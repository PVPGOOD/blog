using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Content.Contracts;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Blog.Modules.Content.Sync;

/// <summary>同步时收集到的图片（按内容哈希去重）。</summary>
internal sealed record SyncAsset(string Hash, string Extension, string ContentType, byte[] Data)
{
    public string Url => $"/media/{Hash}{Extension}";
}

/// <summary>
/// 解析仓库内的相对引用：图片 → <see cref="SyncAsset"/>，其他文章（相对路径或 [[wikilink]]）→ 文章。
/// </summary>
internal sealed class ContentLinkResolver
{
    public const long MaxImageBytes = 10L * 1024 * 1024;

    private static readonly Dictionary<string, string> ImageTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".avif"] = "image/avif",
        [".svg"] = "image/svg+xml",
        [".bmp"] = "image/bmp",
        [".ico"] = "image/x-icon",
    };

    private readonly ContentArchive _archive;
    private readonly Dictionary<string, PostDocument> _postsByPath;
    private readonly ILookup<string, PostDocument> _postsByName;
    private readonly Dictionary<string, SyncAsset> _assetsByPath = new(StringComparer.Ordinal);
    private readonly DateTimeOffset _now;
    private readonly IReadOnlySet<Guid> _lockedIds;
    private readonly IReadOnlySet<string> _lockedPaths;

    /// <param name="now">判断定时文章是否已到发布时间</param>
    /// <param name="lockedIds">紧急下线的文章 id</param>
    /// <param name="lockedPaths">紧急下线的文章路径（文章没写 id 时按路径匹配）</param>
    public ContentLinkResolver(ContentArchive archive, IReadOnlyList<PostDocument> posts, DateTimeOffset now,
        IReadOnlySet<Guid>? lockedIds = null, IReadOnlySet<string>? lockedPaths = null)
    {
        _archive = archive;
        _now = now;
        _lockedIds = lockedIds ?? new HashSet<Guid>();
        _lockedPaths = lockedPaths ?? new HashSet<string>(StringComparer.Ordinal);
        _postsByPath = posts.ToDictionary(p => p.Path, StringComparer.Ordinal);
        _postsByName = posts
            .SelectMany(p => new[] { p.FileStem, p.Title, p.Slug }.Distinct(StringComparer.OrdinalIgnoreCase).Select(name => (name, p)))
            .ToLookup(x => x.name, x => x.p, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 文章同步后是否对公开可见：不是草稿、没有到将来才发布、没有被紧急下线。
    /// 指向不可见文章的链接渲染为纯文本，不暴露其 slug 与标题。
    /// </summary>
    public bool IsPublic(PostDocument post)
        => !post.Draft
           && !(post.Date is { } date && date > _now)
           && !(post.Id is { } id ? _lockedIds.Contains(id) : _lockedPaths.Contains(post.Path));

    /// <summary>本次同步引用到的全部图片。</summary>
    public IReadOnlyCollection<SyncAsset> Assets => _assetsByPath.Values.DistinctBy(a => a.Hash).ToList();

    public static bool IsImagePath(string path) => ImageTypes.ContainsKey(Path.GetExtension(path));

    /// <summary>相对当前文章的图片引用；也接受相对仓库根目录的路径，以及仓库内唯一的文件名（Obsidian 最短路径）。</summary>
    public SyncAsset? ResolveImage(string documentPath, string reference, out string? error)
    {
        error = null;
        var path = ResolvePath(documentPath, reference, allowFileNameLookup: true);
        if (path is null)
        {
            error = $"找不到图片 {reference}";
            return null;
        }
        if (!IsImagePath(path))
        {
            error = $"{reference} 不是支持的图片格式（{string.Join(" ", ImageTypes.Keys)}）";
            return null;
        }
        if (_assetsByPath.TryGetValue(path, out var cached)) return cached;

        var data = _archive.Get(path)!;
        if (data.Length == 0 || data.Length > MaxImageBytes)
        {
            error = $"图片 {reference} 为空或超过 {MaxImageBytes / 1024 / 1024} MB";
            return null;
        }

        var extension = Path.GetExtension(path).ToLowerInvariant();
        var asset = new SyncAsset(Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(), extension == ".jpeg" ? ".jpg" : extension,
            ImageTypes[extension], data);
        _assetsByPath[path] = asset;
        return asset;
    }

    /// <summary>相对路径指向的文章（<c>../other.md</c>），也接受仓库内唯一的文件名（<c>other.md</c>）。</summary>
    public PostDocument? ResolvePostPath(string documentPath, string reference)
    {
        var path = ResolvePath(documentPath, reference, allowFileNameLookup: true);
        return path is null ? null : _postsByPath.GetValueOrDefault(path);
    }

    /// <summary>[[名称]]：按文件名、标题、slug 匹配，也接受 posts/ 下的路径；多篇同名时返回 null 并给出 ambiguous。</summary>
    public PostDocument? ResolvePostName(string documentPath, string name, out bool ambiguous)
    {
        ambiguous = false;
        var trimmed = name.Trim();
        if (trimmed.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) trimmed = trimmed[..^3];

        if (trimmed.Contains('/'))
        {
            foreach (var candidate in new[] { trimmed + ".md", PostDocumentParser.PostsDirectory + trimmed + ".md" })
                if (_postsByPath.TryGetValue(candidate, out var byPath)) return byPath;
            if (ResolvePostPath(documentPath, trimmed + ".md") is { } relative) return relative;
        }

        var matches = _postsByName[trimmed].Distinct().ToList();
        if (matches.Count == 1) return matches[0];
        ambiguous = matches.Count > 1;
        return null;
    }

    private string? ResolvePath(string documentPath, string reference, bool allowFileNameLookup)
    {
        var clean = reference.Trim();
        var cut = clean.IndexOfAny(['?', '#']);
        if (cut >= 0) clean = clean[..cut];
        if (clean.Length == 0) return null;
        try
        {
            clean = Uri.UnescapeDataString(clean);
        }
        catch (UriFormatException)
        {
            return null;
        }

        var directory = documentPath.Contains('/') ? documentPath[..documentPath.LastIndexOf('/')] : string.Empty;
        foreach (var candidate in new[] { Combine(directory, clean), Combine(string.Empty, clean.TrimStart('/')) })
        {
            if (candidate is not null && _archive.Contains(candidate)) return candidate;
        }

        return allowFileNameLookup && !clean.Contains('/') ? _archive.FindByFileName(clean) : null;
    }

    private static string? Combine(string directory, string relative)
    {
        var segments = new List<string>(directory.Length == 0 ? [] : directory.Split('/'));
        foreach (var segment in relative.Replace('\\', '/').Split('/'))
        {
            switch (segment)
            {
                case "" or ".":
                    continue;
                case "..":
                    if (segments.Count == 0) return null;
                    segments.RemoveAt(segments.Count - 1);
                    continue;
                default:
                    segments.Add(segment);
                    continue;
            }
        }
        return segments.Count == 0 ? null : string.Join('/', segments);
    }
}

/// <summary>
/// 改写正文里的仓库内引用，结果仍是 Markdown（前台用 Markdown 渲染，后端用它生成 HTML）：
///   ![](assets/a.png)          → ![](/media/{hash}.png)
///   [文字](../other.md#小节)    → [文字](/post/{slug}#小节)
///   [[文章]] / [[文章|文字]]     → [文字](/post/{slug})
///   ![[a.png]]                 → ![](/media/{hash}.png)
///   %%注释%% / &lt;!-- 注释 --&gt;  → 删除（Obsidian 里不可见的内容不能发布出去）
/// 链接指向未公开的文章（草稿、定时、紧急下线）时只保留文字。
/// 代码块与行内代码里的内容不改写。按源码位置替换，其余字符保持原样。
/// </summary>
internal static partial class MarkdownRewriter
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .UsePreciseSourceLocation()
        .Build();

    public static string Rewrite(PostDocument document, ContentLinkResolver resolver, List<SyncIssue> errors, List<SyncIssue> warnings)
    {
        var body = document.Body;
        var parsed = Markdown.Parse(body, Pipeline);
        var edits = new List<(int Start, int Length, string Text)>();
        var codeSpans = new List<(int Start, int End)>();

        foreach (var node in parsed.Descendants())
        {
            switch (node)
            {
                case CodeBlock code:
                    codeSpans.Add((code.Span.Start, code.Span.End));
                    break;
                case CodeInline inline:
                    codeSpans.Add((inline.Span.Start, inline.Span.End));
                    break;
            }
        }

        // 注释整体删除；注释里的链接、图片不处理（也不会因为引用了不存在的图片而同步失败）
        var comments = HiddenComments(body, codeSpans);
        foreach (var (start, end) in comments) edits.Add((start, end - start, string.Empty));
        bool InComment(int index) => comments.Any(c => index >= c.Start && index < c.End);

        foreach (var node in parsed.Descendants())
        {
            switch (node)
            {
                case LinkInline { IsAutoLink: false } link when !link.UrlSpan.IsEmpty && link.Url is { } url && !InComment(link.Span.Start):
                    var rewrite = RewriteUrl(document, url, link.IsImage, resolver, errors, warnings);
                    if (rewrite.Unlink)
                        edits.Add((link.Span.Start, link.Span.Length, LinkText(body, link)));
                    else if (rewrite.Url is { } replacement)
                        edits.Add((link.UrlSpan.Start, link.UrlSpan.Length, replacement));
                    break;
                case LinkReferenceDefinition definition when !definition.UrlSpan.IsEmpty && definition.Url is { } url && !InComment(definition.Span.Start):
                    var defRewrite = RewriteUrl(document, url, IsImageReference(url), resolver, errors, warnings);
                    if (defRewrite.Unlink || defRewrite.Url is not null)
                        edits.Add((definition.UrlSpan.Start, definition.UrlSpan.Length, defRewrite.Unlink ? "#" : defRewrite.Url!));
                    break;
            }
        }

        foreach (Match match in WikiLink().Matches(body))
        {
            if (codeSpans.Any(c => match.Index < c.End && match.Index + match.Length > c.Start)) continue;
            if (edits.Any(e => match.Index < e.Start + e.Length && match.Index + match.Length > e.Start)) continue;
            if (RewriteWikiLink(document, match, resolver, errors, warnings) is { } replacement)
                edits.Add((match.Index, match.Length, replacement));
        }

        var builder = new StringBuilder(body);
        foreach (var (start, length, text) in edits.OrderByDescending(e => e.Start))
        {
            if (start < 0 || start + length > builder.Length) continue;
            builder.Remove(start, length).Insert(start, text);
        }
        return builder.ToString();
    }

    /// <summary>
    /// 正文里的注释区间 [Start, End)：Obsidian 的 %%…%% 与 HTML 的 &lt;!-- … --&gt;。
    /// 开始标记在代码里的不算；没有结束标记时一直到正文末尾（与 Obsidian、浏览器的表现一致）。
    /// </summary>
    internal static List<(int Start, int End)> HiddenComments(string body, IReadOnlyList<(int Start, int End)> codeSpans)
    {
        var result = new List<(int Start, int End)>();
        var position = 0;
        while (position < body.Length)
        {
            var percent = IndexOutsideCode(body, "%%", position, codeSpans);
            var html = IndexOutsideCode(body, "<!--", position, codeSpans);
            if (percent < 0 && html < 0) break;

            var isPercent = html < 0 || (percent >= 0 && percent < html);
            var open = isPercent ? percent : html;
            var close = isPercent ? "%%" : "-->";
            var closeAt = body.IndexOf(close, open + (isPercent ? 2 : 4), StringComparison.Ordinal);
            var end = closeAt < 0 ? body.Length : closeAt + close.Length;
            result.Add((open, end));
            position = end;
        }
        return result;
    }

    private static int IndexOutsideCode(string body, string token, int from, IReadOnlyList<(int Start, int End)> codeSpans)
    {
        for (var index = body.IndexOf(token, from, StringComparison.Ordinal); index >= 0; index = body.IndexOf(token, index + 1, StringComparison.Ordinal))
        {
            if (!codeSpans.Any(c => index >= c.Start && index <= c.End)) return index;
        }
        return -1;
    }

    /// <summary>链接的文字部分（源码原样），用于把链接降级为纯文本。</summary>
    private static string LinkText(string body, LinkInline link)
    {
        if (link.FirstChild is null || link.LastChild is null) return string.Empty;
        var start = link.FirstChild.Span.Start;
        var end = link.LastChild.Span.End;
        return start >= 0 && end >= start && end < body.Length ? body[start..(end + 1)] : string.Empty;
    }

    /// <summary>front matter 里的图片（cover / og_image）：https 地址原样保留，仓库内路径上传后换成 /media 地址。</summary>
    public static string? ResolveImageField(PostDocument document, string field, string? value, ContentLinkResolver resolver, List<SyncIssue> errors)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (SafeUrl.IsHttpUrl(value)) return value;
        if (IsExternalOrSitePath(value))
        {
            errors.Add(new SyncIssue(document.Path, field, "只支持 http(s) 地址或仓库内图片"));
            return null;
        }

        var reference = WikiEmbedTarget(value) ?? value;
        var asset = resolver.ResolveImage(document.Path, reference, out var error);
        if (asset is null) errors.Add(new SyncIssue(document.Path, field, error!));
        return asset?.Url;
    }

    /// <summary>链接改写结果：Url 为新地址（null 表示保持原样）；Unlink 表示去掉链接只保留文字。</summary>
    private readonly record struct UrlRewrite(string? Url, bool Unlink = false);

    private static UrlRewrite RewriteUrl(PostDocument document, string url, bool isImage, ContentLinkResolver resolver, List<SyncIssue> errors, List<SyncIssue> warnings)
    {
        if (IsExternalOrSitePath(url)) return default;

        if (isImage)
        {
            var asset = resolver.ResolveImage(document.Path, url, out var error);
            if (asset is null) errors.Add(new SyncIssue(document.Path, null, error!));
            return new UrlRewrite(asset?.Url);
        }

        var hash = url.IndexOf('#');
        var pathPart = hash >= 0 ? url[..hash] : url;
        if (pathPart.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || pathPart.Contains(".md?", StringComparison.OrdinalIgnoreCase))
        {
            var target = resolver.ResolvePostPath(document.Path, url);
            if (target is null)
            {
                warnings.Add(new SyncIssue(document.Path, null, $"链接 {url} 指向的文章不存在，已保留原样"));
                return default;
            }
            if (!resolver.IsPublic(target))
            {
                WarnHidden(document, target, url, warnings);
                return new UrlRewrite(null, Unlink: true);
            }
            return new UrlRewrite(PostUrl(target, hash >= 0 ? url[hash..] : null));
        }

        if (ContentLinkResolver.IsImagePath(pathPart) && resolver.ResolveImage(document.Path, url, out _) is { } linked)
            return new UrlRewrite(linked.Url);

        warnings.Add(new SyncIssue(document.Path, null, $"链接 {url} 是仓库内的相对地址，线上无法访问，已保留原样"));
        return default;
    }

    private static string? RewriteWikiLink(PostDocument document, Match match, ContentLinkResolver resolver, List<SyncIssue> errors, List<SyncIssue> warnings)
    {
        var embed = match.Groups["embed"].Success;
        var target = match.Groups["target"].Value.Trim();
        var heading = match.Groups["heading"].Success ? match.Groups["heading"].Value : null;
        var alias = match.Groups["alias"].Success ? match.Groups["alias"].Value.Trim() : null;

        if (ContentLinkResolver.IsImagePath(target))
        {
            var asset = resolver.ResolveImage(document.Path, target, out var error);
            if (asset is null)
            {
                errors.Add(new SyncIssue(document.Path, null, error!));
                return null;
            }
            var alt = EscapeLinkText(alias is { Length: > 0 } && !int.TryParse(alias, out _) ? alias : string.Empty);
            return embed ? $"![{alt}]({asset.Url})" : $"[{(alt.Length > 0 ? alt : EscapeLinkText(target))}]({asset.Url})";
        }

        var post = resolver.ResolvePostName(document.Path, target, out var ambiguous);
        if (post is null)
        {
            warnings.Add(new SyncIssue(document.Path, null, ambiguous
                ? $"[[{target}]] 匹配到多篇文章，请改用 slug 或完整路径，已保留原样"
                : $"[[{target}]] 找不到对应的文章，已保留原样"));
            return null;
        }

        if (!resolver.IsPublic(post))
        {
            // 不用目标文章的标题：只显示作者在本文里写下的文字
            WarnHidden(document, post, $"[[{target}]]", warnings);
            return EscapeLinkText(alias is { Length: > 0 } ? alias : target);
        }

        if (embed) warnings.Add(new SyncIssue(document.Path, null, $"![[{target}]] 嵌入文章不受支持，已转换为链接"));
        var text = EscapeLinkText(alias is { Length: > 0 } ? alias : post.Title);
        return $"[{text}]({PostUrl(post, heading)})";
    }

    private static void WarnHidden(PostDocument document, PostDocument target, string reference, List<SyncIssue> warnings)
        => warnings.Add(new SyncIssue(document.Path, null,
            $"{reference} 指向未公开的文章「{target.Title}」，线上暂时显示为纯文字，对方发布后自动变为链接"));

    private static string PostUrl(PostDocument post, string? fragment)
    {
        var url = $"/post/{Uri.EscapeDataString(post.Slug)}";
        if (fragment is null) return url;
        var heading = fragment.TrimStart('#').Trim();
        return heading.Length == 0 ? url : $"{url}#{Uri.EscapeDataString(Slugs.FromTitle(heading))}";
    }

    private static bool IsExternalOrSitePath(string url)
        => url.StartsWith('#') || url.StartsWith('/') || SchemeRegex().IsMatch(url);

    private static bool IsImageReference(string url) => ContentLinkResolver.IsImagePath(url.Split('?', '#')[0]);

    private static string? WikiEmbedTarget(string value)
    {
        var match = WikiLink().Match(value.Trim());
        return match.Success && match.Length == value.Trim().Length ? match.Groups["target"].Value : null;
    }

    private static string EscapeLinkText(string text) => text.Replace("[", "\\[").Replace("]", "\\]");

    [GeneratedRegex(@"(?<embed>!)?\[\[(?<target>[^\[\]\|#\r\n]+)(?:#(?<heading>[^\[\]\|\r\n]*))?(?:\|(?<alias>[^\[\]\r\n]*))?\]\]")]
    private static partial Regex WikiLink();

    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9+.-]*:")]
    private static partial Regex SchemeRegex();
}
