using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Site.Contracts;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;

namespace Blog.Modules.Site.Seo;

/// <summary>SEO 结果缓存。内容变化事件调用 <see cref="Invalidate"/> 使全部缓存失效。</summary>
internal sealed class SeoCache(IMemoryCache cache)
{
    private CancellationTokenSource _generation = new();
    private readonly Lock _lock = new();

    public async Task<T> GetOrCreateAsync<T>(string key, Func<Task<T>> factory)
    {
        if (cache.TryGetValue(key, out T? value) && value is not null) return value;
        value = await factory();

        CancellationToken token;
        lock (_lock) token = _generation.Token;
        cache.Set(key, value, new MemoryCacheEntryOptions()
            .SetAbsoluteExpiration(TimeSpan.FromMinutes(10))
            .AddExpirationToken(new CancellationChangeToken(token)));
        return value;
    }

    public void Invalidate()
    {
        CancellationTokenSource old;
        lock (_lock)
        {
            old = _generation;
            _generation = new CancellationTokenSource();
        }
        old.Cancel();
        old.Dispose();
    }
}

internal sealed partial class SeoService(
    IEnumerable<ISeoSource> sources,
    ISiteSettingsReader settings,
    ISiteProfileService profile,
    IPostQueries posts,
    IEnumerable<ISeoRule> rules,
    IndexNowQueue indexNow,
    IndexNowClient indexNowClient,
    SeoCache cache,
    TimeProvider clock) : ISeoService
{
    public const int SitemapPartLimit = 50_000;
    public static readonly string[] SitemapParts = ["pages", "posts", "taxonomies"];

    public async Task<SeoDocument> ResolveAsync(SeoRequest request, CancellationToken ct)
    {
        var path = NormalizePath(request.Path);
        var queryKey = request.Query.ContainsKey("q") ? "?q" : string.Empty;
        return await cache.GetOrCreateAsync($"seo.resolve:{path}{queryKey}", async () =>
        {
            var site = await settings.GetAsync(ct);
            var copy = await profile.GetAsync(ct);
            var subject = await ResolveSubjectAsync(request with { Path = path }, ct);
            return SeoDocumentBuilder.Build(subject, IndexPolicy.Decide(subject), site, copy);
        });
    }

    public async Task<string?> SitemapIndexAsync(CancellationToken ct)
    {
        var site = await settings.GetAsync(ct);
        if (!site.SeoEnabled || !site.SitemapEnabled) return null;

        return await cache.GetOrCreateAsync("seo.sitemap-index", async () =>
        {
            var entries = await IndexedEntriesAsync(ct);
            XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
            var root = new XElement(ns + "sitemapindex");
            foreach (var part in SitemapParts)
            {
                var items = entries.Where(e => PartOf(e.Subject) == part).ToList();
                if (items.Count == 0) continue;
                var element = new XElement(ns + "sitemap", new XElement(ns + "loc", $"{site.SiteUrl}/sitemaps/{part}.xml"));
                var lastmod = items.Max(i => i.Decision.LastModified);
                if (lastmod is not null) element.Add(new XElement(ns + "lastmod", lastmod.Value.ToString("yyyy-MM-dd")));
                root.Add(element);
            }
            return Serialize(root);
        });
    }

    public async Task<string?> SitemapPartAsync(string part, CancellationToken ct)
    {
        var site = await settings.GetAsync(ct);
        if (!site.SeoEnabled || !site.SitemapEnabled || !SitemapParts.Contains(part)) return null;

        return await cache.GetOrCreateAsync($"seo.sitemap:{part}", async () =>
        {
            var entries = (await IndexedEntriesAsync(ct)).Where(e => PartOf(e.Subject) == part).Take(SitemapPartLimit);
            XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
            var root = new XElement(ns + "urlset");
            foreach (var (subject, decision) in entries)
            {
                var url = new XElement(ns + "url", new XElement(ns + "loc", site.SiteUrl + (subject.Path == "/" ? "/" : subject.Path)));
                if (decision.LastModified is { } lastmod) url.Add(new XElement(ns + "lastmod", lastmod.ToString("yyyy-MM-dd")));
                url.Add(new XElement(ns + "priority", decision.Priority.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)));
                root.Add(url);
            }
            return Serialize(root);
        });
    }

    public async Task<string> RobotsAsync(CancellationToken ct)
    {
        var site = await settings.GetAsync(ct);
        var sb = new StringBuilder();
        sb.AppendLine("User-agent: *");
        if (!site.SeoEnabled)
        {
            sb.AppendLine("Disallow: /");
            return sb.ToString();
        }
        sb.AppendLine("Allow: /");
        sb.AppendLine("Disallow: /api/");
        if (site.SitemapEnabled) sb.AppendLine().AppendLine($"Sitemap: {site.SiteUrl}/sitemap.xml");
        return sb.ToString();
    }

    public async Task<string?> RssAsync(CancellationToken ct)
    {
        var site = await settings.GetAsync(ct);
        if (!site.SeoEnabled || !site.RssEnabled) return null;

        return await cache.GetOrCreateAsync("seo.rss", async () =>
        {
            var latest = await posts.ListLatestPublishedAsync(20, ct);
            XNamespace atom = "http://www.w3.org/2005/Atom";
            XNamespace content = "http://purl.org/rss/1.0/modules/content/";

            var channel = new XElement("channel",
                new XElement("title", site.SiteTitle),
                new XElement("link", site.SiteUrl + "/"),
                new XElement("description", site.SiteDescription),
                new XElement("language", site.Locale),
                new XElement("lastBuildDate", (latest.FirstOrDefault()?.Summary.UpdatedAt ?? clock.GetUtcNow()).ToString("R")),
                new XElement(atom + "link", new XAttribute("href", $"{site.SiteUrl}/rss.xml"), new XAttribute("rel", "self"), new XAttribute("type", "application/rss+xml")));

            foreach (var post in latest)
            {
                var s = post.Summary;
                var url = $"{site.SiteUrl}/post/{Uri.EscapeDataString(s.Slug)}";
                var item = new XElement("item",
                    new XElement("title", s.Title),
                    new XElement("link", url),
                    new XElement("guid", new XAttribute("isPermaLink", "true"), url),
                    new XElement("pubDate", (s.PublishedAt ?? s.UpdatedAt).ToString("R")),
                    new XElement("description", s.Summary));
                if (s.Category is not null) item.Add(new XElement("category", s.Category));
                foreach (var tag in s.Tags) item.Add(new XElement("category", tag));
                if (site.RssFullContent) item.Add(new XElement(content + "encoded", new XCData(post.ContentHtml)));
                channel.Add(item);
            }

            var rss = new XElement("rss", new XAttribute("version", "2.0"),
                new XAttribute(XNamespace.Xmlns + "atom", atom), new XAttribute(XNamespace.Xmlns + "content", content), channel);
            return Serialize(rss);
        });
    }

    public async Task<SeoDiagnosticsReport> DiagnoseAsync(CancellationToken ct)
    {
        var context = new SeoRuleContext(
            await settings.GetAsync(ct),
            await posts.ListLatestPublishedAsync(1000, ct),
            await EnumerateAllAsync(ct).ToListAsync(ct));

        var items = new List<SeoDiagnosticItem>();
        foreach (var rule in rules) items.AddRange(await rule.EvaluateAsync(context, ct));

        var weights = new Dictionary<string, int> { ["high"] = 3, ["medium"] = 2, ["low"] = 1 };
        var scored = items.Where(i => i.Status != "info").ToList();
        var total = scored.Sum(i => weights.GetValueOrDefault(i.Severity, 1));
        var passed = scored.Where(i => i.Status == "ok").Sum(i => weights.GetValueOrDefault(i.Severity, 1));
        var score = total == 0 ? 100 : (int)Math.Round(passed * 100.0 / total);

        return new SeoDiagnosticsReport(score, scored.Count(i => i.Status == "ok"), scored.Count, clock.GetUtcNow(),
            items.OrderBy(i => i.Status switch { "fail" => 0, "warn" => 1, "ok" => 2, _ => 3 }).ToList());
    }

    public async Task<IndexNowSubmission> SubmitIndexNowAsync(IReadOnlyList<string>? paths, CancellationToken ct)
    {
        var site = await settings.GetAsync(ct);
        if (site.IndexNowKey is null) return new IndexNowSubmission(0, false, "尚未设置 IndexNow 密钥");
        if (!site.SeoEnabled) return new IndexNowSubmission(0, true, "SEO 总开关已关闭，不会推送");

        var targets = paths is { Count: > 0 }
            ? paths.Select(NormalizePath).Distinct().ToList()
            : (await IndexedEntriesAsync(ct)).Select(e => e.Subject.Path).Distinct().ToList();
        indexNow.Enqueue(targets, IndexNowQueue.ManualTrigger);
        return new IndexNowSubmission(targets.Count, true, null);
    }

    public async Task<IndexNowStatus> GetIndexNowStatusAsync(bool verifyKey, CancellationToken ct)
    {
        var site = await settings.GetAsync(ct);
        var configured = site.IndexNowKey is not null;
        var check = verifyKey && configured ? await indexNowClient.CheckKeyAsync(site, ct) : null;
        return new IndexNowStatus(configured, site.SeoEnabled, configured ? site.SiteUrl + IndexNowClient.KeyFilePath : null, check, indexNow.Recent);
    }

    internal async Task<List<(SeoSubject Subject, IndexDecision Decision)>> IndexedEntriesAsync(CancellationToken ct)
        => (await EnumerateAllAsync(ct).ToListAsync(ct))
            .Select(s => (Subject: s, Decision: IndexPolicy.Decide(s)))
            .Where(e => e.Decision is { Index: true, StatusCode: 200 })
            .ToList();

    private async IAsyncEnumerable<SeoSubject> EnumerateAllAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var seen = new HashSet<string>();
        foreach (var source in sources)
            await foreach (var subject in source.EnumerateAsync(ct))
                if (seen.Add(subject.Path)) yield return subject;
    }

    private async Task<SeoSubject> ResolveSubjectAsync(SeoRequest request, CancellationToken ct)
    {
        foreach (var source in sources.Where(s => s.CanResolve(request.Path)))
        {
            if (await source.ResolveAsync(request, ct) is { } subject) return subject;
        }
        return new NotFoundSubject(request.Path);
    }

    internal static string NormalizePath(string? raw)
    {
        var path = (raw ?? "/").Split('?', '#')[0].Trim();
        if (!path.StartsWith('/')) path = "/" + path;
        path = DuplicateSlashes().Replace(path, "/");
        if (path.Length > 1) path = path.TrimEnd('/');
        return path.Length > 512 ? path[..512] : path;
    }

    private static string PartOf(SeoSubject subject) => subject switch
    {
        PostSubject => "posts",
        CategorySubject or CategoryIndexSubject or TagSubject or TagIndexSubject => "taxonomies",
        _ => "pages",
    };

    private static string Serialize(XElement root)
    {
        var sb = new StringBuilder();
        using (var writer = XmlWriter.Create(sb, new XmlWriterSettings { OmitXmlDeclaration = true, Encoding = new UTF8Encoding(false) }))
            new XDocument(root).WriteTo(writer);
        return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + sb;
    }

    [GeneratedRegex("/{2,}")]
    private static partial Regex DuplicateSlashes();
}

/// <summary>站点自身的公开页面：首页与留言板。</summary>
internal sealed class SiteSeoSource(IPostQueries posts, ISiteProfileService profile) : ISeoSource
{
    public bool CanResolve(string path) => path is "/" or "/guestbook";

    public async Task<SeoSubject?> ResolveAsync(SeoRequest request, CancellationToken ct) => request.Path switch
    {
        "/" => new HomeSubject(await LatestAsync(ct)),
        "/guestbook" when await profile.IsDiscussionEnabledAsync(guestbook: true, ct)
            => new StaticPageSubject("/guestbook", SitePageKeys.Guestbook, "留言板", null, null),
        _ => null,
    };

    public async IAsyncEnumerable<SeoSubject> EnumerateAsync([EnumeratorCancellation] CancellationToken ct)
    {
        yield return new HomeSubject(await LatestAsync(ct));
        if (await profile.IsDiscussionEnabledAsync(guestbook: true, ct))
            yield return new StaticPageSubject("/guestbook", SitePageKeys.Guestbook, "留言板", null, null);
    }

    private async Task<DateTimeOffset?> LatestAsync(CancellationToken ct)
        => (await posts.ListLatestPublishedAsync(1, ct)).FirstOrDefault()?.Summary.UpdatedAt;
}
