using Blog.BuildingBlocks.Paging;
using Blog.BuildingBlocks.Persistence;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Content.Domain;
using Blog.Modules.Content.Persistence;
using Npgsql;

namespace Blog.Modules.Content.Application;

internal sealed class PostQueries(SqlDatabase db) : IPostQueries, IPostLookup
{
    public static readonly string[] PublicSortFields = ["publishedAt", "updatedAt", "title"];
    public static readonly string[] AdminSortFields = ["updatedAt", "publishedAt", "syncedAt", "title", "status"];

    private static readonly Dictionary<string, string> PublicSortColumns = new()
    {
        ["publishedAt"] = "p.published_at",
        ["updatedAt"] = "p.updated_at",
        ["title"] = "p.title",
    };

    private static readonly Dictionary<string, string> AdminSortColumns = new()
    {
        ["updatedAt"] = "p.updated_at",
        ["publishedAt"] = "p.published_at",
        ["syncedAt"] = "p.synced_at",
        ["title"] = "p.title",
        ["status"] = "p.status",
    };

    public async Task<Paged<PostSummary>> ListPublishedAsync(PublishedPostQuery query, CancellationToken ct)
    {
        var term = query.Query?.Trim();
        var filter = new SqlFilter()
            .Where(PostRepository.PublicCondition)
            .When(!string.IsNullOrWhiteSpace(query.Category), "p.category = @category", p => p.Add("category", query.Category))
            .When(!string.IsNullOrWhiteSpace(query.Tag), "@tag = ANY(p.tags)", p => p.Add("tag", query.Tag))
            .When(query.Featured is not null, "p.featured = @featured", p => p.Add("featured", query.Featured))
            .When(!string.IsNullOrEmpty(term),
                "p.title ILIKE @pattern OR p.summary ILIKE @pattern OR p.category ILIKE @pattern OR @term = ANY(p.tags)",
                p => p.Add("pattern", SqlText.ContainsPattern(term!)).Add("term", term));

        var total = await db.ScalarAsync<int>($"SELECT count(*) FROM content.posts p {filter.Sql}", ct, filter.Apply);
        var order = SqlText.OrderBy(SortSpec.Parse(query.Sort, PublicSortFields, "-publishedAt"), PublicSortColumns, "p.published_at DESC", "p.id");
        var rows = await db.QueryAsync($"""
            SELECT {PostRepository.SummaryColumns} FROM content.posts p {filter.Sql}
            {order}
            LIMIT @limit OFFSET @offset
            """, PostRepository.Map, ct, filter.WithPage(query.Page));
        return new Paged<PostSummary>(rows.Select(p => p.ToSummary()).ToList(), query.Page.Page, query.Page.PageSize, total);
    }

    public async Task<PublicPostResult> GetPublishedAsync(string slug, CancellationToken ct)
    {
        var post = await db.QueryFirstAsync($"SELECT {PostRepository.Columns} FROM content.posts p WHERE p.slug = @slug",
            PostRepository.Map, ct, p => p.Add("slug", slug));
        if (post is null)
        {
            var target = await db.QueryFirstAsync($"""
                SELECT {PostRepository.SummaryColumns} FROM content.slug_history h
                JOIN content.posts p ON p.id = h.post_id
                WHERE h.old_slug = @slug
                """, PostRepository.Map, ct, p => p.Add("slug", slug));
            return target switch
            {
                { IsPublic: true } => new PublicPostResult(PublicPostKind.Moved, MovedToSlug: target.Slug),
                { Status: PostStatus.Removed, EverPublic: true } => new PublicPostResult(PublicPostKind.Gone),
                _ => new PublicPostResult(PublicPostKind.NotFound),
            };
        }

        if (post is { Status: PostStatus.Removed, EverPublic: true }) return new PublicPostResult(PublicPostKind.Gone);
        return post.IsPublic ? new PublicPostResult(PublicPostKind.Found, post.ToPublished()) : new PublicPostResult(PublicPostKind.NotFound);
    }

