using System.Text.Json;
using System.Text.Json.Serialization;
using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Events;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Results;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Site.Contracts;
using Microsoft.Extensions.Caching.Memory;
using Npgsql;

namespace Blog.Modules.Site;

/// <summary>
/// 站点资料（单例）：前台展示的文案与链接。与 <see cref="SiteSettings"/>（SEO / 功能开关）分开，
/// 各自有版本号，改文案不会和改 SEO 设置互相冲突。
/// </summary>
internal sealed class SiteProfile : AggregateRoot, IVersioned
{
    public static readonly Guid SingletonId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public Guid Id { get; set; } = SingletonId;
    public string? AvatarUrl { get; set; }
    public string HeroTitle { get; set; } = string.Empty;
    public string HeroSubtitle { get; set; } = string.Empty;
    public List<SocialLinkItem> SocialLinks { get; set; } = [];
    public string SeriesTitle { get; set; } = string.Empty;
    public string SeriesSubtitle { get; set; } = string.Empty;
    public List<SeriesItem> Series { get; set; } = [];
    public string AboutSubtitle { get; set; } = string.Empty;
    public string? FooterNote { get; set; }
    public List<PageCopy> Pages { get; set; } = [];
    public List<TextBlockInput> Blocks { get; set; } = [];
    public int PostsPerPage { get; set; } = SiteProfileDefaults.PostsPerPage;
    public bool CommentsEnabled { get; set; } = true;
    public bool GuestbookEnabled { get; set; } = true;
    public DateTimeOffset UpdatedAt { get; set; }
    public long Version { get; set; }

    /// <summary>首次启动时的默认内容，与改版前前台写死的文案一致。</summary>
    public static SiteProfile CreateDefault(DateTimeOffset now) => new()
    {
        AvatarUrl = "/avatar.jpg",
        HeroTitle = "写代码，也记下值得留下的想法。",
        HeroSubtitle = "技术、阅读和偶尔的随想。",
        SocialLinks =
        [
            new("GitHub", "https://github.com/", "github"),
            new("Email", "mailto:hi@example.com", "mail"),
        ],
        SeriesTitle = "持续维护的系列",
        SeriesSubtitle = "围绕一个主题慢慢写下去。",
        Series =
        [
            new("随想", "随想", "生活与思考的碎片"),
            new("编程", "编程", "代码、设计与工具"),
            new("游戏", "游戏", "玩过、想过、写过"),
            new("杂谈", "杂谈", "其它一切"),
        ],
        AboutSubtitle = "关于我，也关于这个持续生长的小站。",
        FooterNote = "Powered by Vue",
        Pages = [.. SiteProfileDefaults.Pages],
        Blocks = [.. SiteProfileDefaults.Blocks],
        PostsPerPage = SiteProfileDefaults.PostsPerPage,
        UpdatedAt = now,
    };

    public SiteProfileView ToView() => new(AvatarUrl, HeroTitle, HeroSubtitle, SocialLinks, SeriesTitle, SeriesSubtitle, Series, AboutSubtitle, FooterNote,
        SiteProfileDefaults.MergePages(Pages),
        SiteProfileDefaults.MergeBlocks(Blocks).Select(b => new TextBlockView(b.Key, b.ContentMd, MarkdownRenderer.RenderSiteBlock(b.ContentMd))).ToList(),
        PostsPerPage is >= 1 and <= MaxPostsPerPage ? PostsPerPage : SiteProfileDefaults.PostsPerPage,
        UpdatedAt, Version, CommentsEnabled, GuestbookEnabled);

    public const int MaxPostsPerPage = 50;
    public const int MaxBlockLength = 5000;

