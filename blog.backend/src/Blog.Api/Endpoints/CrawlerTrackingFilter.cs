using Blog.Modules.Analytics.Contracts;
using Blog.Modules.Site.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Blog.Api.Endpoints;

/// <summary>
/// 记录爬虫对站点的抓取。前台边缘函数请求 SEO 接口时带上访客原始 UA（<see cref="ClientUserAgentHeader"/>），
/// 这里据此识别 Googlebot、Bingbot 等，并把「站点上的路径 + 返回给爬虫的状态码」交给 <see cref="ICrawlerLog"/>。
///
///   /api/seo/resolve?path=/post/x   → /post/x，状态码取 SEO 决定（200 / 301 / 404 / 410）
///   /api/seo/robots.txt 等           → /robots.txt、/sitemap.xml、/sitemaps/*.xml、/rss.xml，状态码取响应
///
/// 该头可被伪造，只影响统计，不参与任何权限判断。
/// </summary>
internal sealed class CrawlerTrackingFilter(ICrawlerLog log) : IEndpointFilter
{
    public const string ClientUserAgentHeader = "X-Client-User-Agent";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var result = await next(context);

        var http = context.HttpContext;
        var requestPath = http.Request.Path.Value ?? string.Empty;
        var isSeoResolve = requestPath.EndsWith("/seo/resolve", StringComparison.Ordinal);
        var userAgent = http.Request.Headers[ClientUserAgentHeader].ToString();
        // 普通前端脚本也查询 resolve；只有边缘渲染转发的请求才代表一次 HTML 抓取。
        if (isSeoResolve && string.IsNullOrWhiteSpace(userAgent)) return result;
        if (string.IsNullOrWhiteSpace(userAgent)) userAgent = http.Request.Headers.UserAgent.ToString();

        var (sitePath, status) = isSeoResolve
            ? (http.Request.Query["path"].ToString() is { Length: > 0 } p ? p : "/", (result as Ok<SeoDocument>)?.Value?.StatusCode ?? StatusOf(result))
            : (PublicPath(requestPath), StatusOf(result));

        log.Record(userAgent, sitePath, status);
        return result;
    }

    private static int StatusOf(object? result) => result is IStatusCodeHttpResult { StatusCode: { } code } ? code : StatusCodes.Status200OK;

    /// <summary>API 路径还原为站点上的访问路径（与边缘函数的代理规则对应）。</summary>
    internal static string PublicPath(string apiPath) => apiPath switch
    {
        "/api/feeds/rss.xml" => "/rss.xml",
        _ when apiPath.StartsWith("/api/seo/", StringComparison.Ordinal) => apiPath["/api/seo".Length..],
        _ => apiPath,
    };
}
