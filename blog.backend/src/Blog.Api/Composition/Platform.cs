using System.Text.Json;
using System.Text.Json.Serialization;
using Blog.Api.Context;
using Blog.Api.Errors;
using Blog.Api.HumanCheck;
using Blog.Api.Moderation;
using Blog.Api.Pipeline;
using Blog.BuildingBlocks.Context;
using Blog.BuildingBlocks.Events;
using Blog.BuildingBlocks.Jobs;
using Blog.BuildingBlocks.Modules;
using Blog.Modules.Analytics;
using Blog.Modules.Audit;
using Blog.Modules.Comments;
using Blog.Modules.Content;
using Blog.Modules.Identity;
using Blog.Modules.Links;
using Blog.Modules.Media;
using Blog.Modules.Site;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

namespace Blog.Api.Composition;

public static class BlogModules
{
    /// <summary>新增业务模块：在这里加入实例，并在 Endpoints/ 下新建路由表。</summary>
    public static IReadOnlyList<IModule> All { get; } =
    [
        new IdentityModule(),
        new ContentModule(),
        new CommentsModule(),
        new LinksModule(),
        new MediaModule(),
        new AnalyticsModule(),
        new SiteModule(),
        new AuditModule(),
    ];
}

public static class Platform
{
    /// <summary>接口 JSON：camelCase、枚举字符串、只使用源生成元数据（见 <see cref="ApiJsonContext"/>）。</summary>
    public static JsonSerializerOptions ConfigureJson(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        // 只用源生成元数据：JIT 运行（测试）时也和 NativeAOT 行为一致，漏登记的类型会立刻报错
        options.TypeInfoResolverChain.Clear();
        options.TypeInfoResolverChain.Add(ApiJsonContext.Default);
        ApiJsonEnums.AddConverters(options.Converters);
        return options;
    }

    /// <summary>模块与平台共用的服务注册（Web 进程与 CLI 都会调用）。</summary>
    public static IServiceCollection AddBlogCore(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddHttpContextAccessor();
        services.AddScoped<IRequestContext, HttpRequestContext>();
        services.AddScoped<IEventPublisher, InProcessEventPublisher>();
        services.AddMemoryCache();

        foreach (var module in BlogModules.All)
        {
            module.Register(services, configuration);
            services.AddSingleton(module);
        }
        services.AddSingleton<IPermissionCatalog, PermissionCatalog>();
        return services;
    }

    public static WebApplicationBuilder AddBlogPlatform(this WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        var services = builder.Services;

        builder.WebHost.ConfigureKestrel(o =>
        {
            o.Limits.MaxRequestBodySize = 5 * 1024 * 1024;
            o.Limits.MaxRequestHeadersTotalSize = 16 * 1024;
            o.AddServerHeader = false;
        });

        // 单行控制台日志（NativeAOT 友好）；级别可用 Logging:LogLevel 配置覆盖
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o =>
        {
            o.SingleLine = true;
            o.TimestampFormat = "HH:mm:ss ";
            o.UseUtcTimestamp = false;
        });
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);

        services.AddBlogCore(configuration);

        services.ConfigureHttpJsonOptions(o => ConfigureJson(o.SerializerOptions));
        services.AddProblemDetails();

        // 容器里由 Dockerfile 指向挂卷目录；本地开发不配置则用系统默认位置
        var keysPath = configuration["DataProtection:KeysPath"];
        var dataProtection = services.AddDataProtection().SetApplicationName("blog-api");
        if (!string.IsNullOrWhiteSpace(keysPath))
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        // 内容仓库令牌等第三方凭据：模块只依赖 ISecretProtector，加密由 DataProtection 完成
        services.AddSingleton<Blog.BuildingBlocks.Security.ISecretProtector, Blog.Api.Security.DataProtectionSecretProtector>();

        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            foreach (var cidr in configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [])
                o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
        });

        var origins = configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
        services.AddCors(o => o.AddDefaultPolicy(p => p
            .WithOrigins(origins)
            .AllowCredentials()
            .WithHeaders("Content-Type", "Authorization", "If-Match", EndpointPipeline.HumanTokenHeader)
            .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
            .WithExposedHeaders("ETag", "Retry-After", "Location", BuildInfo.HeaderName)));

        services.Configure<AdminGatewayOptions>(configuration.GetSection("AdminGateway"));
        services.AddSingleton<Readiness>();
        services.AddHostedService<DatabaseInitializer>();

        services.AddBlogAuthentication(configuration);
        services.AddBlogRateLimiting();
        services.AddContentModeration(configuration);
        services.AddHumanCheck(configuration);
        services.AddOpenApi();

        if (configuration.GetValue("Jobs:Enabled", true))
            services.AddHostedService<ScheduledJobRunner>();

        return builder;
    }

    /// <summary>未配置网关密钥时提醒：后台接口全部关闭（fail-closed），公网接口不受影响。</summary>
    public static void WarnIfAdminGatewayMissing(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AdminGatewayOptions>>().Value;
        if (!AdminGateway.IsConfigured(options))
            app.Logger.LogWarning("AdminGateway:Key is not set (or shorter than {Min} chars): all admin endpoints are disabled. Set ADMIN_GATEWAY_KEY in the deployment .env.", AdminGateway.MinKeyLength);
    }

    public static async Task InitializeModulesAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        foreach (var initializer in scope.ServiceProvider.GetServices<IModuleInitializer>().OrderBy(i => i.Order))
            await initializer.InitializeAsync(scope.ServiceProvider, ct);
    }

    /// <summary>中间件顺序：先还原真实 IP 再记日志；路由之后才能按端点元数据做 CORS、认证、限流、授权与请求体上限。</summary>
    public static WebApplication UseBlogPlatform(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseMiddleware<RequestLoggingMiddleware>();
        app.UseBlogExceptionHandler();
        app.Use(async (http, next) =>
        {
            var headers = http.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
            headers["X-Robots-Tag"] = "noindex";
            headers[BuildInfo.HeaderName] = BuildInfo.HeaderValue;
            if (http.Request.IsHttps && !app.Environment.IsDevelopment())
                headers.StrictTransportSecurity = "max-age=31536000; includeSubDomains";
            await next(http);
        });
        app.UseVisitorFrontend();
        app.UseRouting();
        // 接口面隔离放在 CORS / 认证 / 限流之前：公网请求后台接口与请求不存在的路由得到完全相同的 404
        app.UseMiddleware<AdminGatewayMiddleware>();
        app.UseCors();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
        app.UseMiddleware<BodyLimitMiddleware>();
        return app;
    }
}
