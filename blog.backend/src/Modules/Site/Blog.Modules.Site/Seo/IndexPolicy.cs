using Blog.Modules.Site.Contracts;

namespace Blog.Modules.Site.Seo;

internal sealed record IndexDecision(bool Index, int StatusCode, string? Location, decimal Priority, DateTimeOffset? LastModified)
{
    public static IndexDecision Page(decimal priority, DateTimeOffset? lastModified) => new(true, 200, null, priority, lastModified);
    public static readonly IndexDecision NoIndex = new(false, 200, null, 0, null);
    public static readonly IndexDecision NotFound = new(false, 404, null, 0, null);
    public static readonly IndexDecision Gone = new(false, 410, null, 0, null);
    public static IndexDecision Redirect(string location) => new(false, 301, location, 0, null);
}

/// <summary>
/// 收录规则的唯一来源。页面 robots、sitemap、SEO 诊断都调用这里，因此不会互相矛盾。
/// 未列出的页面默认不收录。
/// </summary>
internal static class IndexPolicy
{
    public const int MinPostsForTagIndex = 2;

    public static IndexDecision Decide(SeoSubject subject) => subject switch
    {
        HomeSubject s => IndexDecision.Page(1.0m, s.LatestUpdatedAt),
        PostSubject { NoIndex: true } => IndexDecision.NoIndex,
        PostSubject s => IndexDecision.Page(0.8m, s.UpdatedAt),
        MovedSubject s => IndexDecision.Redirect(s.Location),
        GoneSubject => IndexDecision.Gone,
        NotFoundSubject => IndexDecision.NotFound,
        PostListSubject { HasQuery: true } => IndexDecision.NoIndex,
        PostListSubject s => IndexDecision.Page(0.7m, s.LatestUpdatedAt),
        CategoryIndexSubject s => IndexDecision.Page(0.5m, s.LatestUpdatedAt),
        CategorySubject { PostCount: 0 } => IndexDecision.NoIndex,
        CategorySubject s => IndexDecision.Page(0.6m, s.LatestUpdatedAt),
        TagIndexSubject => IndexDecision.NoIndex,
        TagSubject { PostCount: < MinPostsForTagIndex } => IndexDecision.NoIndex,
        TagSubject s => IndexDecision.Page(0.5m, s.LatestUpdatedAt),
        ArchiveSubject s => IndexDecision.Page(0.5m, s.LatestUpdatedAt),
        // 友链页允许收录：长期 noindex 的页面上的链接会逐渐不被跟随，友站也就无法经这里被发现
        StaticPageSubject { Key: "guestbook" } => IndexDecision.NoIndex,
        StaticPageSubject { Key: "links" } s => IndexDecision.Page(0.4m, s.UpdatedAt),
        StaticPageSubject s => IndexDecision.Page(0.5m, s.UpdatedAt),
        _ => IndexDecision.NoIndex,
    };
}
