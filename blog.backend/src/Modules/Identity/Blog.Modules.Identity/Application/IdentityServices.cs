using Blog.BuildingBlocks.Context;
using Blog.BuildingBlocks.Modules;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Results;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Identity.Contracts;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Blog.Modules.Identity.Application;

internal sealed class IdentityOptions
{
    /// <summary>「记住我」与外部登录的会话有效期</summary>
    public int SessionLifetimeDays { get; set; } = 30;

    /// <summary>未勾选「记住我」时的会话有效期（Cookie 同时为浏览器会话 Cookie，关闭浏览器即失效）</summary>
    public int ShortSessionHours { get; set; } = 12;
    public ExternalRegistrationOptions External { get; set; } = new();
}

/// <summary>外部登录的注册策略：默认不开放注册，只允许白名单中已验证邮箱自动创建或绑定。</summary>
internal sealed class ExternalRegistrationOptions
{
    public string[] AllowedEmails { get; set; } = [];
}

internal static class Emails
{
    public static string Normalize(string email) => email.Trim().ToLowerInvariant();
}

internal sealed class SignInService(
    SqlDatabase db,
    IRequestContext context,
    TimeProvider clock,
    IOptions<IdentityOptions> options) : ISignInService
{
    private const string ApiTokenPrefix = "blogpat_";
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(5);

    public async Task<Result<SessionTicket>> SignInWithPasswordAsync(string email, string password, bool remember, CancellationToken ct)
    {
        var normalized = Emails.Normalize(email);
        var user = await db.QueryFirstAsync("""
            SELECT u.id, c.hash FROM identity.users u
            LEFT JOIN identity.password_credentials c ON c.user_id = u.id
            WHERE u.email = @email
            """, r => new UserHash(r.Uuid("id"), r.StrN("hash")), ct, p => p.Add("email", normalized));

        // 用户不存在时也做一次哈希校验，避免通过响应时间探测账号是否存在
        var valid = PasswordHasher.Verify(password, user?.Hash ?? PasswordHasher.DummyHash) && user?.Hash is not null;
        if (!valid || user is null)
            return Error.Unauthorized("identity.invalid-credentials", "Email or password is incorrect.");

        var lifetime = remember ? TimeSpan.FromDays(options.Value.SessionLifetimeDays) : TimeSpan.FromHours(options.Value.ShortSessionHours);
        return await IssueSessionAsync(user.Id, "password", lifetime, ct);
    }

    public async Task<Result<SessionTicket>> SignInExternalAsync(ExternalIdentity identity, Guid? currentUserId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var tx = await db.BeginAsync(ct);

        var login = await tx.QueryFirstAsync("SELECT id, user_id FROM identity.external_logins WHERE provider = @provider AND subject = @subject",
            r => new LoginRef(r.Uuid("id"), r.Uuid("user_id")), ct, p => p.Add("provider", identity.Provider).Add("subject", identity.Subject));

        Guid userId;
        if (login is not null)
        {
            userId = login.UserId;
        }
        else if (currentUserId is { } linkTo)
        {
            if (!await tx.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM identity.users WHERE id = @id)", ct, p => p.Add("id", linkTo)))
                return Error.Unauthorized("identity.session-expired", "Current session is no longer valid.");
            userId = linkTo;
        }
        else
        {
            var email = identity.Email is null ? null : Emails.Normalize(identity.Email);
            var allowed = identity.EmailVerified && email is not null
                && options.Value.External.AllowedEmails.Any(a => string.Equals(a.Trim(), email, StringComparison.OrdinalIgnoreCase));
            if (!allowed)
                return Error.Forbidden("identity.registration-closed", "This account is not allowed to sign in.");

            var existing = await tx.ScalarAsync<Guid?>("SELECT id FROM identity.users WHERE email = @email", ct, p => p.Add("email", email));
            if (existing is { } found)
            {
                userId = found;
            }
            else
            {
                userId = Guid.NewGuid();
                await tx.ExecuteAsync("""
                    INSERT INTO identity.users (id, email, username, avatar_url, website, created_at, last_login_at)
                    VALUES (@id, @email, @username, @avatar_url, NULL, @created_at, NULL)
                    """, ct, p => p.Add("id", userId).Add("email", email)
                    .Add("username", Hashing.Truncate(identity.DisplayName ?? email!.Split('@')[0], 40))
                    .Add("avatar_url", identity.AvatarUrl).Add("created_at", now));
            }
        }

        if (login is null)
        {
            await tx.ExecuteAsync("""
                INSERT INTO identity.external_logins (id, user_id, provider, subject, email, created_at, last_used_at)
                VALUES (@id, @user_id, @provider, @subject, @email, @now, @now)
                """, ct, p => p.Add("id", Guid.NewGuid()).Add("user_id", userId).Add("provider", identity.Provider)
                .Add("subject", identity.Subject).Add("email", identity.Email).Add("now", now));
        }
        else
        {
            await tx.ExecuteAsync("UPDATE identity.external_logins SET last_used_at = @now WHERE id = @id", ct,
                p => p.Add("id", login.Id).Add("now", now));
        }

        // 只映射已存在的角色
        if (identity.MappedRoles.Count > 0)
        {
            await tx.ExecuteAsync("""
                INSERT INTO identity.user_roles (user_id, role_name)
                SELECT @user_id, name FROM identity.roles WHERE name = ANY(@roles)
                ON CONFLICT DO NOTHING
                """, ct, p => p.Add("user_id", userId).Add("roles", identity.MappedRoles));
        }

        await tx.CommitAsync(ct);
        return await IssueSessionAsync(userId, $"external:{identity.Provider}", TimeSpan.FromDays(options.Value.SessionLifetimeDays), ct);
    }

    public async Task<AuthenticatedUser?> ValidateSessionAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 128) return null;
        var hash = Hashing.Sha256Hex(token);
        var now = clock.GetUtcNow();

        var session = await db.QueryFirstAsync("SELECT id, user_id, expires_at, last_seen_at FROM identity.sessions WHERE token_hash = @hash",
            r => new SessionRef(r.Uuid("id"), r.Uuid("user_id"), r.Time("expires_at"), r.Time("last_seen_at")), ct, p => p.Add("hash", hash));
        if (session is null || session.ExpiresAt <= now) return null;

        if (now - session.LastSeenAt > TouchInterval)
            await db.ExecuteAsync("UPDATE identity.sessions SET last_seen_at = @now WHERE id = @id", ct, p => p.Add("id", session.Id).Add("now", now));

        return await UserLoader.LoadAuthenticatedAsync(db, session.UserId, ct);
    }

    public async Task<ApiTokenPrincipal?> ValidateApiTokenAsync(string rawToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawToken) || !rawToken.StartsWith(ApiTokenPrefix, StringComparison.Ordinal) || rawToken.Length > 128)
            return null;

        var hash = Hashing.Sha256Hex(rawToken);
        var now = clock.GetUtcNow();
        var token = await db.QueryFirstAsync($"SELECT {ApiTokenRow.Columns} FROM identity.api_tokens WHERE token_hash = @hash",
            ApiTokenRow.Map, ct, p => p.Add("hash", hash));
        if (token is null || !token.IsActive(now)) return null;

        var owner = await UserLoader.LoadAuthenticatedAsync(db, token.UserId, ct);
        if (owner is null) return null;

        if (token.LastUsedAt is null || now - token.LastUsedAt > TouchInterval)
            await db.ExecuteAsync("UPDATE identity.api_tokens SET last_used_at = @now WHERE id = @id", ct, p => p.Add("id", token.Id).Add("now", now));

        var effective = token.Scopes.Where(owner.Permissions.Contains).ToHashSet();
        return new ApiTokenPrincipal(token.Id, token.Name, owner, effective);
    }

    public Task SignOutAsync(string token, CancellationToken ct)
        => db.ExecuteAsync("DELETE FROM identity.sessions WHERE token_hash = @hash", ct, p => p.Add("hash", Hashing.Sha256Hex(token)));

    private async Task<Result<SessionTicket>> IssueSessionAsync(Guid userId, string method, TimeSpan lifetime, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var raw = Hashing.RandomToken(32);
        var expiresAt = now + lifetime;

        await using var tx = await db.BeginAsync(ct);
        await tx.ExecuteAsync("""
            INSERT INTO identity.sessions (id, user_id, token_hash, auth_method, created_at, expires_at, last_seen_at, ip_hash, user_agent)
            VALUES (@id, @user_id, @token_hash, @auth_method, @now, @expires_at, @now, @ip_hash, @user_agent)
            """, ct, p => p.Add("id", Guid.NewGuid()).Add("user_id", userId).Add("token_hash", Hashing.Sha256Hex(raw))
            .Add("auth_method", method).Add("now", now).Add("expires_at", expiresAt)
            .Add("ip_hash", context.IpHash).Add("user_agent", Hashing.Truncate(context.UserAgent, 256)));
        await tx.ExecuteAsync("UPDATE identity.users SET last_login_at = @now WHERE id = @id", ct, p => p.Add("id", userId).Add("now", now));
        await tx.CommitAsync(ct);

        var authenticated = await UserLoader.LoadAuthenticatedAsync(db, userId, ct);
        return new SessionTicket(raw, expiresAt, authenticated!);
    }

    private sealed record UserHash(Guid Id, string? Hash);
    private sealed record LoginRef(Guid Id, Guid UserId);
    private sealed record SessionRef(Guid Id, Guid UserId, DateTimeOffset ExpiresAt, DateTimeOffset LastSeenAt);
}

