using Blog.BuildingBlocks.Paging;

namespace Blog.Modules.Audit.Contracts;

public static class AuditPermissions
{
    public const string Read = "audit.read";
}

public enum AuditSource { Http, Event }

public sealed record AuditEntryInput(
    AuditSource Source,
    string Action,
    string? TargetType,
    string? TargetId,
    string? Summary,
    int? StatusCode,
    string? Method,
    string? Path);

public sealed record AuditRecord(
    Guid Id,
    DateTimeOffset OccurredAt,
    AuditSource Source,
    string ActorKind,
    Guid? ActorId,
    string? ActorName,
    string Action,
    string? TargetType,
    string? TargetId,
    string? Summary,
    int? StatusCode,
    string? Method,
    string? Path,
    string? IpHash);

public sealed record AuditQuery(string? Action, string? TargetType, string? TargetId, Guid? ActorId, PageRequest Page);

/// <summary>审计写入：记录只追加，不可修改。操作者信息从 IRequestContext 获取。</summary>
public interface IAuditLog
{
    Task WriteAsync(AuditEntryInput entry, CancellationToken ct);
}

public interface IAuditQueries
{
    Task<Paged<AuditRecord>> ListAsync(AuditQuery query, CancellationToken ct);
}
