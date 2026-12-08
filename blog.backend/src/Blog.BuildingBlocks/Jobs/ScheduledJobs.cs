using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Blog.BuildingBlocks.Jobs;

/// <summary>定时任务。实现类注册为单例，每次执行在新的 DI scope 中运行。</summary>
public interface IScheduledJob
{
    string Name { get; }
    TimeSpan Interval { get; }
    Task RunAsync(IServiceProvider services, CancellationToken ct);
}

public static class ScheduledJobServiceCollectionExtensions
{
    public static IServiceCollection AddScheduledJob<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TJob>(this IServiceCollection services) where TJob : class, IScheduledJob
    {
        services.AddSingleton<IScheduledJob, TJob>();
        return services;
    }
}

/// <summary>
/// 执行所有定时任务。每个任务执行前获取 PostgreSQL advisory lock，
/// 多实例部署时同一任务同一时刻只会在一个实例上运行。
/// </summary>
public sealed class ScheduledJobRunner(
    IServiceProvider services,
    IEnumerable<IScheduledJob> jobs,
    NpgsqlDataSource dataSource,
    ILogger<ScheduledJobRunner> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => Task.WhenAll(jobs.Select(job => RunLoopAsync(job, stoppingToken)));

    private async Task RunLoopAsync(IScheduledJob job, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(job.Interval);
        do
        {
            try
            {
                await RunOnceAsync(job, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Scheduled job {Job} failed", job.Name);
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    private async Task RunOnceAsync(IScheduledJob job, CancellationToken ct)
    {
        // advisory lock 绑定在连接上：整个任务期间持有同一个连接
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        await using (var acquire = new NpgsqlCommand("SELECT pg_try_advisory_lock(hashtext(@name))", connection))
        {
            acquire.Parameters.AddWithValue("name", job.Name);
            if (await acquire.ExecuteScalarAsync(ct) is not true) return;
        }

        try
        {
            await using var scope = services.CreateAsyncScope();
            await job.RunAsync(scope.ServiceProvider, ct);
        }
        finally
        {
            await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(hashtext(@name))", connection);
            release.Parameters.AddWithValue("name", job.Name);
            await release.ExecuteScalarAsync(CancellationToken.None);
        }
    }
}