internal static class UserLoader
{
    public static async Task<AuthenticatedUser?> LoadAuthenticatedAsync(ISqlExecutor db, Guid userId, CancellationToken ct)
    {
        var user = await db.QueryFirstAsync("SELECT id, username, email, avatar_url FROM identity.users WHERE id = @id",
            r => new UserBasics(r.Uuid("id"), r.Str("username"), r.Str("email"), r.StrN("avatar_url")), ct, p => p.Add("id", userId));
        if (user is null) return null;

        var roles = await db.QueryAsync("SELECT role_name FROM identity.user_roles WHERE user_id = @id ORDER BY role_name",
            r => r.GetString(0), ct, p => p.Add("id", userId));
        var permissions = await db.QueryAsync("SELECT DISTINCT permission FROM identity.role_permissions WHERE role_name = ANY(@roles)",
            r => r.GetString(0), ct, p => p.Add("roles", roles));

        return new AuthenticatedUser(user.Id, user.Username, user.Email, user.AvatarUrl, roles, permissions.ToHashSet());
    }

    private sealed record UserBasics(Guid Id, string Username, string Email, string? AvatarUrl);
}

internal sealed class UserQueries(SqlDatabase db) : IUserQueries
{
    private const string ProfileSql = """
        SELECT
            u.id, u.email, u.username, u.avatar_url, u.website, u.created_at, u.last_login_at,
            coalesce(array(SELECT ur.role_name FROM identity.user_roles ur WHERE ur.user_id = u.id ORDER BY ur.role_name), '{}') AS roles,
            coalesce(array(
                SELECT DISTINCT rp.permission FROM identity.role_permissions rp
                JOIN identity.user_roles ur ON ur.role_name = rp.role_name
                WHERE ur.user_id = u.id ORDER BY rp.permission), '{}') AS permissions,
            coalesce(array(SELECT DISTINCT el.provider FROM identity.external_logins el WHERE el.user_id = u.id), '{}') AS providers
        FROM identity.users u
        """;

