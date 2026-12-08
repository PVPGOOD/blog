using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Blog.BuildingBlocks.Context;
using Blog.BuildingBlocks.Text;

namespace Blog.Api.Context;

/// <summary>
/// 基于当前 HTTP 请求的上下文。没有 HttpContext 时（定时任务、后台队列、CLI）按系统身份处理。
/// </summary>
internal sealed partial class HttpRequestContext(IHttpContextAccessor accessor) : IRequestContext
{
    public const string AnonCookie = "blog_anon";

    private IReadOnlySet<string>? _permissions;
    private string? _issuedAnonToken;

    private HttpContext? Http => accessor.HttpContext;
    private ClaimsPrincipal? User => Http?.User;

    public ActorKind ActorKind => Http is null
        ? ActorKind.System
        : User?.Identity?.IsAuthenticated != true
            ? ActorKind.Anonymous
            : User.FindFirst(BlogClaims.TokenId) is not null ? ActorKind.ApiToken : ActorKind.User;

    public Guid? UserId => Http is null ? null : Guid.TryParse(User?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public string? UserName => Http is null ? "system" : User?.Identity?.IsAuthenticated == true ? User.FindFirstValue(ClaimTypes.Name) : null;

    public Guid? ApiTokenId => Guid.TryParse(User?.FindFirstValue(BlogClaims.TokenId), out var id) ? id : null;

    public bool IsAuthenticated => Http is null || User?.Identity?.IsAuthenticated == true;

    public IReadOnlySet<string> Permissions => _permissions ??=
        User?.FindAll(BlogClaims.Permission).Select(c => c.Value).ToHashSet() ?? new HashSet<string>();

    public bool HasPermission(string permission) => Http is null || Permissions.Contains(permission);

    public string? AnonToken
    {
        get
        {
            if (_issuedAnonToken is not null) return _issuedAnonToken;
            return Http?.Request.Cookies.TryGetValue(AnonCookie, out var raw) == true && IsValidAnonToken(raw) ? raw : null;
        }
    }

    public string EnsureAnonToken()
    {
        if (AnonToken is { } existing) return existing;
        if (Http is null) throw new InvalidOperationException("No HTTP context to issue an anonymous identity.");
        _issuedAnonToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        SetAnonCookie(Http, _issuedAnonToken);
        return _issuedAnonToken;
    }

    public string? IpHash => Hashing.HashIp(Http?.Connection.RemoteIpAddress?.ToString());

    public string? UserAgent => Http?.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;

    public string? Host => Http?.Request.Host.Host;

    public ModerationVerdict Moderation { get; set; } = ModerationVerdict.NotChecked;

    public static bool IsValidAnonToken(string? token) => token is not null && AnonTokenRegex().IsMatch(token);

    public static void SetAnonCookie(HttpContext http, string token)
        => http.Response.Cookies.Append(AnonCookie, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = http.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Expires = DateTimeOffset.UtcNow.AddYears(2),
            Path = "/",
        });

    [GeneratedRegex("^[a-f0-9]{32,64}$")]
    private static partial Regex AnonTokenRegex();
}
