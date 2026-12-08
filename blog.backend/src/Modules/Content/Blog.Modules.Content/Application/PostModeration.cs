using Blog.BuildingBlocks.Events;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Results;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Content.Domain;
using Blog.Modules.Content.Persistence;
using Blog.Modules.Content.Repository;

namespace Blog.Modules.Content.Application;

/// <summary>
/// 紧急下线：不经过 Git 立即让文章对公开不可见，同步时保持锁定；解锁后立即重新同步，恢复为仓库中的状态。
/// </summary>
internal sealed class PostModeration(
    SqlDatabase db,
    IEventPublisher events,
    IContentSyncService sync,
    ContentRepositoryStore repository,
    TimeProvider clock) : IPostModeration
{
    public async Task<Result<AdminPostSummary>> LockAsync(Guid postId, string? reason, CancellationToken ct)
    {
        var trimmed = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (trimmed is { Length: > Post.MaxLockReasonLength })
            return Error.Validation("content.invalid-lock-reason", $"原因最多 {Post.MaxLockReasonLength} 个字符。");

        var post = await PostRepository.GetAsync(db, postId, ct);
        if (post is null) return NotFound();
        if (post.IsLocked) return post.ToAdminSummary();

        var wasPublic = post.IsPublic;
        post.LockedAt = clock.GetUtcNow();
        post.LockReason = trimmed;
        await PostRepository.UpdateAsync(db, post, ct);

        if (wasPublic) await events.PublishAsync([new PostUnpublished(post.Id, post.Slug, post.Title, "紧急下线")], ct);

        // 其他文章里指向它的链接改为纯文字
        if (wasPublic && await repository.ExistsAsync(ct)) await sync.SyncNowAsync(SyncTrigger.Lock, force: true, ct);
        return (await PostRepository.GetAsync(db, postId, ct))!.ToAdminSummary();
    }

    public async Task<Result<AdminPostSummary>> UnlockAsync(Guid postId, CancellationToken ct)
    {
        var post = await PostRepository.GetAsync(db, postId, ct);
        if (post is null) return NotFound();
        if (!post.IsLocked) return post.ToAdminSummary();

        post.LockedAt = null;
        post.LockReason = null;
        post.EverPublic |= post.IsPublic;
        await PostRepository.UpdateAsync(db, post, ct);
        if (post.IsPublic) await events.PublishAsync([new PostPublished(post.Id, post.Slug, post.Title)], ct);

        // 锁定期间仓库可能已经修改（比如删掉了敏感内容）：立即按最新提交重新对齐
        if (await repository.ExistsAsync(ct)) await sync.SyncNowAsync(SyncTrigger.Unlock, force: true, ct);

        return (await PostRepository.GetAsync(db, postId, ct))!.ToAdminSummary();
    }

    private static Error NotFound() => Error.NotFound("content.post-not-found", "Post not found.");
}
