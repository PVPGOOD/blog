namespace Blog.BuildingBlocks.Context;

/// <summary>入口层内容审查的结论；模块只读取这个字段决定业务状态（例如评论进入待审）。</summary>
public enum ModerationVerdict
{
    NotChecked,
    Pass,
    Review,
    Reject,
}

public enum ActorKind
{
    Anonymous,
    User,
    ApiToken,
    System,
}

/// <summary>
/// 当前操作的上下文。由入口层根据 HTTP 请求填充，定时任务使用 <see cref="SystemRequestContext"/>。
/// 模块只通过它获取「谁在操作」，不接触 HTTP。
/// </summary>
public interface IRequestContext
{
    ActorKind ActorKind { get; }
    Guid? UserId { get; }
    string? UserName { get; }
    Guid? ApiTokenId { get; }
    bool IsAuthenticated { get; }
    IReadOnlySet<string> Permissions { get; }

    /// <summary>匿名浏览器身份（Cookie），用于匿名评论自删、投票去重、访问去重。</summary>
    string? AnonToken { get; }

    /// <summary>确保匿名身份存在（必要时签发 Cookie）并返回。</summary>
    string EnsureAnonToken();

    string? IpHash { get; }
    string? UserAgent { get; }
    string? Host { get; }
    ModerationVerdict Moderation { get; }

    bool HasPermission(string permission) => Permissions.Contains(permission);
}

public sealed class SystemRequestContext : IRequestContext
{
    public static readonly SystemRequestContext Instance = new();

    public ActorKind ActorKind => ActorKind.System;
    public Guid? UserId => null;
    public string? UserName => "system";
    public Guid? ApiTokenId => null;
    public bool IsAuthenticated => true;
    public IReadOnlySet<string> Permissions { get; } = new HashSet<string>();
    public string? AnonToken => null;
    public string EnsureAnonToken() => throw new InvalidOperationException("System context has no anonymous identity.");
    public string? IpHash => null;
    public string? UserAgent => null;
    public string? Host => null;
    public ModerationVerdict Moderation => ModerationVerdict.NotChecked;
    public bool HasPermission(string permission) => true;
}
