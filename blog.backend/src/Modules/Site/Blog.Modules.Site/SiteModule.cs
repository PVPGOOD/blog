using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Events;
using Blog.BuildingBlocks.Modules;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Results;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Analytics.Contracts;
using Blog.Modules.Comments.Contracts;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Identity.Contracts;
using Blog.Modules.Links.Contracts;
using Blog.Modules.Media.Contracts;
using Blog.Modules.Site.Contracts;
using Blog.Modules.Site.Seo;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Blog.Modules.Site;

public sealed class SiteModule : IModule
{
    public string Name => "site";

    public IReadOnlyList<PermissionDefinition> Permissions { get; } =
    [
        new(SitePermissions.Settings, "修改站点设置"),
        new(SitePermissions.SeoManage, "查看 SEO 诊断、推送 IndexNow"),
    ];

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleSchema(configuration, "site", typeof(SiteModule).Assembly);
        services.Configure<SiteDefaults>(configuration.GetSection("Site"));
        services.AddMemoryCache();
        services.AddHttpClient(IndexNowClient.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(10));

        services.AddScoped<SiteSettingsStore>();
        services.AddScoped<ISiteSettingsReader>(sp => sp.GetRequiredService<SiteSettingsStore>());
        services.AddScoped<ISiteSettingsService>(sp => sp.GetRequiredService<SiteSettingsStore>());
        services.AddScoped<ISiteProfileService, SiteProfileStore>();
        services.AddScoped<ISiteOverviewQueries, SiteOverviewQueries>();

        services.AddSingleton<SeoCache>();
        services.AddScoped<ISeoService, SeoService>();
        services.AddScoped<ISeoSource, SiteSeoSource>();
        services.AddSingleton<IndexNowQueue>();
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<IndexNowQueue>());
        services.AddScoped<IndexNowClient>();

        SeoRules.Register(services);

        services.AddDomainEventHandler<ContentEvent, ContentChangedSeoHandler>();
        services.AddDomainEventHandler<PageUpdated, PageChangedSeoHandler>();
        services.AddDomainEventHandler<SiteSettingsUpdated, SettingsChangedSeoHandler>();
        services.AddDomainEventHandler<SiteProfileUpdated, SettingsChangedSeoHandler>();
    }
}

/// <summary>首次启动时写入站点设置的默认值（来自配置 Site 节）。</summary>
internal sealed class SiteDefaults
{
    public string SiteUrl { get; set; } = "https://blog.pvpgood.com";
    public string SiteTitle { get; set; } = "博客";
    public string SiteDescription { get; set; } = "记录技术学习、思考和生活。";
    public string TitleTemplate { get; set; } = "{title} · {site}";
    public string AuthorName { get; set; } = "站长";
    public string Locale { get; set; } = "zh-CN";
}

