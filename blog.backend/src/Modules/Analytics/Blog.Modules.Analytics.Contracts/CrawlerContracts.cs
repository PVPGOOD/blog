namespace Blog.Modules.Analytics.Contracts;

/// <summary>记录一次爬虫抓取（非阻塞：进入内存队列，由后台批量写入；识别不出是爬虫时忽略）。</summary>
public interface ICrawlerLog
{
    void Record(string? userAgent, string path, int status);
}

/// <summary>单个爬虫在统计窗口内的抓取情况。</summary>
public sealed record CrawlerStat(string Crawler, string Category, int Hits, int Errors, int Paths, DateTimeOffset LastSeen);

/// <summary>某天各类爬虫的抓取次数。</summary>
public sealed record CrawlerDay(string Date, int Search, int Ai, int Social, int Seo, int Other);

public sealed record CrawlerPath(string Path, int Hits, int Crawlers, int LastStatus);

public sealed record CrawlerHitView(string Crawler, string Category, string Path, int Status, DateTimeOffset At);

public sealed record CrawlerReport(
    int Days,
    int TotalHits,
    IReadOnlyList<CrawlerStat> Crawlers,
    IReadOnlyList<CrawlerDay> Timeline,
    IReadOnlyList<CrawlerPath> TopPaths,
    IReadOnlyList<CrawlerHitView> Recent)
{
    public IReadOnlyList<CrawlerPath> TopPostPaths { get; init; } = [];
    public IReadOnlyList<CrawlerStat> HttpTools { get; init; } = [];
}

public interface ICrawlerQueries
{
    Task<CrawlerReport> ReportAsync(int days, CancellationToken ct);
}
