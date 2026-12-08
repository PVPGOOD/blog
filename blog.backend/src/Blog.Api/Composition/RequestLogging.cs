using System.Diagnostics;

namespace Blog.Api.Composition;

/// <summary>每个请求一行访问日志：方法、路径、状态码、耗时。</summary>
public sealed class RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext http)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            await next(http);
        }
        finally
        {
            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            logger.LogInformation("HTTP {Method} {Path} responded {StatusCode} in {Elapsed:0.0} ms",
                http.Request.Method, http.Request.Path, http.Response.StatusCode, elapsed);
        }
    }
}