    public Task<UserProfile?> GetAsync(Guid userId, CancellationToken ct)
        => db.QueryFirstAsync($"{ProfileSql} WHERE u.id = @id", MapProfile, ct, p => p.Add("id", userId));

    public async Task<IReadOnlyList<UserProfile>> ListAsync(CancellationToken ct)
        => await db.QueryAsync($"{ProfileSql} ORDER BY u.created_at, u.id", MapProfile, ct);

    public async Task<IReadOnlyDictionary<Guid, UserDisplay>> GetDisplaysAsync(IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, UserDisplay>();
        var rows = await db.QueryAsync("""
            SELECT u.id, u.username, u.avatar_url, u.website,
                   EXISTS (SELECT 1 FROM identity.user_roles ur WHERE ur.user_id = u.id AND ur.role_name = @admin) AS is_admin
            FROM identity.users u
            WHERE u.id = ANY(@ids)
            """, r => new UserDisplay(r.Uuid("id"), r.Str("username"), r.StrN("avatar_url"), r.StrN("website"), r.Bool("is_admin")), ct,
            p => p.Add("ids", ids).Add("admin", Roles.Admin));
        return rows.ToDictionary(u => u.Id);
    }

    public Task<int> CountAsync(CancellationToken ct) => db.ScalarAsync<int>("SELECT count(*) FROM identity.users", ct);

    private static UserProfile MapProfile(NpgsqlDataReader r) => new(
        r.Uuid("id"), r.Str("email"), r.Str("username"), r.StrN("avatar_url"), r.StrN("website"),
        r.Strings("roles"), r.Strings("permissions"), r.Strings("providers"),
        r.Time("created_at"), r.TimeN("last_login_at"));
}

