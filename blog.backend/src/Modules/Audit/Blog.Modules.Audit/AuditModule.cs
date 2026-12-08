using Blog.BuildingBlocks.Context;
using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Events;
using Blog.BuildingBlocks.Modules;
using Blog.BuildingBlocks.Paging;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Audit.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Blog.Modules.Audit;

public sealed class AuditModule : IModule
{
    public string Name => "audit";

    public IReadOnlyList<PermissionDefinition> Permissions { get; } =
    [
        new(AuditPermissions.Read, "查看审计日志"),
    ];

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleSchema(configuration, "audit", typeof(AuditModule).Assembly);
        services.AddScoped<IAuditLog, AuditLog>();
        services.AddScoped<IAuditQueries, AuditQueries>();
        services.AddDomainEventHandler<IAuditableEvent, AuditableEventHandler>();
    }
}

/// <summary>只追加写入；不提供修改或删除接口。</summary>
internal sealed class AuditLog(SqlDatabase db, IRequestContext context, TimeProvider clock) : IAuditLog
{
    public async Task WriteAsync(AuditEntryInput entry, CancellationToken ct)
    {
        await db.ExecuteAsync("""
            INSERT INTO audit.entries
                (id, occurred_at, source, actor_kind, actor_id, actor_name, action, target_type, target_id, summary, status_code, method, path, ip_hash)
            VALUES
                (@id, @occurred_at, @source, @actor_kind, @actor_id, @actor_name, @action, @target_type, @target_id, @summary, @status_code, @method, @path, @ip_hash)
            """, ct, p => p
            .Add("id", Guid.NewGuid())
            .Add("occurred_at", clock.GetUtcNow())
            .Add("source", entry.Source.ToString())
            .Add("actor_kind", context.ActorKind.ToString().ToLowerInvariant())
            .Add("actor_id", context.UserId)
            .Add("actor_name", Hashing.Truncate(context.UserName, 80))
            .Add("action", Hashing.Truncate(entry.Action, 80))
            .Add("target_type", Hashing.Truncate(entry.TargetType, 40))
            .Add("target_id", Hashing.Truncate(entry.TargetId, 120))
            .Add("summary", Hashing.Truncate(entry.Summary, 300))
            .Add("status_code", entry.StatusCode)
            .Add("method", entry.Method)
            .Add("path", Hashing.Truncate(entry.Path, 512))
            .Add("ip_hash", context.IpHash));
    }
}

internal sealed class AuditableEventHandler(IAuditLog log) : IDomainEventHandler<IAuditableEvent>
{
    public Task HandleAsync(IAuditableEvent @event, CancellationToken ct)
        => log.WriteAsync(new AuditEntryInput(AuditSource.Event, @event.Action, @event.TargetType, @event.TargetId, @event.Summary, null, null, null), ct);
}

internal sealed class AuditQueries(SqlDatabase db) : IAuditQueries
{
    public async Task<Paged<AuditRecord>> ListAsync(AuditQuery query, CancellationToken ct)
    {
        var filter = new SqlFilter()
            .When(!string.IsNullOrWhiteSpace(query.Action), "action LIKE @action", p => p.Add("action", SqlText.PrefixPattern(query.Action!)))
            .When(!string.IsNullOrWhiteSpace(query.TargetType), "target_type = @target_type", p => p.Add("target_type", query.TargetType))
            .When(!string.IsNullOrWhiteSpace(query.TargetId), "target_id = @target_id", p => p.Add("target_id", query.TargetId))
            .When(query.ActorId is not null, "actor_id = @actor_id", p => p.Add("actor_id", query.ActorId));

        var total = await db.ScalarAsync<int>($"SELECT count(*) FROM audit.entries {filter.Sql}", ct, filter.Apply);
        var rows = await db.QueryAsync($"""
            SELECT id, occurred_at, source, actor_kind, actor_id, actor_name, action, target_type, target_id, summary, status_code, method, path, ip_hash
            FROM audit.entries {filter.Sql}
            ORDER BY occurred_at DESC, id
            LIMIT @limit OFFSET @offset
            """, Map, ct, filter.WithPage(query.Page));
        return new Paged<AuditRecord>(rows, query.Page.Page, query.Page.PageSize, total);
    }

    private static AuditRecord Map(NpgsqlDataReader r) => new(
        r.Uuid("id"), r.Time("occurred_at"), r.Enum<AuditSource>("source"), r.Str("actor_kind"), r.UuidN("actor_id"), r.StrN("actor_name"),
        r.Str("action"), r.StrN("target_type"), r.StrN("target_id"), r.StrN("summary"), r.IntN("status_code"),
        r.StrN("method"), r.StrN("path"), r.StrN("ip_hash"));
}
