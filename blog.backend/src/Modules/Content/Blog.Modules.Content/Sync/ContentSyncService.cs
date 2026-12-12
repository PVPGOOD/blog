using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Blog.BuildingBlocks.Events;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Results;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Content.Persistence;
using Blog.Modules.Content.Repository;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Blog.Modules.Content.Sync;

internal sealed class ContentOptions
{
    /// <summary>front matter 日期不带时区时使用的时区（IANA 或 Windows 时区 ID）；找不到时按 +08:00。</summary>
    public string TimeZone { get; set; } = "Asia/Shanghai";

    /// <summary>提交状态里的「详情」链接（例如管理后台内容仓库页）；为空则不带链接。</summary>
    public string? StatusTargetUrl { get; set; }

    public TimeSpan DefaultOffset(DateTimeOffset at)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(TimeZone).GetUtcOffset(at);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeSpan.FromHours(8);
        }
    }
}

/// <summary>
/// 同步入口：Webhook / 定时轮询 / 手动 / 解锁 / 连接仓库都走这里。
/// 同一时间只有一次同步（进程内信号量 + 事务级 advisory lock，多实例也安全）；排队请求合并为一次。
/// </summary>
internal sealed class ContentSyncService(
    SqlDatabase db,
    ContentRepositoryStore store,
    GiteaClient gitea,
    GitHubClient github,
    ContentSyncQueue queue,
    IEventPublisher events,
    IOptions<ContentOptions> options,
    TimeProvider clock,
    ILogger<ContentSyncService> logger) : IContentSyncService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public void Request(SyncTrigger trigger) => queue.Enqueue(trigger);

    public async Task<Result<SyncRunView>> SyncNowAsync(SyncTrigger trigger, bool force, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var settings = await store.GetAsync(ct);
            if (settings is null)
                return Error.Conflict("content.repository-not-connected", "尚未连接内容仓库，或保存的令牌已无法解密，请重新连接。");

            return await RunAsync(settings, trigger, force, ct);
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<SyncRunView> RunAsync(RepositorySettings settings, SyncTrigger trigger, bool force, CancellationToken ct)
    {
        var started = clock.GetUtcNow();
        string? commit = null;
        try
        {
            commit = settings.IsGitHub
                ? await github.GetHeadAsync(settings.Token, settings.Owner, settings.Name, settings.Branch, ct)
                : (await gitea.GetBranchAsync(settings.Endpoint, settings.Owner, settings.Name, settings.Branch, ct))?.Commit.Id;
            if (commit is null)
                return await RecordFailureAsync(trigger, null, started, [new SyncIssue(null, null, $"分支 {settings.Branch} 不存在（仓库是空的？）")], ct);

            if (!force && await LastSucceededCommitAsync(ct) == commit)
                return new SyncRunView(Guid.Empty, trigger, SyncOutcome.Skipped, commit, started, clock.GetUtcNow(), 0, 0, 0, 0, [], []);

            var bytes = settings.IsGitHub
                ? await github.DownloadArchiveAsync(settings.Token, settings.Owner, settings.Name, commit, ct)
                : await gitea.DownloadArchiveAsync(settings.Endpoint, settings.Owner, settings.Name, commit, ct);
            var archive = ContentArchive.FromTarGz(bytes);
            var now = clock.GetUtcNow();

            await using var tx = await db.BeginAsync(ct);
            if (!await tx.ScalarAsync<bool>("SELECT pg_try_advisory_xact_lock(hashtext('content.sync'))", ct))
                return new SyncRunView(Guid.Empty, trigger, SyncOutcome.Skipped, commit, started, clock.GetUtcNow(), 0, 0, 0, 0, [],
                    [new SyncIssue(null, null, "另一个实例正在同步")]);

            var existing = await PostRepository.ListAllAsync(tx, ct);
            var plan = ContentSyncEngine.Plan(archive, existing, commit, now, options.Value.DefaultOffset(now));
            if (plan.Errors.Count > 0)
            {
                await tx.DisposeAsync();
                return await RecordFailureAsync(trigger, commit, started, plan.Errors, ct, settings);
            }

            await ContentSyncEngine.ApplyAsync(tx, plan, now, ct);
            var run = new SyncRunView(Guid.NewGuid(), trigger, SyncOutcome.Succeeded, commit, started, clock.GetUtcNow(),
                plan.Count(PostChange.Added), plan.Count(PostChange.Updated), plan.Count(PostChange.Removed), plan.Count(PostChange.Unchanged),
                [], plan.Warnings);
            await InsertRunAsync(tx, run, ct);
            await tx.CommitAsync(ct);

            var published = plan.Events.ToList();
            published.Add(new ContentSynced(run.Id, commit, run.Outcome, run.Added, run.Updated, run.Removed));
            await events.PublishAsync(published, ct);

            await SetStatusAsync(settings, commit, "success",
                $"已同步：新增 {run.Added} · 更新 {run.Updated} · 下线 {run.Removed}{(run.Warnings.Count > 0 ? $" · {run.Warnings.Count} 个提示" : "")}", ct);
            logger.LogInformation("Content synced at {Commit}: +{Added} ~{Updated} -{Removed}", commit[..Math.Min(8, commit.Length)], run.Added, run.Updated, run.Removed);
            return run;
        }
        catch (Exception ex) when (ex is GiteaException or GitHubException)
        {
            logger.LogWarning("Content sync failed: {Message}", ex.Message);
            return await RecordFailureAsync(trigger, commit, started, [new SyncIssue(null, null, ex.Message)], ct);
        }
        catch (InvalidDataException ex)
        {
            return await RecordFailureAsync(trigger, commit, started, [new SyncIssue(null, null, $"无法读取仓库归档：{ex.Message}")], ct, settings);
        }
    }

    public async Task<bool> AcceptWebhookAsync(string? signature, string? eventName, ReadOnlyMemory<byte> body, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(signature)) return false;
        var settings = await store.GetAsync(ct);
        if (settings?.WebhookSecret is not { Length: > 0 } secret) return false;

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body.Span);
        byte[] presented;
        try
        {
            presented = Convert.FromHexString(signature.Trim());
        }
        catch (FormatException)
        {
            return false;
        }
        if (!CryptographicOperations.FixedTimeEquals(expected, presented)) return false;

        await store.TouchWebhookAsync(clock.GetUtcNow(), ct);
        if (!string.Equals(eventName, "push", StringComparison.OrdinalIgnoreCase)) return true;

        try
        {
            var push = JsonSerializer.Deserialize(body.Span, GiteaJsonContext.Default.GiteaPushEvent);
            if (push?.Ref is { } pushedRef && pushedRef != $"refs/heads/{settings.Branch}") return true;
        }
        catch (JsonException)
        {
            // 签名正确但内容无法解析：仍然触发一次同步，由同步自己读取最新提交
        }

        queue.Enqueue(SyncTrigger.Webhook);
        return true;
    }

    public async Task<IReadOnlyList<SyncRunView>> ListRunsAsync(int limit, CancellationToken ct)
        => await db.QueryAsync("""
            SELECT id, trigger, outcome, commit, started_at, finished_at, added, updated, removed, unchanged, errors::text AS errors, warnings::text AS warnings
            FROM content.sync_runs
            ORDER BY started_at DESC, id
            LIMIT @limit
            """, MapRun, ct, p => p.Add("limit", Math.Clamp(limit, 1, 100)));

    internal static Task<SyncRunView?> LatestRunAsync(ISqlExecutor db, CancellationToken ct)
        => db.QueryFirstAsync("""
            SELECT id, trigger, outcome, commit, started_at, finished_at, added, updated, removed, unchanged, errors::text AS errors, warnings::text AS warnings
            FROM content.sync_runs ORDER BY started_at DESC, id LIMIT 1
            """, MapRun, ct);

    private Task<string?> LastSucceededCommitAsync(CancellationToken ct)
        => db.ScalarAsync<string?>("SELECT commit FROM content.sync_runs WHERE outcome = 'Succeeded' ORDER BY started_at DESC LIMIT 1", ct);

    private async Task<SyncRunView> RecordFailureAsync(SyncTrigger trigger, string? commit, DateTimeOffset started, IReadOnlyList<SyncIssue> errors,
        CancellationToken ct, RepositorySettings? statusTarget = null)
    {
        var run = new SyncRunView(Guid.NewGuid(), trigger, SyncOutcome.Failed, commit, started, clock.GetUtcNow(), 0, 0, 0, 0, errors, []);
        await InsertRunAsync(db, run, ct);
        await events.PublishAsync([new ContentSynced(run.Id, commit, run.Outcome, 0, 0, 0)], ct);

        if (statusTarget is not null && commit is not null)
        {
            var first = errors[0];
            var where = first.Path is null ? "" : $"{first.Path}{(first.Field is null ? "" : $" {first.Field}")}：";
            await SetStatusAsync(statusTarget, commit, "failure", $"同步失败（{errors.Count} 个错误）{where}{first.Message}", ct);
        }
        return run;
    }

    private async Task SetStatusAsync(RepositorySettings settings, string commit, string state, string description, CancellationToken ct)
    {
        if (settings.IsGitHub) return;

        try
        {
            await gitea.SetCommitStatusAsync(settings.Endpoint, settings.Owner, settings.Name, commit, state, description, options.Value.StatusTargetUrl, ct);
        }
        catch (GiteaException ex)
        {
            logger.LogWarning("Could not set commit status: {Message}", ex.Message);
        }
    }

    private static Task InsertRunAsync(ISqlExecutor executor, SyncRunView run, CancellationToken ct)
        => executor.ExecuteAsync("""
            INSERT INTO content.sync_runs (id, trigger, outcome, commit, started_at, finished_at, added, updated, removed, unchanged, errors, warnings)
            VALUES (@id, @trigger, @outcome, @commit, @started_at, @finished_at, @added, @updated, @removed, @unchanged, @errors, @warnings)
            """, ct, p => p
            .Add("id", run.Id).Add("trigger", run.Trigger.ToString()).Add("outcome", run.Outcome.ToString()).Add("commit", run.Commit)
            .Add("started_at", run.StartedAt).Add("finished_at", run.FinishedAt).Add("added", run.Added).Add("updated", run.Updated)
            .Add("removed", run.Removed).Add("unchanged", run.Unchanged)
            .Json("errors", JsonSerializer.Serialize(Cap(run.Errors), SyncJsonContext.Default.ListSyncIssue))
            .Json("warnings", JsonSerializer.Serialize(Cap(run.Warnings), SyncJsonContext.Default.ListSyncIssue)));

    /// <summary>单次记录最多保存 200 条问题，避免一次异常提交写出巨大的行。</summary>
    private static List<SyncIssue> Cap(IReadOnlyList<SyncIssue> issues) => issues.Take(200).ToList();

    private static SyncRunView MapRun(NpgsqlDataReader r)
        => new(r.Uuid("id"), r.Enum<SyncTrigger>("trigger"), r.Enum<SyncOutcome>("outcome"), r.StrN("commit"), r.Time("started_at"),
            r.Time("finished_at"), r.Int("added"), r.Int("updated"), r.Int("removed"), r.Int("unchanged"),
            JsonSerializer.Deserialize(r.Str("errors"), SyncJsonContext.Default.ListSyncIssue) ?? [],
            JsonSerializer.Deserialize(r.Str("warnings"), SyncJsonContext.Default.ListSyncIssue) ?? []);
}

/// <summary>同步请求队列：容量 1，排队期间的新请求直接合并。</summary>
internal sealed class ContentSyncQueue
{
    private readonly Channel<SyncTrigger> _channel = Channel.CreateBounded<SyncTrigger>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public void Enqueue(SyncTrigger trigger) => _channel.Writer.TryWrite(trigger);

    public IAsyncEnumerable<SyncTrigger> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}

/// <summary>后台执行排队的同步。</summary>
internal sealed class ContentSyncWorker(ContentSyncQueue queue, IServiceScopeFactory scopes, ILogger<ContentSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var trigger in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IContentSyncService>().SyncNowAsync(trigger, force: false, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Content sync ({Trigger}) crashed", trigger);
            }
        }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(List<SyncIssue>))]
internal sealed partial class SyncJsonContext : JsonSerializerContext;
