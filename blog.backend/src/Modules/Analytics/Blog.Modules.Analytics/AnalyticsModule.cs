using Blog.BuildingBlocks.Context;
using Blog.BuildingBlocks.Jobs;
using Blog.BuildingBlocks.Modules;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Analytics.Contracts;
using Blog.Modules.Content.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Blog.Modules.Analytics;

public sealed class AnalyticsModule : IModule
{
    public string Name => "analytics";

    public IReadOnlyList<PermissionDefinition> Permissions { get; } =
    [
        new(AnalyticsPermissions.Read, "查看流量分析"),
    ];

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleSchema(configuration, "analytics", typeof(AnalyticsModule).Assembly);
        services.AddScoped<IAnalyticsService, AnalyticsService>();
        services.AddScoped<IAnalyticsQueries, AnalyticsQueries>();
        services.AddScoped<ICrawlerQueries, CrawlerQueries>();

        // 爬虫抓取记录：同一个实例既是记录入口，也是后台批量写入器
        services.AddSingleton<CrawlerHitWriter>();
        services.AddSingleton<ICrawlerLog>(sp => sp.GetRequiredService<CrawlerHitWriter>());
        services.AddHostedService(sp => sp.GetRequiredService<CrawlerHitWriter>());
        services.AddScheduledJob<CrawlerHitRetentionJob>();
        services.AddScheduledJob<VisitDetailsRetentionJob>();
    }
}

internal sealed class AnalyticsService(SqlDatabase db, IRequestContext context, IPostLookup posts, TimeProvider clock) : IAnalyticsService
{
    private static readonly TimeSpan WriteCooldown = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan UniqueWindow = TimeSpan.FromMinutes(30);
    private static readonly string[] IgnoredPrefixes = ["/admin", "/login", "/api"];

