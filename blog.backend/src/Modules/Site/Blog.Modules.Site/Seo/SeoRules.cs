using System.Globalization;
using System.Text.RegularExpressions;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Site.Contracts;

namespace Blog.Modules.Site.Seo;

internal sealed record SeoRuleContext(SiteSettingsView Settings, IReadOnlyList<PublishedPost> Posts, IReadOnlyList<SeoSubject> Subjects);

/// <summary>SEO 诊断规则。新增一条检查 = 新增一个实现类并在 <see cref="SeoRules.Register"/> 中注册。</summary>
internal interface ISeoRule
{
    Task<IEnumerable<SeoDiagnosticItem>> EvaluateAsync(SeoRuleContext context, CancellationToken ct);
}

internal static class SeoRules
{
    /// <summary>逐个泛型注册（NativeAOT 需要在编译期知道实现类型的构造函数）。</summary>
    public static void Register(Microsoft.Extensions.DependencyInjection.IServiceCollection services)
    {
        Add<SeoTogglesRule>();
        Add<SiteUrlConfiguredRule>();
        Add<VerificationCodesRule>();
        Add<PublishedPostsRule>();
        Add<TitleLengthRule>();
        Add<DescriptionRule>();
        Add<DuplicateTitleRule>();
        Add<MissingCoverRule>();
        Add<SitemapConsistencyRule>();
        Add<BrokenInternalLinkRule>();

        void Add<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)] TRule>()
            where TRule : class, ISeoRule
            => Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped<ISeoRule, TRule>(services);
    }

    public static SeoDiagnosticItem Ok(string key, string title, string category, string? detail = null)
        => new(key, title, category, "info", "ok", detail, null, null);

    public static SeoDiagnosticTarget PostTarget(PublishedPost p) => new("post", p.Summary.Id.ToString(), p.Summary.Title);

    /// <summary>显示宽度：CJK 等全角字符按 2 计算。</summary>
    public static int DisplayWidth(string text)
        => text.Sum(c => CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.OtherLetter || c > 0x2E80 ? 2 : 1);
}

internal sealed class SeoTogglesRule : ISeoRule
{
    public Task<IEnumerable<SeoDiagnosticItem>> EvaluateAsync(SeoRuleContext c, CancellationToken ct)
    {
        var s = c.Settings;
        IEnumerable<SeoDiagnosticItem> items =
        [
            s.SeoEnabled
                ? new("seo-enabled", "SEO 总开关", "basics", "high", "ok", "已开启", null, null)
                : new("seo-enabled", "SEO 总开关", "basics", "high", "fail", "SEO 已关闭：所有页面 noindex，sitemap/RSS 不输出", "在站点设置中开启 SEO", null),
            s.SitemapEnabled
                ? new("sitemap-enabled", "Sitemap", "indexing", "medium", "ok", "/sitemap.xml 正常输出", null, null)
                : new("sitemap-enabled", "Sitemap", "indexing", "medium", "warn", "Sitemap 已关闭", "在站点设置中开启 Sitemap", null),
            s.RssEnabled
                ? new("rss-enabled", "RSS", "indexing", "low", "ok", "/rss.xml 正常输出", null, null)
                : new("rss-enabled", "RSS", "indexing", "low", "warn", "RSS 已关闭", null, null),
        ];
        return Task.FromResult(items);
    }
}

internal sealed class SiteUrlConfiguredRule : ISeoRule
{
    public Task<IEnumerable<SeoDiagnosticItem>> EvaluateAsync(SeoRuleContext c, CancellationToken ct)
    {
        var url = c.Settings.SiteUrl;
        SeoDiagnosticItem item = !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? new("site-url", "站点 URL", "basics", "high", "fail", "站点 URL 无效", "在站点设置中填写正式域名", null)
            : uri.Scheme != Uri.UriSchemeHttps || uri.Host.Contains("localhost") || uri.Host.EndsWith(".pages.dev")
                ? new("site-url", "站点 URL", "basics", "high", "warn", $"{url} 不是正式 https 域名", "canonical 与 sitemap 都以它为准", null)
                : new("site-url", "站点 URL", "basics", "high", "ok", url, null, null);
        return Task.FromResult<IEnumerable<SeoDiagnosticItem>>([item]);
    }
}

