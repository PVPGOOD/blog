namespace Blog.Modules.Analytics;

/// <summary>来源与设备识别：utm 优先，其次按 referrer 域名匹配搜索引擎/社交平台，最后视为直接访问。</summary>
internal static class TrafficClassifier
{
    private static readonly Dictionary<string, string> Assistants = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chatgpt"] = "ChatGPT", ["chatgpt.com"] = "ChatGPT", ["www.chatgpt.com"] = "ChatGPT",
        ["chat.openai.com"] = "ChatGPT", ["gemini"] = "Gemini", ["gemini.google.com"] = "Gemini",
    };

    private static readonly Dictionary<string, string> SearchEngines = new(StringComparer.OrdinalIgnoreCase)
    {
        ["google.com"] = "Google", ["www.google.com"] = "Google", ["google.com.hk"] = "Google", ["google.co.jp"] = "Google",
        ["google.co.uk"] = "Google", ["google.de"] = "Google",
        ["bing.com"] = "Bing", ["www.bing.com"] = "Bing", ["cn.bing.com"] = "Bing",
        ["baidu.com"] = "Baidu", ["www.baidu.com"] = "Baidu", ["m.baidu.com"] = "Baidu",
        ["duckduckgo.com"] = "DuckDuckGo", ["yandex.com"] = "Yandex", ["yandex.ru"] = "Yandex",
        ["search.yahoo.com"] = "Yahoo", ["yahoo.co.jp"] = "Yahoo", ["search.brave.com"] = "Brave",
        ["sogou.com"] = "Sogou", ["www.sogou.com"] = "Sogou", ["so.com"] = "360", ["www.so.com"] = "360",
        ["ecosia.org"] = "Ecosia", ["kagi.com"] = "Kagi", ["startpage.com"] = "Startpage", ["qwant.com"] = "Qwant",
    };

    private static readonly Dictionary<string, string> Social = new(StringComparer.OrdinalIgnoreCase)
    {
        ["twitter.com"] = "Twitter / X", ["x.com"] = "Twitter / X", ["t.co"] = "Twitter / X",
        ["facebook.com"] = "Facebook", ["m.facebook.com"] = "Facebook", ["lm.facebook.com"] = "Facebook",
        ["linkedin.com"] = "LinkedIn", ["www.linkedin.com"] = "LinkedIn",
        ["weibo.com"] = "微博", ["s.weibo.com"] = "微博", ["zhihu.com"] = "知乎", ["www.zhihu.com"] = "知乎",
        ["reddit.com"] = "Reddit", ["www.reddit.com"] = "Reddit", ["old.reddit.com"] = "Reddit",
        ["news.ycombinator.com"] = "Hacker News", ["v2ex.com"] = "V2EX", ["www.v2ex.com"] = "V2EX",
        ["mp.weixin.qq.com"] = "微信公众号", ["t.me"] = "Telegram", ["telegram.me"] = "Telegram",
        ["mastodon.social"] = "Mastodon", ["bsky.app"] = "Bluesky",
        ["youtube.com"] = "YouTube", ["m.youtube.com"] = "YouTube", ["bilibili.com"] = "B 站", ["www.bilibili.com"] = "B 站",
        ["github.com"] = "GitHub", ["www.github.com"] = "GitHub", ["gist.github.com"] = "GitHub", ["dev.to"] = "DEV",
    };

    private static readonly string[] BotKeywords =
    [
        "bot", "spider", "crawler", "crawl", "scraper", "fetcher",
        "googlebot", "bingbot", "baiduspider", "yandex", "duckduckbot", "applebot", "petalbot", "sogou", "360spider", "naverbot",
        "facebookexternalhit", "facebookcatalog", "twitterbot", "linkedinbot", "slackbot", "discordbot", "telegrambot",
        "whatsapp", "wechat", "embedly", "preview", "pinterestbot",
        "ahrefsbot", "semrushbot", "mj12bot", "dotbot", "rogerbot", "screaming frog", "linkpadbot", "blexbot", "seznambot",
        "lighthouse", "headless", "phantomjs", "selenium", "puppeteer", "pingdom", "uptimerobot", "monitis",
        "newrelic", "applicationinsights", "axios/", "node-fetch", "python-requests", "go-http-client", "okhttp",
        "java/", "curl/", "wget/", "httpclient", "libwww",
    ];

    public sealed record Source(string Type, string? Name);

    public static Source ClassifySource(string? referrer, string? currentHost, string? utmSource, string? utmMedium)
    {
        if (!string.IsNullOrWhiteSpace(utmSource))
        {
            var source = utmSource.Trim();
            if (Assistants.TryGetValue(source, out var assistant)) return new Source("ai", assistant);
            if (source.Equals("google", StringComparison.OrdinalIgnoreCase) || SearchEngines.TryGetValue(source, out var taggedEngine) && taggedEngine == "Google")
                return new Source("search", "Google");
            var type = (utmMedium ?? string.Empty).ToLowerInvariant() switch
            {
                "cpc" or "ppc" or "search" or "organic" => "search",
                "social" or "sns" => "social",
                "email" or "newsletter" => "email",
                _ => "link",
            };
            return new Source(type, source.Length > 80 ? source[..80] : source);
        }

        if (!string.IsNullOrWhiteSpace(referrer) && Uri.TryCreate(referrer, UriKind.Absolute, out var uri))
        {
            var host = uri.Host.ToLowerInvariant();
            if (!string.IsNullOrEmpty(currentHost)
                && (string.Equals(host, currentHost, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + currentHost, StringComparison.OrdinalIgnoreCase)))
                return new Source("internal", host);
            if (Assistants.TryGetValue(host, out var assistant)) return new Source("ai", assistant);
            if (SearchEngines.TryGetValue(host, out var engine)) return new Source("search", engine);
            if (Social.TryGetValue(host, out var social)) return new Source("social", social);
            return new Source("link", host.Length > 80 ? host[..80] : host);
        }

        return new Source("direct", null);
    }

    public static (string Device, bool IsBot) ClassifyUserAgent(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return ("other", true);
        var ua = userAgent.ToLowerInvariant();
        if (CrawlerCatalog.Classify(userAgent)?.Category is "ai" or "search" or "seo" or "tool"
            || BotKeywords.Any(ua.Contains) || ua.Length < 16) return ("bot", true);

        var browser = ua.Contains("mozilla") || ua.Contains("safari") || ua.Contains("chrome") || ua.Contains("firefox")
                      || ua.Contains("edg/") || ua.Contains("opera") || ua.Contains("opr/");
        if (!browser) return ("bot", true);
        if (ua.Contains("ipad") || ua.Contains("tablet")) return ("tablet", false);
        if (ua.Contains("mobi") || ua.Contains("iphone") || ua.Contains("android")) return ("mobile", false);
        return ("desktop", false);
    }
}
