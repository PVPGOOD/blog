using System.Text.RegularExpressions;
using Blog.Api.Constraints;
using Blog.Api.Errors;
using Blog.Api.Pipeline;
using Blog.BuildingBlocks.Paging;
using Blog.Modules.Analytics.Contracts;
using Blog.Modules.Content.Contracts;
using Microsoft.Net.Http.Headers;
using static Blog.Api.Pipeline.EndpointProfiles;

namespace Blog.Api.Endpoints;

public sealed record PageBody(
    [property: UserText(Max = 200, Required = true)] string Title,
    [property: UserText(Max = 100_000, Format = TextFormat.Markdown)] string ContentMd) : IRequestBody;

public sealed record LockPostBody([property: UserText(Max = 200)] string? Reason) : IRequestBody;

public sealed record ConnectRepositoryBody(
    [property: HttpUrl, System.ComponentModel.DataAnnotations.Required] string GiteaUrl,
    [property: NotUserText("Gitea 访问令牌"), System.ComponentModel.DataAnnotations.Required, MaxSize(512)] string Token,
    [property: NotUserText("Gitea 用户或组织名"), MaxSize(100)] string? Owner,
    [property: NotUserText("仓库名"), System.ComponentModel.DataAnnotations.Required, MaxSize(100)] string Name,
    bool Private,
    [property: NotUserText("分支名"), MaxSize(100)] string? Branch,
    [property: HttpUrl, System.ComponentModel.DataAnnotations.Required] string WebhookBaseUrl) : IRequestBody;

public sealed record ReplaceTokenBody(
    [property: NotUserText("Gitea 访问令牌"), System.ComponentModel.DataAnnotations.Required, MaxSize(512)] string Token) : IRequestBody;

public sealed record RepairWebhookBody([property: HttpUrl] string? WebhookBaseUrl) : IRequestBody;

public sealed record PostListItem(
    Guid Id, string Slug, string Title, string? Subtitle, string Summary, string? Category, IReadOnlyList<string> Tags,
    bool Featured, int ReadingMinutes, string? CoverImageUrl, DateTimeOffset? PublishedAt, DateTimeOffset UpdatedAt, int ViewCount,
    DateTimeOffset CreatedAt)
{
    public static PostListItem From(PostSummary s, int views)
        => new(s.Id, s.Slug, s.Title, s.Subtitle, s.Summary, s.Category, s.Tags, s.Featured, s.ReadingMinutes, s.CoverImageUrl, s.PublishedAt, s.UpdatedAt, views,
            s.CreatedAt);
}

/// <summary>
/// 正文同时返回 Markdown（前端渲染与目录）和服务端渲染的 HTML（无 JS 场景与 RSS 一致）。
/// SummaryIsExcerpt 为 true 时摘要取自正文开头，文章页标题下不再重复显示。
/// </summary>
public sealed record PostDetail(PostListItem Post, string ContentMd, string ContentHtml, bool SummaryIsExcerpt = false);

