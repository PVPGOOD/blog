using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Paging;
using Blog.BuildingBlocks.Results;

namespace Blog.Modules.Content.Contracts;

public static class ContentPermissions
{
    public const string ReadDrafts = "posts.read-drafts";
    public const string Lock = "posts.lock";
    public const string Sync = "content.sync";
    public const string Repository = "content.repository";
    public const string PagesWrite = "pages.write";
    public const string Edit = "posts.edit";
    public const string Publish = "posts.publish";
}

/// <summary>
/// 文章状态，全部由内容仓库推导（见 docs/content-lifecycle.md）：
///   Draft      front matter 里 draft: true
///   Scheduled  date 在未来，到点由定时任务改为 Published
///   Published  其余情况
///   Removed    文件已从仓库删除（公开访问 410，评论与阅读量保留，文件恢复后文章也恢复）
/// 被锁定（紧急下线）的文章保留推导出的状态，但公开读取一律视为不可见。
/// </summary>
public enum PostStatus { Draft, Scheduled, Published, Removed }

// ───────────── 公开读取 ─────────────

/// <summary>CreatedAt 为文章创建时间（front matter 的 created），UpdatedAt 为最后修改时间。</summary>
public sealed record PostSummary(
    Guid Id,
    string Slug,
    string Title,
    string? Subtitle,
    string Summary,
    string? Category,
    IReadOnlyList<string> Tags,
    bool Featured,
    int ReadingMinutes,
    string? CoverImageUrl,
    DateTimeOffset? PublishedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset CreatedAt,
    int CharacterCount = 0);

public sealed record SeoOverrides(
    string? SeoTitle,
    string? SeoDescription,
    string? OgImage,
    string? CanonicalOverride,
    bool NoIndex)
{
    public static readonly SeoOverrides None = new(null, null, null, null, false);
}

/// <summary>SummaryIsExcerpt：摘要是从正文开头自动截取的（front matter 没写 summary），文章页不必在标题下重复显示。</summary>
public sealed record PublishedPost(PostSummary Summary, string ContentMd, string ContentHtml, SeoOverrides Seo, bool SummaryIsExcerpt = false);

public enum PublicPostKind { Found, Moved, Gone, NotFound }

public sealed record PublicPostResult(PublicPostKind Kind, PublishedPost? Post = null, string? MovedToSlug = null);

public sealed record PublishedPostQuery(string? Query, string? Category, string? Tag, bool? Featured, string? Sort, PageRequest Page);

public sealed record TaxonomyCount(string Name, int Count, DateTimeOffset? LatestUpdatedAt);

public sealed record ArchiveEntry(Guid Id, string Slug, string Title, DateTimeOffset PublishedAt);

public sealed record PageView(string Key, string Title, string ContentMd, string ContentHtml, DateTimeOffset UpdatedAt, long Version);

/// <summary>内容仓库里的图片（按内容哈希寻址，永久缓存）。</summary>
public sealed record ContentAsset(string Hash, string ContentType, byte[] Data);

/// <summary>
/// 图片库（/media/{sha256}.{ext}）：文章图片由同步写入；其他模块（如友链头像）也可以存图，
/// 共用同一套存储、永久缓存与前台 / 后台的 /media 代理。
/// </summary>
public interface IMediaAssetStore
{
    /// <summary>按内容哈希去重保存，返回站内地址 /media/{sha256}.{ext}；不支持的图片类型返回 null。</summary>
    Task<string?> StoreAsync(byte[] data, string contentType, CancellationToken ct);
}

/// <summary>其他模块声明仍在使用的图片（哈希），图片清理任务不会删除它们。</summary>
public interface IMediaAssetReferences
{
    Task<IReadOnlyCollection<string>> ReferencedHashesAsync(CancellationToken ct);
}

// ───────────── 后台 ─────────────

/// <summary>文章在内容仓库中的来源。</summary>
public sealed record PostSource(string Path, string Commit, DateTimeOffset SyncedAt);

/// <summary>紧急下线：锁定期间同步不会让文章重新上线，直到解除锁定。</summary>
public sealed record PostLock(DateTimeOffset LockedAt, string? Reason);

public sealed record AdminPostSummary(
    Guid Id,
    string Slug,
    PostStatus Status,
    string Title,
    string? Category,
    IReadOnlyList<string> Tags,
    bool Featured,
    DateTimeOffset? PublishAt,
    DateTimeOffset? PublishedAt,
    DateTimeOffset UpdatedAt,
    PostSource Source,
    PostLock? Lock);

public sealed record AdminPostDetail(
    AdminPostSummary Post,
    string? Subtitle,
    string Summary,
    string ContentMd,
    string ContentHtml,
    string? CoverImageUrl,
    SeoOverrides Seo,
    IReadOnlyList<string> RedirectFrom,
    int ReadingMinutes);

