using Blog.Modules.Analytics.Contracts;

namespace Blog.Api.Composition;

internal static class StaticFrontend
{
    internal static void UseStaticFrontend(this WebApplication app)
    {
        if (app.Configuration["StaticFrontend:IndexPath"] is not { Length: > 0 } configuredPath)
            return;

        var indexPath = Path.GetFullPath(configuredPath, app.Environment.ContentRootPath);
        var crawlerLog = app.Services.GetRequiredService<ICrawlerLog>();

        app.Use(async (context, next) =>
        {
            var request = context.Request;
            var path = request.Path;
            // API、后台和文件仍走原来的路由；这里只处理静态前台的 HTML 入口。
            if ((!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
                || path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/admin", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/openapi", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/media", StringComparison.OrdinalIgnoreCase)
                || (Path.HasExtension(path.Value) && path != "/index.html"))
            {
                await next(context);
                return;
            }

            var index = new FileInfo(indexPath);
            context.Response.OnStarting(() =>
            {
                crawlerLog.Record(request.Headers.UserAgent.ToString(), path == "/index.html" ? "/" : path.Value ?? "/", context.Response.StatusCode);
                return Task.CompletedTask;
            });
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers.XContentTypeOptions = "nosniff";

            var result = index.Exists
                ? Results.File(indexPath, "text/html; charset=utf-8", lastModified: index.LastWriteTimeUtc)
                : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            await result.ExecuteAsync(context);
        });
    }
}