internal static partial class ContentEndpoints
{
    public static void MapContent(this IEndpointRouteBuilder api)
    {
        // ───────────── 公开 ─────────────
        var posts = api.MapGroup("/api/posts").WithTags("Posts").Profile(PublicRead);
        posts.MapGet("", ListPublished);
        posts.MapGet("/{slug}", GetPublished);

        var reading = api.MapGroup("/api").WithTags("Posts").Profile(PublicRead);
        reading.MapGet("/archive", async (IPostQueries q, CancellationToken ct) => TypedResults.Ok(await q.ListArchiveAsync(ct)));
        reading.MapGet("/taxonomy/categories", async (IPostQueries q, CancellationToken ct) => TypedResults.Ok(await q.ListCategoriesAsync(ct)));
        reading.MapGet("/taxonomy/tags", async (IPostQueries q, CancellationToken ct) => TypedResults.Ok(await q.ListTagsAsync(ct)));
        reading.MapGet("/pages/{key}", GetPage);
        reading.MapGet("/content/media/{file}", GetMedia);

        // ───────────── Webhook（公网可达，但签名不对时与不存在的路由无法区分） ─────────────
        api.MapPost("/api/hooks/content", ContentWebhook).WithTags("Content.Webhook").Profile(Webhook);

        // ───────────── 后台：文章（只读 + 紧急下线） ─────────────
        var admin = api.MapGroup("/api/admin/posts").WithTags("Posts.Admin").Profile(AdminRead).Permission(ContentPermissions.ReadDrafts);
        admin.MapGet("", AdminList);
        admin.MapGet("/{id:guid}", AdminGet);
        admin.MapPost("/{id:guid}/lock", LockPost).Profile(AdminWrite).Permission(ContentPermissions.Lock).Audit("post.lock");
        admin.MapPost("/{id:guid}/unlock", UnlockPost).Profile(AdminWrite).Permission(ContentPermissions.Lock).Audit("post.unlock");

        api.MapGet("/api/admin/taxonomy/categories", async (IPostQueries q, CancellationToken ct) => TypedResults.Ok(await q.AdminListCategoriesAsync(ct)))
            .WithTags("Taxonomy.Admin").Profile(AdminRead).Permission(ContentPermissions.ReadDrafts);

        // ───────────── 后台：内容仓库与同步 ─────────────
        var repository = api.MapGroup("/api/admin/content/repository").WithTags("Content.Admin").Profile(AdminWrite).Permission(ContentPermissions.Repository);
        repository.MapGet("", GetRepository).Profile(AdminRead);
        repository.MapPost("", ConnectRepository).Audit("content.repository-connect");
        repository.MapPut("/token", ReplaceToken).Audit("content.repository-token");
        repository.MapPost("/webhook", RepairWebhook).Audit("content.repository-webhook");
        repository.MapPost("/template", ApplyTemplate).Audit("content.repository-template");
        repository.MapDelete("", DisconnectRepository).Audit("content.repository-disconnect");

        var sync = api.MapGroup("/api/admin/content/sync").WithTags("Content.Admin");
        sync.MapGet("/runs", ListRuns).Profile(AdminRead).Permission(ContentPermissions.ReadDrafts);
        sync.MapPost("", SyncNow).Profile(AdminWrite).Permission(ContentPermissions.Sync).Audit("content.sync-manual");

        // ───────────── 后台：单页 ─────────────
        var pages = api.MapGroup("/api/admin/pages").WithTags("Pages.Admin").Profile(AdminWrite).Permission(ContentPermissions.PagesWrite);
        pages.MapGet("", async (IPageService p, CancellationToken ct) => TypedResults.Ok(await p.ListAsync(ct))).Profile(AdminRead);
        pages.MapGet("/{key}", AdminGetPage).Profile(AdminRead);
        pages.MapPut("/{key}", UpsertPage).Audit("page.update");
    }

    private static async Task<IResult> ListPublished(
        string? q, string? category, string? tag, bool? featured, string? sort, int? page, int? pageSize,
        IPostQueries posts, IAnalyticsQueries analytics, CancellationToken ct)
    {
        var result = await posts.ListPublishedAsync(new PublishedPostQuery(Trim(q, 100), Trim(category, 60), Trim(tag, 40), featured, sort, PageRequest.Create(page, pageSize)), ct);
        var views = await analytics.ViewCountsAsync(result.Items.Select(i => i.Id), ct);
        return TypedResults.Ok(result.Map(s => PostListItem.From(s, views.GetValueOrDefault(s.Id))));
    }