internal sealed class ApiTokenRow
{
    public const string Columns = "id, user_id, name, prefix, scopes, created_at, expires_at, last_used_at, revoked_at";

    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Prefix { get; init; } = string.Empty;
    public List<string> Scopes { get; init; } = [];
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public DateTimeOffset? LastUsedAt { get; init; }
    public DateTimeOffset? RevokedAt { get; init; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && (ExpiresAt is null || ExpiresAt > now);

    public ApiTokenSummary ToSummary(DateTimeOffset now)
        => new(Id, Name, Prefix, Scopes, CreatedAt, ExpiresAt, LastUsedAt, RevokedAt, IsActive(now));

    public static ApiTokenRow Map(NpgsqlDataReader r) => new()
    {
        Id = r.Uuid("id"),
        UserId = r.Uuid("user_id"),
        Name = r.Str("name"),
        Prefix = r.Str("prefix"),
        Scopes = r.Strings("scopes"),
        CreatedAt = r.Time("created_at"),
        ExpiresAt = r.TimeN("expires_at"),
        LastUsedAt = r.TimeN("last_used_at"),
        RevokedAt = r.TimeN("revoked_at"),
    };
}

internal sealed class ApiTokenService(
    SqlDatabase db,
    IRequestContext context,
    IPermissionCatalog catalog,
    TimeProvider clock) : IApiTokenService
{
    private const int MaxLifetimeDays = 3650;

    public async Task<IReadOnlyList<ApiTokenSummary>> ListAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var tokens = await db.QueryAsync($"SELECT {ApiTokenRow.Columns} FROM identity.api_tokens ORDER BY created_at DESC, id", ApiTokenRow.Map, ct);
        return tokens.Select(t => t.ToSummary(now)).ToList();
    }

    public async Task<Result<CreatedApiToken>> CreateAsync(CreateApiTokenCommand command, CancellationToken ct)
    {
        if (context.UserId is not { } ownerId)
            return Error.Unauthorized("identity.login-required", "Only signed-in users can create tokens.");

        var name = command.Name.Trim();
        if (name.Length == 0 || name.Any(char.IsControl))
            return Error.Validation("identity.invalid-token-name", "Token name is invalid.");

        if (command.ExpiresInDays is < 1 or > MaxLifetimeDays)
            return Error.Validation("identity.invalid-token-lifetime", $"Lifetime must be between 1 and {MaxLifetimeDays} days.");

        var scopes = command.Scopes.Select(s => s.Trim()).Where(s => s.Length > 0).Distinct().ToList();
        if (scopes.Count == 0)
            return Error.Validation("identity.token-scopes-required", "At least one scope is required.");

        var unknown = scopes.Where(s => !catalog.Exists(s)).ToList();
        if (unknown.Count > 0)
            return Error.Validation("identity.unknown-scope", $"Unknown scopes: {string.Join(", ", unknown)}");

        var notOwned = scopes.Where(s => !context.HasPermission(s)).ToList();
        if (notOwned.Count > 0)
            return Error.Forbidden("identity.scope-not-owned", $"You do not have: {string.Join(", ", notOwned)}");

        var now = clock.GetUtcNow();
        var raw = "blogpat_" + Hashing.RandomToken(32);
        var token = new ApiTokenRow
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            Name = name,
            Prefix = raw[..12],
            Scopes = scopes,
            CreatedAt = now,
            ExpiresAt = command.ExpiresInDays is { } days ? now.AddDays(days) : null,
        };
        await db.ExecuteAsync("""
            INSERT INTO identity.api_tokens (id, user_id, name, prefix, token_hash, scopes, created_at, expires_at, last_used_at, revoked_at)
            VALUES (@id, @user_id, @name, @prefix, @token_hash, @scopes, @created_at, @expires_at, NULL, NULL)
            """, ct, p => p.Add("id", token.Id).Add("user_id", token.UserId).Add("name", token.Name).Add("prefix", token.Prefix)
            .Add("token_hash", Hashing.Sha256Hex(raw)).Add("scopes", token.Scopes).Add("created_at", now).Add("expires_at", token.ExpiresAt));
        return new CreatedApiToken(token.ToSummary(now), raw);
    }

    public async Task<Result<ApiTokenSummary>> RevokeAsync(Guid tokenId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var token = await db.QueryFirstAsync($"""
            UPDATE identity.api_tokens SET revoked_at = coalesce(revoked_at, @now)
            WHERE id = @id
            RETURNING {ApiTokenRow.Columns}
            """, ApiTokenRow.Map, ct, p => p.Add("id", tokenId).Add("now", now));
        return token is null ? Error.NotFound("identity.token-not-found", "Token not found.") : token.ToSummary(now);
    }

    public async Task<Result> DeleteAsync(Guid tokenId, CancellationToken ct)
    {
        var deleted = await db.ExecuteAsync("DELETE FROM identity.api_tokens WHERE id = @id", ct, p => p.Add("id", tokenId));
        return deleted == 0 ? Error.NotFound("identity.token-not-found", "Token not found.") : Result.Ok();
    }
}

