namespace Blog.Modules.Analytics.Contracts;

public static class AnalyticsPermissions
{
    public const string Read = "analytics.read";
}

public sealed record TrackPageViewCommand(
    string Path,
    string? Title,
    string? Referrer,
    string? UtmSource,
    string? UtmMedium,
    string? UtmCampaign,
    string? VisitorId = null,
    string? VisitIp = null);

public sealed record TrackResult(bool Recorded, bool Unique, bool Bot);

public sealed record CountByKey(string Key, int Count);

public sealed record AnalyticsOverview(
    int Days,
    int TotalViews,
    int UniqueViews,
    int UniqueVisitors,
    int BotViews,
    IReadOnlyList<CountByKey> Sources,
    IReadOnlyList<CountByKey> Devices)
{
    public int UniqueIps { get; init; }
}

public sealed record TimelinePoint(string Date, int Views, int Repeats, int Visitors);

public sealed record TopPost(Guid? PostId, string Slug, string Title, int Views, int Repeats, int Visitors)
{
    public int CrawlerHits { get; init; }
    public IReadOnlyList<SourceStat> Sources { get; init; } = [];
}

public sealed record SourceStat(string SourceType, string? SourceName, int Count);

public sealed record AnalyticsIp(string Ip, int UniqueViews, int Repeats, DateTimeOffset LastSeen, string[] UserAgents)
{
    public string? LatestPath { get; init; }
    public string? LatestSourceType { get; init; }
    public string? LatestSourceName { get; init; }
    public string? LatestUserAgent { get; init; }
}
public sealed record AnalyticsIpPage(IReadOnlyList<AnalyticsIp> Entries, bool HasMore);

public interface IAnalyticsService
{
    Task<TrackResult> TrackAsync(TrackPageViewCommand command, CancellationToken ct);
}

public interface IAnalyticsQueries
{
    Task<AnalyticsOverview> OverviewAsync(int days, CancellationToken ct);
    Task<IReadOnlyList<TimelinePoint>> TimelineAsync(int days, CancellationToken ct);
    Task<IReadOnlyList<TopPost>> TopPostsAsync(int days, int limit, CancellationToken ct);
    Task<IReadOnlyList<SourceStat>> SourcesAsync(int days, int limit, CancellationToken ct);
    Task<IReadOnlyList<CountByKey>> ReferrersAsync(int days, int limit, CancellationToken ct);
    Task<IReadOnlyList<CountByKey>> BotsAsync(int days, int limit, CancellationToken ct);
    Task<AnalyticsIpPage> VisitIpsAsync(int days, int page, CancellationToken ct);

    /// <summary>文章阅读量（独立、非爬虫浏览）。</summary>
    Task<IReadOnlyDictionary<Guid, int>> ViewCountsAsync(IEnumerable<Guid> postIds, CancellationToken ct);
    Task<int> TotalViewsAsync(CancellationToken ct);
}