    private static async Task<IResult> GetPublished(string slug, IPostQueries posts, IAnalyticsQueries analytics, HttpContext http, CancellationToken ct)
    {
        var result = await posts.GetPublishedAsync(slug, ct);
        switch (result.Kind)
        {
            case PublicPostKind.Moved:
                return TypedResults.Redirect($"/api/posts/{Uri.EscapeDataString(result.MovedToSlug!)}", permanent: true);
            case PublicPostKind.Gone:
                return ProblemWriter.Result(http, 410, "content.post-deleted", "This post has been removed.");
            case PublicPostKind.NotFound:
                return ProblemWriter.Result(http, 404, "content.post-not-found", "Post not found.");
        }

        var post = result.Post!;
        var views = await analytics.ViewCountsAsync([post.Summary.Id], ct);
        return TypedResults.Ok(new PostDetail(PostListItem.From(post.Summary, views.GetValueOrDefault(post.Summary.Id)), post.ContentMd, post.ContentHtml, post.SummaryIsExcerpt));
    }

    private static async Task<IResult> GetPage(string key, IPageService pages, HttpContext http, CancellationToken ct)
        => await pages.GetAsync(key, ct) is { } page
            ? TypedResults.Ok(page)
            : ProblemWriter.Result(http, 404, "content.page-not-found", "Page not found.");

    /// <summary>
    /// 内容仓库里的图片：按内容哈希寻址。SVG 可能带脚本，一律在沙箱 CSP 下返回，直接打开也不会执行。
    /// 只被未公开文章使用的图片对公开返回 404（撤回、删除后旧地址失效）；后台经网关访问时照常返回，用于预览草稿。
    /// 浏览器长期缓存；边缘（s-maxage）只缓存一小时，撤回后最迟一小时从边缘消失。
    /// </summary>
    private static async Task<IResult> GetMedia(string file, IPostQueries posts, HttpContext http, CancellationToken ct)
    {
        var match = MediaFileName().Match(file);
        if (!match.Success) return ProblemWriter.Result(http, 404, "content.media-not-found", "Media not found.");

        var hash = match.Groups["hash"].Value;
        var admin = AdminGateway.IsTrusted(http);
        var asset = await posts.GetAssetAsync(hash, includeUnpublished: admin, ct);
        if (asset is null) return ProblemWriter.Result(http, 404, "content.media-not-found", "Media not found.");

        var etag = $"\"{hash}\"";
        if (http.Request.Headers.IfNoneMatch.Contains(etag)) return TypedResults.StatusCode(StatusCodes.Status304NotModified);

        var headers = http.Response.Headers;
        headers.CacheControl = admin ? "private, no-store" : "public, max-age=31536000, s-maxage=3600, immutable";
        headers.ETag = etag;
        headers.XContentTypeOptions = "nosniff";
        headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
        return TypedResults.File(asset.Data, asset.ContentType);
    }