internal sealed class VerificationCodesRule : ISeoRule
{
    public Task<IEnumerable<SeoDiagnosticItem>> EvaluateAsync(SeoRuleContext c, CancellationToken ct)
    {
        IEnumerable<SeoDiagnosticItem> items =
        [
            c.Settings.GoogleSiteVerification is null
                ? new("google-verification", "Google Search Console", "verification", "medium", "warn", "未填写验证码", "在 GSC 选择 HTML 标签验证，把 content 值填入站点设置", null)
                : new("google-verification", "Google Search Console", "verification", "medium", "ok", "已填写", null, null),
            c.Settings.BingSiteVerification is null
                ? new("bing-verification", "Bing Webmaster", "verification", "low", "warn", "未填写验证码", "可从 GSC 直接导入", null)
                : new("bing-verification", "Bing Webmaster", "verification", "low", "ok", "已填写", null, null),
        ];
        return Task.FromResult(items);
    }
}

internal sealed class PublishedPostsRule : ISeoRule
{
    public Task<IEnumerable<SeoDiagnosticItem>> EvaluateAsync(SeoRuleContext c, CancellationToken ct)
    {
        var count = c.Posts.Count;
        SeoDiagnosticItem item = count switch
        {
            0 => new("published-posts", "已发布文章", "content", "high", "fail", "还没有已发布文章", "搜索引擎没有可收录的内容", null),
            < 5 => new("published-posts", "已发布文章", "content", "medium", "warn", $"{count} 篇", "内容越多越容易被收录", null),
            _ => new("published-posts", "已发布文章", "content", "medium", "ok", $"{count} 篇", null, null),
        };
        return Task.FromResult<IEnumerable<SeoDiagnosticItem>>([item]);
    }
}

internal sealed class TitleLengthRule : ISeoRule
{
    public Task<IEnumerable<SeoDiagnosticItem>> EvaluateAsync(SeoRuleContext c, CancellationToken ct)
    {
        var bad = c.Posts.Where(p => SeoRules.DisplayWidth(p.Seo.SeoTitle ?? p.Summary.Title) is < 10 or > 60).ToList();
        IEnumerable<SeoDiagnosticItem> items = bad.Count == 0
            ? [new("title-length", "标题长度", "content", "medium", "ok", "全部文章标题长度合适", null, null)]
            : bad.Select(p => new SeoDiagnosticItem("title-length", "标题长度", "content", "medium", "warn",
                $"「{p.Summary.Title}」显示宽度 {SeoRules.DisplayWidth(p.Seo.SeoTitle ?? p.Summary.Title)}", "建议 10-60（中文字符按 2 计）；可设置 SEO 标题覆盖", SeoRules.PostTarget(p)));
        return Task.FromResult(items);
    }
}

internal sealed class DescriptionRule : ISeoRule
{
    public Task<IEnumerable<SeoDiagnosticItem>> EvaluateAsync(SeoRuleContext c, CancellationToken ct)
    {
        var bad = c.Posts.Select(p => (Post: p, Text: p.Seo.SeoDescription ?? p.Summary.Summary))
            .Where(x => SeoRules.DisplayWidth(x.Text) is < 50 or > 320).ToList();
        IEnumerable<SeoDiagnosticItem> items = bad.Count == 0
            ? [new("description", "文章描述", "content", "medium", "ok", "全部文章描述长度合适", null, null)]
            : bad.Select(x => new SeoDiagnosticItem("description", "文章描述", "content", "medium", "warn",
                string.IsNullOrWhiteSpace(x.Text) ? $"「{x.Post.Summary.Title}」缺少描述" : $"「{x.Post.Summary.Title}」描述显示宽度 {SeoRules.DisplayWidth(x.Text)}",
                "建议 50-320（中文字符按 2 计）", SeoRules.PostTarget(x.Post)));
        return Task.FromResult(items);
    }
}

