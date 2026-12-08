using System.Text;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Content.Domain;

namespace Blog.Modules.Content.Sync;

/// <summary>仓库中一篇文章解析后的内容（图片与内部链接尚未改写）。</summary>
internal sealed record PostDocument(
    string Path,
    Guid? Id,
    string Title,
    string Slug,
    bool SlugExplicit,
    DateTimeOffset? Date,
    DateTimeOffset? LastMod,
    DateTimeOffset? Created,
    bool Draft,
    string? Category,
    IReadOnlyList<string> Tags,
    string? Summary,
    string? Subtitle,
    string? Cover,
    bool Featured,
    bool NoIndex,
    string? SeoTitle,
    string? SeoDescription,
    string? OgImage,
    string? Canonical,
    IReadOnlyList<string> RedirectFrom,
    string FrontMatterRaw,
    string Body)
{
    /// <summary>文件名（不含扩展名），用于 [[wikilink]] 匹配。</summary>
    public string FileStem => System.IO.Path.GetFileNameWithoutExtension(Path);
}

/// <summary>
/// 内容仓库的约定与单篇文章校验。规则与 Obsidian 插件 Blog（myblog） 的「检查当前文章」保持一致。
/// </summary>
internal static class PostDocumentParser
{
    public const string PostsDirectory = "posts/";

    /// <summary>草稿文件夹：这里的文件不管 draft 写的是什么，一律按草稿处理（不会发布）。</summary>
    public const string DraftsDirectory = "posts/drafts/";

    public static bool IsInDraftsFolder(string path) => path.StartsWith(DraftsDirectory, StringComparison.OrdinalIgnoreCase);

    /// <summary>front matter 中认识的字段；Obsidian 自己写入的字段静默忽略。</summary>
    private static readonly HashSet<string> KnownFields =
    [
        "id", "title", "slug", "date", "lastmod", "created", "draft", "category", "categories", "tags", "summary", "description", "subtitle",
        "cover", "image", "featured", "noindex", "seo_title", "seo_description", "og_image", "canonical", "redirect_from",
    ];

    private static readonly HashSet<string> IgnoredFields = ["aliases", "cssclasses", "cssclass", "publish"];

    /// <summary>仓库里哪些文件是文章：posts/ 下的 .md，路径中任何一段以 _ 开头或名为 assets 的除外。</summary>
    public static bool IsPostPath(string path)
        => path.StartsWith(PostsDirectory, StringComparison.Ordinal)
           && path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
           && !path.Split('/').Any(segment => segment.StartsWith('_') || segment.Equals("assets", StringComparison.OrdinalIgnoreCase));

    public static PostDocument? Parse(string path, byte[] bytes, TimeSpan defaultOffset, List<SyncIssue> errors, List<SyncIssue> warnings)
    {
        var errorCount = errors.Count;
        void Error(string? field, string message) => errors.Add(new SyncIssue(path, field, message));
        void Warn(string? field, string message) => warnings.Add(new SyncIssue(path, field, message));

        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            Error(null, "文件不是 UTF-8 编码");
            return null;
        }

        // 多台设备改同一处后合并留下的标记：在 front matter 里只会报出难懂的 YAML 错误，在正文里会被原样发布，所以先于解析单独报告
        if (FindConflictMarker(text) is { } conflictLine)
        {
            Error(null, $"第 {conflictLine} 行起有未解决的 Git 冲突（<<<<<<< / ======= / >>>>>>> 标记）：保留需要的内容、删掉这些标记后再提交");
            return null;
        }

        var frontMatter = FrontMatter.Parse(text, out var body, out var parseError);
        if (parseError is not null)
        {
            Error(null, parseError);
            return null;
        }
        if (frontMatter is null)
        {
            Error(null, "缺少 front matter（文件开头用 --- 包起来的属性，至少需要 title）");
            return null;
        }

        string? Text(string key, int max)
        {
            var value = frontMatter.String(key, out var e);
            if (e is not null) Error(key, e);
            if (value is { } v && v.Length > max) Error(key, $"最多 {max} 个字符");
            return value;
        }

        bool Flag(string key)
        {
            var value = frontMatter.Bool(key, out var e);
            if (e is not null) Error(key, e);
            return value ?? false;
        }

        foreach (var key in frontMatter.Keys)
        {
            if (!KnownFields.Contains(key) && !IgnoredFields.Contains(key)) Warn(key, "未知字段，已忽略");
        }

        var title = Text("title", Post.MaxTitleLength);
        if (title is null) Error("title", "必填");

        Guid? id = null;
        if (Text("id", 64) is { } idText)
        {
            if (Guid.TryParse(idText, out var parsed) && parsed != Guid.Empty) id = parsed;
            else Error("id", "必须是 UUID（例如 3f2c9a6e-1b7d-4c1e-9a52-6d0f8e2b4a17）");
        }
        else
        {
            Warn("id", "未填写：改 slug 或文件名后，评论和阅读量可能无法与文章关联");
        }

