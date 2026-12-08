using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Blog.Api.Errors;
using Blog.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Blog.Api;

public static class AuthSchemes
{
    /// <summary>策略方案：有 Bearer 头走 API Token，否则走会话 Cookie。</summary>
    public const string Default = "blog";
    public const string Session = "blog.session";
    public const string ApiToken = "blog.apitoken";
    public const string External = "blog.external";
}

public static class BlogClaims
{
    public const string Permission = "perm";
    public const string TokenId = "token_id";
    public const string AuthMethod = "auth_method";
}

public static class SessionCookie
{
    public const string Name = "blog_session";

    /// <summary>persistent=false 时不设过期时间（浏览器会话 Cookie，关闭浏览器即失效）；服务端会话仍按 expires 过期。</summary>
    public static void Write(HttpContext http, string token, DateTimeOffset expires, bool persistent = true)
        => http.Response.Cookies.Append(Name, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = http.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Expires = persistent ? expires : null,
            Path = "/",
        });

    public static void Delete(HttpContext http) => http.Response.Cookies.Delete(Name, new CookieOptions { Path = "/" });
}

internal sealed class SessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    ISignInService authentication) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(SessionCookie.Name, out var token) || string.IsNullOrEmpty(token))
            return AuthenticateResult.NoResult();

        var user = await authentication.ValidateSessionAsync(token, Context.RequestAborted);
        if (user is null) return AuthenticateResult.NoResult();

        var principal = PrincipalFactory.Create(user.UserId, user.Username, user.Permissions, Scheme.Name, "session", null);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
        => ProblemWriter.WriteAsync(Context, 401, "auth.unauthenticated", "Sign in required.");

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
        => ProblemWriter.WriteAsync(Context, 403, "auth.forbidden", "You do not have permission to perform this action.");
}

internal sealed class ApiTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    ISignInService authentication) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return AuthenticateResult.NoResult();

        var token = await authentication.ValidateApiTokenAsync(header[7..].Trim(), Context.RequestAborted);
        if (token is null) return AuthenticateResult.Fail("Invalid API token.");

        var principal = PrincipalFactory.Create(token.Owner.UserId, token.Owner.Username, token.EffectivePermissions, Scheme.Name, "apitoken", token.TokenId);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
        => ProblemWriter.WriteAsync(Context, 401, "auth.invalid-token", "A valid API token is required.");

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
        => ProblemWriter.WriteAsync(Context, 403, "auth.insufficient-scope", "The API token does not have the required scope.");
}

internal static class PrincipalFactory
{
    public static ClaimsPrincipal Create(Guid userId, string name, IEnumerable<string> permissions, string scheme, string method, Guid? tokenId)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Name, name),
            new(BlogClaims.AuthMethod, method),
        };
        if (tokenId is { } id) claims.Add(new Claim(BlogClaims.TokenId, id.ToString()));
        claims.AddRange(permissions.Select(p => new Claim(BlogClaims.Permission, p)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, scheme));
    }
}

/// <summary>策略名 <c>perm:xxx</c> 自动生成「已登录且拥有权限 xxx」的授权策略。</summary>
public static class PermissionPolicy
{
    public const string Prefix = "perm:";
    public static string NameFor(string permission) => Prefix + permission;
}

internal sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!policyName.StartsWith(PermissionPolicy.Prefix, StringComparison.Ordinal))
            return await base.GetPolicyAsync(policyName);

        return new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireClaim(BlogClaims.Permission, policyName[PermissionPolicy.Prefix.Length..])
            .Build();
    }
}

// ───────────── 外部登录（按配置注册，默认不启用） ─────────────

public sealed class ExternalProviderOptions
{
    public string DisplayName { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string[] Scopes { get; set; } = [];

    /// <summary>
    /// 授权、令牌、用户信息端点。OIDC 服务商从其 /.well-known/openid-configuration 中抄写这三个地址，
    /// Scopes 填 openid profile email（用户信息端点返回标准 sub/email/name/picture）。
    /// </summary>
    public string AuthorizationEndpoint { get; set; } = "";
    public string TokenEndpoint { get; set; } = "";
    public string UserInformationEndpoint { get; set; } = "";

    /// <summary>非标准 OAuth 的 claims 映射器名称（例如 github）。</summary>
    public string? ClaimsMapper { get; set; }

    public string? RoleClaim { get; set; }
    public Dictionary<string, string> RoleMap { get; set; } = [];
}

public sealed class AuthOptions
{
    public Dictionary<string, ExternalProviderOptions> Providers { get; set; } = [];

    /// <summary>外部登录完成后允许跳转的地址前缀（防开放重定向）。</summary>
    public string[] AllowedReturnUrls { get; set; } = [];
}

public static class AuthenticationSetup
{
    public static IServiceCollection AddBlogAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var authOptions = configuration.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions();
        services.Configure<AuthOptions>(configuration.GetSection("Auth"));

