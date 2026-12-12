using Blog.BuildingBlocks.Results;

namespace Blog.Modules.Content.Contracts;

public sealed record ArticleConflict(string Original, string Upstream);

public sealed record ArticleDraft(
    string Title, string Path, string Branch, string Markdown, string Revision, string UpstreamRevision,
    bool HasDraft, bool CanPublish, ArticleConflict? Conflict, string DraftBranch, bool HasChanges);

public sealed record ArticleDraftCommit(string Revision, DateTimeOffset SavedAt, string Message);
public sealed record ArticleDraftDiff(string Patch);

public sealed record ArticlePreview(
    string Slug, string Title, string? Subtitle, string Description, string Date, string Updated,
    string? Category, IReadOnlyList<string> Tags, bool Featured, int ReadingTime, string? CoverImageUrl, string Content,
    IReadOnlyDictionary<string, string> ImageSources);

public sealed record ArticlePublish(string Commit, bool Synced);
public sealed record ArticleImageLink(string Path);

public interface IPostEditor
{
    Task<Result<ArticleDraft>> GetAsync(Guid id, CancellationToken ct, string? draftBranch = null, bool refresh = true, bool published = false);
    Task<Result<ArticleDraft>> SaveAsync(Guid id, string markdown, string? revision, string? resolveAgainst, CancellationToken ct,
        string? draftBranch = null);
    Task<Result<string[]>> ListBranchesAsync(Guid id, CancellationToken ct);
    Task<Result<ArticleDraft>> CreateBranchAsync(Guid id, string name, string? revision, CancellationToken ct);
    Task<Result<bool>> DeleteBranchAsync(Guid id, string? draftBranch, string revision, CancellationToken ct, bool emptyOnly = false);
    Task<Result<IReadOnlyList<ArticleDraftCommit>>> HistoryAsync(Guid id, string? draftBranch, CancellationToken ct);
    Task<Result<ArticleDraftDiff>> DiffAsync(Guid id, string? draftBranch, string revision, string? from, string? to, CancellationToken ct);
    Task<Result<ArticlePreview>> PreviewSavedAsync(Guid id, string? draftBranch, string revision, CancellationToken ct);
    Task<Result<ArticlePreview>> PreviewAsync(Guid id, string markdown, CancellationToken ct);
    Task<Result<ArticlePublish>> PublishAsync(Guid id, string? revision, CancellationToken ct, string? draftBranch = null);
    Task<Result<ArticleImageLink>> StageImageAsync(Guid id, byte[] bytes, CancellationToken ct);
}
