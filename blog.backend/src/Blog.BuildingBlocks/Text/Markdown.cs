using System.Text.RegularExpressions;
using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Blog.BuildingBlocks.Text;

/// <summary>
/// Markdown 渲染。所有管道都禁用 raw HTML，并清洗链接协议（只允许 http(s)/mailto/tel/站内相对路径）。
///
/// 访客内容（评论、留言）额外按 UGC 规则处理：
///   - 外链加 rel="nofollow ugc noopener" 并在新标签页打开，不为访客链接传递权重（Google / Bing 用户生成内容规范）；
///   - 不渲染图片，改为指向图片地址的普通链接，避免外链图片追踪读者 IP 或插入不当图片。
/// </summary>
public static partial class MarkdownRenderer
{
    private static readonly MarkdownPipeline CommentPipeline = new MarkdownPipelineBuilder()
        .UseAutoLinks()
        .UseEmphasisExtras()
        .UseSoftlineBreakAsHardlineBreak()
        .UsePipeTables()
        .DisableHtml()
        .Build();

    private static readonly MarkdownPipeline ArticlePipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .UseSoftlineBreakAsHardlineBreak()
        .UseAutoLinks()
        .UseEmphasisExtras()
        .UseGenericAttributes()
        .DisableHtml()
        .Build();

    /// <summary>访客评论 / 留言（UGC）。</summary>
    public static string RenderComment(string markdown) => Render(markdown, CommentPipeline, userContent: true);

    /// <summary>站长在后台维护的说明文字块：与评论同样的语法子集，但链接和图片正常渲染。</summary>
    public static string RenderSiteBlock(string markdown) => Render(markdown, CommentPipeline, userContent: false);

    public static string RenderArticle(string markdown) => Render(markdown, ArticlePipeline, userContent: false);

    /// <summary>访客外链的 rel：不传递权重、不暴露 window.opener。</summary>
    public const string UserContentLinkRel = "nofollow ugc noopener";

    /// <summary>中文按 250 字/分钟、英文按 80 词/分钟估算，取较大值。</summary>
    public static int EstimateReadingMinutes(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return 1;
        var plain = ToPlainText(markdown);
        var cjk = plain.Count(Slugs.IsCjk);
        var words = WordRegex().Matches(plain).Count;
        return Math.Max(1, (int)Math.Ceiling(Math.Max(cjk / 250.0, words / 80.0)));
    }

    /// <summary>去掉代码块、图片、链接语法和标签后的纯文本，用于摘要与字数统计。</summary>
    public static string ToPlainText(string markdown)
    {
        var text = FencedCodeRegex().Replace(markdown, " ");
        text = InlineCodeRegex().Replace(text, " ");
        text = ImageRegex().Replace(text, " ");
        text = LinkRegex().Replace(text, "$1");
        text = TagRegex().Replace(text, " ");
        text = HeadingMarkRegex().Replace(text, "");
        return WhitespaceRegex().Replace(text, " ").Trim();
    }

    /// <summary>提取正文中指向站内文章的链接 slug（/post/{slug}）。</summary>
    public static IReadOnlyList<string> ExtractInternalPostSlugs(string markdown)
    {
        var doc = Markdig.Markdown.Parse(markdown ?? string.Empty, ArticlePipeline);
        var slugs = new List<string>();
        foreach (var link in doc.Descendants<LinkInline>())
        {
            if (link.Url is not { } url) continue;
            var path = url;
            if (Uri.TryCreate(url, UriKind.Absolute, out var abs)) path = abs.AbsolutePath;
            if (!path.StartsWith("/post/", StringComparison.Ordinal)) continue;
            var slug = Uri.UnescapeDataString(path[6..].Split('?', '#')[0]);
            if (Slugs.IsValid(slug)) slugs.Add(slug);
        }
        return slugs.Distinct().ToList();
    }

    private static string Render(string markdown, MarkdownPipeline pipeline, bool userContent)
    {
        var doc = Markdig.Markdown.Parse(markdown ?? string.Empty, pipeline);
        // 先收集再修改：改图片会增删子节点，不能边遍历边改
        foreach (var node in doc.Descendants().ToList())
        {
            switch (node)
            {
                case LinkInline link:
                    link.Url = SafeUrl.Sanitize(link.Url);
                    if (userContent)
                    {
                        if (link.IsImage) ImageToLink(link);
                        MarkUserLink(link, link.Url);
                    }
                    break;
                case AutolinkInline auto:
                    auto.Url = SafeUrl.Sanitize(auto.Url) ?? string.Empty;
                    if (userContent) MarkUserLink(auto, auto.Url);
                    break;
            }
        }

        using var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer);
        pipeline.Setup(renderer);
        renderer.Render(doc);
        writer.Flush();
        return writer.ToString();
    }

    /// <summary>图片改为普通链接，链接文字用 alt，没有 alt 时显示"图片"。</summary>
    private static void ImageToLink(LinkInline image)
    {
        image.IsImage = false;
        if (image.FirstChild is null) image.AppendChild(new LiteralInline("图片"));
    }

    /// <summary>站外链接（http(s) 或协议相对地址）加 UGC rel 并在新标签页打开；站内链接、锚点、mailto 保持原样。</summary>
    private static void MarkUserLink(Inline link, string? url)
    {
        if (url is null || !IsExternal(url)) return;
        var attributes = link.GetAttributes();
        attributes.AddProperty("rel", UserContentLinkRel);
        attributes.AddProperty("target", "_blank");
    }

    private static bool IsExternal(string url)
        => url.StartsWith("//", StringComparison.Ordinal)
           || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
           || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"```[\s\S]*?```")] private static partial Regex FencedCodeRegex();
    [GeneratedRegex(@"`[^`]*`")] private static partial Regex InlineCodeRegex();
    [GeneratedRegex(@"!\[[^\]]*\]\([^)]*\)")] private static partial Regex ImageRegex();
    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")] private static partial Regex LinkRegex();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex TagRegex();
    [GeneratedRegex(@"(?m)^\s{0,3}#{1,6}\s*")] private static partial Regex HeadingMarkRegex();
    [GeneratedRegex(@"\s+")] private static partial Regex WhitespaceRegex();
    [GeneratedRegex(@"[A-Za-z]+")] private static partial Regex WordRegex();
}

public static partial class SafeUrl
{
    public static string? Sanitize(string? raw)
    {
        if (raw is null) return null;
        var trimmed = raw.Trim();
        if (trimmed.Length == 0) return "#";
        if (trimmed[0] is '/' or '#' or '?' || trimmed.StartsWith("./", StringComparison.Ordinal) || trimmed.StartsWith("../", StringComparison.Ordinal))
            return trimmed;
        if (!SchemeRegex().IsMatch(trimmed)) return trimmed;
        return trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
               || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
               || trimmed.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
               || trimmed.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : "#";
    }

    public static bool IsHttpUrl(string? raw)
        => !string.IsNullOrWhiteSpace(raw)
           && Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)
           && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    [GeneratedRegex("^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase)]
    private static partial Regex SchemeRegex();
}
