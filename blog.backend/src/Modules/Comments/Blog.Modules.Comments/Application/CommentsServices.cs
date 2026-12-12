using Blog.BuildingBlocks.Context;
using Blog.BuildingBlocks.Paging;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Results;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Comments.Contracts;
using Blog.Modules.Comments.Domain;
using Blog.Modules.Comments.Persistence;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Identity.Contracts;
using Blog.Modules.Site.Contracts;

namespace Blog.Modules.Comments.Application;

internal sealed class CommentsService(
    SqlDatabase db,
    CommentsRepository comments,
    IRequestContext context,
    IPostLookup posts,
    IUserQueries users,
    ISiteProfileService site,
    TimeProvider clock) : ICommentsService
{
    public async Task<Result<CommentView>> CreateAsync(CreateCommentCommand command, CancellationToken ct)
    {
        if (!Comment.TryParseScope(command.Scope, out var slug))
            return Error.Validation("comments.invalid-scope", "Scope must be 'guestbook' or 'post:<slug>'.");
        if (await DiscussionAvailability.CheckAsync(site, slug is null, ct) is { } closed) return closed;

        Guid? postId = null;
        if (slug is not null)
        {
            var post = await posts.FindBySlugAsync(slug, ct);
            if (post is null || post.Status != PostStatus.Published)
                return Error.NotFound("comments.post-not-published", "Post does not exist or is not published.");
            postId = post.Id;
        }

        Comment? parent = null;
        if (command.ParentId is { } parentId)
        {
            parent = await comments.GetAsync(parentId, ct);
            if (parent is null || parent.Scope != command.Scope || parent.Status != CommentStatus.Visible)
                return Error.NotFound("comments.parent-not-found", "Parent comment not found.");
        }

        var content = command.ContentMd?.Trim() ?? string.Empty;
        if (content.Length is 0 or > Comment.MaxContentLength)
            return Error.Validation("comments.invalid-content", $"Content must be 1-{Comment.MaxContentLength} characters.");

        string? guestName = null, guestEmail = null, guestWebsite = null, anonToken = null;
        if (!context.IsAuthenticated)
        {
            guestName = command.GuestName?.Trim();
            if (string.IsNullOrEmpty(guestName) || guestName.Length > 40)
                return Error.Validation("comments.guest-name-required", "Nickname is required (at most 40 characters).");
            guestEmail = string.IsNullOrWhiteSpace(command.GuestEmail) ? null : command.GuestEmail.Trim();
            if (guestEmail is not null && !System.Net.Mail.MailAddress.TryCreate(guestEmail, out _))
                return Error.Validation("comments.invalid-email", "Email is invalid.");
            guestWebsite = string.IsNullOrWhiteSpace(command.GuestWebsite) ? null : command.GuestWebsite.Trim();
            if (guestWebsite is not null && !SafeUrl.IsHttpUrl(guestWebsite))
                return Error.Validation("comments.invalid-website", "Website must be an http(s) URL.");
            anonToken = context.EnsureAnonToken();
        }

        var trusted = context.HasPermission(CommentsPermissions.Moderate);
        var status = !trusted && context.Moderation == ModerationVerdict.Review ? CommentStatus.Pending : CommentStatus.Visible;

        var comment = Comment.Create(command.Scope, postId, parent, context.IsAuthenticated ? context.UserId : null,
            guestName, guestEmail, guestWebsite, content, status, context.IpHash, anonToken, context.UserAgent, clock.GetUtcNow());
        await comments.InsertAsync(comment, ct);

        var displays = await users.GetDisplaysAsync(comment.UserId is { } uid ? [uid] : [], ct);
        return CommentViewMapper.ToView(comment, displays, context, null);
    }

    public async Task<Result> DeleteAsync(Guid commentId, CancellationToken ct)
    {
        var comment = await comments.GetAsync(commentId, ct);
        if (comment is null) return Error.NotFound("comments.not-found", "Comment not found.");

        var allowed = context.HasPermission(CommentsPermissions.Moderate) || comment.IsOwnedBy(context.UserId, context.AnonToken);
        if (!allowed) return Error.Forbidden("comments.not-owner", "You can only delete your own comments.");

        var result = comment.SoftDelete(clock.GetUtcNow());
        if (!result.IsSuccess) return result;
        await comments.UpdateStatusAsync(comment, ct);
        return Result.Ok();
    }

    public async Task<Result<VoteResult>> VoteAsync(Guid commentId, VoteValue vote, CancellationToken ct)
    {
        var scope = await db.ScalarAsync<string>("SELECT scope FROM comments.comments WHERE id = @id AND status = 'Visible'", ct,
            p => p.Add("id", commentId));
        if (scope is null) return Error.NotFound("comments.not-found", "Comment not found.");
        if (await DiscussionAvailability.CheckAsync(site, scope == "guestbook", ct) is { } closed) return closed;

        Guid? userId = context.IsAuthenticated ? context.UserId : null;
        var anonToken = userId is null ? context.EnsureAnonToken() : null;
        var voterClause = userId is not null ? "user_id = @user_id" : "anon_token = @anon_token";

        await using var tx = await db.BeginAsync(ct);

        // 锁住评论行，串行化同一评论的并发投票，计数不会错乱
        await tx.ExecuteAsync("SELECT 1 FROM comments.comments WHERE id = @id FOR UPDATE", ct, p => p.Add("id", commentId));

        var existing = await tx.QueryFirstAsync($"SELECT id, vote FROM comments.votes WHERE comment_id = @comment_id AND {voterClause}",
            r => new ExistingVote(r.Uuid("id"), r.Enum<VoteValue>("vote")), ct,
            p => p.Add("comment_id", commentId).Add("user_id", userId).Add("anon_token", anonToken));

        var previous = existing?.Vote ?? VoteValue.None;
        var likeDelta = (vote == VoteValue.Like ? 1 : 0) - (previous == VoteValue.Like ? 1 : 0);
        var dislikeDelta = (vote == VoteValue.Dislike ? 1 : 0) - (previous == VoteValue.Dislike ? 1 : 0);

        if (vote == VoteValue.None)
        {
            if (existing is not null)
                await tx.ExecuteAsync("DELETE FROM comments.votes WHERE id = @id", ct, p => p.Add("id", existing.Id));
        }
        else if (existing is null)
        {
            await tx.ExecuteAsync("""
                INSERT INTO comments.votes (id, comment_id, user_id, anon_token, vote, created_at)
                VALUES (@id, @comment_id, @user_id, @anon_token, @vote, @created_at)
                """, ct, p => p.Add("id", Guid.NewGuid()).Add("comment_id", commentId).Add("user_id", userId)
                .Add("anon_token", anonToken).Add("vote", vote.ToString()).Add("created_at", clock.GetUtcNow()));
        }
        else if (existing.Vote != vote)
        {
            await tx.ExecuteAsync("UPDATE comments.votes SET vote = @vote WHERE id = @id", ct,
                p => p.Add("id", existing.Id).Add("vote", vote.ToString()));
        }

        var counts = await tx.QueryFirstAsync("""
            UPDATE comments.comments
            SET like_count = GREATEST(0, like_count + @like_delta), dislike_count = GREATEST(0, dislike_count + @dislike_delta)
            WHERE id = @id
            RETURNING like_count, dislike_count
            """, r => new VoteCounts(r.Int("like_count"), r.Int("dislike_count")), ct,
            p => p.Add("id", commentId).Add("like_delta", likeDelta).Add("dislike_delta", dislikeDelta));
        await tx.CommitAsync(ct);

        return new VoteResult(counts!.Likes, counts.Dislikes, vote);
    }

    public async Task<Result<AdminCommentView>> ModerateAsync(Guid commentId, CommentModerationAction action, CancellationToken ct)
    {
        var comment = await comments.GetAsync(commentId, ct);
        if (comment is null) return Error.NotFound("comments.not-found", "Comment not found.");

        var result = comment.Moderate(action);
        if (!result.IsSuccess) return result.Error!;
        await comments.UpdateStatusAsync(comment, ct);

        var displays = await users.GetDisplaysAsync(comment.UserId is { } uid ? [uid] : [], ct);
        return CommentViewMapper.ToAdminView(comment, displays);
    }

    private sealed record ExistingVote(Guid Id, VoteValue Vote);

    private sealed record VoteCounts(int Likes, int Dislikes);
}

