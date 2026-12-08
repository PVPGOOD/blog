using System.Text.Json.Nodes;
using Blog.Modules.Site.Contracts;

namespace Blog.Modules.Site.Seo;

/// <summary>把页面主体 + 收录决定 + 站点设置 + 页面文案组合成完整的 head 描述（title、meta、OG、Twitter、JSON-LD）。</summary>
internal static class SeoDocumentBuilder
{
    public static SeoDocument Build(SeoSubject subject, IndexDecision decision, SiteSettingsView site, SiteProfileView profile)
    {
        var siteUrl = site.SiteUrl.TrimEnd('/');
        var kind = decision.StatusCode switch
        {
            301 => SeoResolutionKind.Redirect,
            404 => SeoResolutionKind.NotFound,
            410 => SeoResolutionKind.Gone,
            _ => SeoResolutionKind.Document,
        };

        var (pageTitle, description) = Describe(subject, site, profile);
        var title = subject is HomeSubject || pageTitle is null
            ? site.SiteTitle
            : site.TitleTemplate.Replace("{title}", pageTitle).Replace("{site}", site.SiteTitle);

        var index = decision.Index && site.SeoEnabled;
        var robots = index ? "index, follow, max-image-preview:large" : "noindex, follow";
        string? canonical = kind == SeoResolutionKind.Document
            ? subject is PostSubject { CanonicalOverride: { } overrideUrl } ? overrideUrl : siteUrl + (subject.Path == "/" ? "/" : subject.Path)
            : null;

        var meta = new List<SeoMetaTag>
        {
            new("description", null, description),
            new("robots", null, robots),
        };
        var links = new List<SeoLinkTag>();
        var jsonLd = new List<JsonObject>();

        if (kind == SeoResolutionKind.Document)
        {
            if (canonical is not null) links.Add(new SeoLinkTag("canonical", canonical));
            if (site.RssEnabled) links.Add(new SeoLinkTag("alternate", siteUrl + "/rss.xml", "application/rss+xml", site.SiteTitle));

            // 专门的分享图（文章 OG 图 / 封面 / 站点默认图）用大图卡片；都没有时退回站点头像（小图卡片），保证每个页面都有 og:image
            var largeImage = subject is PostSubject post ? post.OgImage ?? post.CoverImageUrl ?? site.DefaultOgImage : site.DefaultOgImage;
            var image = AbsoluteUrl(siteUrl, largeImage) ?? AbsoluteUrl(siteUrl, profile.AvatarUrl);
            var ogType = subject is PostSubject ? "article" : "website";
            meta.Add(new(null, "og:type", ogType));
            meta.Add(new(null, "og:title", pageTitle ?? site.SiteTitle));
            meta.Add(new(null, "og:description", description));
            meta.Add(new(null, "og:site_name", site.SiteTitle));
            meta.Add(new(null, "og:locale", site.Locale.Replace('-', '_')));
            if (canonical is not null) meta.Add(new(null, "og:url", canonical));
            if (image is not null) meta.Add(new(null, "og:image", image));
            meta.Add(new("twitter:card", null, largeImage is null ? "summary" : "summary_large_image"));
            meta.Add(new("twitter:title", null, pageTitle ?? site.SiteTitle));
            meta.Add(new("twitter:description", null, description));
            if (image is not null) meta.Add(new("twitter:image", null, image));
            if (site.TwitterHandle is not null) meta.Add(new("twitter:creator", null, "@" + site.TwitterHandle));

            if (subject is HomeSubject)
            {
                if (site.GoogleSiteVerification is not null) meta.Add(new("google-site-verification", null, site.GoogleSiteVerification));
                if (site.BingSiteVerification is not null) meta.Add(new("msvalidate.01", null, site.BingSiteVerification));
            }

            if (subject is PostSubject p)
            {
                meta.Add(new(null, "article:published_time", p.PublishedAt.ToString("O")));
                meta.Add(new(null, "article:modified_time", p.UpdatedAt.ToString("O")));
                if (p.Category is not null) meta.Add(new(null, "article:section", p.Category));
                foreach (var tag in p.Tags) meta.Add(new(null, "article:tag", tag));
            }

            if (index) jsonLd.AddRange(JsonLd(subject, site, profile, siteUrl, canonical, description));
        }

        return new SeoDocument(kind, decision.StatusCode, subject.Path,
            decision.Location, title, description, canonical, robots, meta, links, jsonLd, decision.LastModified);
    }

    /// <summary>列表页与静态页的标题 / 描述来自站点资料的页面文案（与前台页面标题同源）。</summary>
    private static (string? Title, string Description) Describe(SeoSubject subject, SiteSettingsView site, SiteProfileView profile)
    {
        string T(string key) => profile.Page(key).Title;
        string D(string key)
        {
            var page = profile.Page(key);
            var text = (page.SeoDescription ?? page.Intro).Replace("{site}", site.SiteTitle);
            // {count} 只有前台知道，SEO 描述里带占位符时退回通用描述
            return Truncate(string.IsNullOrWhiteSpace(text) || text.Contains("{count}") ? $"{site.SiteTitle}的{page.Title}" : text);
        }

        return subject switch
        {
            HomeSubject => (null, site.SiteDescription),
            PostSubject p => (p.SeoTitle ?? p.Title, Truncate(p.SeoDescription ?? p.Description)),
            PostListSubject => (T(SitePageKeys.Posts), D(SitePageKeys.Posts)),
            CategoryIndexSubject => (T(SitePageKeys.Categories), D(SitePageKeys.Categories)),
            CategorySubject c => ($"{T(SitePageKeys.Categories)}：{c.Name}", $"「{c.Name}」下的 {c.PostCount} 篇文章"),
            TagIndexSubject => (T(SitePageKeys.Tags), D(SitePageKeys.Tags)),
            TagSubject t => ($"{T(SitePageKeys.Tags)}：{t.Name}", $"标签「{t.Name}」下的 {t.PostCount} 篇文章"),
            ArchiveSubject => (T(SitePageKeys.Archives), D(SitePageKeys.Archives)),
            StaticPageSubject s when SitePageKeys.All.Contains(s.Key) => (T(s.Key), D(s.Key)),
            StaticPageSubject s => (s.Title, Truncate(s.Description ?? site.SiteDescription)),
            NotFoundSubject or GoneSubject => (T(SitePageKeys.NotFound), D(SitePageKeys.NotFound)),
            _ => (null, site.SiteDescription),
        };
    }