    public async Task<TrackResult> TrackAsync(TrackPageViewCommand command, CancellationToken ct)
    {
        var path = command.Path.Trim();
        if (path.Length is 0 or > 512 || !path.StartsWith('/') || path.Contains("../")
            || IgnoredPrefixes.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            return new TrackResult(false, false, false);

        if (string.IsNullOrWhiteSpace(context.UserAgent)) return new TrackResult(false, false, true);

        var (device, isBot) = TrafficClassifier.ClassifyUserAgent(context.UserAgent);
        var source = TrafficClassifier.ClassifySource(command.Referrer, context.Host, command.UtmSource, command.UtmMedium);
        var receivedAt = clock.GetUtcNow();
        var visitorId = command.VisitorId;
        string sessionToken;
        if (visitorId is null)
        {
            // 旧前台继续可用；新前台仅在同意后发送独立的统计标识。
            sessionToken = context.AnonToken ?? Hashing.ShortHash($"{context.IpHash}:{context.UserAgent}", 24);
        }
        else
        {
            if (visitorId.Length != 34 || visitorId[1] != ':' || visitorId[0] is not ('c' or 'f' or 'm')
                || !visitorId[2..].All(Uri.IsHexDigit))
                return new TrackResult(false, false, isBot);

            var scope = visitorId[0] == 'f' ? $"{context.Host}:{receivedAt:yyyy-MM-dd}" : context.Host;
            sessionToken = Hashing.Sha256Hex($"analytics:{scope}:{visitorId.ToLowerInvariant()}");
        }

        PostRef? post = null;
        if (path.StartsWith("/post/", StringComparison.Ordinal))
        {
            var slug = Uri.UnescapeDataString(path[6..].Split('?', '#')[0]);
            if (Slugs.IsValid(slug)) post = await posts.FindBySlugAsync(slug, ct);
        }

        // 同一浏览器的多个标签页可能同时上报：锁住该标识和路径，再查重并写入。
        await using var tx = await db.BeginAsync(ct);
        await tx.ExecuteAsync("SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))", ct,
            p => p.Add("key", $"analytics:{sessionToken}:{path}"));
        var now = clock.GetUtcNow();
        var recent = await tx.QueryFirstAsync("""
            SELECT
                bool_or(created_at >= @cooldown_from) AS in_cooldown,
                bool_or(is_unique AND created_at >= @unique_from) AS seen
            FROM analytics.page_views
            WHERE session_token = @session AND path = @path AND created_at >= @unique_from
            """, r => new RecentViews(!r.IsDBNull(0) && r.GetBoolean(0), !r.IsDBNull(1) && r.GetBoolean(1)), ct, p => p
            .Add("cooldown_from", now - WriteCooldown).Add("unique_from", now - UniqueWindow)
            .Add("session", sessionToken).Add("path", path));
        if (recent?.InCooldown == true) return new TrackResult(false, false, isBot);
        var unique = recent?.Seen != true;
        var visitIp = visitorId is not null && !isBot ? command.VisitIp : null;
        var userAgent = visitIp is not null || isBot || visitorId is null
            ? Hashing.Truncate(context.UserAgent, visitIp is null ? 256 : 512)
            : null;

        await tx.ExecuteAsync("""
            INSERT INTO analytics.page_views
                (id, path, post_id, post_slug, title, referrer, source_type, source_name, utm_source, utm_medium, utm_campaign,
                 ip_hash, user_agent, device_type, is_bot, session_token, is_unique, created_at, visit_ip)
            VALUES
                (@id, @path, @post_id, @post_slug, @title, @referrer, @source_type, @source_name, @utm_source, @utm_medium, @utm_campaign,
                 @ip_hash, @user_agent, @device_type, @is_bot, @session_token, @is_unique, @created_at, CAST(@visit_ip AS inet))
            """, ct, p => p
            .Add("id", Guid.NewGuid()).Add("path", path).Add("post_id", post?.Id).Add("post_slug", post?.Slug)
            .Add("title", Hashing.Truncate(command.Title, 200)).Add("referrer", Hashing.Truncate(command.Referrer, 1024))
            .Add("source_type", source.Type).Add("source_name", source.Name)
            .Add("utm_source", Hashing.Truncate(command.UtmSource, 80)).Add("utm_medium", Hashing.Truncate(command.UtmMedium, 80))
            .Add("utm_campaign", Hashing.Truncate(command.UtmCampaign, 80))
            .Add("ip_hash", visitorId is null ? context.IpHash : null)
            .Add("visit_ip", visitIp).Add("user_agent", userAgent).Add("device_type", device)
            .Add("is_bot", isBot).Add("session_token", sessionToken).Add("is_unique", unique).Add("created_at", now));

        if (unique && !isBot && post is { Status: PostStatus.Published })
        {
            await tx.ExecuteAsync("""
                INSERT INTO analytics.post_view_counters (post_id, views) VALUES (@post_id, 1)
                ON CONFLICT (post_id) DO UPDATE SET views = post_view_counters.views + 1
                """, ct, p => p.Add("post_id", post.Id));
        }
        await tx.CommitAsync(ct);

        return new TrackResult(true, unique, isBot);
    }

    private sealed record RecentViews(bool InCooldown, bool Seen);
}

internal sealed class AnalyticsQueries(SqlDatabase db, IPostLookup posts, TimeProvider clock) : IAnalyticsQueries
{
    public async Task<AnalyticsIpPage> VisitIpsAsync(int days, int page, CancellationToken ct)
    {
        const int pageSize = 25;
        var since = clock.GetUtcNow().AddDays(-Math.Clamp(days, 1, VisitDetailsRetentionJob.RetentionDays));
        var offset = (Math.Clamp(page, 1, 1000) - 1) * pageSize;
        var rows = await db.QueryAsync("""
            WITH ranked_ips AS (
                SELECT visit_ip, count(*) FILTER (WHERE is_unique) AS views,
                       count(*) FILTER (WHERE NOT is_unique) AS repeats, max(created_at) AS last_seen
                FROM analytics.page_views
                WHERE visit_ip IS NOT NULL AND created_at >= @since
                GROUP BY visit_ip
                ORDER BY last_seen DESC, visit_ip
                LIMIT @limit OFFSET @offset
            )
            SELECT host(ip.visit_ip) AS address, ip.views, ip.repeats, ip.last_seen, ARRAY(
                SELECT user_agent FROM analytics.page_views AS recent
                WHERE recent.visit_ip = ip.visit_ip AND recent.created_at >= @since AND user_agent IS NOT NULL
                GROUP BY user_agent ORDER BY max(created_at) DESC, user_agent LIMIT 5
            ) AS agents, latest.path, latest.source_type, latest.source_name, latest.user_agent
            FROM ranked_ips AS ip
            JOIN LATERAL (
                SELECT path, source_type, source_name, user_agent
                FROM analytics.page_views
                WHERE visit_ip = ip.visit_ip AND created_at >= @since
                ORDER BY created_at DESC, id DESC LIMIT 1
            ) AS latest ON true
            ORDER BY ip.last_seen DESC, ip.visit_ip
            """, r => new AnalyticsIp(r.Str("address"), (int)r.Long("views"), (int)r.Long("repeats"),
            r.Time("last_seen"), r.GetFieldValue<string[]>(4))
            {
                LatestPath = r.Str("path"),
                LatestSourceType = r.Str("source_type"),
                LatestSourceName = r.StrN("source_name"),
                LatestUserAgent = r.StrN("user_agent"),
            }, ct,
            p => p.Add("since", since).Add("limit", pageSize + 1).Add("offset", offset));
        return new AnalyticsIpPage(rows.Take(pageSize).ToList(), rows.Count > pageSize);
    }