    public void Apply(UpdateSiteProfileCommand c, DateTimeOffset now)
    {
        AvatarUrl = Blank(c.AvatarUrl);
        HeroTitle = c.HeroTitle.Trim();
        HeroSubtitle = c.HeroSubtitle.Trim();
        SocialLinks = c.SocialLinks
            .Select(l => new SocialLinkItem(l.Name.Trim(), l.Url.Trim(), SiteProfileLimits.SocialIcons.Contains(l.Icon) ? l.Icon : "link"))
            .ToList();
        SeriesTitle = c.SeriesTitle.Trim();
        SeriesSubtitle = c.SeriesSubtitle.Trim();
        Series = c.Series.Select(s => new SeriesItem(s.Category.Trim(), Blank(s.Name) ?? s.Category.Trim(), s.Description.Trim())).ToList();
        AboutSubtitle = c.AboutSubtitle.Trim();
        FooterNote = Blank(c.FooterNote);
        if (c.Pages is { } pages)
        {
            var incoming = pages.Select(p => new PageCopy(p.Key, p.Title.Trim(), p.Intro.Trim(), Blank(p.SeoDescription)));
            Pages = SiteProfileDefaults.MergePages([.. SiteProfileDefaults.MergePages(Pages), .. incoming]);
        }
        if (c.Blocks is { } blocks)
        {
            var incoming = blocks.Select(b => new TextBlockInput(b.Key, b.ContentMd.Trim()));
            Blocks = SiteProfileDefaults.MergeBlocks([.. SiteProfileDefaults.MergeBlocks(Blocks), .. incoming]);
        }
        if (c.PostsPerPage is { } perPage) PostsPerPage = perPage;
        if (c.CommentsEnabled is { } commentsEnabled) CommentsEnabled = commentsEnabled;
        if (c.GuestbookEnabled is { } guestbookEnabled) GuestbookEnabled = guestbookEnabled;
        UpdatedAt = now;
        Raise(new SiteProfileUpdated(HeroTitle));
    }

    /// <summary>领域校验：不依赖 HTTP 层，模块被其他入口调用时同样生效。</summary>
    public static Error? Validate(UpdateSiteProfileCommand c)
    {
        if (!string.IsNullOrWhiteSpace(c.AvatarUrl) && !IsImageUrl(c.AvatarUrl))
            return Error.Validation("site.invalid-avatar", "Avatar must be an http(s) URL or a site path starting with '/'.");
        if (c.HeroTitle.Length > 120)
            return Error.Validation("site.invalid-hero-title", "Hero title must be at most 120 characters.");
        if (c.SocialLinks.Count > SiteProfileLimits.MaxSocialLinks)
            return Error.Validation("site.too-many-social-links", $"At most {SiteProfileLimits.MaxSocialLinks} social links.");
        foreach (var link in c.SocialLinks)
        {
            if (string.IsNullOrWhiteSpace(link.Name))
                return Error.Validation("site.invalid-social-link", "Social link name is required.");
            if (!SafeUrl.IsHttpUrl(link.Url) && !IsMailto(link.Url))
                return Error.Validation("site.invalid-social-link", $"Social link '{link.Name}' must be an http(s) or mailto: URL.");
        }
        if (c.Series.Count > SiteProfileLimits.MaxSeries)
            return Error.Validation("site.too-many-series", $"At most {SiteProfileLimits.MaxSeries} series.");
        if (c.Series.Any(s => string.IsNullOrWhiteSpace(s.Category)))
            return Error.Validation("site.invalid-series", "Series category is required.");
        if (c.Series.GroupBy(s => s.Category.Trim()).Any(g => g.Count() > 1))
            return Error.Validation("site.duplicate-series", "Each category can only appear once in the series list.");

        foreach (var page in c.Pages ?? [])
        {
            if (!SitePageKeys.All.Contains(page.Key))
                return Error.Validation("site.unknown-page", $"Unknown page key '{page.Key}'.");
            if (string.IsNullOrWhiteSpace(page.Title) || page.Title.Length > 60)
                return Error.Validation("site.invalid-page-title", $"Title of '{page.Key}' must be 1-60 characters.");
            if (page.Intro.Length > 300 || page.SeoDescription?.Length > 300)
                return Error.Validation("site.invalid-page-intro", $"Intro and SEO description of '{page.Key}' must be at most 300 characters.");
        }
        if (c.Pages?.GroupBy(p => p.Key).Any(g => g.Count() > 1) == true)
            return Error.Validation("site.duplicate-page", "Each page key can only appear once.");

        foreach (var block in c.Blocks ?? [])
        {
            if (!SiteBlockKeys.All.Contains(block.Key))
                return Error.Validation("site.unknown-block", $"Unknown text block key '{block.Key}'.");
            if (block.ContentMd.Length > MaxBlockLength)
                return Error.Validation("site.invalid-block", $"Text block '{block.Key}' must be at most {MaxBlockLength} characters.");
        }
        if (c.Blocks?.GroupBy(b => b.Key).Any(g => g.Count() > 1) == true)
            return Error.Validation("site.duplicate-block", "Each text block key can only appear once.");

        if (c.PostsPerPage is < 1 or > MaxPostsPerPage)
            return Error.Validation("site.invalid-posts-per-page", $"Posts per page must be 1-{MaxPostsPerPage}.");
        return null;
    }

