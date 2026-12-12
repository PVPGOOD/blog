using Blog.Api.Constraints;
using Blog.Api.Errors;
using Blog.Api.Pipeline;
using Blog.BuildingBlocks.Paging;
using Blog.Modules.Analytics.Contracts;
using Blog.Modules.Audit.Contracts;
using Blog.Modules.Media.Contracts;
using Blog.Modules.Site.Contracts;
using static Blog.Api.Pipeline.EndpointProfiles;

namespace Blog.Api.Endpoints;

public sealed record SignUploadBody(
    [property: NotUserText("文件名只用于生成对象键"), System.ComponentModel.DataAnnotations.Required, MaxSize(255)] string Filename,
    [property: NotUserText("MIME 类型，由白名单校验"), System.ComponentModel.DataAnnotations.Required, MaxSize(120)] string ContentType,
    [property: System.ComponentModel.DataAnnotations.Range(1, long.MaxValue)] long Size,
    Guid? PostId) : IRequestBody;

public sealed record TrackBody(
    [property: NotUserText("埋点路径不公开展示"), System.ComponentModel.DataAnnotations.Required, MaxSize(512)] string Path,
    [property: NotUserText("埋点标题不公开展示"), MaxSize(200)] string? Title,
    [property: NotUserText("埋点来源不公开展示"), MaxSize(1024)] string? Referrer,
    [property: NotUserText("UTM 参数"), MaxSize(80)] string? UtmSource,
    [property: NotUserText("UTM 参数"), MaxSize(80)] string? UtmMedium,
    [property: NotUserText("UTM 参数"), MaxSize(80)] string? UtmCampaign,
    [property: NotUserText("统计标识，仅用于去重"), MaxSize(34)] string? VisitorId = null,
    bool IncludeVisitDetails = false) : IRequestBody;

public sealed record SiteSettingsBody(
    [property: HttpUrl, System.ComponentModel.DataAnnotations.Required] string SiteUrl,
    [property: UserText(Max = 120, Required = true)] string SiteTitle,
    [property: UserText(Max = 500)] string SiteDescription,
    [property: NotUserText("标题模板"), System.ComponentModel.DataAnnotations.Required, MaxSize(120)] string TitleTemplate,
    [property: HttpUrl] string? DefaultOgImage,
    [property: UserText(Max = 80, Required = true)] string AuthorName,
    [property: HttpUrl] string? AuthorUrl,
    [property: NotUserText("语言代码"), System.ComponentModel.DataAnnotations.Required, MaxSize(16)] string Locale,
    [property: NotUserText("账号名"), MaxSize(40)] string? TwitterHandle,
    bool SeoEnabled,
    bool SitemapEnabled,
    bool RssEnabled,
    bool RssFullContent,
    [property: NotUserText("站点验证码"), MaxSize(255)] string? GoogleSiteVerification,
    [property: NotUserText("站点验证码"), MaxSize(255)] string? BingSiteVerification,
    [property: NotUserText("IndexNow 密钥"), MaxSize(128)] string? IndexNowKey) : IRequestBody;

public sealed record SocialLinkBody(
    [property: UserText(Max = 40, Required = true)] string Name,
    [property: NotUserText("链接地址，由站点资料校验 http(s) / mailto 协议"), System.ComponentModel.DataAnnotations.Required, MaxSize(512)] string Url,
    [property: NotUserText("图标名，白名单校验"), MaxSize(20)] string? Icon) : IRequestBody;

public sealed record SeriesBody(
    [property: UserText(Max = 60, Required = true)] string Category,
    [property: UserText(Max = 60)] string? Name,
    [property: UserText(Max = 200)] string? Description) : IRequestBody;

public sealed record PageCopyBody(
    [property: NotUserText("页面键，白名单校验"), System.ComponentModel.DataAnnotations.Required, MaxSize(40)] string Key,
    [property: UserText(Max = 60, Required = true)] string Title,
    [property: UserText(Max = 300)] string? Intro,
    [property: UserText(Max = 300)] string? SeoDescription) : IRequestBody;

public sealed record TextBlockBody(
    [property: NotUserText("文字块键，白名单校验"), System.ComponentModel.DataAnnotations.Required, MaxSize(40)] string Key,
    [property: UserText(Max = 5000, Format = TextFormat.Markdown)] string? ContentMd) : IRequestBody;

