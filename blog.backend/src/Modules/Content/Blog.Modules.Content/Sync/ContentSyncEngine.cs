using System.Security.Cryptography;
using System.Text;
using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Content.Domain;
using Blog.Modules.Content.Persistence;

namespace Blog.Modules.Content.Sync;

internal enum PostChange { Added, Updated, Unchanged, Removed }

internal sealed record PlannedPost(Post Post, PostChange Change, string? PreviousSlug, bool SlugChanged);

internal sealed record SlugRedirect(string OldSlug, Guid PostId, string Origin);

/// <summary>一次同步要写入数据库的全部变更（校验失败时 Errors 非空，其余为空）。</summary>
internal sealed class SyncPlan
{
    public List<SyncIssue> Errors { get; } = [];
    public List<SyncIssue> Warnings { get; } = [];
    public List<PlannedPost> Posts { get; } = [];
    public List<SyncAsset> Assets { get; } = [];
    public List<SlugRedirect> Redirects { get; } = [];
    public List<IDomainEvent> Events { get; } = [];

    public int Count(PostChange change) => Posts.Count(p => p.Change == change);
}

/// <summary>
/// 把内容仓库的一个提交与数据库对齐（GitOps：数据库永远等于某个提交的状态）。
///
/// 规划（纯计算，便于单元测试）：
///   1. 解析 posts/ 下全部文章并逐篇校验；任何错误 → 整次同步拒绝
///   2. 全仓库校验：id / slug / redirect_from 不能重复或互相冲突
///   3. 改写图片与内部链接，渲染 HTML，计算内容哈希
///   4. 与已有文章匹配：先 id，再文件路径，最后 slug；推导状态与时间；未出现在仓库的文章标记为 Removed
/// 应用：一个事务里写入文章、图片、旧地址映射（调用方负责提交与发布事件）。
/// </summary>
internal static class ContentSyncEngine
{
    public const string AutoRedirect = "auto";
    public const string FrontMatterRedirect = "front-matter";