    /// <summary>
    /// Gitea push Webhook。请求体原样参与 HMAC 校验；签名不对、未连接仓库时返回与不存在的路由相同的 404。
    /// </summary>
    private static async Task<IResult> ContentWebhook(HttpContext http, IContentSyncService sync, CancellationToken ct)
    {
        const int maxBytes = 1024 * 1024;
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await http.Request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes) return NotFound(http);
            buffer.Write(chunk, 0, read);
        }

        var accepted = await sync.AcceptWebhookAsync(
            http.Request.Headers["X-Gitea-Signature"].FirstOrDefault(),
            http.Request.Headers["X-Gitea-Event"].FirstOrDefault(),
            buffer.GetBuffer().AsMemory(0, (int)buffer.Length), ct);
        return accepted ? TypedResults.Accepted((string?)null) : NotFound(http);
    }

    private static IResult NotFound(HttpContext http) => ProblemWriter.Result(http, 404, "resource.not-found", "Not found.");

    private static async Task<IResult> AdminList(string? status, string? q, string? sort, int? page, int? pageSize, IPostQueries posts, HttpContext http, CancellationToken ct)
    {
        PostStatus? parsed = null;
        if (!string.IsNullOrEmpty(status))
        {
            if (!Enum.TryParse<PostStatus>(status, ignoreCase: true, out var s))
                return ProblemWriter.Result(http, 400, "content.invalid-status", "Unknown status.");
            parsed = s;
        }
        return TypedResults.Ok(await posts.AdminListAsync(new AdminPostQuery(parsed, Trim(q, 100), sort, PageRequest.Create(page, pageSize)), ct));
    }

    private static async Task<IResult> AdminGet(Guid id, IPostQueries posts, HttpContext http, CancellationToken ct)
        => await posts.AdminGetAsync(id, ct) is { } post
            ? TypedResults.Ok(post)
            : ProblemWriter.Result(http, 404, "content.post-not-found", "Post not found.");

    private static async Task<IResult> LockPost(Guid id, LockPostBody? body, IPostModeration moderation, HttpContext http, CancellationToken ct)
        => (await moderation.LockAsync(id, body?.Reason, ct)).ToHttp(http);

    private static async Task<IResult> UnlockPost(Guid id, IPostModeration moderation, HttpContext http, CancellationToken ct)
        => (await moderation.UnlockAsync(id, ct)).ToHttp(http);

    private static async Task<IResult> GetRepository(IContentRepositoryService repository, HttpContext http, CancellationToken ct)
        => await repository.GetAsync(ct) is { } view
            ? TypedResults.Ok(view)
            : ProblemWriter.Result(http, 404, "content.repository-not-connected", "Content repository is not connected.");

    private static async Task<IResult> ConnectRepository(ConnectRepositoryBody body, IContentRepositoryService repository, HttpContext http, CancellationToken ct)
        => (await repository.ConnectAsync(new ConnectRepositoryCommand(body.GiteaUrl, body.Token, body.Owner, body.Name, body.Private, body.Branch, body.WebhookBaseUrl), ct))
            .ToHttp(http, r => r.Created ? TypedResults.Created("/api/admin/content/repository", r) : TypedResults.Ok(r));

    private static async Task<IResult> ReplaceToken(ReplaceTokenBody body, IContentRepositoryService repository, HttpContext http, CancellationToken ct)
        => (await repository.ReplaceTokenAsync(body.Token, ct)).ToHttp(http);

    private static async Task<IResult> RepairWebhook(RepairWebhookBody? body, IContentRepositoryService repository, HttpContext http, CancellationToken ct)
        => (await repository.RepairWebhookAsync(body?.WebhookBaseUrl, ct)).ToHttp(http);

    private static async Task<IResult> ApplyTemplate(IContentRepositoryService repository, HttpContext http, CancellationToken ct)
        => (await repository.ApplyTemplateAsync(ct)).ToHttp(http);

    private static async Task<IResult> DisconnectRepository(IContentRepositoryService repository, HttpContext http, CancellationToken ct)
        => (await repository.DisconnectAsync(ct)).ToHttp(http);

    private static async Task<IResult> ListRuns(int? limit, IContentSyncService sync, CancellationToken ct)
        => TypedResults.Ok(await sync.ListRunsAsync(limit ?? 20, ct));

    private static async Task<IResult> SyncNow(IContentSyncService sync, HttpContext http, CancellationToken ct)
        => (await sync.SyncNowAsync(SyncTrigger.Manual, force: true, ct)).ToHttp(http);

    private static async Task<IResult> AdminGetPage(string key, IPageService pages, HttpContext http, CancellationToken ct)
        => await pages.GetAsync(key, ct) is { } page
            ? new ETagResult<PageView>(page, page.Version, 200)
            : ProblemWriter.Result(http, 404, "content.page-not-found", "Page not found.");

    private static async Task<IResult> UpsertPage(string key, PageBody body, IPageService pages, HttpContext http, CancellationToken ct)
        => (await pages.UpsertAsync(key, body.Title, body.ContentMd ?? string.Empty, http.IfMatch(), ct)).ToHttpWithETag(http, p => p.Version);

    private static string? Trim(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }

    [GeneratedRegex("^(?<hash>[0-9a-f]{64})\\.(png|jpg|gif|webp|avif|svg|bmp|ico)$")]
    private static partial Regex MediaFileName();
}