        var slugText = Text("slug", Slugs.MaxLength);
        var slug = slugText ?? (title is null ? string.Empty : Slugs.FromTitle(title));
        if (slugText is not null && !Slugs.IsValid(slugText))
            Error("slug", "只能包含字母、数字、中文、- 和 _");
        else if (slugText is null && title is not null)
            Warn("slug", $"未填写，按标题生成为「{slug}」，建议显式填写");

        var date = frontMatter.Date("date", defaultOffset, out var dateError);
        if (dateError is not null) Error("date", dateError);
        var lastMod = frontMatter.Date("lastmod", defaultOffset, out var lastModError);
        if (lastModError is not null) Error("lastmod", lastModError);
        var created = frontMatter.Date("created", defaultOffset, out var createdError);
        if (createdError is not null) Error("created", createdError);

        var category = Text("category", Post.MaxCategoryLength);
        if (category is null && frontMatter.List("categories", out var categoriesError) is { Count: > 0 } categories)
        {
            if (categoriesError is not null) Error("categories", categoriesError);
            category = categories[0];
            if (categories.Count > 1) Warn("categories", "只支持一个分类，已使用第一个");
            if (category.Length > Post.MaxCategoryLength) Error("categories", $"分类最多 {Post.MaxCategoryLength} 个字符");
        }

        var tags = frontMatter.List("tags", out var tagsError) ?? [];
        if (tagsError is not null) Error("tags", tagsError);
        tags = tags.Select(t => t.TrimStart('#')).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (tags.Count > Post.MaxTags) Error("tags", $"最多 {Post.MaxTags} 个");
        if (tags.Any(t => t.Length > Post.MaxTagLength || t.Contains(','))) Error("tags", $"每个标签最多 {Post.MaxTagLength} 个字符，且不能包含逗号");

        var summary = Text("summary", Post.MaxSummaryLength) ?? Text("description", Post.MaxSummaryLength);
        var subtitle = Text("subtitle", Post.MaxSubtitleLength);
        var cover = Text("cover", 512) ?? Text("image", 512);
        var seoTitle = Text("seo_title", 200);
        var seoDescription = Text("seo_description", 500);
        var ogImage = Text("og_image", 512);
        var canonical = Text("canonical", 512);
        if (canonical is not null && !SafeUrl.IsHttpUrl(canonical)) Error("canonical", "必须是 http(s) 地址");

        var redirects = new List<string>();
        var redirectList = frontMatter.List("redirect_from", out var redirectError) ?? [];
        foreach (var raw in redirectList)
        {
            var old = raw.Trim().TrimEnd('/');
            if (old.StartsWith("/post/", StringComparison.Ordinal)) old = old[6..];
            old = Uri.UnescapeDataString(old);
            if (!Slugs.IsValid(old)) Error("redirect_from", $"「{raw}」不是合法的 slug");
            else if (old != slug) redirects.Add(old);
        }
        if (redirectError is not null) Error("redirect_from", redirectError);
        if (redirects.Count > Post.MaxRedirects) Error("redirect_from", $"最多 {Post.MaxRedirects} 个");

        if (body.Length > Post.MaxContentLength) Error(null, $"正文最多 {Post.MaxContentLength} 个字符");

        var draft = Flag("draft");
        if (IsInDraftsFolder(path))
        {
            if (frontMatter.Bool("draft", out _) == false)
                Warn("draft", "文件在 posts/drafts/ 里，按草稿处理；要发布请移到其他文件夹（Blog「发布当前文章」会自动移动）");
            draft = true;
        }
        var featured = Flag("featured");
        var noIndex = Flag("noindex");

        if (errors.Count > errorCount || title is null) return null;

        return new PostDocument(path, id, title, slug, slugText is not null, date, lastMod, created, draft, category, tags, summary, subtitle, cover,
            featured, noIndex, seoTitle, seoDescription, ogImage, canonical, redirects.Distinct(StringComparer.Ordinal).ToList(),
            frontMatter.Raw, body);
    }

    /// <summary>
    /// 未解决的 Git 冲突：代码块外先后出现以 <c>&lt;&lt;&lt;&lt;&lt;&lt;&lt;</c> 与 <c>&gt;&gt;&gt;&gt;&gt;&gt;&gt;</c> 开头的行时，返回前者的行号（从 1 开始）。
    /// 单独的 <c>=======</c> 是合法的 Markdown 标题下划线，代码块里的标记是文章内容（例如讲 Git 的文章），都不算。
    /// 规则与 Blog 插件的 findConflictMarker 一致。
    /// </summary>
    internal static int? FindConflictMarker(string text)
    {
        int? start = null;
        var fence = '\0';
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            var trimmed = line.TrimStart(' ');
            if (line.Length - trimmed.Length <= 3 && (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal)))
            {
                if (fence == '\0') fence = trimmed[0];
                else if (trimmed[0] == fence) fence = '\0';
                continue;
            }
            if (fence != '\0') continue;
            if (IsMarker(line, '<')) start ??= i + 1;
            else if (start is not null && IsMarker(line, '>')) return start;
        }
        return null;

        static bool IsMarker(string line, char c) => line.Length >= 7 && line.AsSpan(0, 7).IndexOfAnyExcept(c) < 0 && (line.Length == 7 || line[7] == ' ');
    }
}
