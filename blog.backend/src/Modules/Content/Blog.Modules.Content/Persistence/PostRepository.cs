using Blog.BuildingBlocks.Persistence;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Content.Domain;
using Npgsql;

namespace Blog.Modules.Content.Persistence;

/// <summary>文章行的读写。写入只发生在同步事务、定时发布与锁定中。</summary>
internal static class PostRepository
{
    public const string Columns =
        "p.id, p.slug, p.status, p.title, p.subtitle, p.summary, p.content_md, p.content_html, p.cover_image_url, p.category, p.tags, " +
        "p.featured, p.seo_title, p.seo_description, p.og_image, p.canonical_override, p.no_index, p.reading_minutes, p.redirect_from, " +
        "p.publish_at, p.published_at, p.updated_at, p.created_at, p.source_path, p.source_commit, p.source_hash, p.synced_at, " +
        "p.removed_at, p.locked_at, p.lock_reason, p.ever_public, p.character_count";

    /// <summary>列表用：不读正文，减少传输。</summary>
    public const string SummaryColumns =
        "p.id, p.slug, p.status, p.title, p.subtitle, p.summary, '' AS content_md, '' AS content_html, p.cover_image_url, p.category, p.tags, " +
        "p.featured, p.seo_title, p.seo_description, p.og_image, p.canonical_override, p.no_index, p.reading_minutes, p.redirect_from, " +
        "p.publish_at, p.published_at, p.updated_at, p.created_at, p.source_path, p.source_commit, p.source_hash, p.synced_at, " +
        "p.removed_at, p.locked_at, p.lock_reason, p.ever_public, p.character_count";

    /// <summary>对公开页面可见的条件。</summary>
    public const string PublicCondition = "p.status = 'Published' AND p.locked_at IS NULL";

    public static Task<Post?> GetAsync(ISqlExecutor db, Guid id, CancellationToken ct)
        => db.QueryFirstAsync($"SELECT {Columns} FROM content.posts p WHERE p.id = @id", Map, ct, p => p.Add("id", id));

    public static Task<List<Post>> ListAllAsync(ISqlExecutor db, CancellationToken ct)
        => db.QueryAsync($"SELECT {Columns} FROM content.posts p", Map, ct);

    public static Task InsertAsync(ISqlExecutor db, Post post, CancellationToken ct)
        => db.ExecuteAsync("""
            INSERT INTO content.posts
                (id, slug, status, title, subtitle, summary, content_md, content_html, cover_image_url, category, tags, featured,
                 seo_title, seo_description, og_image, canonical_override, no_index, reading_minutes, redirect_from,
                 publish_at, published_at, updated_at, created_at, source_path, source_commit, source_hash, synced_at,
                 removed_at, locked_at, lock_reason, ever_public)
            VALUES
                (@id, @slug, @status, @title, @subtitle, @summary, @content_md, @content_html, @cover_image_url, @category, @tags, @featured,
                 @seo_title, @seo_description, @og_image, @canonical_override, @no_index, @reading_minutes, @redirect_from,
                 @publish_at, @published_at, @updated_at, @created_at, @source_path, @source_commit, @source_hash, @synced_at,
                 @removed_at, @locked_at, @lock_reason, @ever_public)
            """, ct, p => Bind(p, post));

    public static Task UpdateAsync(ISqlExecutor db, Post post, CancellationToken ct)
        => db.ExecuteAsync("""
            UPDATE content.posts SET
                slug = @slug, status = @status, title = @title, subtitle = @subtitle, summary = @summary, content_md = @content_md,
                content_html = @content_html, cover_image_url = @cover_image_url, category = @category, tags = @tags, featured = @featured,
                seo_title = @seo_title, seo_description = @seo_description, og_image = @og_image, canonical_override = @canonical_override,
                no_index = @no_index, reading_minutes = @reading_minutes, redirect_from = @redirect_from, publish_at = @publish_at,
                published_at = @published_at, updated_at = @updated_at, created_at = @created_at, source_path = @source_path,
                source_commit = @source_commit, source_hash = @source_hash, synced_at = @synced_at, removed_at = @removed_at,
                locked_at = @locked_at, lock_reason = @lock_reason, ever_public = @ever_public
            WHERE id = @id
            """, ct, p => Bind(p, post));

    private static SqlParams Bind(SqlParams p, Post post) => p
        .Add("id", post.Id).Add("slug", post.Slug).Add("status", post.Status.ToString()).Add("title", post.Title)
        .Add("subtitle", post.Subtitle).Add("summary", post.Summary).Add("content_md", post.ContentMd).Add("content_html", post.ContentHtml)
        .Add("cover_image_url", post.CoverImageUrl).Add("category", post.Category).Add("tags", post.Tags).Add("featured", post.Featured)
        .Add("seo_title", post.SeoTitle).Add("seo_description", post.SeoDescription).Add("og_image", post.OgImage)
        .Add("canonical_override", post.CanonicalOverride).Add("no_index", post.NoIndex).Add("reading_minutes", post.ReadingMinutes)
        .Add("redirect_from", post.RedirectFrom).Add("publish_at", post.PublishAt).Add("published_at", post.PublishedAt)
        .Add("updated_at", post.UpdatedAt).Add("created_at", post.CreatedAt).Add("source_path", post.SourcePath)
        .Add("source_commit", post.SourceCommit).Add("source_hash", post.SourceHash).Add("synced_at", post.SyncedAt)
        .Add("removed_at", post.RemovedAt).Add("locked_at", post.LockedAt).Add("lock_reason", post.LockReason)
        .Add("ever_public", post.EverPublic);

    public static Post Map(NpgsqlDataReader r) => new()
    {
        Id = r.Uuid("id"),
        Slug = r.Str("slug"),
        Status = r.Enum<PostStatus>("status"),
        Title = r.Str("title"),
        Subtitle = r.StrN("subtitle"),
        Summary = r.Str("summary"),
        ContentMd = r.Str("content_md"),
        ContentHtml = r.Str("content_html"),
        CoverImageUrl = r.StrN("cover_image_url"),
        Category = r.StrN("category"),
        Tags = r.Strings("tags"),
        Featured = r.Bool("featured"),
        SeoTitle = r.StrN("seo_title"),
        SeoDescription = r.StrN("seo_description"),
        OgImage = r.StrN("og_image"),
        CanonicalOverride = r.StrN("canonical_override"),
        NoIndex = r.Bool("no_index"),
        ReadingMinutes = r.Int("reading_minutes"),
        CharacterCount = r.Int("character_count"),
        RedirectFrom = r.Strings("redirect_from"),
        PublishAt = r.TimeN("publish_at"),
        PublishedAt = r.TimeN("published_at"),
        UpdatedAt = r.Time("updated_at"),
        CreatedAt = r.Time("created_at"),
        SourcePath = r.Str("source_path"),
        SourceCommit = r.Str("source_commit"),
        SourceHash = r.Str("source_hash"),
        SyncedAt = r.Time("synced_at"),
        RemovedAt = r.TimeN("removed_at"),
        LockedAt = r.TimeN("locked_at"),
        LockReason = r.StrN("lock_reason"),
        EverPublic = r.Bool("ever_public"),
    };
}
