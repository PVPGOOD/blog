using System.Net.Http.Json;
using System.Text.Json;
using Blog.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Blog.Api.Tests;

/// <summary>每个测试集合共享一个 PostgreSQL 容器与一个应用实例。</summary>
public sealed class BlogApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminEmail = "admin@example.com";
    public const string AdminPassword = "Passw0rd!123";

    /// <summary>测试用网关密钥：默认客户端都带上（模拟内网 Caddy），公网视角用 <see cref="CreatePublic"/>。</summary>
    public const string GatewayKey = "test-admin-gateway-key-0123456789abcdef";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine")
        .Build();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        using var scope = Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IAdminBootstrapper>().CreateAdminAsync(AdminEmail, "admin", AdminPassword, default);
        if (!result.IsSuccess) throw new InvalidOperationException(result.Error!.Message);

        // 只登录一次：TestServer 中所有请求来源 IP 相同，重复登录会互相占用登录限流额度
        Admin = CreateBrowser();
        var login = await Admin.PostAsJsonAsync("/api/auth/login", new { email = AdminEmail, password = AdminPassword });
        login.EnsureSuccessStatusCode();
    }

    /// <summary>已登录的管理员客户端（整个测试集合共用）。</summary>
    public HttpClient Admin { get; private set; } = null!;

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Blog", _postgres.GetConnectionString());
        builder.UseSetting("Jobs:Enabled", "false");
        builder.UseSetting("Moderation:BlockWords:0", "违禁测试词");
        builder.UseSetting("Moderation:ReviewWords:0", "加微信");
        builder.UseSetting("Moderation:WordListPath", "");
        builder.UseSetting("AdminGateway:Key", GatewayKey);
        builder.ConfigureTestServices(services =>
        {
            services.AddHttpClient("gitea").ConfigurePrimaryHttpMessageHandler(() => Gitea).SetHandlerLifetime(Timeout.InfiniteTimeSpan);
            services.AddHttpClient("indexnow").ConfigurePrimaryHttpMessageHandler(() => IndexNow).SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        });
    }

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Add(AdminGateway.HeaderName, GatewayKey);
    }

    /// <summary>公网视角的客户端：不带网关头（经 Cloudflare Tunnel 访问 v1.pvpgood.com）。</summary>
    public HttpClient CreatePublic()
    {
        var client = CreateBrowser();
        client.DefaultRequestHeaders.Remove(AdminGateway.HeaderName);
        return client;
    }

    public HttpClient CreateBrowser() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    public Task<HttpClient> CreateAdminAsync() => Task.FromResult(Admin);

    // ───────────── 内容仓库 ─────────────

    public const string ContentRepository = "blog-content";

    private readonly SemaphoreSlim _repositoryGate = new(1, 1);
    private bool _repositoryConnected;

    /// <summary>进程内的假 Gitea（整个测试集合共用）。</summary>
    public FakeGitea Gitea { get; } = new();

    public FakeIndexNow IndexNow { get; } = new();

    /// <summary>连接内容仓库（只执行一次）：后端会创建仓库、写入模板并配置 Webhook。</summary>
    public async Task EnsureContentRepositoryAsync()
    {
        await _repositoryGate.WaitAsync();
        try
        {
            if (_repositoryConnected) return;
            var response = await Admin.PostAsJsonAsync("/api/admin/content/repository", new
            {
                giteaUrl = FakeGitea.BaseUrl, token = FakeGitea.Token, name = ContentRepository, @private = true,
                webhookBaseUrl = "https://api.example.test",
            });
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(await response.Content.ReadAsStringAsync());
            _repositoryConnected = true;
        }
        finally
        {
            _repositoryGate.Release();
        }
    }

    /// <summary>模拟推送（值为 null 表示删除文件）并立即同步，返回同步记录。</summary>
    public async Task<JsonElement> PushAndSyncAsync(IReadOnlyDictionary<string, string?> changes, IReadOnlyDictionary<string, byte[]>? binaries = null)
    {
        await EnsureContentRepositoryAsync();
        Gitea.Push(ContentRepository, changes, binaries);
        var response = await Admin.PostAsync("/api/admin/content/sync", null);
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException(text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>一篇文章的 Markdown 源文件。</summary>
    public static string PostSource(string slug, string title = "测试文章", Guid? id = null, bool draft = false, string extra = "",
        string body = "# 正文\n\n内容")
        => $"---\nid: {id ?? Guid.NewGuid()}\ntitle: {title}\nslug: {slug}\ndraft: {(draft ? "true" : "false")}\n" +
           $"summary: 用于集成测试的文章摘要，长度足够通过诊断规则的最小要求，确保流程稳定。\ncategory: 测试\ntags: [t1]\n{extra}\n---\n{body}\n";
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<BlogApiFactory>
{
    public const string Name = "api";
}
