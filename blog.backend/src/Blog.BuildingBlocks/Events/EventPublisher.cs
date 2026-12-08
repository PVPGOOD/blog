using System.Diagnostics.CodeAnalysis;
using Blog.BuildingBlocks.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Blog.BuildingBlocks.Events;

public interface IDomainEventHandler<in TEvent> where TEvent : IDomainEvent
{
    Task HandleAsync(TEvent @event, CancellationToken ct);
}

public interface IEventPublisher
{
    Task PublishAsync(IReadOnlyList<IDomainEvent> events, CancellationToken ct);
}

/// <summary>分发目标：由 <see cref="DomainEventServiceCollectionExtensions.AddDomainEventHandler{TEvent,THandler}"/> 在编译期闭合泛型。</summary>
public interface IDomainEventDispatchTarget
{
    bool Accepts(IDomainEvent @event);
    Task DispatchAsync(IServiceProvider services, IDomainEvent @event, CancellationToken ct);
    string HandlerName { get; }
}

internal sealed class DomainEventDispatchTarget<TEvent, THandler> : IDomainEventDispatchTarget
    where TEvent : IDomainEvent
    where THandler : class, IDomainEventHandler<TEvent>
{
    public bool Accepts(IDomainEvent @event) => @event is TEvent;

    public Task DispatchAsync(IServiceProvider services, IDomainEvent @event, CancellationToken ct)
        => services.GetRequiredService<THandler>().HandleAsync((TEvent)@event, ct);

    public string HandlerName => typeof(THandler).Name;
}

public static class DomainEventServiceCollectionExtensions
{
    /// <summary>
    /// 注册事件处理器。<typeparamref name="TEvent"/> 可以是具体事件、事件基类或接口（如 <see cref="IAuditableEvent"/>），
    /// 派生事件同样会分发到该处理器。泛型在注册处闭合，NativeAOT 下无需 MakeGenericType。
    /// </summary>
    public static IServiceCollection AddDomainEventHandler<TEvent, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>(this IServiceCollection services)
        where TEvent : IDomainEvent
        where THandler : class, IDomainEventHandler<TEvent>
    {
        services.AddScoped<THandler>();
        services.AddSingleton<IDomainEventDispatchTarget, DomainEventDispatchTarget<TEvent, THandler>>();
        return services;
    }
}

/// <summary>
/// 进程内事件分发：遍历注册的分发目标，按类型匹配（含基类与接口）。
/// 处理器失败只记录日志，不影响已经提交的业务操作。
/// </summary>
public sealed class InProcessEventPublisher(
    IServiceProvider services,
    IEnumerable<IDomainEventDispatchTarget> targets,
    ILogger<InProcessEventPublisher> logger) : IEventPublisher
{
    public async Task PublishAsync(IReadOnlyList<IDomainEvent> events, CancellationToken ct)
    {
        foreach (var @event in events)
        {
            foreach (var target in targets)
            {
                if (!target.Accepts(@event)) continue;
                try
                {
                    await target.DispatchAsync(services, @event, ct);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Domain event handler {Handler} failed for {Event}", target.HandlerName, @event.GetType().Name);
                }
            }
        }
    }
}
