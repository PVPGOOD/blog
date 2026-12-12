using System.Text.Json.Nodes;
using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Results;

namespace Blog.Modules.Site.Contracts;

public static class SitePermissions
{
    public const string Settings = "site.settings";
    public const string SeoManage = "seo.manage";
}

// ───────────── 站点设置 ─────────────

public sealed record SiteSettingsView(
    string SiteUrl,
    string SiteTitle,
    string SiteDescription,
    string TitleTemplate,
    string? DefaultOgImage,
    string AuthorName,
    string? AuthorUrl,
    string Locale,
    string? TwitterHandle,
    bool SeoEnabled,
    bool SitemapEnabled,
    bool RssEnabled,
    bool RssFullContent,
    string? GoogleSiteVerification,
    string? BingSiteVerification,
    string? IndexNowKey,
    DateTimeOffset UpdatedAt,
    long Version);

public sealed record UpdateSiteSettingsCommand(
    string SiteUrl,
    string SiteTitle,
    string SiteDescription,
    string TitleTemplate,
    string? DefaultOgImage,
    string AuthorName,
    string? AuthorUrl,
    string Locale,
    string? TwitterHandle,
    bool SeoEnabled,
    bool SitemapEnabled,
    bool RssEnabled,
    bool RssFullContent,
    string? GoogleSiteVerification,
    string? BingSiteVerification,
    string? IndexNowKey);

public sealed record SiteInfo(
    string SiteUrl,
    string SiteTitle,
    string SiteDescription,
    string AuthorName,
    string? AuthorUrl,
    string Locale,
    bool RssEnabled);

public interface ISiteSettingsReader
{
    Task<SiteSettingsView> GetAsync(CancellationToken ct);
}

public interface ISiteSettingsService
{
    Task<Result<SiteSettingsView>> UpdateAsync(long? expectedVersion, UpdateSiteSettingsCommand command, CancellationToken ct);
}

public sealed record SiteSettingsUpdated(string SiteUrl) : IAuditableEvent
{
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public string Action => "site.update-settings";
    public string TargetType => "site";
    public string TargetId => "settings";
    public string? Summary => SiteUrl;
}

// ───────────── 站点资料：前台展示用的文案与链接（首页标语、社交链接、系列、关于页副标题…） ─────────────

public static class SiteProfileLimits
{
    public const int MaxSocialLinks = 12;
    public const int MaxSeries = 30;

    /// <summary>前台 Icon 组件支持的社交图标；未知值按 link 处理。</summary>
    public static readonly IReadOnlySet<string> SocialIcons = new HashSet<string>(StringComparer.Ordinal)
        { "github", "twitter", "linkedin", "mail", "rss", "globe", "link", "message" };
}

public sealed record SocialLinkItem(string Name, string Url, string Icon);

/// <summary>首页「系列」中的一项；Category 与文章分类名对应。</summary>
public sealed record SeriesItem(string Category, string Name, string Description);

/// <summary>
/// 页面文案的键。前台页面标题 / 简介与 SEO 标题 / 描述共用同一份，避免两边不一致。
/// 简介与 SEO 描述支持占位符：<c>{site}</c> 站点名称，<c>{count}</c> 数量（仅前台已知时替换）。
/// </summary>
public static class SitePageKeys
{
    public const string Posts = "posts";
    public const string Categories = "categories";
    public const string Tags = "tags";
    public const string Archives = "archives";
    public const string Guestbook = "guestbook";
    public const string Links = "links";
    public const string NotFound = "not-found";
    public const string PostThanks = "post-thanks";
    public const string Maintenance = "maintenance";

    public static readonly IReadOnlyList<string> All = [Posts, Categories, Tags, Archives, Guestbook, Links, NotFound, PostThanks, Maintenance];
}

/// <summary>说明类文字块（Markdown）的键。</summary>
public static class SiteBlockKeys
{
    public const string CommentGuidelines = "comment-guidelines";
    public const string GuestbookGuidelines = "guestbook-guidelines";
    public const string LinkApply = "link-apply";
    public const string PostLicense = "post-license";
    public const string MaintenanceContact = "maintenance-contact";

    public static readonly IReadOnlyList<string> All = [CommentGuidelines, GuestbookGuidelines, LinkApply, PostLicense, MaintenanceContact];
}

