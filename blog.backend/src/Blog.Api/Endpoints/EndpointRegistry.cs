using Blog.Api.Composition;
using Blog.Api.HumanCheck;
using Blog.Api.Pipeline;
using Microsoft.AspNetCore.Http.HttpResults;
using static Blog.Api.Pipeline.EndpointProfiles;

namespace Blog.Api.Endpoints;

public static class EndpointRegistry
{
    /// <summary>
    /// 所有 HTTP 接口的入口。根路由组统一挂载：档案 → 授权/限流元数据转换、端点管线。
    /// 每个模块一张路由表，见同目录下的 XxxEndpoints。
    /// </summary>
    public static void MapBlogEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("")
            .ApplyEndpointPolicies()
            .AddEndpointFilterFactory(EndpointPipeline.Factory);

        api.MapPlatform();
        api.MapIdentity();
        api.MapContent();
        api.MapPostEditor();
        api.MapComments();
        api.MapLinks();
        api.MapMedia();
        api.MapAnalytics();
        api.MapSite();
        api.MapAudit();
    }

    private static void MapPlatform(this IEndpointRouteBuilder api)
    {
        api.MapGet("/api/health", () => TypedResults.Ok(new HealthResponse("ok", DateTimeOffset.UtcNow, BuildInfo.Version, BuildInfo.ShortCommit)))
            .Profile(PublicRead).NoRateLimit("健康检查由监控高频调用").WithTags("Platform");

        // 直接访问 API 域名时展示构建信息；前端启动时读 /api/version 核对后端 tag
        api.MapGet("/", Version).Profile(PublicRead).WithTags("Platform");
        api.MapGet("/api/version", Version).Profile(PublicRead).WithTags("Platform");

        // 就绪检查：公网只返回是否就绪与未通过的检查项；内网网关请求返回详细说明与是否可初始化。未就绪时 503
        api.MapGet("/api/ready", async (Readiness readiness, HttpContext http, CancellationToken ct) =>
            {
                var report = await readiness.CheckAsync(http.RequestServices, AdminGateway.IsTrusted(http), ct);
                http.Response.Headers.CacheControl = "no-store";
                return TypedResults.Json(report, ApiJsonContext.Default.ReadyResponse, statusCode: report.Ready ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
            })
            .Profile(PublicRead).WithTags("Platform");

        api.MapGet("/api/human/config", (IHumanVerifier verifier) =>
                TypedResults.Ok(new HumanCheckConfig(verifier.Enabled, verifier.Provider, verifier.SiteKey)))
            .Profile(PublicRead).WithTags("Platform");
    }

    private static Ok<VersionResponse> Version(TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        return TypedResults.Ok(new VersionResponse(
            BuildInfo.Name, BuildInfo.Version, BuildInfo.Commit, BuildInfo.ShortCommit, BuildInfo.BuildTime,
            BuildInfo.StartedAt, (long)(now - BuildInfo.StartedAt).TotalSeconds, BuildInfo.Runtime));
    }
}
