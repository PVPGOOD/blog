using Blog.BuildingBlocks.Events;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Results;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Content.Domain;
using Npgsql;

namespace Blog.Modules.Content.Application;

internal sealed class PageService(SqlDatabase db, IEventPublisher events, TimeProvider clock) : IPageService
{
    public const int MaxContentLength = 100_000;

    private const string Columns = "key, title, content_md, content_html, created_at, updated_at, version";

    public async Task<PageView?> GetAsync(string key, CancellationToken ct)
        => await db.QueryFirstAsync($"SELECT {Columns} FROM content.pages WHERE key = @key", MapView, ct, p => p.Add("key", key));

    public async Task<IReadOnlyList<PageView>> ListAsync(CancellationToken ct)
        => await db.QueryAsync($"SELECT {Columns} FROM content.pages ORDER BY key", MapView, ct);

    public async Task<Result<PageView>> UpsertAsync(string key, string title, string contentMd, long? expectedVersion, CancellationToken ct)
    {
        if (!Slugs.IsValidKey(key)) return Error.Validation("content.invalid-page-key", "Page key may only contain a-z, 0-9 and '-'.");
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200) return Error.Validation("content.invalid-title", "Title must be 1-200 characters.");
        if (contentMd.Length > MaxContentLength) return Error.Validation("content.invalid-content", $"Content must be at most {MaxContentLength} characters.");

        var now = clock.GetUtcNow();
        var existing = await db.QueryFirstAsync($"SELECT {Columns} FROM content.pages WHERE key = @key", MapPage, ct, p => p.Add("key", key));
        if (existing is not null && expectedVersion is { } expected && expected != existing.Version)
            return Error.VersionMismatch();

        var page = existing ?? new Page { Key = key, CreatedAt = now };
        page.Update(title, contentMd, now);

        if (existing is null)
        {
            page.Version = 1;
            await InsertAsync(db, page, ct);
        }
        else
        {
            var affected = await db.ExecuteAsync("""
                UPDATE content.pages SET title = @title, content_md = @content_md, content_html = @content_html, updated_at = @updated_at,
                    version = version + 1
                WHERE key = @key AND version = @version
                """, ct, p => p.Add("key", page.Key).Add("title", page.Title).Add("content_md", page.ContentMd)
                .Add("content_html", page.ContentHtml).Add("updated_at", page.UpdatedAt).Add("version", page.Version));
            if (affected == 0) return Error.VersionMismatch();
            page.Version++;
        }

        await events.PublishAsync(page.DequeueEvents(), ct);
        return ToView(page);
    }

    /// <summary>插入单页；key 已存在时不覆盖（返回 false）。</summary>
    internal static async Task<bool> InsertAsync(ISqlExecutor db, Page page, CancellationToken ct)
        => await db.ExecuteAsync($"""
            INSERT INTO content.pages ({Columns})
            VALUES (@key, @title, @content_md, @content_html, @created_at, @updated_at, @version)
            ON CONFLICT (key) DO NOTHING
            """, ct, p => p.Add("key", page.Key).Add("title", page.Title).Add("content_md", page.ContentMd)
            .Add("content_html", page.ContentHtml).Add("created_at", page.CreatedAt).Add("updated_at", page.UpdatedAt)
            .Add("version", page.Version)) > 0;

    private static Page MapPage(NpgsqlDataReader r) => new()
    {
        Key = r.Str("key"),
        Title = r.Str("title"),
        ContentMd = r.Str("content_md"),
        ContentHtml = r.Str("content_html"),
        CreatedAt = r.Time("created_at"),
        UpdatedAt = r.Time("updated_at"),
        Version = r.Long("version"),
    };

    private static PageView MapView(NpgsqlDataReader r) => ToView(MapPage(r));

    private static PageView ToView(Page p) => new(p.Key, p.Title, p.ContentMd, p.ContentHtml, p.UpdatedAt, p.Version);
}
