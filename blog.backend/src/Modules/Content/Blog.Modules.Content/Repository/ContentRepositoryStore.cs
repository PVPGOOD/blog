using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Security;
using Npgsql;

namespace Blog.Modules.Content.Repository;

/// <summary>已连接的内容仓库（令牌与 Webhook 密钥已解密）。</summary>
internal sealed record RepositorySettings(
    string GiteaUrl,
    string Owner,
    string Name,
    string Branch,
    string WebUrl,
    string CloneUrl,
    string TokenUser,
    string Token,
    long? WebhookId,
    string? WebhookUrl,
    string? WebhookSecret,
    DateTimeOffset ConnectedAt,
    DateTimeOffset? LastWebhookAt)
{
    public GiteaEndpoint Endpoint => new(GiteaUrl, Token);
    // 沿用既有地址字段，GitHub.com 用固定站点地址区分；原有 Gitea 连接不需要迁移。
    public bool IsGitHub => GitHubClient.IsGitHub(GiteaUrl);
}

/// <summary>content.repository 单行表的读写；令牌与 Webhook 密钥经 <see cref="ISecretProtector"/> 加密落库。</summary>
internal sealed class ContentRepositoryStore(SqlDatabase db, ISecretProtector protector)
{
    private const string TokenPurpose = "content.gitea-token";
    private const string WebhookPurpose = "content.webhook-secret";

    /// <summary>未连接，或密钥无法解密（DataProtection 密钥丢失）时返回 null。</summary>
    public async Task<RepositorySettings?> GetAsync(CancellationToken ct)
    {
        var rows = await db.QueryAsync("""
            SELECT gitea_url, owner, name, branch, web_url, clone_url, token_user, token_protected, webhook_id, webhook_url,
                   webhook_secret_protected, connected_at, last_webhook_at
            FROM content.repository WHERE id = 1
            """, Map, ct);
        return rows.FirstOrDefault();
    }

    /// <summary>是否有连接记录（即使密钥已无法解密）。</summary>
    public Task<bool> ExistsAsync(CancellationToken ct)
        => db.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM content.repository WHERE id = 1)", ct);

    public Task SaveAsync(RepositorySettings s, CancellationToken ct)
        => db.ExecuteAsync("""
            INSERT INTO content.repository
                (id, gitea_url, owner, name, branch, web_url, clone_url, token_user, token_protected, webhook_id, webhook_url,
                 webhook_secret_protected, connected_at, last_webhook_at)
            VALUES (1, @gitea_url, @owner, @name, @branch, @web_url, @clone_url, @token_user, @token_protected, @webhook_id, @webhook_url,
                 @webhook_secret_protected, @connected_at, @last_webhook_at)
            ON CONFLICT (id) DO UPDATE SET
                gitea_url = excluded.gitea_url, owner = excluded.owner, name = excluded.name, branch = excluded.branch,
                web_url = excluded.web_url, clone_url = excluded.clone_url, token_user = excluded.token_user,
                token_protected = excluded.token_protected, webhook_id = excluded.webhook_id, webhook_url = excluded.webhook_url,
                webhook_secret_protected = excluded.webhook_secret_protected, connected_at = excluded.connected_at,
                last_webhook_at = excluded.last_webhook_at
            """, ct, p => p
            .Add("gitea_url", s.GiteaUrl).Add("owner", s.Owner).Add("name", s.Name).Add("branch", s.Branch).Add("web_url", s.WebUrl)
            .Add("clone_url", s.CloneUrl).Add("token_user", s.TokenUser).Add("token_protected", protector.Protect(TokenPurpose, s.Token))
            .Add("webhook_id", s.WebhookId).Add("webhook_url", s.WebhookUrl)
            .Add("webhook_secret_protected", s.WebhookSecret is null ? null : protector.Protect(WebhookPurpose, s.WebhookSecret))
            .Add("connected_at", s.ConnectedAt).Add("last_webhook_at", s.LastWebhookAt));

    public Task TouchWebhookAsync(DateTimeOffset at, CancellationToken ct)
        => db.ExecuteAsync("UPDATE content.repository SET last_webhook_at = @at WHERE id = 1", ct, p => p.Add("at", at));

    public Task DeleteAsync(CancellationToken ct) => db.ExecuteAsync("DELETE FROM content.repository WHERE id = 1", ct);

    private RepositorySettings? Map(NpgsqlDataReader r)
    {
        var token = protector.Unprotect(TokenPurpose, r.Str("token_protected"));
        if (token is null) return null;
        var secret = r.StrN("webhook_secret_protected") is { } protectedSecret ? protector.Unprotect(WebhookPurpose, protectedSecret) : null;
        var hookIndex = r.GetOrdinal("webhook_id");
        return new RepositorySettings(r.Str("gitea_url"), r.Str("owner"), r.Str("name"), r.Str("branch"), r.Str("web_url"), r.Str("clone_url"),
            r.Str("token_user"), token, r.IsDBNull(hookIndex) ? null : r.GetInt64(hookIndex), r.StrN("webhook_url"), secret,
            r.Time("connected_at"), r.TimeN("last_webhook_at"));
    }
}
