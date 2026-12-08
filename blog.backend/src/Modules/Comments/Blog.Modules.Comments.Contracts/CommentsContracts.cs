using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Paging;
using Blog.BuildingBlocks.Results;

namespace Blog.Modules.Comments.Contracts;

public static class CommentsPermissions
{
    public const string Moderate = "comments.moderate";
}

public enum CommentStatus { Visible, Pending, Hidden, Spam, Deleted }

public enum CommentModerationAction { Approve, Hide, Show, MarkSpam }

public enum VoteValue { None, Like, Dislike }

public sealed record CommentView(
    Guid Id,
    string Scope,
    Guid? ParentId,
    Guid ThreadRootId,
    string AuthorName,
    string? AuthorAvatarUrl,
    string? AuthorWebsite,
    bool IsRegistered,
    bool IsSiteAuthor,
    string ContentHtml,
    int LikeCount,
    int DislikeCount,
    VoteValue MyVote,
    bool CanDelete,
    bool IsDeleted,
    bool IsPending,
    DateTimeOffset CreatedAt);

public sealed record CommentThread(int Total, IReadOnlyList<CommentView> Items);

public sealed record AdminCommentView(
    Guid Id,
    string Scope,
    Guid? ParentId,
    CommentStatus Status,
    Guid? UserId,
    string AuthorName,
    string? GuestEmail,
    string? GuestWebsite,
    string ContentMd,
    int LikeCount,
    int DislikeCount,
    string? IpHash,
    string? UserAgent,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DeletedAt,
    IReadOnlyList<CommentModerationAction> AllowedActions);

public sealed record CreateCommentCommand(
    string Scope,
    Guid? ParentId,
    string? GuestName,
    string? GuestEmail,
    string? GuestWebsite,
    string ContentMd);

public sealed record VoteResult(int LikeCount, int DislikeCount, VoteValue MyVote);

public sealed record CommentStats(int Visible, int Pending, int Spam, int Hidden, int Total);

public interface ICommentsService
{
    Task<Result<CommentView>> CreateAsync(CreateCommentCommand command, CancellationToken ct);
    Task<Result> DeleteAsync(Guid commentId, CancellationToken ct);
    Task<Result<VoteResult>> VoteAsync(Guid commentId, VoteValue vote, CancellationToken ct);
    Task<Result<AdminCommentView>> ModerateAsync(Guid commentId, CommentModerationAction action, CancellationToken ct);
}

public interface ICommentsQueries
{
    Task<Result<CommentThread>> ListForScopeAsync(string scope, CancellationToken ct);
    Task<Paged<AdminCommentView>> AdminListAsync(CommentStatus? status, string? scope, PageRequest page, CancellationToken ct);
    Task<CommentStats> StatsAsync(CancellationToken ct);
}

public abstract record CommentEvent(Guid CommentId, string Scope) : IAuditableEvent
{
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public abstract string Action { get; }
    public string TargetType => "comment";
    public string TargetId => CommentId.ToString();
    public virtual string? Summary => Scope;
}

public sealed record CommentCreated(Guid CommentId, string Scope, CommentStatus Status) : CommentEvent(CommentId, Scope)
{
    public override string Action => "comment.create";
    public override string? Summary => $"{Scope} ({Status.ToString().ToLowerInvariant()})";
}

public sealed record CommentDeleted(Guid CommentId, string Scope) : CommentEvent(CommentId, Scope)
{
    public override string Action => "comment.delete";
}

public sealed record CommentModerated(Guid CommentId, string Scope, CommentModerationAction Moderation, CommentStatus NewStatus) : CommentEvent(CommentId, Scope)
{
    public override string Action => "comment.moderate";
    public override string? Summary => $"{Moderation} → {NewStatus}";
}