internal sealed class CommentsQueries(SqlDatabase db, IRequestContext context, IUserQueries users, IPostLookup posts, ISiteProfileService site) : ICommentsQueries
{
    public async Task<Result<CommentThread>> ListForScopeAsync(string scope, CancellationToken ct)
    {
        if (!Comment.TryParseScope(scope, out var slug))
            return Error.Validation("comments.invalid-scope", "Scope must be 'guestbook' or 'post:<slug>'.");
        if (await DiscussionAvailability.CheckAsync(site, slug is null, ct) is { } closed) return closed;

        // 文章撤回、删除或紧急下线后，评论也不再公开
        if (slug is not null && await posts.FindBySlugAsync(slug, ct) is not { Status: PostStatus.Published })
            return Error.NotFound("comments.post-not-published", "Post does not exist or is not published.");

        var viewerId = context.IsAuthenticated ? context.UserId : null;
        var anonToken = context.AnonToken;

        // 公开可见 + 已删除占位 + 当前访客自己的待审评论
        var raw = await db.QueryAsync($"""
            SELECT {CommentsRepository.Columns} FROM comments.comments
            WHERE scope = @scope AND (
                status IN ('Visible', 'Deleted')
                OR (status = 'Pending' AND (
                    (@viewer_id IS NOT NULL AND user_id = @viewer_id)
                    OR (@anon_token IS NOT NULL AND user_id IS NULL AND anon_token = @anon_token))))
            ORDER BY created_at, id
            """, CommentsRepository.Map, ct, p => p.Add("scope", scope).Add("viewer_id", viewerId).Add("anon_token", anonToken));

        // 楼层根被删 → 整楼隐藏；被删的回复只有仍被引用时才保留占位
        var deletedRoots = raw.Where(c => c.ParentId is null && c.Status == CommentStatus.Deleted).Select(c => c.Id).ToHashSet();
        var referenced = raw.Where(c => c.ParentId is not null).Select(c => c.ParentId!.Value).ToHashSet();
        var visible = raw.Where(c => !deletedRoots.Contains(c.ThreadRootId)
                                     && !(c.Status == CommentStatus.Deleted && c.ParentId is not null && !referenced.Contains(c.Id)))
            .ToList();

        var ids = visible.Select(c => c.Id).ToList();
        Dictionary<Guid, VoteValue> myVotes = [];
        if (ids.Count > 0 && (viewerId is not null || anonToken is not null))
        {
            var voterClause = viewerId is not null ? "user_id = @user_id" : "anon_token = @anon_token";
            var votes = await db.QueryAsync($"SELECT comment_id, vote FROM comments.votes WHERE comment_id = ANY(@ids) AND {voterClause}",
                r => (Id: r.Uuid("comment_id"), Vote: r.Enum<VoteValue>("vote")), ct,
                p => p.Add("ids", ids).Add("user_id", viewerId).Add("anon_token", anonToken));
            myVotes = votes.ToDictionary(v => v.Id, v => v.Vote);
        }

        var displays = await users.GetDisplaysAsync(visible.Where(c => c.UserId is not null).Select(c => c.UserId!.Value), ct);
        var items = visible.Select(c => CommentViewMapper.ToView(c, displays, context, myVotes)).ToList();
        return new CommentThread(items.Count(i => !i.IsDeleted), items);
    }

