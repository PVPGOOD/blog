using Blog.Api.Constraints;
using Blog.Api.Context;
using Blog.Api.Errors;
using Blog.Api.Pipeline;
using Blog.BuildingBlocks.Context;
using Blog.BuildingBlocks.Paging;
using Blog.Modules.Comments.Contracts;
using Blog.Modules.Links.Contracts;
using static Blog.Api.Pipeline.EndpointProfiles;

namespace Blog.Api.Endpoints;

public sealed record CreateCommentBody(
    [property: NotUserText("评论范围标识，格式由模块校验")] string Scope,
    Guid? ParentId,
    [property: UserText(Max = 40)] string? GuestName,
    [property: NotUserText("访客邮箱不公开展示"), Email] string? GuestEmail,
    [property: HttpUrl] string? GuestWebsite,
    [property: UserText(Max = 10_000, Required = true, Format = TextFormat.Markdown)] string ContentMd) : IRequestBody;

public sealed record VoteBody(VoteValue Vote) : IRequestBody;

public sealed record AnonIdentityBody([property: NotUserText("匿名身份令牌")] string AnonToken) : IRequestBody;

public sealed record ApplyLinkBody(
    [property: UserText(Max = 80, Required = true)] string Name,
    [property: HttpUrl, System.ComponentModel.DataAnnotations.Required] string Url,
    [property: UserText(Max = 500)] string? Description,
    [property: HttpUrl] string? AvatarUrl,
    [property: NotUserText("联系邮箱不公开展示"), Email] string? ContactEmail,
    [property: UserText(Max = 1000)] string? Message) : IRequestBody;

public sealed record LinkBody(
    [property: UserText(Max = 80, Required = true)] string Name,
    [property: HttpUrl, System.ComponentModel.DataAnnotations.Required] string Url,
    [property: UserText(Max = 500)] string? Description,
    [property: HttpUrl] string? AvatarUrl,
    Guid? GroupId,
    int SortOrder,
    [property: NotUserText("联系邮箱不公开展示"), Email] string? ContactEmail,
    [property: NotUserText("链接属性，取值固定")] string? Rel = null) : IRequestBody;

public sealed record LinkSettingsBody(bool ApplyEnabled) : IRequestBody;

public sealed record LinkGroupBody(
    [property: UserText(Max = 60, Required = true)] string Name,
    [property: UserText(Max = 500)] string? Description,
    [property: HttpUrl] string? CoverImageUrl,
    int SortOrder) : IRequestBody;

internal static class EngagementEndpoints
{
    public static void MapComments(this IEndpointRouteBuilder api)
    {
        var comments = api.MapGroup("/api/comments").WithTags("Comments");
        comments.MapGet("", ListComments).Profile(PublicRead);
        comments.MapPost("", CreateComment).Profile(PublicWrite).Audit("comment.create");
        comments.MapDelete("/{id:guid}", DeleteComment).Profile(PublicWrite).NoModeration("无请求体").Audit("comment.delete");
        comments.MapPost("/{id:guid}/votes", Vote).Profile(PublicWrite).RateLimit(RateLimitPolicies.CommentsVote).NoModeration("无文本字段");
        comments.MapGet("/identity", GetIdentity).Profile(PublicRead);
        comments.MapPut("/identity", SetIdentity).Profile(PublicWrite).NoModeration("匿名身份令牌不公开展示");

        var admin = api.MapGroup("/api/admin/comments").WithTags("Comments.Admin").Profile(AdminWrite).Permission(CommentsPermissions.Moderate);
        admin.MapGet("", AdminListComments).Profile(AdminRead);
        admin.MapPost("/{id:guid}/approve", (Guid id, ICommentsService comments, HttpContext http, CancellationToken ct) => Moderate(id, CommentModerationAction.Approve, comments, http, ct))
            .Audit("comment.approve");
        admin.MapPost("/{id:guid}/hide", (Guid id, ICommentsService comments, HttpContext http, CancellationToken ct) => Moderate(id, CommentModerationAction.Hide, comments, http, ct))
            .Audit("comment.hide");
        admin.MapPost("/{id:guid}/show", (Guid id, ICommentsService comments, HttpContext http, CancellationToken ct) => Moderate(id, CommentModerationAction.Show, comments, http, ct))
            .Audit("comment.show");
        admin.MapPost("/{id:guid}/mark-spam", (Guid id, ICommentsService comments, HttpContext http, CancellationToken ct) => Moderate(id, CommentModerationAction.MarkSpam, comments, http, ct))
            .Audit("comment.mark-spam");
        admin.MapDelete("/{id:guid}", DeleteComment).Audit("comment.admin-delete");
    }