internal sealed class SiteSettings : AggregateRoot, IVersioned
{
    public static readonly Guid SingletonId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public Guid Id { get; set; } = SingletonId;
    public string SiteUrl { get; set; } = string.Empty;
    public string SiteTitle { get; set; } = string.Empty;
    public string SiteDescription { get; set; } = string.Empty;
    public string TitleTemplate { get; set; } = "{title} · {site}";
    public string? DefaultOgImage { get; set; }
    public string AuthorName { get; set; } = string.Empty;
    public string? AuthorUrl { get; set; }
    public string Locale { get; set; } = "zh-CN";
    public string? TwitterHandle { get; set; }
    public bool SeoEnabled { get; set; } = true;
    public bool SitemapEnabled { get; set; } = true;
    public bool RssEnabled { get; set; } = true;
    public bool RssFullContent { get; set; } = true;
    public string? GoogleSiteVerification { get; set; }
    public string? BingSiteVerification { get; set; }
    public string? IndexNowKey { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public long Version { get; set; }

    public SiteSettingsView ToView() => new(SiteUrl, SiteTitle, SiteDescription, TitleTemplate, DefaultOgImage, AuthorName, AuthorUrl, Locale,
        TwitterHandle, SeoEnabled, SitemapEnabled, RssEnabled, RssFullContent, GoogleSiteVerification, BingSiteVerification,
        IndexNowKey, UpdatedAt, Version);

    public void Apply(UpdateSiteSettingsCommand c, DateTimeOffset now)
    {
        SiteUrl = c.SiteUrl.Trim().TrimEnd('/');
        SiteTitle = c.SiteTitle.Trim();
        SiteDescription = c.SiteDescription.Trim();
        TitleTemplate = c.TitleTemplate.Trim();
        DefaultOgImage = Blank(c.DefaultOgImage);
        AuthorName = c.AuthorName.Trim();
        AuthorUrl = Blank(c.AuthorUrl);
        Locale = c.Locale.Trim();
        TwitterHandle = Blank(c.TwitterHandle)?.TrimStart('@');
        SeoEnabled = c.SeoEnabled;
        SitemapEnabled = c.SitemapEnabled;
        RssEnabled = c.RssEnabled;
        RssFullContent = c.RssFullContent;
        GoogleSiteVerification = Blank(c.GoogleSiteVerification);
        BingSiteVerification = Blank(c.BingSiteVerification);
        IndexNowKey = Blank(c.IndexNowKey);
        UpdatedAt = now;
        Raise(new SiteSettingsUpdated(SiteUrl));
    }

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

internal sealed class SiteSettingsStore(SqlDatabase db, IEventPublisher events, IMemoryCache cache, IOptions<SiteDefaults> defaults, TimeProvider clock)
    : ISiteSettingsReader, ISiteSettingsService
{
    private const string CacheKey = "site.settings";

    private const string Columns =
        "id, site_url, site_title, site_description, title_template, default_og_image, author_name, author_url, locale, twitter_handle, " +
        "seo_enabled, sitemap_enabled, rss_enabled, rss_full_content, google_site_verification, bing_site_verification, " +
        "index_now_key, updated_at, version";

    public async Task<SiteSettingsView> GetAsync(CancellationToken ct)
    {
        if (cache.TryGetValue(CacheKey, out SiteSettingsView? cached) && cached is not null) return cached;
        var entity = await LoadOrCreateAsync(ct);
        var view = entity.ToView();
        cache.Set(CacheKey, view, TimeSpan.FromMinutes(5));
        return view;
    }

    public async Task<Result<SiteSettingsView>> UpdateAsync(long? expectedVersion, UpdateSiteSettingsCommand command, CancellationToken ct)
    {
        if (!SafeUrl.IsHttpUrl(command.SiteUrl)) return Error.Validation("site.invalid-site-url", "Site URL must be an http(s) URL.");
        if (string.IsNullOrWhiteSpace(command.SiteTitle) || command.SiteTitle.Length > 120) return Error.Validation("site.invalid-title", "Site title must be 1-120 characters.");
        if (command.SiteDescription.Length > 500) return Error.Validation("site.invalid-description", "Description must be at most 500 characters.");
        if (!command.TitleTemplate.Contains("{title}")) return Error.Validation("site.invalid-title-template", "Title template must contain {title}.");
        if (!string.IsNullOrWhiteSpace(command.DefaultOgImage) && !SafeUrl.IsHttpUrl(command.DefaultOgImage)) return Error.Validation("site.invalid-og-image", "Default OG image must be an http(s) URL.");
        if (!string.IsNullOrWhiteSpace(command.AuthorUrl) && !SafeUrl.IsHttpUrl(command.AuthorUrl)) return Error.Validation("site.invalid-author-url", "Author URL must be an http(s) URL.");
        if (command.IndexNowKey?.Trim() is { Length: > 0 } key && (key.Length is < 8 or > 128 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')))
            return Error.Validation("site.invalid-indexnow-key", "IndexNow 密钥需为 8-128 位字母、数字或 -");

        var entity = await LoadOrCreateAsync(ct);
        if (expectedVersion is { } v && v != entity.Version) return Error.VersionMismatch();

        entity.Apply(command, clock.GetUtcNow());
        var affected = await db.ExecuteAsync("""
            UPDATE site.settings SET
                site_url = @site_url, site_title = @site_title, site_description = @site_description, title_template = @title_template,
                default_og_image = @default_og_image, author_name = @author_name, author_url = @author_url, locale = @locale,
                twitter_handle = @twitter_handle, seo_enabled = @seo_enabled, sitemap_enabled = @sitemap_enabled, rss_enabled = @rss_enabled,
                rss_full_content = @rss_full_content,
                google_site_verification = @google_site_verification, bing_site_verification = @bing_site_verification,
                index_now_key = @index_now_key, updated_at = @updated_at, version = version + 1
            WHERE id = @id AND version = @version
            """, ct, p => Bind(p, entity).Add("version", entity.Version));
        if (affected == 0) return Error.VersionMismatch();

        entity.Version++;
        cache.Remove(CacheKey);
        await events.PublishAsync(entity.DequeueEvents(), ct);
        return entity.ToView();
    }

    private async Task<SiteSettings> LoadOrCreateAsync(CancellationToken ct)
    {
        var entity = await db.QueryFirstAsync($"SELECT {Columns} FROM site.settings WHERE id = @id", Map, ct, p => p.Add("id", SiteSettings.SingletonId));
        if (entity is not null) return entity;

        var d = defaults.Value;
        entity = new SiteSettings
        {
            SiteUrl = d.SiteUrl.TrimEnd('/'),
            SiteTitle = d.SiteTitle,
            SiteDescription = d.SiteDescription,
            TitleTemplate = d.TitleTemplate,
            AuthorName = d.AuthorName,
            Locale = d.Locale,
            UpdatedAt = clock.GetUtcNow(),
            Version = 1,
        };
        await db.ExecuteAsync($"""
            INSERT INTO site.settings ({Columns})
            VALUES (@id, @site_url, @site_title, @site_description, @title_template, @default_og_image, @author_name, @author_url, @locale,
                    @twitter_handle, @seo_enabled, @sitemap_enabled, @rss_enabled, @rss_full_content,
                    @google_site_verification, @bing_site_verification, @index_now_key, @updated_at, @version)
            ON CONFLICT (id) DO NOTHING
            """, ct, p => Bind(p, entity).Add("version", entity.Version));
        return (await db.QueryFirstAsync($"SELECT {Columns} FROM site.settings WHERE id = @id", Map, ct, p => p.Add("id", SiteSettings.SingletonId)))!;
    }

    private static SqlParams Bind(SqlParams p, SiteSettings s) => p
        .Add("id", s.Id).Add("site_url", s.SiteUrl).Add("site_title", s.SiteTitle).Add("site_description", s.SiteDescription)
        .Add("title_template", s.TitleTemplate).Add("default_og_image", s.DefaultOgImage).Add("author_name", s.AuthorName)
        .Add("author_url", s.AuthorUrl).Add("locale", s.Locale).Add("twitter_handle", s.TwitterHandle).Add("seo_enabled", s.SeoEnabled)
        .Add("sitemap_enabled", s.SitemapEnabled).Add("rss_enabled", s.RssEnabled).Add("rss_full_content", s.RssFullContent)
        .Add("google_site_verification", s.GoogleSiteVerification)
        .Add("bing_site_verification", s.BingSiteVerification).Add("index_now_key", s.IndexNowKey).Add("updated_at", s.UpdatedAt);

    private static SiteSettings Map(NpgsqlDataReader r) => new()
    {
        Id = r.Uuid("id"),
        SiteUrl = r.Str("site_url"),
        SiteTitle = r.Str("site_title"),
        SiteDescription = r.Str("site_description"),
        TitleTemplate = r.Str("title_template"),
        DefaultOgImage = r.StrN("default_og_image"),
        AuthorName = r.Str("author_name"),
        AuthorUrl = r.StrN("author_url"),
        Locale = r.Str("locale"),
        TwitterHandle = r.StrN("twitter_handle"),
        SeoEnabled = r.Bool("seo_enabled"),
        SitemapEnabled = r.Bool("sitemap_enabled"),
        RssEnabled = r.Bool("rss_enabled"),
        RssFullContent = r.Bool("rss_full_content"),
        GoogleSiteVerification = r.StrN("google_site_verification"),
        BingSiteVerification = r.StrN("bing_site_verification"),
        IndexNowKey = r.StrN("index_now_key"),
        UpdatedAt = r.Time("updated_at"),
        Version = r.Long("version"),
    };
}

internal sealed class SiteOverviewQueries(
    IPostQueries posts,
    ICommentsQueries comments,
    ILinkQueries links,
    IMediaQueries media,
    IUserQueries users,
    IAnalyticsQueries analytics) : ISiteOverviewQueries
{
    public async Task<SiteOverview> GetAsync(CancellationToken ct)
    {
        var postCounts = await posts.CountAsync(ct);
        var commentStats = await comments.StatsAsync(ct);
        return new SiteOverview(
            postCounts.Total, postCounts.Published, postCounts.Drafts, postCounts.Scheduled,
            commentStats.Visible, commentStats.Pending,
            await links.PendingCountAsync(ct),
            await media.CountAsync(ct),
            await users.CountAsync(ct),
            await analytics.TotalViewsAsync(ct));
    }
}
