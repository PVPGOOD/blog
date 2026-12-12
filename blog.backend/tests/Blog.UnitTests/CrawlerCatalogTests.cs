using Blog.Api.Endpoints;
using Blog.Modules.Analytics;

namespace Blog.UnitTests;

public sealed class CrawlerCatalogTests
{
    [Theory]
    [InlineData("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)", "Googlebot", "search")]
    [InlineData("Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; Googlebot/2.1; +http://www.google.com/bot.html) Chrome/120.0 Safari/537.36", "Googlebot", "search")]
    [InlineData("Mozilla/5.0 (compatible; bingbot/2.0; +http://www.bing.com/bingbot.htm)", "Bingbot", "search")]
    [InlineData("Mozilla/5.0 (compatible; Baiduspider/2.0; +http://www.baidu.com/search/spider.html)", "Baiduspider", "search")]
    [InlineData("Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; GPTBot/1.2; +https://openai.com/gptbot)", "GPTBot", "ai")]
    [InlineData("Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; ClaudeBot/1.0; +claudebot@anthropic.com)", "ClaudeBot", "ai")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.4 Safari/605.1.15 (Applebot/0.1)", "Applebot", "search")]
    [InlineData("facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)", "Facebook", "social")]
    [InlineData("TelegramBot (like TwitterBot)", "TelegramBot", "social")]
    [InlineData("Mozilla/5.0 (compatible; AhrefsBot/7.0; +http://ahrefs.com/robot/)", "AhrefsBot", "seo")]
    [InlineData("SomeNewCrawler/1.0 (+https://example.com/crawler)", "其它爬虫", "other")]
    [InlineData("curl/8.12.1", "curl", "tool")]
    [InlineData("Wget/1.25.0", "wget", "tool")]
    public void Known_automated_clients_are_classified(string userAgent, string name, string category)
    {
        var crawler = CrawlerCatalog.Classify(userAgent);
        Assert.NotNull(crawler);
        Assert.Equal(name, crawler!.Name);
        Assert.Equal(category, crawler.Category);
    }

    [Theory]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0 Safari/537.36")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 17_5 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.5 Mobile/15E148 Safari/604.1")]
    [InlineData("")]
    [InlineData(null)]
    public void Browsers_are_not_crawlers(string? userAgent) => Assert.Null(CrawlerCatalog.Classify(userAgent));

    [Theory]
    [InlineData("/api/seo/robots.txt", "/robots.txt")]
    [InlineData("/api/seo/sitemap.xml", "/sitemap.xml")]
    [InlineData("/api/seo/sitemaps/posts.xml", "/sitemaps/posts.xml")]
    [InlineData("/api/feeds/rss.xml", "/rss.xml")]
    public void Api_paths_map_back_to_site_paths(string apiPath, string sitePath)
        => Assert.Equal(sitePath, CrawlerTrackingFilter.PublicPath(apiPath));
}
