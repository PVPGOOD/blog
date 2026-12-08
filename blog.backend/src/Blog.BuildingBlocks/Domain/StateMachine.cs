using Blog.BuildingBlocks.Results;

namespace Blog.BuildingBlocks.Domain;

/// <summary>
/// 声明式状态机：只允许注册过的流转，非法流转返回 Conflict 错误（入口层映射为 409）。
/// </summary>
public sealed class StateMachine<TState, TAction>
    where TState : struct, Enum
    where TAction : struct, Enum
{
    private readonly Dictionary<(TState From, TAction Action), TState> _transitions = new();
    private readonly string _errorCode;

    public StateMachine(string errorCode) => _errorCode = errorCode;

    public StateMachine<TState, TAction> Permit(TState from, TAction action, TState to)
    {
        _transitions[(from, action)] = to;
        return this;
    }

    public StateMachine<TState, TAction> Permit(IEnumerable<TState> from, TAction action, TState to)
    {
        foreach (var state in from) Permit(state, action, to);
        return this;
    }

    public bool CanFire(TState state, TAction action) => _transitions.ContainsKey((state, action));

    public IReadOnlyList<TAction> AllowedActions(TState state)
        => _transitions.Keys.Where(k => EqualityComparer<TState>.Default.Equals(k.From, state))
            .Select(k => k.Action)
            .ToList();

    public Result<TState> Fire(TState state, TAction action)
        => _transitions.TryGetValue((state, action), out var next)
            ? next
            : Error.Conflict(_errorCode, $"Cannot {ToKebab(action.ToString())} when state is {ToKebab(state.ToString())}.");

    private static string ToKebab(string value)
        => string.Concat(value.Select((c, i) => char.IsUpper(c) && i > 0 ? "-" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}
