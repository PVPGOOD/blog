using System.Security.Claims;
using Blog.Api.Composition;
using Blog.Api.Constraints;
using Blog.Api.Errors;
using Blog.Api.HumanCheck;
using Blog.Api.Pipeline;
using Blog.BuildingBlocks.Modules;
using Blog.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using static Blog.Api.Pipeline.EndpointProfiles;

namespace Blog.Api.Endpoints;

public sealed record LoginBody(
    [property: NotUserText("登录凭据"), Email, System.ComponentModel.DataAnnotations.Required] string Email,
    [property: NotUserText("登录凭据"), System.ComponentModel.DataAnnotations.Required, MaxSize(200)] string Password,
    bool RememberMe = false) : IRequestBody;

public sealed record SetupAdminBody(
    [property: NotUserText("登录凭据"), Email, System.ComponentModel.DataAnnotations.Required] string Email,
    [property: NotUserText("用户名"), MaxSize(80)] string? Username,
    [property: NotUserText("登录凭据"), System.ComponentModel.DataAnnotations.Required, MaxSize(200)] string Password) : IRequestBody;

public sealed record CreateTokenBody(
    [property: UserText(Max = 80, Required = true)] string Name,
    [property: NotUserText("权限名称")] IReadOnlyList<string> Scopes,
    [property: System.ComponentModel.DataAnnotations.Range(1, 3650)] int? ExpiresInDays) : IRequestBody;

public sealed record MeResponse(Guid Id, string Username, string Email, string? AvatarUrl, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions);

public sealed record AuthProviderView(string Id, string DisplayName, string Type);

internal static class IdentityEndpoints
{
    public static void MapIdentity(this IEndpointRouteBuilder api)
    {
        // 登录相关全部属于后台入口：只能经内网网关访问，公网请求与不存在的路由一样返回 404
        var auth = api.MapGroup("/api/auth").WithTags("Auth").Profile(AdminEntry);
        auth.MapGet("/providers", Providers);
        auth.MapPost("/login", Login).RateLimit(RateLimitPolicies.AuthLogin).HumanCheck(HumanCheckMode.Adaptive).Audit("auth.login");
        auth.MapPost("/logout", Logout).Audit("auth.logout");
        auth.MapGet("/me", Me);
        auth.MapGet("/external/{provider}/start", ExternalStart);
        auth.MapGet("/external/{provider}/complete", ExternalComplete);

        // 初始化向导：还没有管理员时在管理后台创建第一个管理员（之后返回 409 setup.completed）
        api.MapPost("/api/setup/admin", SetupAdmin).WithTags("Auth").Profile(AdminEntry)
            .RateLimit(RateLimitPolicies.AuthLogin).Audit("setup.admin");

        var tokens = api.MapGroup("/api/admin/tokens").WithTags("Tokens").Profile(AdminWrite).Permission(IdentityPermissions.TokensManage);
        tokens.MapGet("", ListTokens).Profile(AdminRead);
        tokens.MapPost("", CreateToken).Audit("token.create");
        tokens.MapPost("/{id:guid}/revoke", RevokeToken).Audit("token.revoke");
        tokens.MapDelete("/{id:guid}", DeleteToken).Audit("token.delete");

        var admin = api.MapGroup("/api/admin").WithTags("Identity.Admin").Profile(AdminRead);
        admin.MapGet("/permissions", (IPermissionCatalog catalog) => TypedResults.Ok(catalog.All)).Permission(IdentityPermissions.TokensManage);
        admin.MapGet("/users", async (IUserQueries users, CancellationToken ct) => TypedResults.Ok(await users.ListAsync(ct))).Permission(IdentityPermissions.UsersManage);
    }

    private static IResult Providers(IOptions<AuthOptions> options)
        => TypedResults.Ok(new[] { new AuthProviderView("password", "邮箱密码", "password") }
            .Concat(options.Value.Providers.Select(p => new AuthProviderView(p.Key, string.IsNullOrEmpty(p.Value.DisplayName) ? p.Key : p.Value.DisplayName, "oauth")))
            .ToArray());

    private static async Task<IResult> Login(LoginBody body, ISignInService signIn, IUserQueries users, RiskTracker risk, HttpContext http, CancellationToken ct)
    {
        var ip = LoginFailureSignal.Ip(http);
        // 「记住我」只决定会话长短与 Cookie 是否持久，不涉及保存密码
        var result = await signIn.SignInWithPasswordAsync(body.Email, body.Password, body.RememberMe, ct);
        if (!result.IsSuccess)
        {
            risk.Increment(LoginFailureSignal.Kind, ip, TimeSpan.FromMinutes(15));
            return result.Error!.ToProblem(http);
        }

        risk.Reset(LoginFailureSignal.Kind, ip);
        SessionCookie.Write(http, result.Value.Token, result.Value.ExpiresAt, persistent: body.RememberMe);
        return TypedResults.Ok(ToMe(result.Value.User));
    }