    private static IEnumerable<JsonObject> JsonLd(SeoSubject subject, SiteSettingsView site, SiteProfileView profile, string siteUrl, string? canonical, string description)
    {
        var author = new JsonObject { ["@type"] = "Person", ["name"] = site.AuthorName, ["url"] = site.AuthorUrl ?? siteUrl + "/" };
        if (AbsoluteUrl(siteUrl, profile.AvatarUrl) is { } avatar) author["image"] = avatar;

        // sameAs：作者在其它平台的主页（GitHub、X…），帮助搜索引擎把站点与同名账号关联；跳过 mailto 与只有域名的占位链接
        var sameAs = new JsonArray();
        foreach (var url in profile.SocialLinks.Select(l => l.Url).Where(IsProfileUrl).Distinct(StringComparer.OrdinalIgnoreCase))
            sameAs.Add((JsonNode)JsonValue.Create(url));
        if (sameAs.Count > 0) author["sameAs"] = sameAs;

        switch (subject)
        {
            case HomeSubject:
                yield return new JsonObject
                {
                    ["@context"] = "https://schema.org",
                    ["@type"] = "WebSite",
                    ["name"] = site.SiteTitle,
                    ["alternateName"] = AlternateNames(site),
                    ["url"] = siteUrl + "/",
                    ["description"] = site.SiteDescription,
                    ["inLanguage"] = site.Locale,
                    ["author"] = author,
                };
                break;

            case PostSubject p:
                var posting = new JsonObject
                {
                    ["@context"] = "https://schema.org",
                    ["@type"] = "BlogPosting",
                    ["headline"] = p.Title,
                    ["description"] = description,
                    ["datePublished"] = p.PublishedAt.ToString("O"),
                    ["dateModified"] = p.UpdatedAt.ToString("O"),
                    ["mainEntityOfPage"] = canonical,
                    ["author"] = author,
                    ["inLanguage"] = site.Locale,
                    ["keywords"] = string.Join(", ", p.Tags),
                };
                if ((p.OgImage ?? p.CoverImageUrl) is { } img) posting["image"] = img;
                yield return posting;

                // 显式按 JsonNode 添加：泛型 Add<T> 需要运行时生成序列化代码
                var crumbs = new JsonArray();
                crumbs.Add((JsonNode)Crumb(1, site.SiteTitle, siteUrl + "/"));
                if (p.Category is not null) crumbs.Add((JsonNode)Crumb(2, p.Category, $"{siteUrl}/categories/{Uri.EscapeDataString(p.Category)}"));
                crumbs.Add((JsonNode)Crumb(crumbs.Count + 1, p.Title, canonical!));
                yield return new JsonObject
                {
                    ["@context"] = "https://schema.org",
                    ["@type"] = "BreadcrumbList",
                    ["itemListElement"] = crumbs,
                };
                break;

            case CategorySubject or TagSubject or PostListSubject or ArchiveSubject:
                yield return new JsonObject
                {
                    ["@context"] = "https://schema.org",
                    ["@type"] = "CollectionPage",
                    ["name"] = site.SiteTitle,
                    ["url"] = canonical,
                    ["description"] = description,
                };
                break;
        }
    }

    /// <summary>站点的其他叫法：作者名及其全大写形式，用于品牌词搜索。</summary>
    private static JsonArray AlternateNames(SiteSettingsView site)
    {
        var names = new JsonArray();
        foreach (var name in new[] { site.AuthorName, site.AuthorName.ToUpperInvariant() }
                     .Where(n => !string.IsNullOrWhiteSpace(n) && !string.Equals(n, site.SiteTitle, StringComparison.Ordinal))
                     .Distinct(StringComparer.Ordinal))
            names.Add((JsonNode)JsonValue.Create(name));
        return names;
    }

    /// <summary>站内相对路径转绝对地址；http(s) 原样返回；其它（空、data: 等）返回 null</summary>
    internal static string? AbsoluteUrl(string siteUrl, string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return url;
        return url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) ? siteUrl + url : null;
    }

    /// <summary>可作为 sameAs 的个人主页：http(s) 且路径不为空（排除 https://github.com/ 这类占位链接）</summary>
    internal static bool IsProfileUrl(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri)
           && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
           && uri.AbsolutePath.Trim('/').Length > 0;

    private static JsonObject Crumb(int position, string name, string item)
        => new() { ["@type"] = "ListItem", ["position"] = position, ["name"] = name, ["item"] = item };

    private static string Truncate(string value) => value.Length <= 160 ? value : value[..159] + "…";
}
