namespace Blog.BuildingBlocks.Domain;

/// <summary>领域事件标记。事件在事务提交后由 <see cref="Events.IEventPublisher"/> 分发。</summary>
public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}

/// <summary>
/// 可审计事件：Audit 模块只订阅这个接口，因此不需要引用任何业务模块。
/// </summary>
public interface IAuditableEvent : IDomainEvent
{
    string Action { get; }
    string TargetType { get; }
    string TargetId { get; }
    string? Summary { get; }
}

/// <summary>聚合根：收集领域事件，保存成功后统一发布。</summary>
public abstract class AggregateRoot
{
    private readonly List<IDomainEvent> _events = [];

    public IReadOnlyCollection<IDomainEvent> PendingEvents => _events;

    protected void Raise(IDomainEvent @event) => _events.Add(@event);

    public IReadOnlyList<IDomainEvent> DequeueEvents()
    {
        var copy = _events.ToList();
        _events.Clear();
        return copy;
    }
}

/// <summary>乐观并发：UPDATE ... WHERE version = @version 并自增；入口层据此输出 ETag。</summary>
public interface IVersioned
{
    long Version { get; }
}

/// <summary>软删除：查询时由仓储显式过滤 <c>deleted_at IS NULL</c>。</summary>
public interface ISoftDeletable
{
    DateTimeOffset? DeletedAt { get; }
}