public sealed record SiteProfileBody(
    [property: NotUserText("头像地址，校验为 http(s) 或站内路径"), MaxSize(512)] string? AvatarUrl,
    [property: UserText(Max = 120)] string? HeroTitle,
    [property: UserText(Max = 300)] string? HeroSubtitle,
    [property: MaxSize(SiteProfileLimits.MaxSocialLinks)] IReadOnlyList<SocialLinkBody>? SocialLinks,
    [property: UserText(Max = 60)] string? SeriesTitle,
    [property: UserText(Max = 200)] string? SeriesSubtitle,
    [property: MaxSize(SiteProfileLimits.MaxSeries)] IReadOnlyList<SeriesBody>? Series,
    [property: UserText(Max = 200)] string? AboutSubtitle,
    [property: UserText(Max = 200)] string? FooterNote,
    [property: MaxSize(30)] IReadOnlyList<PageCopyBody>? Pages,
    [property: MaxSize(30)] IReadOnlyList<TextBlockBody>? Blocks,
    [property: System.ComponentModel.DataAnnotations.Range(1, 50)] int? PostsPerPage,
    bool? CommentsEnabled,
    bool? GuestbookEnabled) : IRequestBody;

public sealed record IndexNowBody([property: NotUserText("站内路径")] IReadOnlyList<string>? Paths) : IRequestBody;

internal static class SiteEndpoints
{
    public static void MapMedia(this IEndpointRouteBuilder api)
    {
        var media = api.MapGroup("/api/admin/media").WithTags("Media.Admin").Profile(AdminWrite);
        media.MapGet("", ListMedia).Profile(AdminRead).Permission(MediaPermissions.Upload);
        media.MapPost("/uploads", SignUpload).Permission(MediaPermissions.Upload).RateLimit(RateLimitPolicies.MediaSign).Audit("media.sign-upload");
        media.MapPost("/{id:guid}/confirm", ConfirmUpload).Permission(MediaPermissions.Upload).Audit("media.confirm");
        media.MapDelete("/{id:guid}", DeleteMedia).Permission(MediaPermissions.Delete).Audit("media.delete");
    }

    public static void MapAnalytics(this IEndpointRouteBuilder api)
    {
        api.MapPost("/api/analytics/page-views", Track).WithTags("Analytics").Profile(Tracking);

        var admin = api.MapGroup("/api/admin/analytics").WithTags("Analytics.Admin").Profile(AdminRead).Permission(AnalyticsPermissions.Read);
        admin.MapGet("/overview", async (int? days, IAnalyticsQueries q, CancellationToken ct) => TypedResults.Ok(await q.OverviewAsync(days ?? 30, ct)));
        admin.MapGet("/timeline", async (int? days, IAnalyticsQueries q, CancellationToken ct) => TypedResults.Ok(await q.TimelineAsync(days ?? 30, ct)));
        admin.MapGet("/top-posts", async (int? days, int? limit, IAnalyticsQueries q, CancellationToken ct) => TypedResults.Ok(await q.TopPostsAsync(days ?? 30, limit ?? 10, ct)));
        admin.MapGet("/sources", async (int? days, int? limit, IAnalyticsQueries q, CancellationToken ct) => TypedResults.Ok(await q.SourcesAsync(days ?? 30, limit ?? 30, ct)));
        admin.MapGet("/referrers", async (int? days, int? limit, IAnalyticsQueries q, CancellationToken ct) => TypedResults.Ok(await q.ReferrersAsync(days ?? 30, limit ?? 30, ct)));
        admin.MapGet("/bots", async (int? days, int? limit, IAnalyticsQueries q, CancellationToken ct) => TypedResults.Ok(await q.BotsAsync(days ?? 30, limit ?? 20, ct)));
        admin.MapGet("/crawlers", async (int? days, ICrawlerQueries q, CancellationToken ct) => TypedResults.Ok(await q.ReportAsync(days ?? 30, ct)));
        admin.MapGet("/visit-ips", async (int? days, int? page, HttpContext http, IAnalyticsQueries q, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return TypedResults.Ok(await q.VisitIpsAsync(days ?? 7, page ?? 1, ct));
        });
    }