    public async Task<IReadOnlyList<ArchiveEntry>> ListArchiveAsync(CancellationToken ct)
        => await db.QueryAsync($"""
            SELECT p.id, p.slug, p.title, p.published_at FROM content.posts p
            WHERE {PostRepository.PublicCondition}
            ORDER BY p.published_at DESC, p.id
            """, r => new ArchiveEntry(r.Uuid("id"), r.Str("slug"), r.Str("title"), r.Time("published_at")), ct);

    public async Task<IReadOnlyList<TaxonomyCount>> ListCategoriesAsync(CancellationToken ct)
        => await db.QueryAsync($"""
            SELECT p.category AS name, count(*) AS count, max(p.updated_at) AS latest
            FROM content.posts p
            WHERE {PostRepository.PublicCondition} AND p.category IS NOT NULL
            GROUP BY p.category
            ORDER BY count DESC, name
            """, MapTaxonomy, ct);

    public async Task<IReadOnlyList<TaxonomyCount>> ListTagsAsync(CancellationToken ct)
        => await db.QueryAsync($"""
            SELECT t.tag AS name, count(*) AS count, max(p.updated_at) AS latest
            FROM content.posts p, unnest(p.tags) AS t(tag)
            WHERE {PostRepository.PublicCondition}
            GROUP BY t.tag
            ORDER BY count DESC, name
            """, MapTaxonomy, ct);

    public async Task<Paged<AdminPostSummary>> AdminListAsync(AdminPostQuery query, CancellationToken ct)
    {
        var term = query.Query?.Trim();
        var filter = new SqlFilter()
            .When(query.Status is not null, "p.status = @status", p => p.Add("status", query.Status?.ToString()))
            .When(query.Status is null, "p.status <> 'Removed'")
            .When(!string.IsNullOrEmpty(term), "p.title ILIKE @pattern OR p.slug ILIKE @pattern OR p.source_path ILIKE @pattern",
                p => p.Add("pattern", SqlText.ContainsPattern(term!)));

        var total = await db.ScalarAsync<int>($"SELECT count(*) FROM content.posts p {filter.Sql}", ct, filter.Apply);
        var order = SqlText.OrderBy(SortSpec.Parse(query.Sort, AdminSortFields, "-updatedAt"), AdminSortColumns, "p.updated_at DESC", "p.id");
        var rows = await db.QueryAsync($"""
            SELECT {PostRepository.SummaryColumns} FROM content.posts p {filter.Sql}
            {order}
            LIMIT @limit OFFSET @offset
            """, PostRepository.Map, ct, filter.WithPage(query.Page));
        return new Paged<AdminPostSummary>(rows.Select(p => p.ToAdminSummary()).ToList(), query.Page.Page, query.Page.PageSize, total);
    }

    public async Task<AdminPostDetail?> AdminGetAsync(Guid postId, CancellationToken ct)
        => (await PostRepository.GetAsync(db, postId, ct))?.ToAdminDetail();

    public async Task<IReadOnlyList<CategoryStat>> AdminListCategoriesAsync(CancellationToken ct)
        => await db.QueryAsync($"""
            SELECT p.category AS name,
                   count(*) AS count,
                   count(*) FILTER (WHERE {PostRepository.PublicCondition}) AS published,
                   max(p.updated_at) AS latest
            FROM content.posts p
            WHERE p.category IS NOT NULL AND p.status <> 'Removed'
            GROUP BY p.category
            ORDER BY count DESC, name
            """, r => new CategoryStat(r.Str("name"), (int)r.Long("count"), (int)r.Long("published"), r.TimeN("latest")), ct);

    public async Task<PostCounts> CountAsync(CancellationToken ct)
    {
        var groups = await db.QueryAsync("SELECT status, count(*) AS count FROM content.posts GROUP BY status",
            r => (Status: r.Enum<PostStatus>("status"), Count: (int)r.Long("count")), ct);
        int Of(PostStatus s) => groups.FirstOrDefault(g => g.Status == s).Count;
        return new PostCounts(groups.Where(g => g.Status != PostStatus.Removed).Sum(g => g.Count),
            Of(PostStatus.Published), Of(PostStatus.Draft), Of(PostStatus.Scheduled), Of(PostStatus.Removed));
    }