    private static bool IsImageUrl(string value)
    {
        var v = value.Trim();
        return SafeUrl.IsHttpUrl(v) || (v.StartsWith('/') && !v.StartsWith("//", StringComparison.Ordinal) && !v.Contains(':'));
    }

    private static bool IsMailto(string value)
        => value.Trim() is var v && v.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) && v.Length > 7 && v.Contains('@');

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

/// <summary>jsonb 列的源生成序列化（NativeAOT 下不能用反射序列化）。</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(List<SocialLinkItem>))]
[JsonSerializable(typeof(List<SeriesItem>))]
[JsonSerializable(typeof(List<PageCopy>))]
[JsonSerializable(typeof(List<TextBlockInput>))]
internal sealed partial class SiteJsonContext : JsonSerializerContext;

internal sealed class SiteProfileStore(SqlDatabase db, IEventPublisher events, IMemoryCache cache, TimeProvider clock) : ISiteProfileService
{
    private const string CacheKey = "site.profile";

    private const string Columns =
        "id, avatar_url, hero_title, hero_subtitle, social_links, series_title, series_subtitle, series, about_subtitle, footer_note, " +
        "pages, blocks, posts_per_page, updated_at, version, comments_enabled, guestbook_enabled";

    public async Task<SiteProfileView> GetAsync(CancellationToken ct)
    {
        if (cache.TryGetValue(CacheKey, out SiteProfileView? cached) && cached is not null) return cached;
        var view = (await LoadOrCreateAsync(ct)).ToView();
        cache.Set(CacheKey, view, TimeSpan.FromMinutes(5));
        return view;
    }

    // 互动接口直接读取持久化开关，避免其他实例的文案缓存继续允许互动。
    public Task<bool> IsDiscussionEnabledAsync(bool guestbook, CancellationToken ct)
        => db.ScalarAsync<bool>("""
            SELECT COALESCE(
                (SELECT CASE WHEN @guestbook THEN guestbook_enabled ELSE comments_enabled END
                 FROM site.site_profiles WHERE id = @id), true)
            """, ct, p => p.Add("id", SiteProfile.SingletonId).Add("guestbook", guestbook));

    public async Task<Result<SiteProfileView>> UpdateAsync(long? expectedVersion, UpdateSiteProfileCommand command, CancellationToken ct)
    {
        if (SiteProfile.Validate(command) is { } error) return error;

        var entity = await LoadOrCreateAsync(ct);
        if (expectedVersion is { } v && v != entity.Version) return Error.VersionMismatch();

        entity.Apply(command, clock.GetUtcNow());
        var affected = await db.ExecuteAsync("""
            UPDATE site.site_profiles SET
                avatar_url = @avatar_url, hero_title = @hero_title, hero_subtitle = @hero_subtitle, social_links = @social_links,
                series_title = @series_title, series_subtitle = @series_subtitle, series = @series, about_subtitle = @about_subtitle,
                footer_note = @footer_note, pages = @pages, blocks = @blocks, posts_per_page = @posts_per_page, updated_at = @updated_at,
                comments_enabled = @comments_enabled, guestbook_enabled = @guestbook_enabled, version = version + 1
            WHERE id = @id AND version = @version
            """, ct, p => Bind(p, entity).Add("version", entity.Version));
        if (affected == 0) return Error.VersionMismatch();

        entity.Version++;
        cache.Remove(CacheKey);
        await events.PublishAsync(entity.DequeueEvents(), ct);
        return entity.ToView();
    }

