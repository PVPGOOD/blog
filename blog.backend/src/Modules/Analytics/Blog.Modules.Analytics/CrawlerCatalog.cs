namespace Blog.Modules.Analytics;

/// <summary>
/// 已知爬虫识别（按 User-Agent 子串，先具体后笼统）。分类：
///   search  搜索引擎    ai  AI 训练 / 检索    social  社交与聊天软件的链接预览
///   seo     SEO 工具    other  其它自称 bot / spider / crawler 的程序
/// </summary>
internal static class CrawlerCatalog
{
    public sealed record Crawler(string Name, string Category);

    private static readonly (string Needle, Crawler Crawler)[] Known =
    [
        // AI（放在搜索引擎前面：部分 AI 爬虫 UA 里也含 Google / Apple 等字样）
        ("gptbot", new("GPTBot", "ai")),
        ("chatgpt-user", new("ChatGPT-User", "ai")),
        ("oai-searchbot", new("OAI-SearchBot", "ai")),
        ("claudebot", new("ClaudeBot", "ai")),
        ("claude-user", new("Claude-User", "ai")),
        ("claude-searchbot", new("Claude-SearchBot", "ai")),
        ("anthropic-ai", new("Anthropic", "ai")),
        ("perplexitybot", new("PerplexityBot", "ai")),
        ("perplexity-user", new("Perplexity-User", "ai")),
        ("ccbot", new("CCBot", "ai")),
        ("bytespider", new("Bytespider", "ai")),
        ("amazonbot", new("Amazonbot", "ai")),
        ("meta-externalagent", new("Meta-ExternalAgent", "ai")),
        ("applebot-extended", new("Applebot-Extended", "ai")),
        ("cohere-ai", new("Cohere", "ai")),
        ("diffbot", new("Diffbot", "ai")),
        ("youbot", new("YouBot", "ai")),
        ("mistralai-user", new("MistralAI-User", "ai")),

        // 搜索引擎
        ("googlebot", new("Googlebot", "search")),
        ("google-inspectiontool", new("Google Inspection Tool", "search")),
        ("googleother", new("GoogleOther", "search")),
        ("storebot-google", new("Googlebot", "search")),
        ("adsbot-google", new("AdsBot-Google", "search")),
        ("mediapartners-google", new("Google AdSense", "search")),
        ("google-site-verification", new("Google Site Verification", "search")),
        ("bingbot", new("Bingbot", "search")),
        ("bingpreview", new("Bingbot", "search")),
        ("msnbot", new("Bingbot", "search")),
        ("adidxbot", new("Bingbot", "search")),
        ("baiduspider", new("Baiduspider", "search")),
        ("yandex", new("YandexBot", "search")),
        ("duckduckbot", new("DuckDuckBot", "search")),
        ("duckassistbot", new("DuckDuckBot", "search")),
        ("applebot", new("Applebot", "search")),
        ("sogou", new("Sogou", "search")),
        ("360spider", new("360Spider", "search")),
        ("haosouspider", new("360Spider", "search")),
        ("petalbot", new("PetalBot", "search")),
        ("yeti", new("Naver Yeti", "search")),
        ("seznambot", new("SeznamBot", "search")),
        ("qwantify", new("Qwant", "search")),
        ("coccocbot", new("Coc Coc", "search")),
        ("mojeekbot", new("MojeekBot", "search")),
        ("yisouspider", new("YisouSpider", "search")),

        // 社交 / 聊天软件链接预览
        ("facebookexternalhit", new("Facebook", "social")),
        ("facebookcatalog", new("Facebook", "social")),
        // TelegramBot 的 UA 含 "like TwitterBot"，必须排在 Twitterbot 前面
        ("telegrambot", new("TelegramBot", "social")),
        ("twitterbot", new("Twitterbot", "social")),
        ("linkedinbot", new("LinkedInBot", "social")),
        ("slackbot", new("Slackbot", "social")),
        ("discordbot", new("Discordbot", "social")),
        ("whatsapp", new("WhatsApp", "social")),
        ("pinterest", new("Pinterest", "social")),
        ("redditbot", new("Redditbot", "social")),
        ("mastodon", new("Mastodon", "social")),
        ("bluesky", new("Bluesky", "social")),
        ("micromessenger", new("微信", "social")),
        ("embedly", new("Embedly", "social")),
        ("skypeuripreview", new("Skype", "social")),

        // SEO 工具
        ("ahrefsbot", new("AhrefsBot", "seo")),
        ("ahrefssiteaudit", new("AhrefsBot", "seo")),
        ("semrushbot", new("SemrushBot", "seo")),
        ("mj12bot", new("MJ12bot", "seo")),
        ("dotbot", new("DotBot", "seo")),
        ("rogerbot", new("Moz", "seo")),
        ("screaming frog", new("Screaming Frog", "seo")),
        ("dataforseobot", new("DataForSeoBot", "seo")),
        ("serpstatbot", new("SerpstatBot", "seo")),
        ("blexbot", new("BLEXBot", "seo")),
        ("barkrowler", new("Barkrowler", "seo")),

        ("curl/", new("curl", "tool")),
        ("wget/", new("wget", "tool")),
    ];

    private static readonly string[] GenericNeedles = ["bot", "spider", "crawler", "crawl", "slurp", "archiver", "fetcher"];

    /// <summary>识别不出时返回 null。</summary>
    public static Crawler? Classify(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return null;
        var ua = userAgent.ToLowerInvariant();
        foreach (var (needle, crawler) in Known)
            if (ua.Contains(needle, StringComparison.Ordinal)) return crawler;
        return GenericNeedles.Any(n => ua.Contains(n, StringComparison.Ordinal)) ? new Crawler("其它爬虫", "other") : null;
    }
}