    public static void MapLinks(this IEndpointRouteBuilder api)
    {
        api.MapGet("/api/links", async (ILinkQueries links, CancellationToken ct) => TypedResults.Ok(await links.PublicDirectoryAsync(ct)))
            .WithTags("Links").Profile(PublicRead);
        api.MapPost("/api/links/applications", ApplyLink)
            .WithTags("Links").Profile(PublicWrite).RateLimit(RateLimitPolicies.LinksApply).Audit("link.apply");

        var admin = api.MapGroup("/api/admin/links").WithTags("Links.Admin").Profile(AdminWrite).Permission(LinksPermissions.Manage);
        admin.MapGet("", AdminListLinks).Profile(AdminRead);
        admin.MapGet("/settings", async (ILinkQueries links, CancellationToken ct) => TypedResults.Ok(await links.SettingsAsync(ct))).Profile(AdminRead);
        admin.MapPut("/settings", async (LinkSettingsBody body, ILinksService links, CancellationToken ct) =>
            TypedResults.Ok(await links.UpdateSettingsAsync(new LinkSettings(body.ApplyEnabled), ct))).Audit("link.settings");
        admin.MapPost("", CreateLink).Audit("link.create");
        admin.MapPut("/{id:guid}", UpdateLink).Audit("link.update");
        admin.MapPost("/{id:guid}/approve", (Guid id, ILinksService links, HttpContext http, CancellationToken ct) => ApplyLinkAction(id, LinkAction.Approve, links, http, ct))
            .Audit("link.approve");
        admin.MapPost("/{id:guid}/reject", (Guid id, ILinksService links, HttpContext http, CancellationToken ct) => ApplyLinkAction(id, LinkAction.Reject, links, http, ct))
            .Audit("link.reject");
        admin.MapDelete("/{id:guid}", DeleteLink).Audit("link.delete");
        admin.MapPost("/{id:guid}/check", async (Guid id, ILinksService links, HttpContext http, CancellationToken ct) => (await links.CheckAsync(id, ct)).ToHttp(http))
            .Audit("link.check");

        var groups = api.MapGroup("/api/admin/link-groups").WithTags("Links.Admin").Profile(AdminWrite).Permission(LinksPermissions.Manage);
        groups.MapGet("", async (ILinkQueries links, CancellationToken ct) => TypedResults.Ok(await links.AdminGroupsAsync(ct))).Profile(AdminRead);
        groups.MapPost("", CreateGroup).Audit("link-group.create");
        groups.MapPut("/{id:guid}", UpdateGroup).Audit("link-group.update");
        groups.MapDelete("/{id:guid}", DeleteGroup).Audit("link-group.delete");
    }

    // ───────────── 评论 ─────────────

    private static async Task<IResult> ListComments(string? scope, ICommentsQueries comments, HttpContext http, CancellationToken ct)
        => (await comments.ListForScopeAsync(scope ?? string.Empty, ct)).ToHttp(http);

    private static async Task<IResult> CreateComment(CreateCommentBody body, ICommentsService comments, HttpContext http, CancellationToken ct)
        => (await comments.CreateAsync(new CreateCommentCommand(body.Scope, body.ParentId, body.GuestName, body.GuestEmail, body.GuestWebsite, body.ContentMd), ct))
            .ToHttp(http, view => TypedResults.Created($"/api/comments/{view.Id}", view));

    private static async Task<IResult> DeleteComment(Guid id, ICommentsService comments, HttpContext http, CancellationToken ct)
        => (await comments.DeleteAsync(id, ct)).ToHttp(http);

    private static async Task<IResult> Vote(Guid id, VoteBody body, ICommentsService comments, HttpContext http, CancellationToken ct)
        => (await comments.VoteAsync(id, body.Vote, ct)).ToHttp(http);

    private static IResult GetIdentity(IRequestContext context)
        => TypedResults.Ok(new AnonIdentityResponse(context.EnsureAnonToken()));