    public static SyncPlan Plan(ContentArchive archive, IReadOnlyList<Post> existing, string commit, DateTimeOffset now, TimeSpan defaultOffset)
    {
        var plan = new SyncPlan();

        // ── 1. 解析 ──
        var documents = new List<PostDocument>();
        var publishedPaths = existing.Where(p => p.Status != PostStatus.Removed).Select(p => p.SourcePath).ToHashSet(StringComparer.Ordinal);
        foreach (var path in archive.Paths.Where(PostDocumentParser.IsPostPath).Order(StringComparer.Ordinal))
        {
            var bytes = archive.Get(path)!;
            if (bytes.Length > Post.MaxContentLength * 4)
            {
                plan.Errors.Add(new SyncIssue(path, null, "文件过大"));
                continue;
            }
            // 空白文件（在 Obsidian 里新建了笔记还没写）不算文章，跳过；
            // 但已有文章的文件被清空时仍然报错，避免误操作把文章当成删除而下线
            if (IsBlank(bytes))
            {
                if (publishedPaths.Contains(path))
                    plan.Errors.Add(new SyncIssue(path, null, "文件是空的。要删除这篇文章请直接删除文件；否则请恢复文件内容"));
                else
                    plan.Warnings.Add(new SyncIssue(path, null, "空白文件，不是文章，已跳过"));
                continue;
            }
            if (PostDocumentParser.Parse(path, bytes, defaultOffset, plan.Errors, plan.Warnings) is { } document)
                documents.Add(document);
        }

        // ── 2. 全仓库唯一性 ──
        foreach (var group in documents.Where(d => d.Id is not null).GroupBy(d => d.Id!.Value).Where(g => g.Count() > 1))
            foreach (var d in group)
                plan.Errors.Add(new SyncIssue(d.Path, "id", $"与 {string.Join("、", group.Where(o => o != d).Select(o => o.Path))} 重复（复制文章后请重新生成 id）"));

        var slugOwners = new Dictionary<string, List<(PostDocument Doc, string Field)>>(StringComparer.Ordinal);
        foreach (var d in documents)
        {
            Claim(slugOwners, d.Slug, d, "slug");
            foreach (var old in d.RedirectFrom) Claim(slugOwners, old, d, "redirect_from");
        }
        foreach (var (slug, owners) in slugOwners.Where(kv => kv.Value.Select(o => o.Doc).Distinct().Count() > 1))
            foreach (var (doc, field) in owners)
                plan.Errors.Add(new SyncIssue(doc.Path, field,
                    $"「{slug}」已被 {string.Join("、", owners.Where(o => o.Doc != doc).Select(o => o.Doc.Path).Distinct())} 使用"));

        // ── 3. 改写与渲染 ──
        var locked = existing.Where(p => p.IsLocked).ToList();
        var resolver = new ContentLinkResolver(archive, documents, now,
            locked.Select(p => p.Id).ToHashSet(), locked.Select(p => p.SourcePath).ToHashSet(StringComparer.Ordinal));
        var rendered = new List<(PostDocument Doc, string Body, string? Cover, string? OgImage)>();
        foreach (var d in documents)
        {
            var body = MarkdownRewriter.Rewrite(d, resolver, plan.Errors, plan.Warnings);
            var cover = MarkdownRewriter.ResolveImageField(d, "cover", d.Cover, resolver, plan.Errors);
            var ogImage = MarkdownRewriter.ResolveImageField(d, "og_image", d.OgImage, resolver, plan.Errors);
            rendered.Add((d, body, cover, ogImage));
        }

        if (plan.Errors.Count > 0)
        {
            plan.Warnings.Clear();
            return plan;
        }
        plan.Assets.AddRange(resolver.Assets);

        // ── 4. 匹配与状态推导 ──
        var byId = existing.ToDictionary(p => p.Id);
        var byPath = existing.GroupBy(p => p.SourcePath, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var bySlug = existing.ToDictionary(p => p.Slug, StringComparer.Ordinal);
        var claimed = new HashSet<Guid>();
        var liveSlugs = new HashSet<string>(documents.Select(d => d.Slug), StringComparer.Ordinal);

        foreach (var (d, body, cover, ogImage) in rendered)
        {
            Post? match = null;
            if (d.Id is { } id) match = byId.GetValueOrDefault(id);
            if (d.Id is null)
            {
                match = byPath.GetValueOrDefault(d.Path) is { } samePath && !claimed.Contains(samePath.Id) ? samePath
                    : bySlug.GetValueOrDefault(d.Slug) is { } sameSlug && !claimed.Contains(sameSlug.Id) ? sameSlug
                    : null;
            }
            if (match is not null && !claimed.Add(match.Id)) match = null;

            var post = match is null ? new Post { Id = d.Id ?? Guid.NewGuid(), CreatedAt = now } : Clone(match);
            var before = match;
            var hash = ContentHash(d, body, cover, ogImage);

            post.Slug = d.Slug;
            post.Title = d.Title;
            post.Subtitle = d.Subtitle;
            post.Summary = d.Summary ?? Post.AutoSummary(body);
            if (post.Summary.Length > Post.MaxSummaryLength) post.Summary = post.Summary[..Post.MaxSummaryLength];
            post.ContentMd = body;
            if (before is null || before.SourceHash != hash) post.ContentHtml = MarkdownRenderer.RenderArticle(body);
            post.CoverImageUrl = cover;
            post.Category = d.Category;
            post.Tags = d.Tags.ToList();
            post.Featured = d.Featured;
            post.SeoTitle = d.SeoTitle;
            post.SeoDescription = d.SeoDescription;
            post.OgImage = ogImage;
            post.CanonicalOverride = d.Canonical;
            post.NoIndex = d.NoIndex;
            post.ReadingMinutes = MarkdownRenderer.EstimateReadingMinutes(body);
            post.RedirectFrom = d.RedirectFrom.ToList();
            post.SourcePath = d.Path;
            post.SourceCommit = commit;
            post.SourceHash = hash;
            post.SyncedAt = now;
            post.RemovedAt = null;

            post.Status = d.Draft ? PostStatus.Draft : d.Date is { } date && date > now ? PostStatus.Scheduled : PostStatus.Published;
            post.PublishAt = post.Status == PostStatus.Scheduled ? d.Date : null;
            post.PublishedAt = post.Status switch
            {
                PostStatus.Published => d.Date ?? before?.PublishedAt ?? now,
                PostStatus.Scheduled => null,
                _ => d.Date ?? before?.PublishedAt,
            };
            post.EverPublic = (before?.EverPublic ?? false) || post.IsPublic;
            // 创建时间：front matter 的 created；没写时用发布时间 date，再没有就是第一次同步的时间
            post.CreatedAt = d.Created ?? d.Date ?? before?.CreatedAt ?? now;
            var contentChanged = before is null || before.SourceHash != hash;
            // 最后修改时间：lastmod 改了就用它；内容变了但 lastmod 没跟着改（比如没用插件直接提交），用同步时间
            post.UpdatedAt = d.LastMod is { } lastMod && (before is null || !contentChanged || lastMod != before.UpdatedAt)
                ? lastMod
                : contentChanged ? Later(now, post.PublishedAt) : before!.UpdatedAt;
            if (post.Status == PostStatus.Published && before is null && d.LastMod is null) post.UpdatedAt = post.PublishedAt ?? now;

            var slugChanged = before is not null && before.Slug != post.Slug;
            var change = before is null ? PostChange.Added
                : contentChanged || slugChanged || before.Status != post.Status || before.SourcePath != post.SourcePath || before.RemovedAt is not null
                    || before.PublishAt != post.PublishAt || before.PublishedAt != post.PublishedAt || before.UpdatedAt != post.UpdatedAt
                    || before.CreatedAt != post.CreatedAt
                    ? PostChange.Updated
                    : PostChange.Unchanged;

            plan.Posts.Add(new PlannedPost(post, change, before?.Slug, slugChanged));
            AddEvents(plan.Events, before, post, contentChanged);

            if (slugChanged) plan.Redirects.Add(new SlugRedirect(before!.Slug, post.Id, AutoRedirect));
            foreach (var old in d.RedirectFrom) plan.Redirects.Add(new SlugRedirect(old, post.Id, FrontMatterRedirect));
        }

        // 仓库里不再存在的文章：标记为已下线（保留内容、评论与阅读量），并让出被新文章占用的 slug
        foreach (var gone in existing.Where(p => !claimed.Contains(p.Id)))
        {
            var post = Clone(gone);
            var change = PostChange.Unchanged;
            if (post.Status != PostStatus.Removed)
            {
                post.Status = PostStatus.Removed;
                post.RemovedAt = now;
                post.PublishAt = null;
                change = PostChange.Removed;
            }
            if (liveSlugs.Contains(post.Slug))
            {
                post.Slug = $"__removed-{post.Id:N}";
                if (change == PostChange.Unchanged) change = PostChange.Updated;
            }
            post.SourceCommit = gone.Status == PostStatus.Removed ? gone.SourceCommit : commit;
            post.SyncedAt = change == PostChange.Unchanged ? gone.SyncedAt : now;

            plan.Posts.Add(new PlannedPost(post, change, gone.Slug, post.Slug != gone.Slug));
            if (gone.IsPublic && change == PostChange.Removed) plan.Events.Add(new PostUnpublished(post.Id, gone.Slug, post.Title, "文件已删除"));
        }

        return plan;
    }

    /// <summary>在事务中写入规划结果。</summary>
    public static async Task ApplyAsync(SqlTransaction tx, SyncPlan plan, DateTimeOffset now, CancellationToken ct)
    {
        var existingIds = (await tx.QueryAsync("SELECT id FROM content.posts", r => r.GetGuid(0), ct)).ToHashSet();

        // slug 有唯一索引：先把要改 slug 的文章换成临时值，避免两篇文章互换 slug 时冲突
        var renamed = plan.Posts.Where(p => p.Change != PostChange.Added && p.SlugChanged).Select(p => p.Post.Id).ToList();
        if (renamed.Count > 0)
            await tx.ExecuteAsync("UPDATE content.posts SET slug = '__sync-' || replace(id::text, '-', '') WHERE id = ANY(@ids)", ct,
                p => p.Add("ids", renamed));

        foreach (var planned in plan.Posts)
        {
            switch (planned.Change)
            {
                case PostChange.Added when !existingIds.Contains(planned.Post.Id):
                    await PostRepository.InsertAsync(tx, planned.Post, ct);
                    break;
                case PostChange.Added or PostChange.Updated or PostChange.Removed:
                    await PostRepository.UpdateAsync(tx, planned.Post, ct);
                    break;
            }
        }

        var unchanged = plan.Posts.Where(p => p.Change == PostChange.Unchanged && p.Post.Status != PostStatus.Removed).Select(p => p.Post.Id).ToList();
        if (unchanged.Count > 0)
        {
            var commit = plan.Posts.First(p => p.Change == PostChange.Unchanged && p.Post.Status != PostStatus.Removed).Post.SourceCommit;
            await tx.ExecuteAsync("UPDATE content.posts SET source_commit = @commit, synced_at = @now WHERE id = ANY(@ids)", ct,
                p => p.Add("commit", commit).Add("now", now).Add("ids", unchanged));
        }

        foreach (var asset in plan.Assets)
        {
            await tx.ExecuteAsync("""
                INSERT INTO content.assets (hash, content_type, size, data, created_at, last_seen_at)
                VALUES (@hash, @content_type, @size, @data, @now, @now)
                ON CONFLICT (hash) DO UPDATE SET last_seen_at = excluded.last_seen_at
                """, ct, p => p.Add("hash", asset.Hash).Add("content_type", asset.ContentType).Add("size", asset.Data.Length)
                .Add("data", asset.Data).Add("now", now));
        }

        // 旧地址：front matter 声明的整体重建；自动记录的保留（除非旧地址又被文章当前 slug 使用）
        await tx.ExecuteAsync("DELETE FROM content.slug_history WHERE origin = @origin", ct, p => p.Add("origin", FrontMatterRedirect));
        foreach (var redirect in plan.Redirects)
        {
            await tx.ExecuteAsync("""
                INSERT INTO content.slug_history (old_slug, post_id, origin, changed_at) VALUES (@old_slug, @post_id, @origin, @now)
                ON CONFLICT (old_slug) DO UPDATE SET post_id = excluded.post_id, origin = excluded.origin, changed_at = excluded.changed_at
                """, ct, p => p.Add("old_slug", redirect.OldSlug).Add("post_id", redirect.PostId).Add("origin", redirect.Origin).Add("now", now));
        }
        await tx.ExecuteAsync("DELETE FROM content.slug_history h USING content.posts p WHERE p.slug = h.old_slug", ct);
    }

    internal static string ContentHash(PostDocument d, string body, string? cover, string? ogImage)
    {
        var builder = new StringBuilder()
            .Append(d.FrontMatterRaw).Append('\0')
            .Append(body).Append('\0')
            .Append(cover).Append('\0')
            .Append(ogImage);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()))).ToLowerInvariant();
    }

    private static void AddEvents(List<IDomainEvent> events, Post? before, Post after, bool contentChanged)
    {
        var wasPublic = before?.IsPublic ?? false;
        var isPublic = after.IsPublic;

        if (!wasPublic && isPublic) events.Add(new PostPublished(after.Id, after.Slug, after.Title));
        else if (wasPublic && !isPublic)
            events.Add(new PostUnpublished(after.Id, before!.Slug, after.Title, after.Status == PostStatus.Scheduled ? "改为定时发布" : "改为草稿"));
        else if (wasPublic && isPublic)
        {
            if (before!.Slug != after.Slug) events.Add(new PostSlugChanged(after.Id, before.Slug, after.Slug, after.Title));
            else if (contentChanged) events.Add(new PostUpdated(after.Id, after.Slug, after.Title));
        }

        if (after.Status == PostStatus.Scheduled && !after.IsLocked && (before?.Status != PostStatus.Scheduled || before.PublishAt != after.PublishAt))
            events.Add(new PostScheduled(after.Id, after.Slug, after.Title, after.PublishAt!.Value));
    }

    private static void Claim(Dictionary<string, List<(PostDocument, string)>> owners, string slug, PostDocument doc, string field)
    {
        if (!owners.TryGetValue(slug, out var list)) owners[slug] = list = [];
        list.Add((doc, field));
    }

    /// <summary>只有空白字符（含 UTF-8 BOM）。</summary>
    internal static bool IsBlank(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) bytes = bytes[3..];
        return bytes.IndexOfAnyExcept(" \t\r\n"u8) < 0;
    }

    private static DateTimeOffset Later(DateTimeOffset a, DateTimeOffset? b) => b is { } value && value > a ? value : a;

    private static Post Clone(Post p) => new()
    {
        Id = p.Id, Slug = p.Slug, Status = p.Status, Title = p.Title, Subtitle = p.Subtitle, Summary = p.Summary, ContentMd = p.ContentMd,
        ContentHtml = p.ContentHtml, CoverImageUrl = p.CoverImageUrl, Category = p.Category, Tags = p.Tags.ToList(), Featured = p.Featured,
        SeoTitle = p.SeoTitle, SeoDescription = p.SeoDescription, OgImage = p.OgImage, CanonicalOverride = p.CanonicalOverride,
        NoIndex = p.NoIndex, ReadingMinutes = p.ReadingMinutes, RedirectFrom = p.RedirectFrom.ToList(), PublishAt = p.PublishAt,
        PublishedAt = p.PublishedAt, UpdatedAt = p.UpdatedAt, CreatedAt = p.CreatedAt, SourcePath = p.SourcePath,
        SourceCommit = p.SourceCommit, SourceHash = p.SourceHash, SyncedAt = p.SyncedAt, RemovedAt = p.RemovedAt,
        LockedAt = p.LockedAt, LockReason = p.LockReason, EverPublic = p.EverPublic,
    };
}
