using System.Security.Cryptography;
using System.Text;
using Blog.Api.Errors;
using Blog.Api.Pipeline;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Blog.Api;

/// <summary>
/// 内网网关密钥。配置 AdminGateway:Key（环境变量 AdminGateway__Key，部署 .env 的 ADMIN_GATEWAY_KEY）。
/// 管理后台容器里的 Caddy 反代时注入 X-Admin-Gateway 头（覆盖客户端自带的同名头）。
/// </summary>
public sealed class AdminGatewayOptions
{
    public string? Key { get; set; }
}

public static class AdminGateway
{
    public const string HeaderName = "X-Admin-Gateway";

    /// <summary>密钥过短视为未配置：后台接口全部关闭（fail-closed）。</summary>
    public const int MinKeyLength = 32;

    private const string TrustedItem = "blog.admin-gateway.trusted";

    public static bool IsConfigured(AdminGatewayOptions options) => options.Key is { Length: >= MinKeyLength };

    /// <summary>请求是否来自内网网关（带正确的 X-Admin-Gateway）。结果按请求缓存。</summary>
    public static bool IsTrusted(HttpContext http)
    {
        if (http.Items.TryGetValue(TrustedItem, out var cached) && cached is bool b) return b;

        var options = http.RequestServices.GetRequiredService<IOptions<AdminGatewayOptions>>().Value;
        var trusted = IsConfigured(options)
            && http.Request.Headers.TryGetValue(HeaderName, out var values)
            && values.Count == 1
            && FixedTimeEquals(values[0]!, options.Key!);
        http.Items[TrustedItem] = trusted;
        return trusted;
    }

    // 先各自取 SHA-256 再定长比较：不泄露长度，也不因前缀相同而提早返回
    private static bool FixedTimeEquals(string presented, string expected)
        => CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(presented)), SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
}

/// <summary>
/// 接口面隔离（路由之后、CORS / 认证 / 限流之前）：
///   没有匹配的路由                      → 404 resource.not-found
///   Admin 接口面且不是内网网关请求       → 同样的 404（不暴露接口是否存在，也不进入认证与限流）
///   没有接口面元数据的端点（如 OpenAPI） → 按 Admin 处理
///   CORS 预检（OPTIONS + Origin + Access-Control-Request-Method）→ 放行给 CORS 中间件
///     路由对预检请求匹配不到业务端点（得到无元数据的 405 端点），拦下会导致前台跨域写接口全部失败；
///     CORS 中间件对任何路径的预检给出相同结果（只看 Origin 是否在白名单），不会泄露后台接口是否存在，
///     真正的后续请求仍会经过这里的检查
/// </summary>
public sealed class AdminGatewayMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext http)
    {
        if (IsCorsPreflight(http.Request)) return next(http);

        var endpoint = http.GetEndpoint();
        if (endpoint is null) return NotFound(http);

        var surface = endpoint.Metadata.GetMetadata<SurfaceMetadata>()?.Surface ?? EndpointSurface.Admin;
        if (surface == EndpointSurface.Admin && !AdminGateway.IsTrusted(http)) return NotFound(http);

        return next(http);
    }

    private static bool IsCorsPreflight(HttpRequest request)
        => HttpMethods.IsOptions(request.Method)
           && request.Headers.ContainsKey(HeaderNames.Origin)
           && request.Headers.ContainsKey(HeaderNames.AccessControlRequestMethod);

    public static Task NotFound(HttpContext http) => ProblemWriter.WriteAsync(http, StatusCodes.Status404NotFound, "resource.not-found", "Not found.");
}
