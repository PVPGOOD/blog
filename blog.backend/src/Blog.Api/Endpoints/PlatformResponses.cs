using Blog.Modules.Links.Contracts;

namespace Blog.Api.Endpoints;

// 接口响应里原先的匿名类型：NativeAOT 下的请求委托生成器与 JSON 源生成都要求具名类型。

public sealed record HealthResponse(string Status, DateTimeOffset Time, string Version, string? Commit);

/// <summary>构建信息：GET / 与 GET /api/version。前端据 Version 判断后端 tag 是否在自己接受的范围内。</summary>
public sealed record VersionResponse(
    string Name,
    string Version,
    string? Commit,
    string? ShortCommit,
    DateTimeOffset? BuildTime,
    DateTimeOffset StartedAt,
    long UptimeSeconds,
    string Runtime);

public sealed record HumanCheckConfig(bool Enabled, string Provider, string? SiteKey);

public sealed record AffectedResponse(int Affected);

public sealed record AnonIdentityResponse(string AnonToken);

public sealed record LinkApplicationAccepted(Guid Id, LinkStatus Status);