    public static void MapSite(this IEndpointRouteBuilder api)
    {
        // ───────────── 公开：站点信息、SEO、订阅源 ─────────────
        var pub = api.MapGroup("/api").WithTags("Site").Profile(PublicRead);
        // SEO 相关接口：搜索引擎经前台边缘函数访问，按原始 UA 记录爬虫抓取（见 CrawlerTrackingFilter）
        var crawled = pub.MapGroup("").AddEndpointFilter<CrawlerTrackingFilter>();
        pub.MapGet("/site/info", SiteInfo);
        pub.MapGet("/site/profile", async (ISiteProfileService profile, HttpContext http, CancellationToken ct) =>
        {
            // 后台保存后刷新前台即可看到；服务端有内存缓存，保存时清除
            http.Response.Headers.CacheControl = "no-cache";
            return TypedResults.Ok(await profile.GetAsync(ct));
        });
        crawled.MapGet("/seo/resolve", Resolve);
        crawled.MapGet("/seo/sitemap.xml", async (ISeoService seo, HttpContext http, CancellationToken ct) => Xml(http, await seo.SitemapIndexAsync(ct)));
        crawled.MapGet("/seo/sitemaps/{part}.xml", async (string part, ISeoService seo, HttpContext http, CancellationToken ct) => Xml(http, await seo.SitemapPartAsync(part, ct)));
        crawled.MapGet("/seo/robots.txt", async (ISeoService seo, HttpContext http, CancellationToken ct) => Text(http, await seo.RobotsAsync(ct), "text/plain"));
        pub.MapGet("/seo/indexnow-key.txt", async (ISiteSettingsReader settings, HttpContext http, CancellationToken ct) => Text(http, (await settings.GetAsync(ct)).IndexNowKey, "text/plain"));
        crawled.MapGet("/feeds/rss.xml", async (ISeoService seo, HttpContext http, CancellationToken ct) => Text(http, await seo.RssAsync(ct), "application/rss+xml"));

        // ───────────── 后台 ─────────────
        api.MapGet("/api/admin/overview", async (ISiteOverviewQueries q, CancellationToken ct) => TypedResults.Ok(await q.GetAsync(ct)))
            .WithTags("Site.Admin").Profile(AdminRead);

        var settings = api.MapGroup("/api/admin/site/settings").WithTags("Site.Admin").Profile(AdminWrite).Permission(SitePermissions.Settings);
        settings.MapGet("", async (ISiteSettingsReader reader, CancellationToken ct) =>
        {
            var view = await reader.GetAsync(ct);
            return new ETagResult<SiteSettingsView>(view, view.Version, 200);
        }).Profile(AdminRead);
        settings.MapPut("", UpdateSettings).RequireIfMatch().Audit("site.update-settings");

        var profileAdmin = api.MapGroup("/api/admin/site/profile").WithTags("Site.Admin").Profile(AdminWrite).Permission(SitePermissions.Settings);
        profileAdmin.MapGet("", async (ISiteProfileService profile, CancellationToken ct) =>
        {
            var view = await profile.GetAsync(ct);
            return new ETagResult<SiteProfileView>(view, view.Version, 200);
        }).Profile(AdminRead);
        profileAdmin.MapPut("", UpdateProfile).RequireIfMatch().Audit("site.update-profile");

        var seoAdmin = api.MapGroup("/api/admin/seo").WithTags("Seo.Admin").Profile(AdminWrite).Permission(SitePermissions.SeoManage);
        seoAdmin.MapGet("/diagnostics", async (ISeoService seo, CancellationToken ct) => TypedResults.Ok(await seo.DiagnoseAsync(ct))).Profile(AdminRead);
        seoAdmin.MapGet("/preview", async (string? path, ISeoService seo, CancellationToken ct) =>
            TypedResults.Ok(await seo.ResolveAsync(new SeoRequest(path ?? "/", new Dictionary<string, string>()), ct))).Profile(AdminRead);
        seoAdmin.MapGet("/indexnow", async (bool? verify, ISeoService seo, CancellationToken ct) =>
            TypedResults.Ok(await seo.GetIndexNowStatusAsync(verify == true, ct))).Profile(AdminRead);
        seoAdmin.MapPost("/indexnow", async (IndexNowBody? body, ISeoService seo, CancellationToken ct) =>
            TypedResults.Ok(await seo.SubmitIndexNowAsync(body?.Paths, ct))).Audit("seo.indexnow");
    }

    public static void MapAudit(this IEndpointRouteBuilder api)
        => api.MapGet("/api/admin/audit", ListAudit).WithTags("Audit.Admin").Profile(AdminRead).Permission(AuditPermissions.Read);

    // ───────────── 媒体 ─────────────

    private static async Task<IResult> ListMedia(Guid? postId, string? status, int? page, int? pageSize, IMediaQueries media, CancellationToken ct)
    {
        MediaStatus? parsed = Enum.TryParse<MediaStatus>(status, ignoreCase: true, out var s) ? s : null;
        return TypedResults.Ok(await media.ListAsync(postId, parsed, PageRequest.Create(page, pageSize, @default: 30), ct));
    }

    private static async Task<IResult> SignUpload(SignUploadBody body, IMediaService media, HttpContext http, CancellationToken ct)
        => (await media.SignUploadAsync(new SignUploadCommand(body.Filename, body.ContentType, body.Size, body.PostId), ct)).ToHttp(http);

    private static async Task<IResult> ConfirmUpload(Guid id, IMediaService media, HttpContext http, CancellationToken ct)
        => (await media.ConfirmAsync(id, ct)).ToHttp(http);

    private static async Task<IResult> DeleteMedia(Guid id, IMediaService media, HttpContext http, CancellationToken ct)
        => (await media.DeleteAsync(id, ct)).ToHttp(http);