    public async Task<AnalyticsOverview> OverviewAsync(int days, CancellationToken ct)
    {
        days = Math.Clamp(days, 1, 365);
        var now = clock.GetUtcNow();
        var since = now.AddDays(-days);
        var ipSince = now.AddDays(-Math.Min(days, VisitDetailsRetentionJob.RetentionDays));

        var totals = await db.QueryFirstAsync("""
            SELECT
                count(*) FILTER (WHERE NOT is_bot)                    AS total,
                count(*) FILTER (WHERE NOT is_bot AND is_unique)      AS unique_views,
                count(DISTINCT session_token) FILTER (WHERE NOT is_bot) AS visitors,
                count(*) FILTER (WHERE is_bot)                        AS bots,
                count(DISTINCT visit_ip) FILTER (WHERE NOT is_bot AND created_at >= @ip_since) AS unique_ips
            FROM analytics.page_views
            WHERE created_at >= @since
            """, r => new Totals(r.Long("total"), r.Long("unique_views"), r.Long("visitors"), r.Long("bots"), r.Long("unique_ips")), ct,
            p => p.Add("since", since).Add("ip_since", ipSince));

        var sources = await CountByAsync("source_type", since, ct);
        var devices = await CountByAsync("device_type", since, ct);
        return new AnalyticsOverview(days, (int)totals!.Total, (int)totals.Unique, (int)totals.Visitors, (int)totals.Bots, sources, devices)
        {
            UniqueIps = (int)totals.UniqueIps,
        };
    }

    /// <summary>独立浏览按列分组计数；列名只能是代码常量。</summary>
    private Task<List<CountByKey>> CountByAsync(string column, DateTimeOffset since, CancellationToken ct)
        => db.QueryAsync($"""
            SELECT {column} AS key, count(*) AS count
            FROM analytics.page_views
            WHERE created_at >= @since AND NOT is_bot AND is_unique
            GROUP BY {column}
            ORDER BY count DESC, key
            """, r => new CountByKey(r.Str("key"), (int)r.Long("count")), ct, p => p.Add("since", since));

    public async Task<IReadOnlyList<TimelinePoint>> TimelineAsync(int days, CancellationToken ct)
    {
        days = Math.Clamp(days, 1, 365);
        var start = clock.GetUtcNow().UtcDateTime.Date.AddDays(-(days - 1));
        var since = new DateTimeOffset(start, TimeSpan.Zero);

        var rows = await db.QueryAsync("""
            SELECT
                to_char((created_at AT TIME ZONE 'UTC')::date, 'YYYY-MM-DD') AS day,
                count(*) FILTER (WHERE is_unique)     AS views,
                count(*) FILTER (WHERE NOT is_unique) AS repeats,
                count(DISTINCT session_token)         AS visitors
            FROM analytics.page_views
            WHERE created_at >= @since AND NOT is_bot
            GROUP BY 1
            """, r => new TimelinePoint(r.Str("day"), (int)r.Long("views"), (int)r.Long("repeats"), (int)r.Long("visitors")), ct,
            p => p.Add("since", since));

        var byDay = rows.ToDictionary(r => r.Date);
        return Enumerable.Range(0, days)
            .Select(i => start.AddDays(i).ToString("yyyy-MM-dd"))
            .Select(day => byDay.TryGetValue(day, out var point) ? point : new TimelinePoint(day, 0, 0, 0))
            .ToList();
    }