internal sealed class DuplicateTitleRule : ISeoRule
{
    public Task<IEnumerable<SeoDiagnosticItem>> EvaluateAsync(SeoRuleContext c, CancellationToken ct)
    {
        var duplicates = c.Posts.GroupBy(p => (p.Seo.SeoTitle ?? p.Summary.Title).Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList();
        IEnumerable<SeoDiagnosticItem> items = duplicates.Count == 0
            ? [new("duplicate-title", "标题重复", "content", "medium", "ok", "没有重复标题", null, null)]
            : duplicates.SelectMany(g => g.Select(p => new SeoDiagnosticItem("duplicate-title", "标题重复", "content", "medium", "warn",
                $"「{g.Key}」被 {g.Count()} 篇文章使用", "重复标题会让搜索结果难以区分", SeoRules.PostTarget(p))));
        return Task.FromResult(items);
    }
}

internal sealed class MissingCoverRule : ISeoRule
{
    public Task<IEnumerable<SeoDiagnosticItem>> EvaluateAsync(SeoRuleContext c, CancellationToken ct)
    {
        var missing = c.Posts.Where(p => p.Summary.CoverImageUrl is null && p.Seo.OgImage is null).ToList();
        IEnumerable<SeoDiagnosticItem> items = missing.Count == 0
            ? [new("missing-cover", "分享封面", "content", "low", "ok", "全部文章都有封面", null, null)]
            : missing.Select(p => new SeoDiagnosticItem("missing-cover", "分享封面", "content", "low", "warn",
                $"「{p.Summary.Title}」没有封面", c.Settings.DefaultOgImage is null ? "分享预览将没有图片" : "分享预览将使用站点默认图", SeoRules.PostTarget(p)));
        return Task.FromResult(items);
    }
}

/// <summary>回归保护：sitemap 中不应出现 noindex、跳转或 404 的页面。</summary>
internal sealed class SitemapConsistencyRule : ISeoRule
{
    public Task<IEnumerable<SeoDiagnosticItem>> EvaluateAsync(SeoRuleContext c, CancellationToken ct)
    {
        var decisions = c.Subjects.Select(s => (Subject: s, Decision: IndexPolicy.Decide(s))).ToList();
        var inSitemap = decisions.Count(d => d.Decision is { Index: true, StatusCode: 200 });
        var excluded = decisions.Count - inSitemap;
        var inconsistent = decisions.Where(d => d.Decision.Index && d.Decision.StatusCode != 200).ToList();
        IEnumerable<SeoDiagnosticItem> items = inconsistent.Count == 0
            ? [new("sitemap-consistency", "Sitemap 一致性", "indexing", "high", "ok", $"收录 {inSitemap} 个页面，排除 {excluded} 个 noindex 页面", null, null)]
            : inconsistent.Select(d => new SeoDiagnosticItem("sitemap-consistency", "Sitemap 一致性", "indexing", "high", "fail",
                $"{d.Subject.Path} 状态码 {d.Decision.StatusCode} 却被标记为收录", "检查 IndexPolicy", null));
        return Task.FromResult(items);
    }
}

internal sealed partial class BrokenInternalLinkRule(IPostLookup lookup) : ISeoRule
{
    public async Task<IEnumerable<SeoDiagnosticItem>> EvaluateAsync(SeoRuleContext c, CancellationToken ct)
    {
        var links = c.Posts.SelectMany(p => PostLinkRegex().Matches(p.ContentHtml)
                .Select(m => (Post: p, Slug: Uri.UnescapeDataString(m.Groups["slug"].Value))))
            .ToList();
        var existing = await lookup.ExistingPublishedSlugsAsync(links.Select(l => l.Slug), ct);
        var broken = links.Where(l => !existing.Contains(l.Slug)).ToList();

        return broken.Count == 0
            ? [new("broken-internal-link", "站内链接", "content", "medium", "ok", $"检查了 {links.Count} 个站内文章链接", null, null)]
            : broken.Select(l => new SeoDiagnosticItem("broken-internal-link", "站内链接", "content", "medium", "fail",
                $"「{l.Post.Summary.Title}」链接到不存在的文章 /post/{l.Slug}", "修正链接或恢复目标文章", SeoRules.PostTarget(l.Post)));
    }

    [GeneratedRegex("href=\"(?:https?://[^/\"]+)?/post/(?<slug>[^\"?#/]+)")]
    private static partial Regex PostLinkRegex();
}