    // ───────────── 统计 ─────────────

    private static async Task<IResult> Track(TrackBody body, HttpContext http, IAnalyticsService analytics, CancellationToken ct)
    {
        var ip = body.IncludeVisitDetails ? http.Connection.RemoteIpAddress : null;
        if (ip?.IsIPv4MappedToIPv6 == true) ip = ip.MapToIPv4();
        if (ip?.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && ip.ScopeId != 0)
            ip = new System.Net.IPAddress(ip.GetAddressBytes());
        return TypedResults.Ok(await analytics.TrackAsync(
            new TrackPageViewCommand(body.Path, body.Title, body.Referrer, body.UtmSource, body.UtmMedium, body.UtmCampaign, body.VisitorId, ip?.ToString()), ct));
    }

    // ───────────── 站点 ─────────────

    private static async Task<IResult> SiteInfo(ISiteSettingsReader reader, HttpContext http, CancellationToken ct)
    {
        var s = await reader.GetAsync(ct);
        http.Response.Headers.CacheControl = "no-cache";
        return TypedResults.Ok(new Modules.Site.Contracts.SiteInfo(s.SiteUrl, s.SiteTitle, s.SiteDescription, s.AuthorName, s.AuthorUrl, s.Locale, s.RssEnabled));
    }

    private static async Task<IResult> Resolve(string? path, string? q, ISeoService seo, HttpContext http, CancellationToken ct)
    {
        var query = new Dictionary<string, string>();
        if (!string.IsNullOrEmpty(q)) query["q"] = q;
        http.Response.Headers.CacheControl = "public, max-age=60";
        return TypedResults.Ok(await seo.ResolveAsync(new SeoRequest(path ?? "/", query), ct));
    }

    private static async Task<IResult> UpdateSettings(SiteSettingsBody body, ISiteSettingsService settings, HttpContext http, CancellationToken ct)
    {
        var command = new UpdateSiteSettingsCommand(body.SiteUrl, body.SiteTitle, body.SiteDescription ?? string.Empty, body.TitleTemplate, body.DefaultOgImage,
            body.AuthorName, body.AuthorUrl, body.Locale, body.TwitterHandle, body.SeoEnabled, body.SitemapEnabled, body.RssEnabled, body.RssFullContent,
            body.GoogleSiteVerification, body.BingSiteVerification, body.IndexNowKey);
        return (await settings.UpdateAsync(http.IfMatch(), command, ct)).ToHttpWithETag(http, v => v.Version);
    }

    private static async Task<IResult> UpdateProfile(SiteProfileBody body, ISiteProfileService profile, HttpContext http, CancellationToken ct)
    {
        var command = new UpdateSiteProfileCommand(
            body.AvatarUrl,
            body.HeroTitle ?? string.Empty,
            body.HeroSubtitle ?? string.Empty,
            (body.SocialLinks ?? []).Select(l => new SocialLinkItem(l.Name, l.Url, l.Icon ?? "link")).ToList(),
            body.SeriesTitle ?? string.Empty,
            body.SeriesSubtitle ?? string.Empty,
            (body.Series ?? []).Select(s => new SeriesItem(s.Category, s.Name ?? s.Category, s.Description ?? string.Empty)).ToList(),
            body.AboutSubtitle ?? string.Empty,
            body.FooterNote,
            body.Pages?.Select(p => new PageCopy(p.Key, p.Title, p.Intro ?? string.Empty, p.SeoDescription)).ToList(),
            body.Blocks?.Select(b => new TextBlockInput(b.Key, b.ContentMd ?? string.Empty)).ToList(),
            body.PostsPerPage,
            body.CommentsEnabled,
            body.GuestbookEnabled);
        return (await profile.UpdateAsync(http.IfMatch(), command, ct)).ToHttpWithETag(http, v => v.Version);
    }

    // ───────────── 审计 ─────────────

    private static async Task<IResult> ListAudit(string? action, string? targetType, string? targetId, Guid? actorId, int? page, int? pageSize, IAuditQueries audit, CancellationToken ct)
        => TypedResults.Ok(await audit.ListAsync(new AuditQuery(action, targetType, targetId, actorId, PageRequest.Create(page, pageSize, max: 200, @default: 50)), ct));

    private static IResult Xml(HttpContext http, string? xml) => Text(http, xml, "application/xml");

    private static IResult Text(HttpContext http, string? content, string contentType)
    {
        if (content is null) return ProblemWriter.Result(http, 404, "site.not-available", "This resource is disabled or not configured.");
        http.Response.Headers.CacheControl = "public, max-age=300";
        return TypedResults.Text(content, contentType + "; charset=utf-8");
    }
}
