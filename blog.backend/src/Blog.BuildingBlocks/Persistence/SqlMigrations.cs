using System.Reflection;
using Blog.BuildingBlocks.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Blog.BuildingBlocks.Persistence;

public static class SqlDatabaseServiceCollectionExtensions
{
    public const string ConnectionStringName = "Blog";

    /// <summary>注册全局 <see cref="NpgsqlDataSource"/> 与 <see cref="SqlDatabase"/>（可重复调用，只注册一次）。</summary>
    public static IServiceCollection AddSqlDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(_ =>
        {
            var connectionString = configuration.GetConnectionString(ConnectionStringName)
                ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");
            // Slim builder 只带需要的类型映射，NativeAOT 下体积更小
            var builder = new NpgsqlSlimDataSourceBuilder(connectionString);
            builder.EnableArrays();
            builder.EnableJsonTypes();
            return builder.Build();
        });
        services.TryAddSingleton<SqlDatabase>();
        return services;
    }

    /// <summary>
    /// 注册模块的数据库结构：模块程序集中的 <c>sql/NNN_name.sql</c> 嵌入资源按文件名顺序执行一次，
    /// 执行记录保存在 <c>public.schema_migrations</c>。
    /// </summary>
    public static IServiceCollection AddModuleSchema(this IServiceCollection services, IConfiguration configuration, string module, Assembly assembly)
    {
        services.AddSqlDatabase(configuration);
        services.AddSingleton<IModuleInitializer>(new SqlMigrationInitializer(module, assembly));
        return services;
    }
}

/// <summary>
/// 按模块执行版本化 SQL 脚本：
///   - 全局事务级 advisory lock，多实例同时启动也只会有一个在迁移
///   - 每个脚本在同一事务里执行并记录，失败整体回滚
///   - 基线：模块 schema 里存在 EF 时代的 <c>__ef_migrations_history</c> 时，视为 001 脚本已执行
/// </summary>
internal sealed class SqlMigrationInitializer(string module, Assembly assembly) : IModuleInitializer
{
    private const string ResourcePrefix = "sql/";

    public int Order => 0;

    public async Task InitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<SqlDatabase>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Blog.Migrations");

        var scripts = assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.Ordinal))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        if (scripts.Count == 0) return;

        await using var tx = await db.BeginAsync(ct);
        await tx.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS public.schema_migrations (
                module     varchar(40)  NOT NULL,
                script     varchar(120) NOT NULL,
                applied_at timestamptz  NOT NULL DEFAULT now(),
                PRIMARY KEY (module, script)
            );
            """, ct);
        await tx.ExecuteAsync("SELECT pg_advisory_xact_lock(hashtext('blog.schema-migrations'))", ct);

        var applied = (await tx.QueryAsync("SELECT script FROM public.schema_migrations WHERE module = @module",
            r => r.GetString(0), ct, p => p.Add("module", module))).ToHashSet(StringComparer.Ordinal);

        if (applied.Count == 0 && await tx.ScalarAsync<bool>(
                "SELECT to_regclass(@table) IS NOT NULL", ct, p => p.Add("table", $"{module}.__ef_migrations_history")))
        {
            var baseline = ScriptName(scripts[0]);
            await Record(tx, baseline, ct);
            applied.Add(baseline);
            logger.LogInformation("Schema {Module}: existing EF database, baseline {Script}", module, baseline);
        }

        foreach (var resource in scripts)
        {
            var name = ScriptName(resource);
            if (applied.Contains(name)) continue;

            await using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            var sql = await reader.ReadToEndAsync(ct);

            await tx.ExecuteAsync(sql, ct);
            await Record(tx, name, ct);
            logger.LogInformation("Schema {Module}: applied {Script}", module, name);
        }

        await tx.CommitAsync(ct);
    }

    private Task<int> Record(SqlTransaction tx, string script, CancellationToken ct)
        => tx.ExecuteAsync("INSERT INTO public.schema_migrations (module, script) VALUES (@module, @script)", ct,
            p => p.Add("module", module).Add("script", script));

    private static string ScriptName(string resource) => Path.GetFileNameWithoutExtension(resource[ResourcePrefix.Length..]);
}
