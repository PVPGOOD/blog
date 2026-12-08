using System.Reflection;
using Blog.Api.Constraints;
using Blog.Api.Pipeline;
using Blog.BuildingBlocks.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Api.Tests;

/// <summary>启动检查的反例：确认漏声明的接口会被拦下。</summary>
public class StartupChecksTests
{
    private sealed record LooseBody(string Text) : IRequestBody;
    private sealed class NotABody { public string? Text { get; set; } }

    private static IReadOnlyList<string> Check(Delegate handler, string method, params object[] metadata)
    {
        var endpoint = new RouteEndpoint(
            _ => Task.CompletedTask,
            RoutePatternFactory.Parse("/api/test"),
            0,
            new EndpointMetadataCollection([new HttpMethodMetadata([method]), handler.Method, .. metadata]),
            "test");
        var description = new EndpointDescription(endpoint, method, "/api/test", EffectivePolicy.From(endpoint.Metadata), handler.Method);
        var catalog = new PermissionCatalog([new FakeModule()]);
        return StartupChecks.Validate([description], catalog, new NoServices());
    }

    [Fact]
    public void Missing_profile_fails() => Assert.Contains(Check(() => 1, "GET"), e => e.Contains("没有声明端点档案"));

    [Fact]
    public void Undeclared_string_field_fails()
        => Assert.Contains(Check((LooseBody body) => 1, "POST", new ProfileMetadata(EndpointProfiles.AdminWrite)), e => e.Contains("LooseBody.Text"));

    [Fact]
    public void Body_without_marker_interface_fails()
        => Assert.Contains(Check((NotABody body) => 1, "POST", new ProfileMetadata(EndpointProfiles.AdminWrite)), e => e.Contains("必须实现 IRequestBody"));

    [Fact]
    public void Public_write_without_moderation_reason_fails()
        => Assert.Contains(Check(() => 1, "POST", new ProfileMetadata(EndpointProfiles.PublicWrite), new ModerationOverrideMetadata(ModerationMode.Off, null)),
            e => e.Contains("关闭内容审查必须写明原因"));

    [Fact]
    public void Machine_endpoint_without_scope_fails()
        => Assert.Contains(Check(() => 1, "PUT", new ProfileMetadata(EndpointProfiles.Machine)), e => e.Contains("Token 作用域"));

    [Fact]
    public void Unknown_permission_fails()
        => Assert.Contains(Check(() => 1, "GET", new ProfileMetadata(EndpointProfiles.AdminRead), new PermissionMetadata("nope.nope")), e => e.Contains("nope.nope"));

    [Fact]
    public void Disabling_rate_limit_requires_reason()
        => Assert.Contains(Check(() => 1, "GET", new ProfileMetadata(EndpointProfiles.PublicRead), new RateLimitOverrideMetadata(null, null)), e => e.Contains("关闭限流必须写明原因"));

    [Fact]
    public void Well_formed_endpoint_passes()
        => Assert.Empty(Check(() => 1, "GET", new ProfileMetadata(EndpointProfiles.AdminRead), new PermissionMetadata("fake.read")));

    private sealed class FakeModule : IModule
    {
        public string Name => "fake";
        public IReadOnlyList<PermissionDefinition> Permissions { get; } = [new("fake.read", "fake")];
        public void Register(IServiceCollection services, Microsoft.Extensions.Configuration.IConfiguration configuration) { }
    }

    private sealed class NoServices : IServiceProviderIsService
    {
        public bool IsService(Type serviceType) => false;
    }
}
