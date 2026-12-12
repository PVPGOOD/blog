using Blog.Api.Constraints;
using Blog.Api.Errors;
using Blog.Api.Pipeline;
using Blog.Modules.Content.Contracts;
using static Blog.Api.Pipeline.EndpointProfiles;

namespace Blog.Api.Endpoints;

public sealed record ArticleDraftBody(
    [property: NotUserText("保留 Git 文件的原始 Markdown"), MaxSize(1_000_000)] string Markdown,
    [property: NotUserText("解决冲突时确认的发布分支提交"), MaxSize(40)] string? ResolveAgainst = null) : IRequestBody;

public sealed record ArticleDraftBranchBody(
    [property: NotUserText("本地 Git 草稿分支名"), MaxSize(40)] string Name) : IRequestBody;

internal static class PostEditorEndpoints
{
    public static void MapPostEditor(this IEndpointRouteBuilder api)
    {
        var draft = api.MapGroup("/api/admin/posts/{id:guid}/draft").WithTags("Posts.Editor");
        draft.MapGet("", Read).Profile(AdminRead).Permission(ContentPermissions.Edit);
        draft.MapPut("", Save).Profile(AdminWrite).Permission(ContentPermissions.Edit).Audit("post.draft-save");
        draft.MapDelete("", DeleteBranch).Profile(AdminWrite).Permission(ContentPermissions.Edit).Audit("post.draft-delete");
        draft.MapGet("/branch", Branches).Profile(AdminRead).Permission(ContentPermissions.Edit);
        draft.MapPost("/branch", CreateBranch).Profile(AdminWrite).Permission(ContentPermissions.Edit).Audit("post.draft-create");
        draft.MapGet("/diff", Diff).Profile(AdminRead).Permission(ContentPermissions.Edit);
        draft.MapGet("/history", History).Profile(AdminRead).Permission(ContentPermissions.Edit);
        draft.MapPost("/images", StageImage).Profile(AdminWrite).Permission(ContentPermissions.Edit).Audit("post.draft-image");
        draft.MapGet("/preview", PreviewSaved).Profile(AdminRead).Permission(ContentPermissions.Edit);
        draft.MapPost("/preview", Preview).Profile(AdminWrite).Permission(ContentPermissions.Edit);
        draft.MapPost("/publish", Publish).Profile(AdminWrite).Permission(ContentPermissions.Publish).Audit("post.publish");
    }

    private static async Task<IResult> Read(Guid id, string? draftBranch, bool? refresh, bool? published, IPostEditor editor,
        HttpContext http, CancellationToken ct)
        => DraftResponse(await editor.GetAsync(id, ct, draftBranch, refresh ?? true, published ?? false), http);

    private static async Task<IResult> Save(Guid id, string? draftBranch, ArticleDraftBody body, IPostEditor editor, HttpContext http, CancellationToken ct)
        => Revision(http) is { } revision
            ? DraftResponse(await editor.SaveAsync(id, body.Markdown ?? "", revision, body.ResolveAgainst, ct, draftBranch), http)
            : MissingRevision(http);

    private static async Task<IResult> Branches(Guid id, IPostEditor editor, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        return (await editor.ListBranchesAsync(id, ct)).ToHttp(http);
    }

    private static async Task<IResult> CreateBranch(Guid id, ArticleDraftBranchBody body, IPostEditor editor, HttpContext http, CancellationToken ct)
    {
        var revision = Revision(http);
        return revision is null && http.Request.Headers.ContainsKey("If-Match")
            ? MissingRevision(http)
            : DraftResponse(await editor.CreateBranchAsync(id, body.Name ?? "", revision, ct), http);
    }

    private static async Task<IResult> DeleteBranch(Guid id, string? draftBranch, bool? emptyOnly, IPostEditor editor,
        HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        return Revision(http) is { } revision
            ? (await editor.DeleteBranchAsync(id, draftBranch, revision, ct, emptyOnly ?? false)).ToHttp(http)
            : MissingRevision(http);
    }

    private static async Task<IResult> Diff(Guid id, string? draftBranch, string? from, string? to, IPostEditor editor,
        HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if ((from is not null || to is not null) && (!IsRevision(from) || !IsRevision(to)))
            return ProblemWriter.Result(http, 400, "content.editor-draft-diff", "请指定要比较的两个草稿提交。");
        return Revision(http) is { } revision
            ? (await editor.DiffAsync(id, draftBranch, revision, from?.ToLowerInvariant(), to?.ToLowerInvariant(), ct)).ToHttp(http)
            : MissingRevision(http);
    }

    private static async Task<IResult> History(Guid id, string? draftBranch, IPostEditor editor, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        return (await editor.HistoryAsync(id, draftBranch, ct)).ToHttp(http);
    }

    private static async Task<IResult> PreviewSaved(Guid id, string? draftBranch, string? revision, IPostEditor editor,
        HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        return IsRevision(revision)
            ? (await editor.PreviewSavedAsync(id, draftBranch, revision!.ToLowerInvariant(), ct)).ToHttp(http)
            : ProblemWriter.Result(http, 400, "content.editor-draft-commit", "请指定草稿提交 SHA。");
    }

    private static async Task<IResult> Preview(Guid id, ArticleDraftBody body, IPostEditor editor, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        return (await editor.PreviewAsync(id, body.Markdown ?? "", ct)).ToHttp(http);
    }

    private static async Task<IResult> StageImage(Guid id, IPostEditor editor, HttpContext http, CancellationToken ct)
    {
        const int maxBytes = 2 * 1024 * 1024;
        http.Response.Headers.CacheControl = "no-store";
        using var bytes = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await http.Request.Body.ReadAsync(buffer, ct)) > 0)
        {
            if (bytes.Length + read > maxBytes)
                return ProblemWriter.Result(http, 413, "request.too-large", "图片不能超过 2 MB。");
            bytes.Write(buffer, 0, read);
        }
        return (await editor.StageImageAsync(id, bytes.ToArray(), ct)).ToHttp(http);
    }

    private static async Task<IResult> Publish(Guid id, string? draftBranch, IPostEditor editor, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        return Revision(http) is { } revision
            ? (await editor.PublishAsync(id, revision, ct, draftBranch)).ToHttp(http)
            : MissingRevision(http);
    }

    private static IResult DraftResponse(Blog.BuildingBlocks.Results.Result<ArticleDraft> result, HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (result.IsSuccess) http.Response.Headers.ETag = $"\"{result.Value.Revision}\"";
        return result.ToHttp(http);
    }

    private static string? Revision(HttpContext http)
    {
        var tags = http.Request.GetTypedHeaders().IfMatch;
        if (tags.Count != 1 || tags[0].IsWeak) return null;
        var value = tags[0].Tag.Value?.Trim('"');
        return IsRevision(value) ? value!.ToLowerInvariant() : null;
    }

    private static bool IsRevision(string? value) => value is { Length: 40 } && value.All(Uri.IsHexDigit);

    private static IResult MissingRevision(HttpContext http)
        => ProblemWriter.Result(http, 428, "concurrency.if-match-required", "请提供当前草稿版本。");
}
