using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Events;
using Blog.BuildingBlocks.Jobs;
using Blog.BuildingBlocks.Persistence;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Content.Repository;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Modules.Content.Sync;

/// <summary>
/// 定时发布：date 到点的文章改为已发布（锁定的文章状态照改，但不对公开可见、不发事件）。
/// 有文章上线时重新同步一次，引用了这些文章的其他文章随之把纯文字恢复为链接。
/// </summary>
internal sealed class ScheduledPublishJob(TimeProvider clock) : IScheduledJob
{
    public string Name => "content.scheduled-publish";
    public TimeSpan Interval => TimeSpan.FromMinutes(1);

    public async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<SqlDatabase>();
        var due = await db.QueryAsync("""
            UPDATE content.posts SET status = 'Published', published_at = publish_at, updated_at = greatest(updated_at, publish_at), publish_at = NULL,
                ever_public = ever_public OR locked_at IS NULL
            WHERE status = 'Scheduled' AND publish_at <= @now
            RETURNING id, slug, title, locked_at
            """, r => (Id: r.Uuid("id"), Slug: r.Str("slug"), Title: r.Str("title"), Locked: r.TimeN("locked_at") is not null), ct,
            p => p.Add("now", clock.GetUtcNow()));

        var published = due.Where(d => !d.Locked).Select(d => (IDomainEvent)new PostPublished(d.Id, d.Slug, d.Title)).ToList();
        if (published.Count == 0) return;
        await services.GetRequiredService<IEventPublisher>().PublishAsync(published, ct);
        if (await services.GetRequiredService<ContentRepositoryStore>().ExistsAsync(ct))
            await services.GetRequiredService<IContentSyncService>().SyncNowAsync(SyncTrigger.Schedule, force: true, ct);
    }
}

/// <summary>兜底轮询：Webhook 丢失时，最多延迟一个周期也能同步到最新提交（提交未变化时不做任何事）。</summary>
internal sealed class ContentPollJob : IScheduledJob
{
    public string Name => "content.poll";
    public TimeSpan Interval => TimeSpan.FromMinutes(5);

    public async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        if (await services.GetRequiredService<ContentRepositoryStore>().ExistsAsync(ct))
            services.GetRequiredService<IContentSyncService>().Request(SyncTrigger.Poll);
    }
}

/// <summary>
/// 清理不再被任何文章引用、也没有被其他模块声明使用（<see cref="IMediaAssetReferences"/>），
/// 且超过保留期未出现在同步中的图片（保留期内被缓存的旧页面仍能加载图片）。
/// </summary>
internal sealed class AssetPurgeJob(TimeProvider clock) : IScheduledJob
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    public string Name => "content.asset-purge";
    public TimeSpan Interval => TimeSpan.FromHours(6);

    public async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var references in services.GetServices<IMediaAssetReferences>())
            keep.UnionWith(await references.ReferencedHashesAsync(ct));

        await services.GetRequiredService<SqlDatabase>().ExecuteAsync("""
            DELETE FROM content.assets a
            WHERE a.last_seen_at < @threshold
              AND NOT (a.hash = ANY(@keep))
              AND NOT EXISTS (
                  SELECT 1 FROM content.posts p
                  WHERE p.content_md LIKE '%' || a.hash || '%' OR p.cover_image_url LIKE '%' || a.hash || '%' OR p.og_image LIKE '%' || a.hash || '%')
            """, ct, p => p.Add("threshold", clock.GetUtcNow() - Retention).Add("keep", keep));
    }
}
