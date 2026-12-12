using System.Text.Json;

namespace Blog.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class CrawlerTrackingTests(BlogApiFactory factory)
{
    private const string Googlebot = "Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)";

    [Fact]
    public async Task Crawler_hits_forwarded_by_the_edge_are_reported()
    {
        // 公网视角：边缘函数带着访客原始 UA 请求 SEO 接口
        var edge = factory.CreatePublic();
        await Send(edge, "/api/seo/resolve?path=/crawler-missing-page", Googlebot);
        await Send(edge, "/api/seo/robots.txt", Googlebot);
        await Send(edge, "/api/seo/resolve?path=/post/crawler-rank-first", Googlebot);
        await Send(edge, "/api/seo/resolve?path=/post/crawler-rank-first", Googlebot);
        await Send(edge, "/api/seo/resolve?path=/post/crawler-rank-last", Googlebot);
        await Send(edge, "/api/seo/resolve?path=/", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/129.0 Safari/537.36");

        // 后台批量写入是异步的：轮询报表直到出现记录
        JsonElement google = default;
        for (var i = 0; i < 40; i++)
        {
            using var report = JsonDocument.Parse(await (await factory.Admin.GetAsync("/api/admin/analytics/crawlers?days=7")).Content.ReadAsStringAsync());
            var found = report.RootElement.GetProperty("crawlers").EnumerateArray().FirstOrDefault(c => c.GetProperty("crawler").GetString() == "Googlebot");
            if (found.ValueKind == JsonValueKind.Object && found.GetProperty("hits").GetInt32() >= 5)
            {
                google = found.Clone();
                Assert.Equal(7, report.RootElement.GetProperty("timeline").GetArrayLength());
                Assert.Contains(report.RootElement.GetProperty("topPaths").EnumerateArray(), p => p.GetProperty("path").GetString() == "/robots.txt");
                var postPaths = report.RootElement.GetProperty("topPostPaths").EnumerateArray().ToArray();
                Assert.Equal(new[] { "/post/crawler-rank-first", "/post/crawler-rank-last" }, postPaths.Select(p => p.GetProperty("path").GetString()));
                Assert.Equal(2, postPaths[0].GetProperty("hits").GetInt32());
                Assert.Contains(report.RootElement.GetProperty("recent").EnumerateArray(),
                    h => h.GetProperty("path").GetString() == "/crawler-missing-page" && h.GetProperty("status").GetInt32() == 404);
                break;
            }
            await Task.Delay(250);
        }

        Assert.Equal(JsonValueKind.Object, google.ValueKind);
        Assert.Equal("search", google.GetProperty("category").GetString());
        Assert.True(google.GetProperty("errors").GetInt32() >= 1);
    }

    private static async Task Send(HttpClient client, string path, string userAgent)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("X-Client-User-Agent", userAgent);
        (await client.SendAsync(request)).Dispose();
    }
}