    public async Task<IReadOnlyList<PublishedPost>> ListLatestPublishedAsync(int limit, CancellationToken ct)
    {
        var rows = await db.QueryAsync($"""
            SELECT {PostRepository.Columns} FROM content.posts p
            WHERE {PostRepository.PublicCondition}
            ORDER BY p.published_at DESC, p.id
            LIMIT @limit
            """, PostRepository.Map, ct, p => p.Add("limit", Math.Clamp(limit, 1, 1000)));
        return rows.Select(p => p.ToPublished()).ToList();
    }

    /// <summary>
    /// 图片只要被未公开的文章（草稿、定时、紧急下线、已删除）使用、且没有被任何公开文章使用，就不对公开返回：
    /// 撤回或删除文章后，旧的图片地址随之失效。没有被文章使用的图片（如友链头像）照常返回。
    /// </summary>
    public Task<ContentAsset?> GetAssetAsync(string hash, bool includeUnpublished, CancellationToken ct)
        => db.QueryFirstAsync($"""
            SELECT a.hash, a.content_type, a.data FROM content.assets a
            WHERE a.hash = @hash AND (
                @include_unpublished
                OR EXISTS (SELECT 1 FROM content.posts p WHERE {PostRepository.PublicCondition} AND {ReferencesAsset})
                OR NOT EXISTS (SELECT 1 FROM content.posts p WHERE NOT ({PostRepository.PublicCondition}) AND {ReferencesAsset}))
            """, r => new ContentAsset(r.Str("hash"), r.Str("content_type"), r.Bytes("data")), ct,
            p => p.Add("hash", hash).Add("include_unpublished", includeUnpublished));

    private const string ReferencesAsset =
        "(strpos(p.content_md, a.hash) > 0 OR strpos(coalesce(p.cover_image_url, ''), a.hash) > 0 OR strpos(coalesce(p.og_image, ''), a.hash) > 0)";

    // ───────────── IPostLookup ─────────────

    private const string LookupSql = "SELECT p.id, p.slug, p.title, p.status, p.published_at, p.locked_at FROM content.posts p";

    public Task<PostRef?> FindBySlugAsync(string slug, CancellationToken ct)
        => db.QueryFirstAsync($"{LookupSql} WHERE p.slug = @slug", MapRef, ct, p => p.Add("slug", slug));

    public Task<PostRef?> FindByIdAsync(Guid id, CancellationToken ct)
        => db.QueryFirstAsync($"{LookupSql} WHERE p.id = @id", MapRef, ct, p => p.Add("id", id));

    public async Task<IReadOnlyDictionary<Guid, PostRef>> FindManyAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return new Dictionary<Guid, PostRef>();
        var rows = await db.QueryAsync($"{LookupSql} WHERE p.id = ANY(@ids)", MapRef, ct, p => p.Add("ids", list));
        return rows.ToDictionary(r => r.Id);
    }

    public async Task<IReadOnlySet<string>> ExistingPublishedSlugsAsync(IEnumerable<string> slugs, CancellationToken ct)
    {
        var list = slugs.Distinct().ToList();
        if (list.Count == 0) return new HashSet<string>();
        var rows = await db.QueryAsync($"""
            SELECT p.slug FROM content.posts p WHERE {PostRepository.PublicCondition} AND p.slug = ANY(@slugs)
            UNION
            SELECT h.old_slug FROM content.slug_history h JOIN content.posts p ON p.id = h.post_id
            WHERE {PostRepository.PublicCondition} AND h.old_slug = ANY(@slugs)
            """, r => r.GetString(0), ct, p => p.Add("slugs", list));
        return rows.ToHashSet();
    }

    /// <summary>锁定的文章对其他模块表现为草稿：不可评论、不计阅读量。</summary>
    private static PostRef MapRef(NpgsqlDataReader r)
    {
        var status = r.Enum<PostStatus>("status");
        if (status == PostStatus.Published && r.TimeN("locked_at") is not null) status = PostStatus.Draft;
        return new PostRef(r.Uuid("id"), r.Str("slug"), r.Str("title"), status, r.TimeN("published_at"));
    }

    private static TaxonomyCount MapTaxonomy(NpgsqlDataReader r) => new(r.Str("name"), (int)r.Long("count"), r.TimeN("latest"));
}