    private async Task<SiteProfile> LoadOrCreateAsync(CancellationToken ct)
    {
        var entity = await db.QueryFirstAsync($"SELECT {Columns} FROM site.site_profiles WHERE id = @id", Map, ct,
            p => p.Add("id", SiteProfile.SingletonId));
        if (entity is not null) return entity;

        entity = SiteProfile.CreateDefault(clock.GetUtcNow());
        entity.Version = 1;
        // 多实例并发创建时只保留先写入的那一行
        await db.ExecuteAsync($"""
            INSERT INTO site.site_profiles ({Columns})
            VALUES (@id, @avatar_url, @hero_title, @hero_subtitle, @social_links, @series_title, @series_subtitle, @series, @about_subtitle,
                    @footer_note, @pages, @blocks, @posts_per_page, @updated_at, @version, @comments_enabled, @guestbook_enabled)
            ON CONFLICT (id) DO NOTHING
            """, ct, p => Bind(p, entity).Add("version", entity.Version));
        return (await db.QueryFirstAsync($"SELECT {Columns} FROM site.site_profiles WHERE id = @id", Map, ct,
            p => p.Add("id", SiteProfile.SingletonId)))!;
    }

    private static SqlParams Bind(SqlParams p, SiteProfile e) => p
        .Add("id", e.Id).Add("avatar_url", e.AvatarUrl).Add("hero_title", e.HeroTitle).Add("hero_subtitle", e.HeroSubtitle)
        .Json("social_links", JsonSerializer.Serialize(e.SocialLinks, SiteJsonContext.Default.ListSocialLinkItem))
        .Add("series_title", e.SeriesTitle).Add("series_subtitle", e.SeriesSubtitle)
        .Json("series", JsonSerializer.Serialize(e.Series, SiteJsonContext.Default.ListSeriesItem))
        .Add("about_subtitle", e.AboutSubtitle).Add("footer_note", e.FooterNote)
        .Json("pages", JsonSerializer.Serialize(e.Pages, SiteJsonContext.Default.ListPageCopy))
        .Json("blocks", JsonSerializer.Serialize(e.Blocks, SiteJsonContext.Default.ListTextBlockInput))
        .Add("posts_per_page", e.PostsPerPage).Add("updated_at", e.UpdatedAt)
        .Add("comments_enabled", e.CommentsEnabled).Add("guestbook_enabled", e.GuestbookEnabled);

    private static SiteProfile Map(NpgsqlDataReader r) => new()
    {
        Id = r.Uuid("id"),
        AvatarUrl = r.StrN("avatar_url"),
        HeroTitle = r.Str("hero_title"),
        HeroSubtitle = r.Str("hero_subtitle"),
        SocialLinks = JsonSerializer.Deserialize(r.Str("social_links"), SiteJsonContext.Default.ListSocialLinkItem) ?? [],
        SeriesTitle = r.Str("series_title"),
        SeriesSubtitle = r.Str("series_subtitle"),
        Series = JsonSerializer.Deserialize(r.Str("series"), SiteJsonContext.Default.ListSeriesItem) ?? [],
        AboutSubtitle = r.Str("about_subtitle"),
        FooterNote = r.StrN("footer_note"),
        Pages = JsonSerializer.Deserialize(r.Str("pages"), SiteJsonContext.Default.ListPageCopy) ?? [],
        Blocks = JsonSerializer.Deserialize(r.Str("blocks"), SiteJsonContext.Default.ListTextBlockInput) ?? [],
        PostsPerPage = r.Int("posts_per_page"),
        CommentsEnabled = r.GetBoolean(r.GetOrdinal("comments_enabled")),
        GuestbookEnabled = r.GetBoolean(r.GetOrdinal("guestbook_enabled")),
        UpdatedAt = r.Time("updated_at"),
        Version = r.Long("version"),
    };
}