internal sealed class AdminBootstrapper(SqlDatabase db, IUserQueries users, TimeProvider clock) : IAdminBootstrapper
{
    private const string HasAdminSql = "SELECT EXISTS (SELECT 1 FROM identity.user_roles WHERE role_name = @role)";

    public async Task<bool> HasAdminAsync(CancellationToken ct)
        => await db.ScalarAsync<bool>(HasAdminSql, ct, p => p.Add("role", Roles.Admin));

    public Task<Result<UserProfile>> CreateAdminAsync(string email, string username, string password, CancellationToken ct)
        => CreateCoreAsync(email, username, password, onlyIfNoAdmin: false, ct);

    public Task<Result<UserProfile>> CreateFirstAdminAsync(string email, string username, string password, CancellationToken ct)
        => CreateCoreAsync(email, username, password, onlyIfNoAdmin: true, ct);

    private async Task<Result<UserProfile>> CreateCoreAsync(string email, string username, string password, bool onlyIfNoAdmin, CancellationToken ct)
    {
        var normalized = Emails.Normalize(email);
        if (!System.Net.Mail.MailAddress.TryCreate(normalized, out _))
            return Error.Validation("identity.invalid-email", "Email is invalid.");
        if (password.Length is < PasswordHasher.MinPasswordLength or > PasswordHasher.MaxPasswordLength)
            return Error.Validation("identity.invalid-password", $"Password must be {PasswordHasher.MinPasswordLength}-{PasswordHasher.MaxPasswordLength} characters.");

        var now = clock.GetUtcNow();
        var hash = PasswordHasher.Hash(password);
        await using var tx = await db.BeginAsync(ct);

        if (onlyIfNoAdmin)
        {
            // 事务级咨询锁：并发的初始化请求串行执行，只有第一个能看到「没有管理员」
            await tx.ExecuteAsync("SELECT pg_advisory_xact_lock(hashtext('identity.first-admin'))", ct);
            if (await tx.ScalarAsync<bool>(HasAdminSql, ct, p => p.Add("role", Roles.Admin)))
                return Error.Conflict("setup.completed", "An administrator already exists.");
        }

        var userId = await tx.ScalarAsync<Guid?>("SELECT id FROM identity.users WHERE email = @email", ct, p => p.Add("email", normalized));
        if (userId is null)
        {
            userId = Guid.NewGuid();
            await tx.ExecuteAsync("""
                INSERT INTO identity.users (id, email, username, avatar_url, website, created_at, last_login_at)
                VALUES (@id, @email, @username, NULL, NULL, @now, NULL)
                """, ct, p => p.Add("id", userId).Add("email", normalized)
                .Add("username", string.IsNullOrWhiteSpace(username) ? normalized.Split('@')[0] : username.Trim()).Add("now", now));
        }

        await tx.ExecuteAsync("""
            INSERT INTO identity.password_credentials (user_id, hash, updated_at) VALUES (@user_id, @hash, @now)
            ON CONFLICT (user_id) DO UPDATE SET hash = excluded.hash, updated_at = excluded.updated_at
            """, ct, p => p.Add("user_id", userId).Add("hash", hash).Add("now", now));

        // admin 角色由 AdminRoleInitializer 在启动时保证存在
        await tx.ExecuteAsync("""
            INSERT INTO identity.user_roles (user_id, role_name) VALUES (@user_id, @role)
            ON CONFLICT DO NOTHING
            """, ct, p => p.Add("user_id", userId).Add("role", Roles.Admin));
        await tx.CommitAsync(ct);

        return (await users.GetAsync(userId.Value, ct))!;
    }
}