public sealed record AdminPostQuery(PostStatus? Status, string? Query, string? Sort, PageRequest Page);

public sealed record PostCounts(int Total, int Published, int Drafts, int Scheduled, int Removed);

public sealed record CategoryStat(string Name, int PostCount, int PublishedCount, DateTimeOffset? LatestPostAt);

public sealed record PostRef(Guid Id, string Slug, string Title, PostStatus Status, DateTimeOffset? PublishedAt);

public interface IPostQueries
{
    Task<Paged<PostSummary>> ListPublishedAsync(PublishedPostQuery query, CancellationToken ct);
    Task<PublicPostResult> GetPublishedAsync(string slug, CancellationToken ct);
    Task<IReadOnlyList<ArchiveEntry>> ListArchiveAsync(CancellationToken ct);
    Task<IReadOnlyList<TaxonomyCount>> ListCategoriesAsync(CancellationToken ct);
    Task<IReadOnlyList<TaxonomyCount>> ListTagsAsync(CancellationToken ct);

    Task<Paged<AdminPostSummary>> AdminListAsync(AdminPostQuery query, CancellationToken ct);
    Task<AdminPostDetail?> AdminGetAsync(Guid postId, CancellationToken ct);
    Task<IReadOnlyList<CategoryStat>> AdminListCategoriesAsync(CancellationToken ct);
    Task<PostCounts> CountAsync(CancellationToken ct);

    /// <summary>RSS / sitemap 用：按发布时间倒序的已发布文章（含正文 HTML）。</summary>
    Task<IReadOnlyList<PublishedPost>> ListLatestPublishedAsync(int limit, CancellationToken ct);

    /// <summary>按哈希读取图片；includeUnpublished 为 false 时只返回公开文章（或不属于任何文章）的图片。</summary>
    Task<ContentAsset?> GetAssetAsync(string hash, bool includeUnpublished, CancellationToken ct);
}

public interface IPostLookup
{
    Task<PostRef?> FindBySlugAsync(string slug, CancellationToken ct);
    Task<PostRef?> FindByIdAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyDictionary<Guid, PostRef>> FindManyAsync(IEnumerable<Guid> ids, CancellationToken ct);
    Task<IReadOnlySet<string>> ExistingPublishedSlugsAsync(IEnumerable<string> slugs, CancellationToken ct);
}

public interface IPostModeration
{
    /// <summary>紧急下线：立即对公开不可见，并在同步时保持下线。</summary>
    Task<Result<AdminPostSummary>> LockAsync(Guid postId, string? reason, CancellationToken ct);

    /// <summary>解除锁定并立即重新同步，状态恢复为仓库中的状态。</summary>
    Task<Result<AdminPostSummary>> UnlockAsync(Guid postId, CancellationToken ct);
}

public interface IPageService
{
    Task<PageView?> GetAsync(string key, CancellationToken ct);
    Task<IReadOnlyList<PageView>> ListAsync(CancellationToken ct);
    Task<Result<PageView>> UpsertAsync(string key, string title, string contentMd, long? expectedVersion, CancellationToken ct);
}

// ───────────── 内容仓库 ─────────────

/// <summary>连接 Gitea 或 GitHub；地址为 https://github.com 时使用只读同步，不需要回调地址。</summary>
public sealed record ConnectRepositoryCommand(
    string GiteaUrl,
    string Token,
    string? Owner,
    string Name,
    bool Private,
    string? Branch,
    string? WebhookBaseUrl);

public sealed record RepositoryWebhook(long Id, string Url, DateTimeOffset? LastReceivedAt);

public sealed record ContentRepositoryView(
    string GiteaUrl,
    string Owner,
    string Name,
    string Branch,
    string WebUrl,
    string CloneUrl,
    string TokenUser,
    RepositoryWebhook? Webhook,
    DateTimeOffset ConnectedAt,
    SyncRunView? LastSync);

/// <summary>TemplateFilesUpdated：由后端维护、内容有变化而被覆盖更新的文件（Blog 插件）。</summary>
public sealed record ConnectRepositoryResult(ContentRepositoryView Repository, bool Created, IReadOnlyList<string> TemplateFilesAdded,
    IReadOnlyList<string> TemplateFilesUpdated);

/// <summary>FilesAdded：补充的缺失文件；FilesUpdated：更新到新版本的 Blog 插件文件。其他已有文件不会被覆盖。</summary>
public sealed record TemplateUpdateResult(IReadOnlyList<string> FilesAdded, IReadOnlyList<string> FilesUpdated);

