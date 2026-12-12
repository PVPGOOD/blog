using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Content.Contracts;

namespace Blog.Modules.Content.Domain;

/// <summary>
/// 文章：内容仓库中一个 Markdown 文件在某个提交上的投影。只由同步、定时发布与锁定修改。
/// </summary>
internal sealed class Post
{
    public const int MaxTitleLength = 200;
    public const int MaxSubtitleLength = 200;
    public const int MaxSummaryLength = 500;
    public const int MaxContentLength = 200_000;
    public const int MaxTags = 30;
    public const int MaxTagLength = 40;
    public const int MaxCategoryLength = 60;
    public const int MaxRedirects = 20;
    public const int MaxLockReasonLength = 200;

    public Guid Id { get; set; }
    public string Slug { get; set; } = string.Empty;
    public PostStatus Status { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Subtitle { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string ContentMd { get; set; } = string.Empty;
    public string ContentHtml { get; set; } = string.Empty;
    public string? CoverImageUrl { get; set; }
    public string? Category { get; set; }
    public List<string> Tags { get; set; } = [];
    public bool Featured { get; set; }
    public string? SeoTitle { get; set; }
    public string? SeoDescription { get; set; }
    public string? OgImage { get; set; }
    public string? CanonicalOverride { get; set; }
    public bool NoIndex { get; set; }
    public int ReadingMinutes { get; set; }
    public int CharacterCount { get; set; }
    public List<string> RedirectFrom { get; set; } = [];
    public DateTimeOffset? PublishAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string SourcePath { get; set; } = string.Empty;
    public string SourceCommit { get; set; } = string.Empty;
    public string SourceHash { get; set; } = string.Empty;
    public DateTimeOffset SyncedAt { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }
    public DateTimeOffset? LockedAt { get; set; }
    public string? LockReason { get; set; }

    /// <summary>曾经对公开可见。删除后只有公开过的文章返回 410，从未公开的草稿返回 404（不暴露其存在）。</summary>
    public bool EverPublic { get; set; }

    public bool IsLocked => LockedAt is not null;

    /// <summary>对公开页面可见。</summary>
    public bool IsPublic => Status == PostStatus.Published && !IsLocked;

    public SeoOverrides Seo => new(SeoTitle, SeoDescription, OgImage, CanonicalOverride, NoIndex);

    /// <summary>公开读取、IPostLookup 看到的状态：锁定的文章视为草稿（不可见、不能评论、不计阅读）。</summary>
    public PostStatus PublicStatus => IsLocked && Status == PostStatus.Published ? PostStatus.Draft : Status;

    public static string AutoSummary(string markdown)
    {
        var plain = MarkdownRenderer.ToPlainText(markdown);
        return plain.Length <= 160 ? plain : plain[..160].TrimEnd() + "…";
    }

    public PostSummary ToSummary()
        => new(Id, Slug, Title, Subtitle, Summary, Category, Tags, Featured, ReadingMinutes, CoverImageUrl, PublishedAt, UpdatedAt, CreatedAt, CharacterCount);

    public PublishedPost ToPublished() => new(ToSummary(), ContentMd, ContentHtml, Seo, Summary == AutoSummary(ContentMd));

    public AdminPostSummary ToAdminSummary()
        => new(Id, Slug, Status, Title, Category, Tags, Featured, PublishAt, PublishedAt, UpdatedAt,
            new PostSource(SourcePath, SourceCommit, SyncedAt),
            LockedAt is { } locked ? new PostLock(locked, LockReason) : null);

    public AdminPostDetail ToAdminDetail()
        => new(ToAdminSummary(), Subtitle, Summary, ContentMd, ContentHtml, CoverImageUrl, Seo, RedirectFrom, ReadingMinutes);
}

internal sealed class Page : AggregateRoot, IVersioned
{
    public string Key { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ContentMd { get; set; } = string.Empty;
    public string ContentHtml { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public long Version { get; set; }

    public void Update(string title, string contentMd, DateTimeOffset now)
    {
        Title = title.Trim();
        ContentMd = contentMd;
        ContentHtml = MarkdownRenderer.RenderArticle(contentMd);
        UpdatedAt = now;
        Raise(new PageUpdated(Key, Title));
    }
}
