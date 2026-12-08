using System.Runtime.CompilerServices;
using Blog.Api.Pipeline;
using Blog.BuildingBlocks.Modules;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Api.Tests;

[Collection(ApiCollection.Name)]
public class ApiSurfaceTests(BlogApiFactory factory)
{
    /// <summary>
    /// 接口清单快照：任何接口的鉴权、限流、审查、审计变化都会让测试失败。
    /// 确认变更无误后，把 api-surface.received.txt 覆盖到 api-surface.verified.txt 并提交。
    /// </summary>
    [Fact]
    public void Api_surface_matches_verified_snapshot()
    {
        _ = factory.CreateClient();
        var endpoints = EndpointInventory.Describe([factory.Services.GetRequiredService<EndpointDataSource>()]);
        var actual = ApiSurface.Render(endpoints);

        var directory = SourceDirectory();
        var verifiedPath = Path.Combine(directory, "api-surface.verified.txt");
        var receivedPath = Path.Combine(directory, "api-surface.received.txt");

        var verified = File.Exists(verifiedPath) ? File.ReadAllText(verifiedPath).ReplaceLineEndings() : string.Empty;
        if (verified == actual.ReplaceLineEndings())
        {
            File.Delete(receivedPath);
            return;
        }

        File.WriteAllText(receivedPath, actual);
        Assert.Fail($"接口清单与快照不一致。请检查差异后用 {receivedPath} 覆盖 {verifiedPath}。");
    }

    [Fact]
    public void Startup_checks_pass_for_all_endpoints()
    {
        _ = factory.CreateClient();
        var endpoints = EndpointInventory.Describe([factory.Services.GetRequiredService<EndpointDataSource>()]);
        var errors = StartupChecks.Validate(endpoints, factory.Services.GetRequiredService<IPermissionCatalog>(), factory.Services.GetRequiredService<IServiceProviderIsService>());
        Assert.Empty(errors);
        Assert.All(endpoints, e => Assert.NotNull(e.Policy));
    }

    /// <summary>
    /// 所有无路由参数的 GET 接口（含 OpenAPI 文档）都不能返回 500。
    /// 接口 JSON 只使用源生成元数据，漏登记的响应类型会在这里暴露（NativeAOT 下同样会失败）。
    /// </summary>
    [Fact]
    public async Task Parameterless_get_endpoints_serialize_without_errors()
    {
        var admin = factory.Admin;
        var endpoints = EndpointInventory.Describe([factory.Services.GetRequiredService<EndpointDataSource>()])
            .Where(e => e.Method == "GET" && !e.Path.Contains('{'))
            .Select(e => e.Path)
            .Append("/openapi/v1.json")
            .Distinct()
            .ToList();

        var failures = new List<string>();
        foreach (var path in endpoints)
        {
            var response = await admin.GetAsync(path);
            if ((int)response.StatusCode >= 500)
                failures.Add($"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        }
        Assert.Empty(failures);
    }

    [Fact]
    public async Task Root_and_version_expose_build_info_anonymously()
    {
        var anonymous = factory.CreateClient();
        foreach (var path in new[] { "/", "/api/version" })
        {
            var response = await anonymous.GetAsync(path);
            response.EnsureSuccessStatusCode();
            using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("blog-api", json.RootElement.GetProperty("name").GetString());
            Assert.False(string.IsNullOrEmpty(json.RootElement.GetProperty("version").GetString()));
            Assert.StartsWith("jit", json.RootElement.GetProperty("runtime").GetString());
            Assert.True(response.Headers.Contains("X-Api-Version"));
        }
    }

    private static string SourceDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