public interface IContentRepositoryService
{
    /// <summary>未连接时返回 null。</summary>
    Task<ContentRepositoryView?> GetAsync(CancellationToken ct);
    Task<Result<ConnectRepositoryResult>> ConnectAsync(ConnectRepositoryCommand command, CancellationToken ct);
    Task<Result<ContentRepositoryView>> ReplaceTokenAsync(string token, CancellationToken ct);
    Task<Result<ContentRepositoryView>> RepairWebhookAsync(string? webhookBaseUrl, CancellationToken ct);
    Task<Result<TemplateUpdateResult>> ApplyTemplateAsync(CancellationToken ct);

    /// <summary>断开连接：删除仓库上的 Webhook 和保存的令牌；已同步的文章保留。仓库本身不动。</summary>
    Task<Result> DisconnectAsync(CancellationToken ct);
}

/// <summary>同步来源；Lock / Schedule 为紧急下线、定时发布到点后重新渲染引用了这些文章的其他文章。</summary>
public enum SyncTrigger { Webhook, Poll, Manual, Unlock, Connect, Lock, Schedule }

public enum SyncOutcome { Succeeded, Failed, Skipped }

/// <summary>同步问题：Path 为仓库内文件路径（仓库级问题为 null），Field 为 front matter 字段名（没有则为 null）。</summary>
public sealed record SyncIssue(string? Path, string? Field, string Message);

public sealed record SyncRunView(
    Guid Id,
    SyncTrigger Trigger,
    SyncOutcome Outcome,
    string? Commit,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    int Added,
    int Updated,
    int Removed,
    int Unchanged,
    IReadOnlyList<SyncIssue> Errors,
    IReadOnlyList<SyncIssue> Warnings);

public interface IContentSyncService
{
    /// <summary>排队同步（连续请求合并为一次），立即返回。</summary>
    void Request(SyncTrigger trigger);

    /// <summary>立即同步到分支最新提交；<paramref name="force"/> 为 true 时即使提交未变化也重新对齐。</summary>
    Task<Result<SyncRunView>> SyncNowAsync(SyncTrigger trigger, bool force, CancellationToken ct);

    /// <summary>
    /// 处理 Gitea Webhook：签名正确才排队同步。返回 false 表示签名不对或未连接仓库，
    /// 入口层应返回与不存在路由完全相同的 404。
    /// </summary>
    Task<bool> AcceptWebhookAsync(string? signature, string? eventName, ReadOnlyMemory<byte> body, CancellationToken ct);

    Task<IReadOnlyList<SyncRunView>> ListRunsAsync(int limit, CancellationToken ct);
}

// ───────────── 事件 ─────────────

/// <summary>文章对公开可见性或公开内容发生变化（由同步、定时发布、锁定产生）。</summary>
public abstract record ContentEvent(Guid PostId, string Slug, string Title) : IAuditableEvent
{
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public abstract string Action { get; }
    public string TargetType => "post";
    public string TargetId => PostId.ToString();
    public virtual string? Summary => Title;
}

public sealed record PostPublished(Guid PostId, string Slug, string Title) : ContentEvent(PostId, Slug, Title)
{
    public override string Action => "post.publish";
}

/// <summary>已发布文章的公开内容更新。</summary>
public sealed record PostUpdated(Guid PostId, string Slug, string Title) : ContentEvent(PostId, Slug, Title)
{
    public override string Action => "post.update";
}

public sealed record PostScheduled(Guid PostId, string Slug, string Title, DateTimeOffset PublishAt) : ContentEvent(PostId, Slug, Title)
{
    public override string Action => "post.schedule";
}

/// <summary>从公开页面消失：改回草稿、改为定时、被删除或被锁定。</summary>
public sealed record PostUnpublished(Guid PostId, string Slug, string Title, string Reason) : ContentEvent(PostId, Slug, Title)
{
    public override string Action => "post.unpublish";
    public override string? Summary => $"{Title}（{Reason}）";
}

public sealed record PostSlugChanged(Guid PostId, string OldSlug, string NewSlug, string Title) : ContentEvent(PostId, NewSlug, Title)
{
    public override string Action => "post.change-slug";
    public override string? Summary => $"{OldSlug} → {NewSlug}";
}

public sealed record ContentSynced(Guid RunId, string? Commit, SyncOutcome Outcome, int Added, int Updated, int Removed) : IAuditableEvent
{
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public string Action => Outcome == SyncOutcome.Succeeded ? "content.sync" : "content.sync-failed";
    public string TargetType => "content-repository";
    public string TargetId => Commit ?? "-";
    public string? Summary => Outcome == SyncOutcome.Succeeded ? $"新增 {Added} · 更新 {Updated} · 下线 {Removed}" : "同步失败";
}

public sealed record PageUpdated(string Key, string Title) : IAuditableEvent
{
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public string Action => "page.update";
    public string TargetType => "page";
    public string TargetId => Key;
    public string? Summary => Title;
}