        var builder = services
            .AddAuthentication(o =>
            {
                o.DefaultScheme = AuthSchemes.Default;
                o.DefaultChallengeScheme = AuthSchemes.Default;
                o.DefaultForbidScheme = AuthSchemes.Default;
            })
            .AddPolicyScheme(AuthSchemes.Default, "Session or API token", o =>
                o.ForwardDefaultSelector = ctx => ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                    ? AuthSchemes.ApiToken
                    : AuthSchemes.Session)
            .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(AuthSchemes.Session, null)
            .AddScheme<AuthenticationSchemeOptions, ApiTokenAuthenticationHandler>(AuthSchemes.ApiToken, null)
            .AddCookie(AuthSchemes.External, o =>
            {
                o.Cookie.Name = "blog_external";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.ExpireTimeSpan = TimeSpan.FromMinutes(5);
            });

        foreach (var (name, provider) in authOptions.Providers)
        {
            builder.AddOAuth(name, provider.DisplayName, o =>
            {
                o.SignInScheme = AuthSchemes.External;
                o.ClientId = provider.ClientId;
                o.ClientSecret = provider.ClientSecret;
                o.CallbackPath = $"/api/auth/external/{name}/callback";
                o.AuthorizationEndpoint = provider.AuthorizationEndpoint;
                o.TokenEndpoint = provider.TokenEndpoint;
                o.UserInformationEndpoint = provider.UserInformationEndpoint;
                o.UsePkce = true;
                foreach (var scope in provider.Scopes) o.Scope.Add(scope);
                o.Events.OnCreatingTicket = async ctx =>
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, ctx.Options.UserInformationEndpoint);
                    request.Headers.Authorization = new("Bearer", ctx.AccessToken);
                    request.Headers.UserAgent.ParseAdd("blog-api");
                    using var response = await ctx.Backchannel.SendAsync(request, ctx.HttpContext.RequestAborted);
                    response.EnsureSuccessStatusCode();
                    using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ctx.HttpContext.RequestAborted));
                    ExternalClaimsMappers.Apply(provider.ClaimsMapper, json.RootElement, ctx.Identity!);
                };
            });
        }

        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddAuthorization(o =>
        {
            // 默认拒绝：没有声明鉴权的端点要求登录
            o.FallbackPolicy = new AuthorizationPolicyBuilder(AuthSchemes.Default).RequireAuthenticatedUser().Build();
        });
        return services;
    }
}

/// <summary>非标准 OAuth 服务商的用户信息 → 统一 claims。新增服务商在这里加一个分支。</summary>
internal static class ExternalClaimsMappers
{
    public static void Apply(string? mapper, JsonElement user, ClaimsIdentity identity)
    {
        switch (mapper?.ToLowerInvariant())
        {
            case "github":
                Add(identity, "sub", user.TryGetProperty("id", out var id) ? id.ToString() : null);
                Add(identity, "email", Get(user, "email"));
                Add(identity, "email_verified", Get(user, "email") is null ? "false" : "true");
                Add(identity, "name", Get(user, "name") ?? Get(user, "login"));
                Add(identity, "picture", Get(user, "avatar_url"));
                break;
            default:
                Add(identity, "sub", Get(user, "sub") ?? Get(user, "id"));
                Add(identity, "email", Get(user, "email"));
                Add(identity, "email_verified", Get(user, "email_verified"));
                Add(identity, "name", Get(user, "name"));
                Add(identity, "picture", Get(user, "picture"));
                break;
        }
    }

    private static string? Get(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number
            ? v.ToString()
            : null;

    private static void Add(ClaimsIdentity identity, string type, string? value)
    {
        if (!string.IsNullOrEmpty(value)) identity.AddClaim(new Claim(type, value));
    }
}

public static class ExternalIdentityReader
{
    public static ExternalIdentity? Read(string provider, ClaimsPrincipal principal, ExternalProviderOptions options)
    {
        string? Claim(params string[] types) => types.Select(t => principal.FindFirst(t)?.Value).FirstOrDefault(v => !string.IsNullOrEmpty(v));

        var subject = Claim("sub", ClaimTypes.NameIdentifier);
        if (subject is null) return null;

        var roles = new List<string>();
        if (options.RoleClaim is { } roleClaim)
        {
            foreach (var value in principal.FindAll(roleClaim).Select(c => c.Value))
                if (options.RoleMap.TryGetValue(value, out var mapped)) roles.Add(mapped);
        }

        return new ExternalIdentity(
            provider,
            subject,
            Claim("email", ClaimTypes.Email),
            string.Equals(Claim("email_verified"), "true", StringComparison.OrdinalIgnoreCase),
            Claim("name", ClaimTypes.Name, "preferred_username"),
            Claim("picture"),
            roles);
    }
}
