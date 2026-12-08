using System.Runtime.CompilerServices;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Site.Contracts;

namespace Blog.Modules.Content.Seo;

/// <summary>向 SEO 引擎提供文章、列表、分类、标签、归档与「关于」页。</summary>
internal sealed class ContentSeoSource(IPostQueries posts, IPageService pages) : ISeoSource
{
    private static readonly string[] Prefixes = ["/post/", "/categories", "/tags"];
    private static readonly string[] ExactPaths = ["/posts", "/archives", "/about"];

    public bool CanResolve(string path)
        => ExactPaths.Contains(path) || Prefixes.Any(p => path == p || path.StartsWith(p.EndsWith('/') ? p : p + "/", StringComparison.Ordinal));

    public async Task<SeoSubject?> ResolveAsync(SeoRequest request, CancellationToken ct)
    {
        var path = request.Path;
        switch (path)
        {
            case "/posts":
                return new PostListSubject(path, request.Query.ContainsKey("q"), await LatestAsync(ct));
            case "/archives":
                return new ArchiveSubject(path, await LatestAsync(ct));
            case "/categories":
                return new CategoryIndexSubject(path, await LatestAsync(ct));
            case "/tags":
                return new TagIndexSubject(path, await LatestAsync(ct));
            case "/about":
                var about = await pages.GetAsync("about", ct);
                return about is null ? new NotFoundSubject(path) : new StaticPageSubject(path, "about", about.Title, null, about.UpdatedAt);
        }

        if (path.StartsWith("/post/", StringComparison.Ordinal))
        {
            var slug = Uri.UnescapeDataString(path[6..]);
            var result = await posts.GetPublishedAsync(slug, ct);
            return result.Kind switch
            {
                PublicPostKind.Found => ToSubject(result.Post!),
                PublicPostKind.Moved => new MovedSubject(path, $"/post/{Uri.EscapeDataString(result.MovedToSlug!)}"),
                PublicPostKind.Gone => new GoneSubject(path),
                _ => new NotFoundSubject(path),
            };
        }

        if (path.StartsWith("/categories/", StringComparison.Ordinal))
        {
            var name = Uri.UnescapeDataString(path["/categories/".Length..]);
            var category = (await posts.ListCategoriesAsync(ct)).FirstOrDefault(c => c.Name == name);
            return category is null ? new NotFoundSubject(path) : new CategorySubject(path, category.Name, category.Count, category.LatestUpdatedAt);
        }

        if (path.StartsWith("/tags/", StringComparison.Ordinal))
        {
            var name = Uri.UnescapeDataString(path["/tags/".Length..]);
            var tag = (await posts.ListTagsAsync(ct)).FirstOrDefault(t => t.Name == name);
            return tag is null ? new NotFoundSubject(path) : new TagSubject(path, tag.Name, tag.Count, tag.LatestUpdatedAt);
        }

        return null;
    }

    public async IAsyncEnumerable<SeoSubject> EnumerateAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var latest = await LatestAsync(ct);
        yield return new PostListSubject("/posts", false, latest);
        yield return new ArchiveSubject("/archives", latest);
        yield return new CategoryIndexSubject("/categories", latest);
        yield return new TagIndexSubject("/tags", latest);

        if (await pages.GetAsync("about", ct) is { } about)
            yield return new StaticPageSubject("/about", "about", about.Title, null, about.UpdatedAt);

        foreach (var category in await posts.ListCategoriesAsync(ct))
            yield return new CategorySubject($"/categories/{Uri.EscapeDataString(category.Name)}", category.Name, category.Count, category.LatestUpdatedAt);

        foreach (var tag in await posts.ListTagsAsync(ct))
            yield return new TagSubject($"/tags/{Uri.EscapeDataString(tag.Name)}", tag.Name, tag.Count, tag.LatestUpdatedAt);

        foreach (var post in await posts.ListLatestPublishedAsync(1000, ct))
            yield return ToSubject(post);
    }

    private async Task<DateTimeOffset?> LatestAsync(CancellationToken ct)
        => (await posts.ListLatestPublishedAsync(1, ct)).FirstOrDefault()?.Summary.UpdatedAt;

    private static PostSubject ToSubject(PublishedPost post)
    {
        var s = post.Summary;
        return new PostSubject(
            $"/post/{Uri.EscapeDataString(s.Slug)}", s.Id, s.Slug, s.Title, s.Summary, s.CoverImageUrl,
            s.PublishedAt ?? s.UpdatedAt, s.UpdatedAt, s.Category, s.Tags,
            post.Seo.SeoTitle, post.Seo.SeoDescription, post.Seo.OgImage, post.Seo.CanonicalOverride, post.Seo.NoIndex);
    }
}
