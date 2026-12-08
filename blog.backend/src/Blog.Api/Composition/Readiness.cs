using Blog.Modules.Identity.Contracts;
using Npgsql;

namespace Blog.Api.Composition;

/// <summary>就绪检查的一项。Detail 只在内网网关请求中返回（可能含连接错误等内部信息）。</summary>
public sealed record ReadyCheck(string Key, bool Ok, string? Code, string? Detail);

/// <summary>
/// GET /api/ready 的响应。
///   Scope          public（公网）或 admin（内网网关）
///   SetupAvailable 仅 admin：数据库就绪但还没有管理员，可以在管理后台创建第一个管理员
/// </summary>
public sealed record ReadyResponse(bool Ready, string Scope, IReadOnlyList<ReadyCheck> Checks, bool? SetupAvailable);

/// <summary>
/// 服务就绪状态：
///   database  能连上数据库，且各模块迁移与初始化已完成（启动时先试一次，失败由 <see cref="DatabaseInitializer"/> 重试）
///   admin     至少有一个管理员（没有时需要在管理后台完成初始化）
/// </summary>
public sealed class Readiness(IConfiguration configuration, ILogger<Readiness> logger)
{
    public const string DatabaseKey = "database";
    public const string AdminKey = "admin";

    private readonly SemaphoreSlim _initLock = new(1, 1);
    private volatile bool _initialized;
    private volatile bool _hasAdmin;
    private string? _initError;

    public bool IsInitialized => _initialized;

    /// <summary>执行迁移与模块初始化；已完成则直接返回 true。失败只记录，不抛出。</summary>
    public async Task<bool> TryInitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        if (_initialized) return true;
        if (!configuration.GetValue("Database:MigrateOnStartup", true))
        {
            _initialized = true;
            return true;
        }

        await _initLock.WaitAsync(ct);
        try
        {
            if (_initialized) return true;
            await services.InitializeModulesAsync(ct);
            _initialized = true;
            _initError = null;
            logger.LogInformation("Database initialized");
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _initError = ex.Message;
            logger.LogError("Database initialization failed, will retry: {Message}", ex.Message);
            return false;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public async Task<ReadyResponse> CheckAsync(IServiceProvider services, bool detailed, CancellationToken ct)
    {
        var checks = new List<ReadyCheck>(2);
        string? detail(string? value) => detailed ? value : null;

        var databaseOk = false;
        if (!_initialized)
        {
            checks.Add(new ReadyCheck(DatabaseKey, false, "database.not-initialized",
                detail($"数据库未连接或迁移未完成，服务每 10 秒自动重试。最近错误：{_initError ?? "（尚未尝试）"}")));
        }
        else
        {
            try
            {
                var dataSource = services.GetRequiredService<NpgsqlDataSource>();
                await using var command = dataSource.CreateCommand("SELECT 1");
                command.CommandTimeout = 3;
                await command.ExecuteScalarAsync(ct);
                databaseOk = true;
                checks.Add(new ReadyCheck(DatabaseKey, true, null, null));
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
                checks.Add(new ReadyCheck(DatabaseKey, false, "database.unavailable", detail($"数据库暂时不可用：{ex.Message}")));
            }
        }

        if (!databaseOk)
        {
            checks.Add(new ReadyCheck(AdminKey, false, "database.unavailable", detail("数据库就绪后才能检查管理员账户。")));
        }
        else
        {
            // 有管理员后不会再变回没有，缓存正结果避免每次查询
            if (!_hasAdmin)
            {
                await using var scope = services.CreateAsyncScope();
                _hasAdmin = await scope.ServiceProvider.GetRequiredService<IAdminBootstrapper>().HasAdminAsync(ct);
            }
            checks.Add(_hasAdmin
                ? new ReadyCheck(AdminKey, true, null, null)
                : new ReadyCheck(AdminKey, false, "setup.admin-missing", detail("还没有管理员账户：请在管理后台完成初始化，创建第一个管理员。")));
        }

        var ready = checks.All(c => c.Ok);
        return new ReadyResponse(ready, detailed ? "admin" : "public", checks, detailed ? databaseOk && !_hasAdmin : null);
    }

    /// <summary>初始化向导创建管理员后调用。</summary>
    public void MarkAdminCreated() => _hasAdmin = true;
}

/// <summary>启动时数据库初始化失败的话，每 10 秒重试一次，直到成功。</summary>
public sealed class DatabaseInitializer(Readiness readiness, IServiceProvider services) : BackgroundService
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!readiness.IsInitialized && !stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(RetryInterval, stoppingToken);
            await readiness.TryInitializeAsync(services, stoppingToken);
        }
    }
}
