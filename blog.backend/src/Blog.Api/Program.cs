using Blog.Api.Composition;
using Blog.Api.Endpoints;
using Blog.Api.Pipeline;

if (Cli.IsCommand(args))
    return await Cli.RunAsync(args);

var builder = WebApplication.CreateBuilder(args);
builder.AddBlogPlatform();

var app = builder.Build();
app.Logger.LogInformation(
    "启动 {Application}：版本={Version}，tag={GitTag}，commit={GitCommit}，构建时间={BuildTime:O}，运行时={Runtime}",
    BuildInfo.Name, BuildInfo.Version, BuildInfo.Tag ?? "none", BuildInfo.Commit ?? "unknown",
    BuildInfo.BuildTime, BuildInfo.Runtime);

// 数据库迁移与模块初始化：先尝试一次；失败（数据库未就绪）不阻止启动，DatabaseInitializer 在后台重试，
// 期间 GET /api/ready 报告未就绪，前台与后台据此显示初始化状态
await app.Services.GetRequiredService<Readiness>().TryInitializeAsync(app.Services, app.Lifetime.ApplicationStopping);
app.WarnIfAdminGatewayMissing();

app.UseStaticFrontend();
app.UseBlogPlatform();
app.MapBlogEndpoints();
app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();

StartupChecks.EnsureValid(app);

app.Run();
return 0;

public partial class Program;
