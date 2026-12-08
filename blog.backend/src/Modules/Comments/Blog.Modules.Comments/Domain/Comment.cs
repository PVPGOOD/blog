using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Results;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Comments.Contracts;

namespace Blog.Modules.Comments.Domain;

/// <summary>
/// 评论。删除一律是软删除：状态改为 Deleted，保留 IP 哈希、UA、邮箱、匿名令牌等取证字段。
/// </summary>
internal sealed class Comment : AggregateRoot
{
    public const int MaxContentLength = 10_000;
    public const string GuestbookScope = "guestbook";
    public const string PostScopePrefix = "post:";

    private static readonly StateMachine<CommentStatus, CommentModerationAction> Moderation =
        new StateMachine<CommentStatus, CommentModerationAction>("comments.invalid-transition")
            .Permit(CommentStatus.Pending, CommentModerationAction.Approve, CommentStatus.Visible)
            .Permit([CommentStatus.Visible, CommentStatus.Pending], CommentModerationAction.Hide, CommentStatus.Hidden)
            .Permit([CommentStatus.Hidden, CommentStatus.Spam], CommentModerationAction.Show, CommentStatus.Visible)
            .Permit([CommentStatus.Visible, CommentStatus.Pending, CommentStatus.Hidden], CommentModerationAction.MarkSpam, CommentStatus.Spam);

    private Comment() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Scope { get; private set; } = string.Empty;
    public Guid? PostId { get; private set; }
    public Guid? ParentId { get; private set; }
    public Guid ThreadRootId { get; private set; }
    public Guid? UserId { get; private set; }
    public string? GuestName { get; private set; }
    public string? GuestEmail { get; private set; }
    public string? GuestWebsite { get; private set; }
    public string ContentMd { get; private set; } = string.Empty;
    public string ContentHtml { get; private set; } = string.Empty;
    public CommentStatus Status { get; private set; }
    public string? IpHash { get; private set; }
    public string? AnonToken { get; private set; }
    public string? UserAgent { get; private set; }
    public int LikeCount { get; private set; }
    public int DislikeCount { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    public IReadOnlyList<CommentModerationAction> AllowedActions => Moderation.AllowedActions(Status);

    public static Comment Create(
        string scope, Guid? postId, Comment? parent, Guid? userId,
        string? guestName, string? guestEmail, string? guestWebsite,
        string contentMd, CommentStatus status, string? ipHash, string? anonToken, string? userAgent, DateTimeOffset now)
    {
        var comment = new Comment
        {
            Scope = scope,
            PostId = postId,
            ParentId = parent?.Id,
            UserId = userId,
            GuestName = guestName,
            GuestEmail = guestEmail,
            GuestWebsite = guestWebsite,
            ContentMd = contentMd,
            ContentHtml = MarkdownRenderer.RenderComment(contentMd),
            Status = status,
            IpHash = ipHash,
            AnonToken = anonToken,
            UserAgent = Hashing.Truncate(userAgent, 256),
            CreatedAt = now,
        };
        comment.ThreadRootId = parent?.ThreadRootId ?? comment.Id;
        comment.Raise(new CommentCreated(comment.Id, scope, status));
        return comment;
    }

    /// <summary>仓储从数据库行还原（不触发领域事件）。</summary>
    public static Comment Rehydrate(CommentRecord r) => new()
    {
        Id = r.Id,
        Scope = r.Scope,
        PostId = r.PostId,
        ParentId = r.ParentId,
        ThreadRootId = r.ThreadRootId,
        UserId = r.UserId,
        GuestName = r.GuestName,
        GuestEmail = r.GuestEmail,
        GuestWebsite = r.GuestWebsite,
        ContentMd = r.ContentMd,
        ContentHtml = r.ContentHtml,
        Status = r.Status,
        IpHash = r.IpHash,
        AnonToken = r.AnonToken,
        UserAgent = r.UserAgent,
        LikeCount = r.LikeCount,
        DislikeCount = r.DislikeCount,
        CreatedAt = r.CreatedAt,
        DeletedAt = r.DeletedAt,
    };

    public bool IsOwnedBy(Guid? userId, string? anonToken)
        => (userId is not null && UserId == userId)
           || (UserId is null && !string.IsNullOrEmpty(anonToken) && AnonToken == anonToken);

    public Result SoftDelete(DateTimeOffset now)
    {
        if (Status == CommentStatus.Deleted) return Error.Gone("comments.already-deleted", "Comment was already deleted.");
        Status = CommentStatus.Deleted;
        DeletedAt = now;
        Raise(new CommentDeleted(Id, Scope));
        return Result.Ok();
    }

    public Result Moderate(CommentModerationAction action)
    {
        var next = Moderation.Fire(Status, action);
        if (!next.IsSuccess) return next.Error!;
        Status = next.Value;
        Raise(new CommentModerated(Id, Scope, action, Status));
        return Result.Ok();
    }

    public static bool TryParseScope(string? scope, out string? postSlug)
    {
        postSlug = null;
        if (scope == GuestbookScope) return true;
        if (scope is null || !scope.StartsWith(PostScopePrefix, StringComparison.Ordinal)) return false;
        postSlug = scope[PostScopePrefix.Length..];
        return Slugs.IsValid(postSlug);
    }
}

internal sealed record CommentRecord(
    Guid Id, string Scope, Guid? PostId, Guid? ParentId, Guid ThreadRootId, Guid? UserId,
    string? GuestName, string? GuestEmail, string? GuestWebsite, string ContentMd, string ContentHtml, CommentStatus Status,
    string? IpHash, string? AnonToken, string? UserAgent, int LikeCount, int DislikeCount, DateTimeOffset CreatedAt, DateTimeOffset? DeletedAt);

internal sealed class CommentVote
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CommentId { get; set; }
    public Guid? UserId { get; set; }
    public string? AnonToken { get; set; }
    public VoteValue Vote { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