    private static IResult SetIdentity(AnonIdentityBody body, HttpContext http)
    {
        if (!HttpRequestContext.IsValidAnonToken(body.AnonToken))
            return ProblemWriter.Result(http, 400, "comments.invalid-identity", "Identity token must be 32-64 lowercase hex characters.");
        HttpRequestContext.SetAnonCookie(http, body.AnonToken);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> AdminListComments(string? status, string? scope, int? page, int? pageSize, ICommentsQueries comments, HttpContext http, CancellationToken ct)
    {
        CommentStatus? parsed = null;
        if (!string.IsNullOrEmpty(status))
        {
            if (!Enum.TryParse<CommentStatus>(status, ignoreCase: true, out var s))
                return ProblemWriter.Result(http, 400, "comments.invalid-status", "Unknown status.");
            parsed = s;
        }
        return TypedResults.Ok(await comments.AdminListAsync(parsed, scope, PageRequest.Create(page, pageSize, max: 200, @default: 30), ct));
    }

    private static async Task<IResult> Moderate(Guid id, CommentModerationAction action, ICommentsService comments, HttpContext http, CancellationToken ct)
        => (await comments.ModerateAsync(id, action, ct)).ToHttp(http);

    // ───────────── 友链 ─────────────

    private static async Task<IResult> ApplyLink(ApplyLinkBody body, ILinksService links, HttpContext http, CancellationToken ct)
        => (await links.ApplyAsync(new ApplyLinkCommand(body.Name, body.Url, body.Description, body.AvatarUrl, body.ContactEmail, body.Message), ct))
            .ToHttp(http, link => TypedResults.Accepted((string?)null, new LinkApplicationAccepted(link.Id, link.Status)));

    private static async Task<IResult> AdminListLinks(string? status, ILinkQueries links, HttpContext http, CancellationToken ct)
    {
        LinkStatus? parsed = null;
        if (!string.IsNullOrEmpty(status))
        {
            if (!Enum.TryParse<LinkStatus>(status, ignoreCase: true, out var s))
                return ProblemWriter.Result(http, 400, "links.invalid-status", "Unknown status.");
            parsed = s;
        }
        return TypedResults.Ok(await links.AdminListAsync(parsed, ct));
    }

    private static UpsertLinkCommand ToCommand(LinkBody b) => new(b.Name, b.Url, b.Description, b.AvatarUrl, b.GroupId, b.SortOrder, b.ContactEmail, b.Rel);

    private static async Task<IResult> CreateLink(LinkBody body, ILinksService links, HttpContext http, CancellationToken ct)
        => (await links.CreateAsync(ToCommand(body), ct)).ToHttpWithETag(http, l => l.Version, StatusCodes.Status201Created);

    private static async Task<IResult> UpdateLink(Guid id, LinkBody body, ILinksService links, HttpContext http, CancellationToken ct)
        => (await links.UpdateAsync(id, http.IfMatch(), ToCommand(body), ct)).ToHttpWithETag(http, l => l.Version);

    private static async Task<IResult> ApplyLinkAction(Guid id, LinkAction action, ILinksService links, HttpContext http, CancellationToken ct)
        => (await links.ApplyActionAsync(id, action, ct)).ToHttpWithETag(http, l => l.Version);

    private static async Task<IResult> DeleteLink(Guid id, ILinksService links, HttpContext http, CancellationToken ct)
        => (await links.DeleteAsync(id, ct)).ToHttp(http);

    private static async Task<IResult> CreateGroup(LinkGroupBody body, ILinksService links, HttpContext http, CancellationToken ct)
        => (await links.CreateGroupAsync(new UpsertLinkGroupCommand(body.Name, body.Description, body.CoverImageUrl, body.SortOrder), ct))
            .ToHttpWithETag(http, g => g.Version, StatusCodes.Status201Created);

    private static async Task<IResult> UpdateGroup(Guid id, LinkGroupBody body, ILinksService links, HttpContext http, CancellationToken ct)
        => (await links.UpdateGroupAsync(id, http.IfMatch(), new UpsertLinkGroupCommand(body.Name, body.Description, body.CoverImageUrl, body.SortOrder), ct))
            .ToHttpWithETag(http, g => g.Version);

    private static async Task<IResult> DeleteGroup(Guid id, ILinksService links, HttpContext http, CancellationToken ct)
        => (await links.DeleteGroupAsync(id, ct)).ToHttp(http);
}