    public async Task<Paged<AdminCommentView>> AdminListAsync(CommentStatus? status, string? scope, PageRequest page, CancellationToken ct)
    {
        var filter = new SqlFilter()
            .When(status is not null, "status = @status", p => p.Add("status", status.ToString()))
            .When(!string.IsNullOrWhiteSpace(scope), "scope = @scope", p => p.Add("scope", scope));

        var total = await db.ScalarAsync<int>($"SELECT count(*) FROM comments.comments {filter.Sql}", ct, filter.Apply);
        var rows = await db.QueryAsync($"""
            SELECT {CommentsRepository.Columns} FROM comments.comments {filter.Sql}
            ORDER BY created_at DESC, id
            LIMIT @limit OFFSET @offset
            """, CommentsRepository.Map, ct, filter.WithPage(page));
        var displays = await users.GetDisplaysAsync(rows.Where(c => c.UserId is not null).Select(c => c.UserId!.Value), ct);
        return new Paged<AdminCommentView>(rows.Select(c => CommentViewMapper.ToAdminView(c, displays)).ToList(), page.Page, page.PageSize, total);
    }

    public async Task<CommentStats> StatsAsync(CancellationToken ct)
    {
        var groups = await db.QueryAsync("SELECT status, count(*) AS count FROM comments.comments GROUP BY status",
            r => (Status: r.Enum<CommentStatus>("status"), Count: (int)r.Long("count")), ct);
        int Of(CommentStatus st) => groups.FirstOrDefault(g => g.Status == st).Count;
        return new CommentStats(Of(CommentStatus.Visible), Of(CommentStatus.Pending), Of(CommentStatus.Spam), Of(CommentStatus.Hidden), groups.Sum(g => g.Count));
    }
}