    private static async Task<IResult> SetupAdmin(SetupAdminBody body, IAdminBootstrapper bootstrapper, ISignInService signIn, Readiness readiness, HttpContext http, CancellationToken ct)
    {
        var created = await bootstrapper.CreateFirstAdminAsync(body.Email, body.Username ?? string.Empty, body.Password, ct);
        if (!created.IsSuccess) return created.Error!.ToProblem(http);
        readiness.MarkAdminCreated();

        // 创建后直接登录，后台无需再输一次密码
        var result = await signIn.SignInWithPasswordAsync(body.Email, body.Password, remember: true, ct);
        if (!result.IsSuccess) return result.Error!.ToProblem(http);
        SessionCookie.Write(http, result.Value.Token, result.Value.ExpiresAt);
        return TypedResults.Created("/api/auth/me", ToMe(result.Value.User));
    }

    private static async Task<IResult> Logout(ISignInService signIn, HttpContext http, CancellationToken ct)
    {
        if (http.Request.Cookies.TryGetValue(SessionCookie.Name, out var token) && !string.IsNullOrEmpty(token))
            await signIn.SignOutAsync(token, ct);
        SessionCookie.Delete(http);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> Me(IUserQueries users, HttpContext http, CancellationToken ct)
    {
        if (http.User.Identity?.IsAuthenticated != true || !Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            return ProblemWriter.Result(http, 401, "auth.unauthenticated", "Not signed in.");

        var profile = await users.GetAsync(id, ct);
        if (profile is null) return ProblemWriter.Result(http, 401, "auth.unauthenticated", "Not signed in.");
        var permissions = http.User.FindAll(BlogClaims.Permission).Select(c => c.Value).Order().ToList();
        return TypedResults.Ok(new MeResponse(profile.Id, profile.Username, profile.Email, profile.AvatarUrl, profile.Roles, permissions));
    }

    private static IResult ExternalStart(string provider, string? returnUrl, IOptions<AuthOptions> options, HttpContext http)
    {
        if (!options.Value.Providers.ContainsKey(provider))
            return ProblemWriter.Result(http, 404, "auth.provider-not-found", "Login provider is not configured.");

        var complete = $"/api/auth/external/{Uri.EscapeDataString(provider)}/complete?returnUrl={Uri.EscapeDataString(returnUrl ?? "/")}";
        return TypedResults.Challenge(new AuthenticationProperties { RedirectUri = complete }, [provider]);
    }

    private static async Task<IResult> ExternalComplete(string provider, string? returnUrl, IOptions<AuthOptions> options, ISignInService signIn, HttpContext http, CancellationToken ct)
    {
        var target = SafeReturnUrl(returnUrl, options.Value);
        if (!options.Value.Providers.TryGetValue(provider, out var providerOptions))
            return TypedResults.Redirect(WithError(target, "provider-not-found"));

        var external = await http.AuthenticateAsync(AuthSchemes.External);
        if (!external.Succeeded || ExternalIdentityReader.Read(provider, external.Principal!, providerOptions) is not { } identity)
            return TypedResults.Redirect(WithError(target, "external-failed"));

        Guid? currentUserId = http.User.Identity?.IsAuthenticated == true && Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
        var result = await signIn.SignInExternalAsync(identity, currentUserId, ct);
        await http.SignOutAsync(AuthSchemes.External);
        if (!result.IsSuccess) return TypedResults.Redirect(WithError(target, result.Error!.Code));

        SessionCookie.Write(http, result.Value.Token, result.Value.ExpiresAt);
        return TypedResults.Redirect(target);
    }

    private static async Task<IResult> ListTokens(IApiTokenService tokens, CancellationToken ct) => TypedResults.Ok(await tokens.ListAsync(ct));

    private static async Task<IResult> CreateToken(CreateTokenBody body, IApiTokenService tokens, HttpContext http, CancellationToken ct)
        => (await tokens.CreateAsync(new CreateApiTokenCommand(body.Name, body.Scopes ?? [], body.ExpiresInDays), ct))
            .ToHttp(http, created => TypedResults.Created($"/api/admin/tokens/{created.Token.Id}", created));

    private static async Task<IResult> RevokeToken(Guid id, IApiTokenService tokens, HttpContext http, CancellationToken ct)
        => (await tokens.RevokeAsync(id, ct)).ToHttp(http);

    private static async Task<IResult> DeleteToken(Guid id, IApiTokenService tokens, HttpContext http, CancellationToken ct)
        => (await tokens.DeleteAsync(id, ct)).ToHttp(http);

    private static MeResponse ToMe(AuthenticatedUser user)
        => new(user.UserId, user.Username, user.Email, user.AvatarUrl, user.Roles, user.Permissions.Order().ToList());

    /// <summary>只允许站内相对路径，或配置中允许的地址前缀，防止开放重定向。</summary>
    internal static string SafeReturnUrl(string? returnUrl, AuthOptions options)
    {
        if (string.IsNullOrWhiteSpace(returnUrl)) return "/";
        if (returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal) && !returnUrl.StartsWith("/\\", StringComparison.Ordinal)) return returnUrl;
        return options.AllowedReturnUrls.Any(prefix => returnUrl.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) ? returnUrl : "/";
    }

    private static string WithError(string url, string code) => $"{url}{(url.Contains('?') ? '&' : '?')}loginError={Uri.EscapeDataString(code)}";
}
