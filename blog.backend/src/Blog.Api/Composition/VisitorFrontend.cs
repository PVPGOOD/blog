using Blog.Modules.Analytics.Contracts;
using Microsoft.Extensions.FileProviders;

namespace Blog.Api.Composition;

internal static class VisitorFrontend
{
    private const string ContentPolicy = "default-src 'self'; script-src 'self'; "
        + "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; font-src 'self' https://fonts.gstatic.com data:; "
        + "img-src 'self' https: data: blob:; object-src 'none'; base-uri 'self'; form-action 'self'; ";

    internal static void UseVisitorFrontend(this WebApplication app)
    {
        if (app.Configuration["VisitorFrontend:Root"] is not { Length: > 0 } root)
            return;

        var files = new PhysicalFileProvider(Path.GetFullPath(root, app.Environment.ContentRootPath));
        app.Lifetime.ApplicationStopped.Register(files.Dispose);
        var index = files.GetFileInfo("index.html");
        if (!index.Exists)
            throw new InvalidOperationException("访客前台目录缺少 index.html。");

        var previewOrigin = app.Configuration["VisitorFrontend:PreviewOrigin"] is { Length: > 0 } configured
            && Uri.TryCreate(configured, UriKind.Absolute, out var uri)
            && uri.Scheme is "https" or "http"
            ? uri.GetLeftPart(UriPartial.Authority)
            : null;
        var crawlerLog = app.Services.GetRequiredService<ICrawlerLog>();

        app.Use(async (http, next) =>
        {
            var request = http.Request;
            var originalPath = request.Path;
            request.Path = originalPath switch
            {
                { Value: "/rss.xml" } => "/api/feeds/rss.xml",
                { Value: "/robots.txt" or "/sitemap.xml" } => new PathString("/api/seo").Add(originalPath),
                _ when originalPath.StartsWithSegments("/sitemaps") => new PathString("/api/seo").Add(originalPath),
                _ when originalPath.StartsWithSegments("/media") => new PathString("/api/content").Add(originalPath),
                _ => originalPath,
            };

            if ((!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
                || IsReserved(request.Path)
                || (Path.HasExtension(request.Path.Value) && request.Path != "/index.html"))
            {
                await next(http);
                return;
            }

            var headers = http.Response.Headers;
            var preview = request.Path == "/preview/post";
            headers.ContentSecurityPolicy = $"{ContentPolicy}frame-ancestors {(preview ? previewOrigin : null) ?? "'none'"}";
            if (preview && previewOrigin is not null)
                headers.Remove("X-Frame-Options");
            else if (!preview)
                headers.Remove("X-Robots-Tag");
            headers.CacheControl = "no-cache";
            http.Response.OnStarting(() =>
            {
                if (!preview)
                    crawlerLog.Record(request.Headers.UserAgent.ToString(), originalPath.Value ?? "/", http.Response.StatusCode);
                return Task.CompletedTask;
            });

            await Results.File(index.PhysicalPath!, "text/html; charset=utf-8", lastModified: index.LastModified)
                .ExecuteAsync(http);
        });

        app.UseWhen(http => !IsReserved(http.Request.Path) || http.Request.Path.StartsWithSegments("/assets"), branch =>
            branch.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = files,
                OnPrepareResponse = context => context.Context.Response.Headers.CacheControl =
                    context.Context.Request.Path.StartsWithSegments("/assets")
                        ? "public, max-age=31536000, immutable"
                        : "no-cache",
            }));
    }

    private static bool IsReserved(PathString path) =>
        path.StartsWithSegments("/api") || path.StartsWithSegments("/admin") || path.StartsWithSegments("/openapi")
        || path.StartsWithSegments("/assets");
}