internal static class DiscussionAvailability
{
    public static async Task<Error?> CheckAsync(ISiteProfileService site, bool guestbook, CancellationToken ct)
        => await site.IsDiscussionEnabledAsync(guestbook, ct)
            ? null
            : Error.Forbidden("comments.closed", "This discussion is closed.");
}

internal static class CommentViewMapper
{
    public static CommentView ToView(Comment c, IReadOnlyDictionary<Guid, UserDisplay> displays, IRequestContext viewer, IReadOnlyDictionary<Guid, VoteValue>? votes)
    {
        if (c.Status == CommentStatus.Deleted)
        {
            return new CommentView(c.Id, c.Scope, c.ParentId, c.ThreadRootId, "[已删除]", null, null, false, false,
                "<p class=\"deleted-placeholder\">此评论已被删除</p>", 0, 0, VoteValue.None, false, true, false, c.CreatedAt);
        }

        UserDisplay? user = c.UserId is { } uid && displays.TryGetValue(uid, out var d) ? d : null;
        var canDelete = viewer.HasPermission(CommentsPermissions.Moderate)
                        || c.IsOwnedBy(viewer.IsAuthenticated ? viewer.UserId : null, viewer.AnonToken);
        var myVote = votes is not null && votes.TryGetValue(c.Id, out var v) ? v : VoteValue.None;

        return new CommentView(
            c.Id, c.Scope, c.ParentId, c.ThreadRootId,
            user?.Username ?? c.GuestName ?? "匿名",
            user?.AvatarUrl,
            user is not null ? user.Website : c.GuestWebsite,
            user is not null,
            user?.IsAdmin ?? false,
            c.ContentHtml, c.LikeCount, c.DislikeCount, myVote, canDelete, false,
            c.Status == CommentStatus.Pending,
            c.CreatedAt);
    }

    public static AdminCommentView ToAdminView(Comment c, IReadOnlyDictionary<Guid, UserDisplay> displays)
    {
        var name = c.UserId is { } uid && displays.TryGetValue(uid, out var user) ? user.Username : c.GuestName ?? "匿名";
        return new AdminCommentView(c.Id, c.Scope, c.ParentId, c.Status, c.UserId, name, c.GuestEmail, c.GuestWebsite, c.ContentMd,
            c.LikeCount, c.DislikeCount, c.IpHash, c.UserAgent, c.CreatedAt, c.DeletedAt, c.AllowedActions);
    }
}
