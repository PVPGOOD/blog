using Blog.Modules.Site.Seo;

namespace Blog.UnitTests;

public sealed class SeoUrlTests
{
    [Theory]
    [InlineData("https://github.com/PVPGOOD", true)]
    [InlineData("https://x.com/pvpgood/", true)]
    [InlineData("https://github.com/", false)]
    [InlineData("https://linkedin.com", false)]
    [InlineData("mailto:hi@example.com", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("", false)]
    public void Only_real_profile_pages_are_used_for_sameAs(string url, bool expected)
        => Assert.Equal(expected, SeoDocumentBuilder.IsProfileUrl(url));

    [Theory]
    [InlineData("/avatar.jpg", "https://blog.pvpgood.com/avatar.jpg")]
    [InlineData("https://img.example.com/a.png", "https://img.example.com/a.png")]
    [InlineData("//evil.example/a.png", null)]
    [InlineData("data:image/png;base64,AAAA", null)]
    [InlineData(null, null)]
    public void Og_image_urls_are_absolute(string? url, string? expected)
        => Assert.Equal(expected, SeoDocumentBuilder.AbsoluteUrl("https://blog.pvpgood.com", url));
}

public sealed class IndexNowTests
{
    [Theory]
    [InlineData(200, "已提交")]
    [InlineData(202, "已接收")]
    [InlineData(403, "密钥无效")]
    [InlineData(422, "网址不属于该站点")]
    [InlineData(429, "推送过于频繁")]
    [InlineData(500, "HTTP 500")]
    public void Status_codes_are_explained(int status, string expected)
        => Assert.StartsWith(expected, IndexNowClient.DescribeStatus(status));

    [Fact]
    public void Only_the_most_recent_attempts_are_kept_newest_first()
    {
        var queue = new IndexNowQueue(null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<IndexNowQueue>.Instance, TimeProvider.System);
        for (var i = 0; i < IndexNowQueue.MaxRecent + 5; i++)
            queue.Record(new Blog.Modules.Site.Contracts.IndexNowAttempt(DateTimeOffset.UnixEpoch.AddMinutes(i), "manual", i, [], 200, true, "已提交"));

        Assert.Equal(IndexNowQueue.MaxRecent, queue.Recent.Count);
        Assert.Equal(IndexNowQueue.MaxRecent + 4, queue.Recent[0].UrlCount);
    }
}
