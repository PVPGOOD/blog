using Blog.BuildingBlocks.Jobs;
using Blog.BuildingBlocks.Modules;
using Blog.BuildingBlocks.Persistence;
using Blog.Modules.Content.Application;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Content.Domain;
using Blog.Modules.Content.Repository;
using Blog.Modules.Content.Seo;
using Blog.Modules.Content.Sync;
using Blog.Modules.Site.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Blog.Modules.Content;

public sealed class ContentModule : IModule
{
    public string Name => "content";

    public IReadOnlyList<PermissionDefinition> Permissions { get; } =
    [
        new(ContentPermissions.ReadDrafts, "查看文章（含草稿）与同步状态"),
        new(ContentPermissions.Lock, "紧急下线 / 解除锁定文章"),
        new(ContentPermissions.Sync, "手动触发内容同步"),
        new(ContentPermissions.Repository, "连接与管理内容仓库"),
        new(ContentPermissions.PagesWrite, "编辑单页（关于等）"),
        new(ContentPermissions.Edit, "编辑文章草稿"),
        new(ContentPermissions.Publish, "发布文章到内容仓库"),
    ];

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleSchema(configuration, "content", typeof(ContentModule).Assembly);
        services.Configure<ContentOptions>(configuration.GetSection("Content"));

        services.AddScoped<PostQueries>();
        services.AddScoped<IPostQueries>(sp => sp.GetRequiredService<PostQueries>());
        services.AddScoped<IPostLookup>(sp => sp.GetRequiredService<PostQueries>());
        services.AddScoped<IPostModeration, PostModeration>();
        services.AddScoped<IMediaAssetStore, MediaAssetStore>();
        services.AddScoped<IPageService, PageService>();
        services.AddScoped<ISeoSource, ContentSeoSource>();

        // 内容仓库：连接信息（加密令牌）与同步
        services.AddHttpClient(GiteaClient.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddSingleton<GiteaClient>();
        services.AddHttpClient(GitHubClient.HttpClientName)
            .RemoveAllLoggers()
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddSingleton<GitHubClient>();
        services.AddScoped<ContentRepositoryStore>();
        services.AddScoped<IContentRepositoryService, ContentRepositoryService>();
        services.AddScoped<IContentSyncService, ContentSyncService>();
        services.AddScoped<IPostEditor, PostEditor>();
        services.AddSingleton<ContentSyncQueue>();
        if (configuration.GetValue("Jobs:Enabled", true)) services.AddSingleton<IHostedService, ContentSyncWorker>();

        services.AddSingleton<IModuleInitializer, DefaultPagesInitializer>();
        services.AddScheduledJob<ScheduledPublishJob>();
        services.AddScheduledJob<ContentPollJob>();
        services.AddScheduledJob<AssetPurgeJob>();
    }
}

/// <summary>首次启动写入默认的「关于」页：前台与 SEO 立即有真实页面，后台「关于页」直接在此基础上编辑。已存在则不覆盖。</summary>
internal sealed class DefaultPagesInitializer(TimeProvider clock) : IModuleInitializer
{
    public const string AboutKey = "about";

    private const string AboutMarkdown = """
        ## 你好 👋

        欢迎来到我的博客。这里记录我在工程、设计、阅读上的想法与碎片。

        ## 联系方式

        可以通过下方社交链接找到我。如果你喜欢这里的内容，欢迎订阅 RSS。
        """;

    public int Order => 20;

    public async Task InitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<SqlDatabase>();
        var now = clock.GetUtcNow();
        var page = new Page { Key = AboutKey, CreatedAt = now, Version = 1 };
        page.Update("关于", AboutMarkdown, now);
        page.DequeueEvents();
        // ON CONFLICT DO NOTHING：已存在（或多实例同时启动）时不覆盖
        await PageService.InsertAsync(db, page, ct);
    }
}
