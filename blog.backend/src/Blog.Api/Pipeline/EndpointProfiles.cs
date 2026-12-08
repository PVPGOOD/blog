namespace Blog.Api.Pipeline;

public enum AuthKind
{
    /// <summary>匿名可访问。</summary>
    Anonymous,

    /// <summary>需要登录（Cookie 会话或 API Token），可再叠加 .Permission(...)。</summary>
    Authenticated,

    /// <summary>只接受 API Token，必须声明权限（即 Token 作用域）。</summary>
    ApiToken,
}

public enum ModerationMode
{
    Off,

    /// <summary>Reject 直接 422；Review 放行并写入请求上下文。</summary>
    Enforce,

    /// <summary>只记录结论，不拦截。</summary>
    LogOnly,
}

public enum HumanCheckMode
{
    Off,
    Always,

    /// <summary>由 IRiskSignal 判断有风险时才要求验证。</summary>
    Adaptive,
}

public enum AuditMode { Off, On }

/// <summary>
/// 接口面：决定请求能否从公网到达。
///   Public  公网可访问（前台）
///   Admin   只能经内网网关访问（请求必须带正确的 X-Admin-Gateway 头，否则一律 404，与不存在的路由无法区分）
/// </summary>
public enum EndpointSurface { Public, Admin }

/// <summary>
/// 端点档案：一类接口共享的全部约束。每个 /api 端点必须恰好选择一个档案（启动检查强制）。
/// </summary>
public sealed record EndpointProfile(
    string Name,
    AuthKind Auth,
    string? RateLimit,
    long BodyLimit,
    ModerationMode Moderation,
    HumanCheckMode HumanCheck,
    AuditMode Audit,
    EndpointSurface Surface);

/// <summary>全站接口约束的唯一来源：改这里，使用该档案的所有接口一起变化。</summary>
public static class EndpointProfiles
{
    private const long KB = 1024;
    private const long MB = 1024 * KB;

    /// <summary>公开读取：文章、评论列表、SEO。</summary>
    public static readonly EndpointProfile PublicRead = new(
        nameof(PublicRead), AuthKind.Anonymous, RateLimitPolicies.PublicRead, 0, ModerationMode.Off, HumanCheckMode.Off, AuditMode.Off, EndpointSurface.Public);

    /// <summary>公开写入：发评论、投票、友链申请。</summary>
    public static readonly EndpointProfile PublicWrite = new(
        nameof(PublicWrite), AuthKind.Anonymous, RateLimitPolicies.PublicWrite, 64 * KB, ModerationMode.Enforce, HumanCheckMode.Off, AuditMode.On, EndpointSurface.Public);

    /// <summary>访问上报：高频、只接收埋点数据。</summary>
    public static readonly EndpointProfile Tracking = new(
        nameof(Tracking), AuthKind.Anonymous, RateLimitPolicies.Tracking, 4 * KB, ModerationMode.Off, HumanCheckMode.Off, AuditMode.Off, EndpointSurface.Public);

    /// <summary>后台入口：登录、登出、当前用户、外部登录、初始化。无需登录，但只能经内网网关访问。</summary>
    public static readonly EndpointProfile AdminEntry = new(
        nameof(AdminEntry), AuthKind.Anonymous, RateLimitPolicies.Admin, 64 * KB, ModerationMode.Off, HumanCheckMode.Off, AuditMode.Off, EndpointSurface.Admin);

    /// <summary>后台读取：登录后按权限访问。</summary>
    public static readonly EndpointProfile AdminRead = new(
        nameof(AdminRead), AuthKind.Authenticated, RateLimitPolicies.Admin, 0, ModerationMode.Off, HumanCheckMode.Off, AuditMode.Off, EndpointSurface.Admin);

    /// <summary>后台写入：发文章、审核、设置。</summary>
    public static readonly EndpointProfile AdminWrite = new(
        nameof(AdminWrite), AuthKind.Authenticated, RateLimitPolicies.Admin, 2 * MB, ModerationMode.LogOnly, HumanCheckMode.Off, AuditMode.On, EndpointSurface.Admin);

    /// <summary>
    /// 外部系统回调（Gitea Webhook）：公网可达、匿名，由处理器自己校验签名；签名不对时返回与不存在的路由相同的 404。
    /// </summary>
    public static readonly EndpointProfile Webhook = new(
        nameof(Webhook), AuthKind.Anonymous, RateLimitPolicies.Webhook, 1 * MB, ModerationMode.Off, HumanCheckMode.Off, AuditMode.Off, EndpointSurface.Public);

    /// <summary>机器调用：API Token + 作用域（脚本、自动化，经内网网关）。</summary>
    public static readonly EndpointProfile Machine = new(
        nameof(Machine), AuthKind.ApiToken, RateLimitPolicies.Machine, 2 * MB, ModerationMode.Off, HumanCheckMode.Off, AuditMode.On, EndpointSurface.Admin);
}
