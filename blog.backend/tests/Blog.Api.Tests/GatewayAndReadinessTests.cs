using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Blog.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class GatewayAndReadinessTests(BlogApiFactory factory)
{
    public static TheoryData<string, string> AdminRequests => new()
    {
        { "GET", "/api/admin/posts" },
        { "GET", "/api/admin/site/settings" },
        { "GET", "/api/auth/me" },
        { "GET", "/api/auth/providers" },
        { "POST", "/api/auth/login" },
        { "POST", "/api/setup/admin" },
        { "POST", "/api/admin/content/sync" },
        { "GET", "/api/admin/content/repository" },
        { "GET", "/openapi/v1.json" },
    };

    [Theory]
    [MemberData(nameof(AdminRequests))]
    public async Task Public_requests_to_admin_surface_look_exactly_like_missing_routes(string method, string path)
    {
        var client = factory.CreatePublic();
        var admin = await Send(client, method, path);
        var missing = await Send(client, method, "/api/definitely-not-a-route");

        Assert.Equal(HttpStatusCode.NotFound, admin.StatusCode);
        Assert.Equal(missing.StatusCode, admin.StatusCode);
        Assert.Equal(await Shape(missing), await Shape(admin));
        Assert.Equal(HeaderNames(missing), HeaderNames(admin));
    }

    [Theory]
    [InlineData("/api/analytics/page-views")]
    [InlineData("/api/comments/")]
    [InlineData("/api/links/applications")]
    public async Task Cors_preflight_for_public_writes_succeeds_from_the_site(string path)
    {
        var response = await Preflight(factory.CreatePublic(), path, "https://blog.pvpgood.com");
        Assert.True(response.IsSuccessStatusCode, $"preflight {path} → {(int)response.StatusCode}");
        Assert.Equal("https://blog.pvpgood.com", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task Cors_preflight_does_not_reveal_admin_routes()
    {
        var client = factory.CreatePublic();
        foreach (var origin in new[] { "https://blog.pvpgood.com", "https://evil.example" })
        {
            var admin = await Preflight(client, "/api/admin/posts", origin);
            var missing = await Preflight(client, "/api/definitely-not-a-route", origin);
            Assert.Equal(missing.StatusCode, admin.StatusCode);
            Assert.Equal(HeaderNames(missing), HeaderNames(admin));
            Assert.Equal(await missing.Content.ReadAsStringAsync(), await admin.Content.ReadAsStringAsync());
        }
    }

    private static Task<HttpResponseMessage> Preflight(HttpClient client, string path, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, path);
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type");
        return client.SendAsync(request);
    }

    [Fact]
    public async Task Wrong_or_duplicated_gateway_key_is_rejected()
    {
        var wrong = factory.CreatePublic();
        wrong.DefaultRequestHeaders.Add(AdminGateway.HeaderName, BlogApiFactory.GatewayKey + "x");
        Assert.Equal(HttpStatusCode.NotFound, (await wrong.GetAsync("/api/auth/providers")).StatusCode);

        var twice = factory.CreatePublic();
        twice.DefaultRequestHeaders.Add(AdminGateway.HeaderName, [BlogApiFactory.GatewayKey, BlogApiFactory.GatewayKey]);
        Assert.Equal(HttpStatusCode.NotFound, (await twice.GetAsync("/api/auth/providers")).StatusCode);
    }

    [Fact]
    public async Task Public_surface_still_works_without_gateway()
    {
        var client = factory.CreatePublic();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/posts")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/site/info")).StatusCode);
    }

    [Fact]
    public async Task Ready_reports_public_summary_and_gateway_details()
    {
        using var pub = JsonDocument.Parse(await (await factory.CreatePublic().GetAsync("/api/ready")).Content.ReadAsStringAsync());
        Assert.True(pub.RootElement.GetProperty("ready").GetBoolean());
        Assert.Equal("public", pub.RootElement.GetProperty("scope").GetString());
        Assert.Equal(JsonValueKind.Null, pub.RootElement.GetProperty("setupAvailable").ValueKind);
        Assert.All(pub.RootElement.GetProperty("checks").EnumerateArray(), c => Assert.Equal(JsonValueKind.Null, c.GetProperty("detail").ValueKind));

        using var gw = JsonDocument.Parse(await (await factory.CreateBrowser().GetAsync("/api/ready")).Content.ReadAsStringAsync());
        Assert.Equal("admin", gw.RootElement.GetProperty("scope").GetString());
        Assert.False(gw.RootElement.GetProperty("setupAvailable").GetBoolean());
    }

    [Fact]
    public async Task Setup_is_closed_once_an_admin_exists()
    {
        var response = await factory.CreateBrowser().PostAsJsonAsync("/api/setup/admin", new { email = "second@example.com", password = "Another-Passw0rd!" });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("setup.completed", body.RootElement.GetProperty("code").GetString());
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, string method, string path)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method is "POST" or "PUT") request.Content = JsonContent.Create(new { email = "x@example.com", password = "x" });
        if (method == "OPTIONS")
        {
            request.Headers.Add("Origin", "https://evil.example");
            request.Headers.Add("Access-Control-Request-Method", "GET");
        }
        return client.SendAsync(request);
    }

    /// <summary>响应体去掉每次都不同的 instance / traceId 后比较。</summary>
    private static async Task<string> Shape(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var fields = doc.RootElement.EnumerateObject()
            .Where(p => p.Name is not ("instance" or "traceId"))
            .Select(p => $"{p.Name}={p.Value}");
        return string.Join("|", fields);
    }

    private static string HeaderNames(HttpResponseMessage response)
        => string.Join(",", response.Headers.Concat(response.Content.Headers).Select(h => h.Key.ToLowerInvariant()).Order());
}