public sealed record PageCopy(string Key, string Title, string Intro, string? SeoDescription);

public sealed record TextBlockInput(string Key, string ContentMd);

public sealed record TextBlockView(string Key, string ContentMd, string ContentHtml);

public sealed record SiteProfileView(
    string? AvatarUrl,
    string HeroTitle,
    string HeroSubtitle,
    IReadOnlyList<SocialLinkItem> SocialLinks,
    string SeriesTitle,
    string SeriesSubtitle,
    IReadOnlyList<SeriesItem> Series,
    string AboutSubtitle,
    string? FooterNote,
    IReadOnlyList<PageCopy> Pages,
    IReadOnlyList<TextBlockView> Blocks,
    int PostsPerPage,
    DateTimeOffset UpdatedAt,
    long Version,
    bool CommentsEnabled = true,
    bool GuestbookEnabled = true)
{
    /// <summary>取页面文案；视图总是包含全部已知键（缺失时由默认值补齐）。</summary>
    public PageCopy Page(string key) => Pages.FirstOrDefault(p => p.Key == key) ?? new PageCopy(key, key, string.Empty, null);
}

/// <summary>
/// 更新站点资料。社交链接与系列整体替换；Pages / Blocks 按键合并（只替换提交了的键）；
/// PostsPerPage 和讨论区开关为 null 时保持不变。
/// </summary>
public sealed record UpdateSiteProfileCommand(
    string? AvatarUrl,
    string HeroTitle,
    string HeroSubtitle,
    IReadOnlyList<SocialLinkItem> SocialLinks,
    string SeriesTitle,
    string SeriesSubtitle,
    IReadOnlyList<SeriesItem> Series,
    string AboutSubtitle,
    string? FooterNote,
    IReadOnlyList<PageCopy>? Pages = null,
    IReadOnlyList<TextBlockInput>? Blocks = null,
    int? PostsPerPage = null,
    bool? CommentsEnabled = null,
    bool? GuestbookEnabled = null);

public interface ISiteProfileService
{
    Task<SiteProfileView> GetAsync(CancellationToken ct);
    Task<bool> IsDiscussionEnabledAsync(bool guestbook, CancellationToken ct);
    Task<Result<SiteProfileView>> UpdateAsync(long? expectedVersion, UpdateSiteProfileCommand command, CancellationToken ct);
}

public sealed record SiteProfileUpdated(string HeroTitle) : IAuditableEvent
{
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public string Action => "site.update-profile";
    public string TargetType => "site";
    public string TargetId => "profile";
    public string? Summary => HeroTitle;
}

// ───────────── SEO：各模块通过 ISeoSource 提供页面主体 ─────────────

public sealed record SeoRequest(string Path, IReadOnlyDictionary<string, string> Query);

public abstract record SeoSubject(string Path);

public sealed record HomeSubject(DateTimeOffset? LatestUpdatedAt) : SeoSubject("/");

public sealed record PostSubject(
    string Path,
    Guid PostId,
    string Slug,
    string Title,
    string Description,
    string? CoverImageUrl,
    DateTimeOffset PublishedAt,
    DateTimeOffset UpdatedAt,
    string? Category,
    IReadOnlyList<string> Tags,
    string? SeoTitle,
    string? SeoDescription,
    string? OgImage,
    string? CanonicalOverride,
    bool NoIndex) : SeoSubject(Path);

public sealed record MovedSubject(string Path, string Location) : SeoSubject(Path);

public sealed record GoneSubject(string Path) : SeoSubject(Path);

public sealed record NotFoundSubject(string Path) : SeoSubject(Path);

public sealed record PostListSubject(string Path, bool HasQuery, DateTimeOffset? LatestUpdatedAt) : SeoSubject(Path);

public sealed record CategoryIndexSubject(string Path, DateTimeOffset? LatestUpdatedAt) : SeoSubject(Path);

public sealed record CategorySubject(string Path, string Name, int PostCount, DateTimeOffset? LatestUpdatedAt) : SeoSubject(Path);

public sealed record TagIndexSubject(string Path, DateTimeOffset? LatestUpdatedAt) : SeoSubject(Path);

public sealed record TagSubject(string Path, string Name, int PostCount, DateTimeOffset? LatestUpdatedAt) : SeoSubject(Path);

