using Blog.BuildingBlocks.Jobs;
using Blog.BuildingBlocks.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Blog.Modules.Analytics;

internal sealed class VisitDetailsRetentionJob(TimeProvider clock) : IScheduledJob
{
    public const int RetentionDays = 7;
    public string Name => "analytics.visit-details-retention";
    public TimeSpan Interval => TimeSpan.FromHours(1);

    public Task RunAsync(IServiceProvider services, CancellationToken ct)
        => services.GetRequiredService<SqlDatabase>().ExecuteAsync("""
            UPDATE analytics.page_views SET visit_ip = NULL, user_agent = NULL
            WHERE visit_ip IS NOT NULL AND created_at < @threshold
            """, ct, p => p.Add("threshold", clock.GetUtcNow().AddDays(-RetentionDays)));
}