    public async Task<IReadOnlyList<TopPost>> TopPostsAsync(int days, int limit, CancellationToken ct)
    {
        days = Math.Clamp(days, 1, 365);
        limit = Math.Clamp(limit, 1, 100);
        var since = clock.GetUtcNow().AddDays(-days);

        var rows = await db.QueryAsync("""
            SELECT
                post_id,
                max(post_slug)                        AS slug,
                count(*) FILTER (WHERE is_unique)     AS views,
                count(*) FILTER (WHERE NOT is_unique) AS repeats,
                count(DISTINCT session_token)         AS visitors
            FROM analytics.page_views
            WHERE created_at >= @since AND NOT is_bot AND post_id IS NOT NULL
            GROUP BY post_id
            ORDER BY views DESC, post_id
            LIMIT @limit
            """, r => new TopRow(r.Uuid("post_id"), r.StrN("slug"), (int)r.Long("views"), (int)r.Long("repeats"), (int)r.Long("visitors")), ct,
            p => p.Add("since", since).Add("limit", limit));

        if (rows.Count == 0) return [];
        var ids = rows.Select(row => row.PostId).ToArray();
        var refs = await posts.FindManyAsync(ids, ct);
        var ranked = rows.Select(row => refs.TryGetValue(row.PostId, out var post)
            ? new TopPost(row.PostId, post.Slug, post.Title, row.Views, row.Repeats, row.Visitors)
            : new TopPost(row.PostId, row.Slug ?? string.Empty, row.Slug ?? "（已删除）", row.Views, row.Repeats, row.Visitors)).ToList();

        var sources = await db.QueryAsync("""
            SELECT post_id, source_type, source_name, count
            FROM (
                SELECT post_id, source_type, source_name, count(*) AS count,
                       row_number() OVER (PARTITION BY post_id ORDER BY count(*) DESC, source_type, source_name) AS rank
                FROM analytics.page_views
                WHERE created_at >= @since AND NOT is_bot AND is_unique AND post_id = ANY(@ids)
                GROUP BY post_id, source_type, source_name
            ) AS ranked_sources
            WHERE rank <= 5
            ORDER BY post_id, rank
            """, r => (PostId: r.Uuid("post_id"), Source: new SourceStat(r.Str("source_type"), r.StrN("source_name"), (int)r.Long("count"))),
            ct, p => p.Add("since", since).Add("ids", ids));
        var byPost = sources.ToLookup(row => row.PostId, row => row.Source);

        var paths = ranked.Select(post => "/post/" + Uri.EscapeDataString(post.Slug)).ToArray();
        var crawls = await db.QueryAsync("""
            SELECT path, count(*) AS hits
            FROM analytics.crawler_hits
            WHERE created_at >= @since AND category <> 'tool' AND path = ANY(@paths)
            GROUP BY path
            """, r => (Path: r.Str("path"), Hits: (int)r.Long("hits")), ct,
            p => p.Add("since", since).Add("paths", paths));
        var byPath = crawls.ToDictionary(row => row.Path, row => row.Hits);
        return ranked.Select((post, index) => post with
        {
            Sources = byPost[post.PostId!.Value].ToList(),
            CrawlerHits = byPath.GetValueOrDefault(paths[index]),
        }).ToList();
    }

    public async Task<IReadOnlyList<SourceStat>> SourcesAsync(int days, int limit, CancellationToken ct)
        => await db.QueryAsync("""
            SELECT source_type, source_name, count(*) AS count
            FROM analytics.page_views
            WHERE created_at >= @since AND NOT is_bot
            GROUP BY source_type, source_name
            ORDER BY count DESC, source_type, source_name
            LIMIT @limit
            """, r => new SourceStat(r.Str("source_type"), r.StrN("source_name"), (int)r.Long("count")), ct,
            p => p.Add("since", Since(days)).Add("limit", Math.Clamp(limit, 1, 100)));

    public async Task<IReadOnlyList<CountByKey>> ReferrersAsync(int days, int limit, CancellationToken ct)
        => await db.QueryAsync("""
            SELECT referrer AS key, count(*) AS count
            FROM analytics.page_views
            WHERE created_at >= @since AND NOT is_bot AND referrer IS NOT NULL AND source_type <> 'internal'
            GROUP BY referrer
            ORDER BY count DESC, key
            LIMIT @limit
            """, r => new CountByKey(r.Str("key"), (int)r.Long("count")), ct,
            p => p.Add("since", Since(days)).Add("limit", Math.Clamp(limit, 1, 100)));

    public async Task<IReadOnlyList<CountByKey>> BotsAsync(int days, int limit, CancellationToken ct)
        => await db.QueryAsync("""
            SELECT left(user_agent, 60) AS key, count(*) AS count
            FROM analytics.page_views
            WHERE created_at >= @since AND is_bot AND user_agent IS NOT NULL
            GROUP BY 1
            ORDER BY count DESC, key
            LIMIT @limit
            """, r => new CountByKey(r.Str("key"), (int)r.Long("count")), ct,
            p => p.Add("since", Since(days)).Add("limit", Math.Clamp(limit, 1, 100)));

    public async Task<IReadOnlyDictionary<Guid, int>> ViewCountsAsync(IEnumerable<Guid> postIds, CancellationToken ct)
    {
        var ids = postIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, int>();
        var rows = await db.QueryAsync("SELECT post_id, views FROM analytics.post_view_counters WHERE post_id = ANY(@ids)",
            r => (Id: r.Uuid("post_id"), Views: r.Int("views")), ct, p => p.Add("ids", ids));
        return rows.ToDictionary(r => r.Id, r => r.Views);
    }

    public async Task<int> TotalViewsAsync(CancellationToken ct)
        => (int)await db.ScalarAsync<long>("SELECT coalesce(sum(views), 0) FROM analytics.post_view_counters", ct);

    private DateTimeOffset Since(int days) => clock.GetUtcNow().AddDays(-Math.Clamp(days, 1, 365));

    private sealed record Totals(long Total, long Unique, long Visitors, long Bots, long UniqueIps);

    private sealed record TopRow(Guid PostId, string? Slug, int Views, int Repeats, int Visitors);
}