public sealed record ArchiveSubject(string Path, DateTimeOffset? LatestUpdatedAt) : SeoSubject(Path);

public sealed record StaticPageSubject(string Path, string Key, string Title, string? Description, DateTimeOffset? UpdatedAt) : SeoSubject(Path);

/// <summary>
/// 有公开页面的模块实现此接口，即自动进入页面 meta、sitemap 与 SEO 诊断。
/// </summary>
public interface ISeoSource
{
    bool CanResolve(string path);
    Task<SeoSubject?> ResolveAsync(SeoRequest request, CancellationToken ct);
    IAsyncEnumerable<SeoSubject> EnumerateAsync(CancellationToken ct);
}

public enum SeoResolutionKind { Document, Redirect, NotFound, Gone }

public sealed record SeoMetaTag(string? Name, string? Property, string Content);

public sealed record SeoLinkTag(string Rel, string Href, string? Type = null, string? Title = null);

public sealed record SeoDocument(
    SeoResolutionKind Kind,
    int StatusCode,
    string Path,
    string? Location,
    string Title,
    string Description,
    string? Canonical,
    string Robots,
    IReadOnlyList<SeoMetaTag> Meta,
    IReadOnlyList<SeoLinkTag> Links,
    IReadOnlyList<JsonObject> JsonLd,
    DateTimeOffset? LastModified);

public sealed record SeoDiagnosticTarget(string Type, string Id, string? Label);

public sealed record SeoDiagnosticItem(
    string Key,
    string Title,
    string Category,
    string Severity,
    string Status,
    string? Detail,
    string? FixHint,
    SeoDiagnosticTarget? Target);

public sealed record SeoDiagnosticsReport(int Score, int Passed, int Total, DateTimeOffset CheckedAt, IReadOnlyList<SeoDiagnosticItem> Items);

public sealed record IndexNowSubmission(int Submitted, bool Configured, string? Error);

/// <summary>
/// IndexNow 推送状态：是否可以推送、密钥文件地址与可访问性检查（按需），以及最近的推送记录（保存在内存中，重启后清空）。
/// </summary>
public sealed record IndexNowStatus(
    bool Configured,
    bool SeoEnabled,
    string? KeyLocation,
    IndexNowKeyCheck? KeyCheck,
    IReadOnlyList<IndexNowAttempt> Recent);

/// <summary>从公网读取密钥文件的结果：Ok 表示能访问且内容与密钥一致。</summary>
public sealed record IndexNowKeyCheck(bool Ok, string Message);

/// <summary>
/// 一次推送：Trigger 为 manual（后台手动）或 content（文章变化）；Urls 最多列出前 5 个；
/// Status 为 IndexNow 返回的状态码（0 = 请求失败）；Result 为说明。
/// </summary>
public sealed record IndexNowAttempt(DateTimeOffset At, string Trigger, int UrlCount, IReadOnlyList<string> Urls, int Status, bool Success, string Result);

public interface ISeoService
{
    Task<SeoDocument> ResolveAsync(SeoRequest request, CancellationToken ct);
    Task<string?> SitemapIndexAsync(CancellationToken ct);
    Task<string?> SitemapPartAsync(string part, CancellationToken ct);
    Task<string> RobotsAsync(CancellationToken ct);
    Task<string?> RssAsync(CancellationToken ct);
    Task<SeoDiagnosticsReport> DiagnoseAsync(CancellationToken ct);
    Task<IndexNowSubmission> SubmitIndexNowAsync(IReadOnlyList<string>? paths, CancellationToken ct);

    /// <summary>IndexNow 状态；verifyKey 为 true 时从公网读取一次密钥文件确认搜索引擎能验证。</summary>
    Task<IndexNowStatus> GetIndexNowStatusAsync(bool verifyKey, CancellationToken ct);
}

// ───────────── 后台概览 ─────────────

public sealed record SiteOverview(
    int TotalPosts,
    int PublishedPosts,
    int DraftPosts,
    int ScheduledPosts,
    int VisibleComments,
    int PendingComments,
    int PendingLinks,
    int MediaCount,
    int UserCount,
    int TotalViews);

public interface ISiteOverviewQueries
{
    Task<SiteOverview> GetAsync(CancellationToken ct);
}
