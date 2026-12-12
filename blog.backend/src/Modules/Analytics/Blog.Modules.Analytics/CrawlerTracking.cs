using System.Threading.Channels;
using Blog.BuildingBlocks.Jobs;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Analytics.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Blog.Modules.Analytics;

internal sealed record CrawlerHit(string Crawler, string Category, string Path, int Status, string UserAgent, DateTimeOffset At);

/// <summary>
/// 爬虫抓取记录：请求线程只做 UA 识别并放入有界队列（满了丢弃最旧的），后台每 2 秒或攒够 200 条批量写库，
/// 不增加 SEO 接口的响应时间，数据库短暂不可用时也不影响页面。
/// </summary>
internal sealed class CrawlerHitWriter(IServiceProvider services, TimeProvider clock, ILogger<CrawlerHitWriter> logger)
    : BackgroundService, ICrawlerLog
{
    private const int BatchSize = 200;
    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(2);

    private readonly Channel<CrawlerHit> _queue = Channel.CreateBounded<CrawlerHit>(
        new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    public void Record(string? userAgent, string path, int status)
    {
        if (CrawlerCatalog.Classify(userAgent) is not { } crawler) return;
        var normalized = string.IsNullOrWhiteSpace(path) ? "/" : Hashing.Truncate(path.Trim(), 512)!;
        _queue.Writer.TryWrite(new CrawlerHit(crawler.Name, crawler.Category, normalized, status, Hashing.Truncate(userAgent, 256)!, clock.GetUtcNow()));
    }

    /// <summary>测试用：立即写入队列中已有的记录。</summary>
    internal async Task FlushPendingAsync(CancellationToken ct)
    {
        var batch = new List<CrawlerHit>();
        while (_queue.Reader.TryRead(out var hit)) batch.Add(hit);
        if (batch.Count > 0) await FlushAsync(batch, ct);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<CrawlerHit>(BatchSize);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeout.CancelAfter(FlushInterval);
                while (batch.Count < BatchSize && await _queue.Reader.WaitToReadAsync(timeout.Token))
                    while (batch.Count < BatchSize && _queue.Reader.TryRead(out var hit)) batch.Add(hit);
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                // 到了刷新间隔
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (batch.Count == 0) continue;
            try
            {
                await FlushAsync(batch, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Dropped {Count} crawler hits: {Message}", batch.Count, ex.Message);
            }
            batch.Clear();
        }
    }

    private async Task FlushAsync(List<CrawlerHit> batch, CancellationToken ct)
    {
        var db = services.GetRequiredService<SqlDatabase>();
        await using var tx = await db.BeginAsync(ct);
        foreach (var h in batch)
        {
            await tx.ExecuteAsync("""
                INSERT INTO analytics.crawler_hits (crawler, category, path, status, user_agent, created_at)
                VALUES (@crawler, @category, @path, @status, @user_agent, @created_at)
                """, ct, p => p.Add("crawler", h.Crawler).Add("category", h.Category).Add("path", h.Path)
                .Add("status", h.Status).Add("user_agent", h.UserAgent).Add("created_at", h.At));
        }
        await tx.CommitAsync(ct);
    }
}

internal sealed class CrawlerQueries(SqlDatabase db, TimeProvider clock) : ICrawlerQueries
{
    public async Task<CrawlerReport> ReportAsync(int days, CancellationToken ct)
    {
        days = Math.Clamp(days, 1, 180);
        var start = clock.GetUtcNow().UtcDateTime.Date.AddDays(-(days - 1));
        var since = new DateTimeOffset(start, TimeSpan.Zero);

        var crawlers = await db.QueryAsync("""
            SELECT crawler, max(category) AS category, count(*) AS hits,
                   count(*) FILTER (WHERE status >= 400) AS errors,
                   count(DISTINCT path) AS paths, max(created_at) AS last_seen
            FROM analytics.crawler_hits
            WHERE created_at >= @since
            GROUP BY crawler
            ORDER BY hits DESC, crawler
            """, r => new CrawlerStat(r.Str("crawler"), r.Str("category"), (int)r.Long("hits"), (int)r.Long("errors"), (int)r.Long("paths"), r.Time("last_seen")), ct,
            p => p.Add("since", since));

        var rows = await db.QueryAsync("""
            SELECT to_char((created_at AT TIME ZONE 'UTC')::date, 'YYYY-MM-DD') AS day,
                   count(*) FILTER (WHERE category = 'search') AS search,
                   count(*) FILTER (WHERE category = 'ai')     AS ai,
                   count(*) FILTER (WHERE category = 'social') AS social,
                   count(*) FILTER (WHERE category = 'seo')    AS seo,
                   count(*) FILTER (WHERE category = 'other')  AS other
            FROM analytics.crawler_hits
            WHERE created_at >= @since AND category <> 'tool'
            GROUP BY 1
            """, r => new CrawlerDay(r.Str("day"), (int)r.Long("search"), (int)r.Long("ai"), (int)r.Long("social"), (int)r.Long("seo"), (int)r.Long("other")), ct,
            p => p.Add("since", since));
        var byDay = rows.ToDictionary(r => r.Date);
        var timeline = Enumerable.Range(0, days)
            .Select(i => start.AddDays(i).ToString("yyyy-MM-dd"))
            .Select(d => byDay.TryGetValue(d, out var v) ? v : new CrawlerDay(d, 0, 0, 0, 0, 0))
            .ToList();

        var paths = await TopPathsAsync(since, postsOnly: false, ct);
        var postPaths = await TopPathsAsync(since, postsOnly: true, ct);
        var recent = await db.QueryAsync("""
            SELECT crawler, category, path, status, created_at
            FROM analytics.crawler_hits
            WHERE created_at >= @since AND category <> 'tool'
            ORDER BY created_at DESC, id DESC
            LIMIT 20
            """, r => new CrawlerHitView(r.Str("crawler"), r.Str("category"), r.Str("path"), r.Int("status"), r.Time("created_at")), ct,
            p => p.Add("since", since));

        var bots = crawlers.Where(c => c.Category != "tool").ToList();
        return new CrawlerReport(days, bots.Sum(c => c.Hits), bots, timeline, paths, recent)
        {
            TopPostPaths = postPaths,
            HttpTools = crawlers.Where(c => c.Category == "tool").ToList(),
        };
    }

    private Task<List<CrawlerPath>> TopPathsAsync(DateTimeOffset since, bool postsOnly, CancellationToken ct)
        => db.QueryAsync("""
            SELECT h.path, count(*) AS hits, count(DISTINCT h.crawler) AS crawlers,
                   (SELECT h2.status FROM analytics.crawler_hits h2
                    WHERE h2.path = h.path AND h2.created_at >= @since AND h2.category <> 'tool'
                    ORDER BY h2.created_at DESC, h2.id DESC LIMIT 1) AS last_status
            FROM analytics.crawler_hits h
            WHERE h.created_at >= @since AND h.category <> 'tool' AND (NOT @posts_only OR h.path ~ '^/post/[^/]+$')
            GROUP BY h.path
            ORDER BY hits DESC, h.path
            LIMIT 15
            """, r => new CrawlerPath(r.Str("path"), (int)r.Long("hits"), (int)r.Long("crawlers"), r.Int("last_status")), ct,
            p => p.Add("since", since).Add("posts_only", postsOnly));
}

/// <summary>爬虫明细只保留 180 天。</summary>
internal sealed class CrawlerHitRetentionJob(TimeProvider clock) : IScheduledJob
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(180);

    public string Name => "analytics.crawler-retention";
    public TimeSpan Interval => TimeSpan.FromHours(12);

    public Task RunAsync(IServiceProvider services, CancellationToken ct)
        => services.GetRequiredService<SqlDatabase>().ExecuteAsync(
            "DELETE FROM analytics.crawler_hits WHERE created_at < @threshold", ct,
            p => p.Add("threshold", clock.GetUtcNow() - Retention));
}
