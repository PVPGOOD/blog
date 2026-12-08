using Blog.BuildingBlocks.Events;
using Blog.BuildingBlocks.Persistence;
using Blog.Modules.Comments.Contracts;
using Blog.Modules.Comments.Domain;
using Npgsql;

namespace Blog.Modules.Comments.Persistence;

internal sealed class CommentsRepository(SqlDatabase db, IEventPublisher events)
{
    public const string Columns =
        "id, scope, post_id, parent_id, thread_root_id, user_id, guest_name, guest_email, guest_website, content_md, content_html, status, " +
        "ip_hash, anon_token, user_agent, like_count, dislike_count, created_at, deleted_at";

    public Task<Comment?> GetAsync(Guid id, CancellationToken ct)
        => db.QueryFirstAsync($"SELECT {Columns} FROM comments.comments WHERE id = @id", Map, ct, p => p.Add("id", id));

    public async Task InsertAsync(Comment c, CancellationToken ct)
    {
        await db.ExecuteAsync($"""
            INSERT INTO comments.comments ({Columns})
            VALUES (@id, @scope, @post_id, @parent_id, @thread_root_id, @user_id, @guest_name, @guest_email, @guest_website, @content_md, @content_html,
                    @status, @ip_hash, @anon_token, @user_agent, @like_count, @dislike_count, @created_at, @deleted_at)
            """, ct, p => p
            .Add("id", c.Id).Add("scope", c.Scope).Add("post_id", c.PostId).Add("parent_id", c.ParentId).Add("thread_root_id", c.ThreadRootId)
            .Add("user_id", c.UserId).Add("guest_name", c.GuestName).Add("guest_email", c.GuestEmail).Add("guest_website", c.GuestWebsite)
            .Add("content_md", c.ContentMd).Add("content_html", c.ContentHtml).Add("status", c.Status.ToString())
            .Add("ip_hash", c.IpHash).Add("anon_token", c.AnonToken).Add("user_agent", c.UserAgent)
            .Add("like_count", c.LikeCount).Add("dislike_count", c.DislikeCount).Add("created_at", c.CreatedAt).Add("deleted_at", c.DeletedAt));
        await events.PublishAsync(c.DequeueEvents(), ct);
    }

    /// <summary>状态变更（审核、软删除）。点赞计数由投票单独原子更新，不在这里覆盖。</summary>
    public async Task UpdateStatusAsync(Comment c, CancellationToken ct)
    {
        await db.ExecuteAsync("UPDATE comments.comments SET status = @status, deleted_at = @deleted_at WHERE id = @id", ct,
            p => p.Add("id", c.Id).Add("status", c.Status.ToString()).Add("deleted_at", c.DeletedAt));
        await events.PublishAsync(c.DequeueEvents(), ct);
    }

    public static Comment Map(NpgsqlDataReader r) => Comment.Rehydrate(new CommentRecord(
        r.Uuid("id"), r.Str("scope"), r.UuidN("post_id"), r.UuidN("parent_id"), r.Uuid("thread_root_id"), r.UuidN("user_id"),
        r.StrN("guest_name"), r.StrN("guest_email"), r.StrN("guest_website"), r.Str("content_md"), r.Str("content_html"),
        r.Enum<CommentStatus>("status"), r.StrN("ip_hash"), r.StrN("anon_token"), r.StrN("user_agent"),
        r.Int("like_count"), r.Int("dislike_count"), r.Time("created_at"), r.TimeN("deleted_at")));
}
