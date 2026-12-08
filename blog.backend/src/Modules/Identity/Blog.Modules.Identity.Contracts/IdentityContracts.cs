using Blog.BuildingBlocks.Results;

namespace Blog.Modules.Identity.Contracts;

public static class IdentityPermissions
{
    public const string UsersManage = "users.manage";
    public const string TokensManage = "tokens.manage";
}

public static class Roles
{
    public const string Admin = "admin";
}

public sealed record AuthenticatedUser(
    Guid UserId,
    string Username,
    string Email,
    string? AvatarUrl,
    IReadOnlyList<string> Roles,
    IReadOnlySet<string> Permissions);

public sealed record SessionTicket(string Token, DateTimeOffset ExpiresAt, AuthenticatedUser User);

/// <summary>API Token 身份：有效权限 = Token 作用域 ∩ 所有者当前权限。</summary>
public sealed record ApiTokenPrincipal(Guid TokenId, string TokenName, AuthenticatedUser Owner, IReadOnlySet<string> EffectivePermissions);

public sealed record ExternalIdentity(
    string Provider,
    string Subject,
    string? Email,
    bool EmailVerified,
    string? DisplayName,
    string? AvatarUrl,
    IReadOnlyList<string> MappedRoles);

public sealed record UserProfile(
    Guid Id,
    string Email,
    string Username,
    string? AvatarUrl,
    string? Website,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<string> ExternalLogins,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastLoginAt);

public sealed record UserDisplay(Guid Id, string Username, string? AvatarUrl, string? Website, bool IsAdmin);

public sealed record ApiTokenSummary(
    Guid Id,
    string Name,
    string Prefix,
    IReadOnlyList<string> Scopes,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset? RevokedAt,
    bool Active);

public sealed record CreatedApiToken(ApiTokenSummary Token, string RawToken);

public sealed record CreateApiTokenCommand(string Name, IReadOnlyList<string> Scopes, int? ExpiresInDays);

public interface ISignInService
{
    /// <summary>密码登录。remember=true 签发长期会话（默认 30 天），否则为短会话（默认 12 小时，配合浏览器会话 Cookie）。</summary>
    Task<Result<SessionTicket>> SignInWithPasswordAsync(string email, string password, bool remember, CancellationToken ct);

    /// <summary>外部登录：命中已绑定账号、绑定到当前登录用户，或按注册策略创建/拒绝。</summary>
    Task<Result<SessionTicket>> SignInExternalAsync(ExternalIdentity identity, Guid? currentUserId, CancellationToken ct);

    Task<AuthenticatedUser?> ValidateSessionAsync(string token, CancellationToken ct);
    Task<ApiTokenPrincipal?> ValidateApiTokenAsync(string rawToken, CancellationToken ct);
    Task SignOutAsync(string token, CancellationToken ct);
}

public interface IUserQueries
{
    Task<UserProfile?> GetAsync(Guid userId, CancellationToken ct);
    Task<IReadOnlyList<UserProfile>> ListAsync(CancellationToken ct);
    Task<IReadOnlyDictionary<Guid, UserDisplay>> GetDisplaysAsync(IEnumerable<Guid> userIds, CancellationToken ct);
    Task<int> CountAsync(CancellationToken ct);
}

public interface IApiTokenService
{
    Task<IReadOnlyList<ApiTokenSummary>> ListAsync(CancellationToken ct);
    Task<Result<CreatedApiToken>> CreateAsync(CreateApiTokenCommand command, CancellationToken ct);
    Task<Result<ApiTokenSummary>> RevokeAsync(Guid tokenId, CancellationToken ct);
    Task<Result> DeleteAsync(Guid tokenId, CancellationToken ct);
}

public interface IAdminBootstrapper
{
    /// <summary>创建或重置管理员（CLI create-admin）。</summary>
    Task<Result<UserProfile>> CreateAdminAsync(string email, string username, string password, CancellationToken ct);

    /// <summary>是否已有至少一个管理员。</summary>
    Task<bool> HasAdminAsync(CancellationToken ct);

    /// <summary>初始化向导：仅在还没有任何管理员时创建（并发请求只有一个成功），否则返回 setup.completed。</summary>
    Task<Result<UserProfile>> CreateFirstAdminAsync(string email, string username, string password, CancellationToken ct);
}
