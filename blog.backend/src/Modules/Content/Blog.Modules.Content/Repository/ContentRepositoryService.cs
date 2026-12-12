using System.Text.RegularExpressions;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Results;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Content.Sync;
using Blog.Modules.Site.Contracts;
using Microsoft.Extensions.Logging;

namespace Blog.Modules.Content.Repository;

/// <summary>
/// 连接 Gitea 或 GitHub 内容仓库；令牌加密存储，连接成功后立即同步。
/// </summary>
internal sealed partial class ContentRepositoryService(
    SqlDatabase db,
    ContentRepositoryStore store,
    GiteaClient gitea,
    GitHubClient github,
    IContentSyncService sync,
    ISiteSettingsReader site,
    TimeProvider clock,
    ILogger<ContentRepositoryService> logger) : IContentRepositoryService
{
    public const string WebhookPath = "/api/hooks/content";

    public async Task<ContentRepositoryView?> GetAsync(CancellationToken ct)
    {
        var settings = await store.GetAsync(ct);
        return settings is null ? null : await ToViewAsync(settings, ct);
    }

    public async Task<Result<ConnectRepositoryResult>> ConnectAsync(ConnectRepositoryCommand command, CancellationToken ct)
    {
        var validation = Validate(command);
        if (validation is not null) return validation;

        var endpoint = new GiteaEndpoint(GiteaEndpoint.NormalizeBaseUrl(command.GiteaUrl), command.Token.Trim());
        if (GitHubClient.IsGitHub(endpoint.BaseUrl))
            return await ConnectGitHubAsync(command, endpoint.Token, ct);

        try
        {
            var user = await gitea.GetUserAsync(endpoint, ct);
            var owner = string.IsNullOrWhiteSpace(command.Owner) ? user.Login : command.Owner.Trim();
            var name = command.Name.Trim();

            var repo = await gitea.GetRepoAsync(endpoint, owner, name, ct);
            var created = false;
            if (repo is null)
            {
                var branchForNew = string.IsNullOrWhiteSpace(command.Branch) ? "main" : command.Branch.Trim();
                try
                {
                    repo = await gitea.CreateRepoAsync(endpoint, owner, string.Equals(owner, user.Login, StringComparison.OrdinalIgnoreCase),
                        name, command.Private, branchForNew, ct);
                }
                catch (GiteaException ex) when (ex.Status is 403 or 404)
                {
                    return Error.Forbidden("content.repository-create-forbidden",
                        $"无法创建仓库 {owner}/{name}：{ex.Message}。个人仓库需要令牌具备 user 写权限，组织仓库需要该组织的创建权限。");
                }
                created = true;
            }

            if (repo.Permissions is { Admin: false })
                return Error.Forbidden("content.repository-not-admin",
                    $"令牌对仓库 {owner}/{name} 没有管理权限，无法配置 Webhook。请使用仓库所有者的令牌。");

            var branch = string.IsNullOrWhiteSpace(command.Branch) ? repo.DefaultBranch ?? "main" : command.Branch.Trim();
            var (added, updated) = await ApplyTemplateFilesAsync(endpoint, repo.Owner.Login, repo.Name, branch, created || repo.Empty, ct);

            var previous = await store.GetAsync(ct);
            var secret = Hashing.RandomToken(32);
            var hookUrl = command.WebhookBaseUrl!.Trim().TrimEnd('/') + WebhookPath;
            var hookId = await UpsertWebhookAsync(endpoint, repo.Owner.Login, repo.Name, hookUrl, secret, branch, ct);

            // 换了仓库：尽量删掉旧仓库上的 Webhook，避免旧仓库继续触发同步
            if (previous is not null && previous.WebhookId is { } oldHook
                && !(previous.GiteaUrl.Equals(endpoint.BaseUrl, StringComparison.OrdinalIgnoreCase)
                    && previous.Owner.Equals(repo.Owner.Login, StringComparison.OrdinalIgnoreCase)
                    && previous.Name.Equals(repo.Name, StringComparison.OrdinalIgnoreCase)))
                await TryDeleteHookAsync(previous, oldHook, ct);

            var settings = new RepositorySettings(endpoint.BaseUrl, repo.Owner.Login, repo.Name, branch, repo.HtmlUrl, repo.CloneUrl, user.Login,
                endpoint.Token, hookId, hookUrl, secret, clock.GetUtcNow(), null);
            await store.SaveAsync(settings, ct);

            await sync.SyncNowAsync(SyncTrigger.Connect, force: true, ct);
            return new ConnectRepositoryResult(await ToViewAsync(settings, ct), created, added, updated);
        }
        catch (GiteaException ex)
        {
            return ToError(ex);
        }
    }

    private async Task<Result<ConnectRepositoryResult>> ConnectGitHubAsync(ConnectRepositoryCommand command, string token, CancellationToken ct)
    {
        var owner = command.Owner!.Trim();
        var name = command.Name.Trim();
        try
        {
            var user = await github.GetUserAsync(token, ct);
            var repo = await github.GetRepositoryAsync(token, owner, name, ct);
            var branch = string.IsNullOrWhiteSpace(command.Branch) ? repo.DefaultBranch ?? "main" : command.Branch.Trim();
            await github.GetHeadAsync(token, owner, name, branch, ct);

            var webUrl = $"{GitHubClient.WebBaseUrl}/{owner}/{name}";
            var settings = new RepositorySettings(GitHubClient.WebBaseUrl, owner, name, branch, webUrl, $"{webUrl}.git", user.Login,
                token, null, null, null, clock.GetUtcNow(), null);
            var previous = await store.GetAsync(ct);
            await store.SaveAsync(settings, ct);
            if (previous?.WebhookId is { } oldHook)
                await TryDeleteHookAsync(previous, oldHook, ct);

            await sync.SyncNowAsync(SyncTrigger.Connect, force: true, ct);
            return new ConnectRepositoryResult(await ToViewAsync(settings, ct), false, [], []);
        }
        catch (GitHubException ex)
        {
            return ToGitHubError(ex);
        }
    }

    public async Task<Result<ContentRepositoryView>> ReplaceTokenAsync(string token, CancellationToken ct)
    {
        var settings = await store.GetAsync(ct);
        if (settings is null) return NotConnected();
        if (string.IsNullOrWhiteSpace(token)) return Error.Validation("content.invalid-token", "请填写仓库访问令牌。");

        var endpoint = settings.Endpoint with { Token = token.Trim() };
        if (settings.IsGitHub)
        {
            try
            {
                var user = await github.GetUserAsync(endpoint.Token, ct);
                await github.GetHeadAsync(endpoint.Token, settings.Owner, settings.Name, settings.Branch, ct);
                var updated = settings with { Token = endpoint.Token, TokenUser = user.Login };
                await store.SaveAsync(updated, ct);
                return await ToViewAsync(updated, ct);
            }
            catch (GitHubException ex)
            {
                return ToGitHubError(ex);
            }
        }

        try
        {
            var user = await gitea.GetUserAsync(endpoint, ct);
            var repo = await gitea.GetRepoAsync(endpoint, settings.Owner, settings.Name, ct);
            if (repo is null) return Error.NotFound("content.repository-not-found", $"新令牌无法访问仓库 {settings.Owner}/{settings.Name}。");

            var updated = settings with { Token = endpoint.Token, TokenUser = user.Login };
            await store.SaveAsync(updated, ct);
            return await ToViewAsync(updated, ct);
        }
        catch (GiteaException ex)
        {
            return ToError(ex);
        }
    }

    public async Task<Result<ContentRepositoryView>> RepairWebhookAsync(string? webhookBaseUrl, CancellationToken ct)
    {
        var settings = await store.GetAsync(ct);
        if (settings is null) return NotConnected();
        if (settings.IsGitHub) return Error.Conflict("content.github-read-only", "GitHub 仓库使用轮询和手动同步，无需配置 Webhook。");

        var baseUrl = !string.IsNullOrWhiteSpace(webhookBaseUrl) ? webhookBaseUrl.Trim().TrimEnd('/')
            : settings.WebhookUrl is { } existing && existing.EndsWith(WebhookPath, StringComparison.Ordinal) ? existing[..^WebhookPath.Length]
            : null;
        if (baseUrl is null || !SafeUrl.IsHttpUrl(baseUrl))
            return Error.Validation("content.invalid-webhook-url", "请填写 Webhook 回调地址（后端的公网地址，例如 https://api.example.com）。");

        try
        {
            var secret = Hashing.RandomToken(32);
            var hookUrl = baseUrl + WebhookPath;
            var hookId = await UpsertWebhookAsync(settings.Endpoint, settings.Owner, settings.Name, hookUrl, secret, settings.Branch, ct);
            var updated = settings with { WebhookId = hookId, WebhookUrl = hookUrl, WebhookSecret = secret };
            await store.SaveAsync(updated, ct);
            return await ToViewAsync(updated, ct);
        }
        catch (GiteaException ex)
        {
            return ToError(ex);
        }
    }

    public async Task<Result<TemplateUpdateResult>> ApplyTemplateAsync(CancellationToken ct)
    {
        var settings = await store.GetAsync(ct);
        if (settings is null) return NotConnected();
        if (settings.IsGitHub) return Error.Conflict("content.github-read-only", "GitHub 仓库为只读连接，请用 Git 写入模板文件。");
        try
        {
            var repo = await gitea.GetRepoAsync(settings.Endpoint, settings.Owner, settings.Name, ct);
            if (repo is null) return Error.NotFound("content.repository-not-found", $"仓库 {settings.Owner}/{settings.Name} 不存在或无法访问。");
            var (added, updated) = await ApplyTemplateFilesAsync(settings.Endpoint, settings.Owner, settings.Name, settings.Branch, repo.Empty, ct);
            return new TemplateUpdateResult(added, updated);
        }
        catch (GiteaException ex)
        {
            return ToError(ex);
        }
    }

    public async Task<Result> DisconnectAsync(CancellationToken ct)
    {
        var settings = await store.GetAsync(ct);
        if (settings is null && !await store.ExistsAsync(ct)) return NotConnected();
        if (settings?.WebhookId is { } hookId) await TryDeleteHookAsync(settings, hookId, ct);
        await store.DeleteAsync(ct);
        return Result.Ok();
    }

    // ───────────── 内部 ─────────────

    /// <summary>写入缺失的模板文件、更新 Blog 插件（一次提交）；返回新增与更新的文件。</summary>
    private async Task<(IReadOnlyList<string> Added, IReadOnlyList<string> Updated)> ApplyTemplateFilesAsync(
        GiteaEndpoint endpoint, string owner, string name, string branch, bool empty, CancellationToken ct)
    {
        IReadOnlyDictionary<string, string> existing = empty ? new Dictionary<string, string>() : await gitea.ListFilesAsync(endpoint, owner, name, branch, ct);
        var siteUrl = (await site.GetAsync(ct)).SiteUrl;
        var changes = ContentTemplate.Changes(existing, siteUrl);
        if (changes.Count == 0) return ([], []);

        var added = changes.Where(c => c.ReplaceSha is null).Select(c => c.Path).ToList();
        var updated = changes.Where(c => c.ReplaceSha is not null).Select(c => c.Path).ToList();
        var message = existing.Count == 0 ? "chore: 初始化博客内容仓库"
            : added.Count == 0 ? "chore: 更新 Blog 插件"
            : "chore: 补充博客内容仓库模板文件";
        await gitea.CommitFilesAsync(endpoint, owner, name, branch, message, changes, ct);
        return (added, updated);
    }

    private async Task<long> UpsertWebhookAsync(GiteaEndpoint endpoint, string owner, string name, string url, string secret, string branch, CancellationToken ct)
    {
        var hooks = await gitea.ListHooksAsync(endpoint, owner, name, ct);
        var existing = hooks.FirstOrDefault(h => string.Equals(h.Config.Url, url, StringComparison.OrdinalIgnoreCase));
        var hook = existing is null
            ? await gitea.CreateHookAsync(endpoint, owner, name, url, secret, branch, ct)
            : await gitea.UpdateHookAsync(endpoint, owner, name, existing.Id, url, secret, branch, ct);
        return hook.Id;
    }

    private async Task TryDeleteHookAsync(RepositorySettings settings, long hookId, CancellationToken ct)
    {
        try
        {
            await gitea.DeleteHookAsync(settings.Endpoint, settings.Owner, settings.Name, hookId, ct);
        }
        catch (GiteaException ex)
        {
            logger.LogWarning("Could not delete webhook {HookId} on {Owner}/{Name}: {Message}", hookId, settings.Owner, settings.Name, ex.Message);
        }
    }

    private async Task<ContentRepositoryView> ToViewAsync(RepositorySettings s, CancellationToken ct)
        => new(s.GiteaUrl, s.Owner, s.Name, s.Branch, s.WebUrl, s.CloneUrl, s.TokenUser,
            s.WebhookId is { } id && s.WebhookUrl is { } url ? new RepositoryWebhook(id, url, s.LastWebhookAt) : null,
            s.ConnectedAt, await ContentSyncService.LatestRunAsync(db, ct));

    private static Error? Validate(ConnectRepositoryCommand c)
    {
        if (!SafeUrl.IsHttpUrl(c.GiteaUrl)) return Error.Validation("content.invalid-gitea-url", "仓库服务地址必须是 http(s) 地址。");
        if (string.IsNullOrWhiteSpace(c.Token)) return Error.Validation("content.invalid-token", "请填写仓库访问令牌。");
        var name = c.Name?.Trim() ?? string.Empty;
        if (!RepoName().IsMatch(name)) return Error.Validation("content.invalid-repository-name", "仓库名只能包含字母、数字、-、_、.，最多 100 个字符。");
        if (!string.IsNullOrWhiteSpace(c.Owner) && !RepoName().IsMatch(c.Owner.Trim())) return Error.Validation("content.invalid-owner", "所有者名称不合法。");
        if (!string.IsNullOrWhiteSpace(c.Branch) && !BranchName().IsMatch(c.Branch.Trim())) return Error.Validation("content.invalid-branch", "分支名不合法。");
        if (GitHubClient.IsGitHub(GiteaEndpoint.NormalizeBaseUrl(c.GiteaUrl)))
        {
            if (string.IsNullOrWhiteSpace(c.Owner) || c.Owner.Trim() is "." or "..")
                return Error.Validation("content.invalid-owner", "请填写 GitHub 用户或组织名。");
            if (name is "." or "..")
                return Error.Validation("content.invalid-repository-name", "GitHub 仓库名不合法。");
            return null;
        }
        if (!SafeUrl.IsHttpUrl(c.WebhookBaseUrl)) return Error.Validation("content.invalid-webhook-url", "Webhook 回调地址必须是 http(s) 地址。");
        return null;
    }

    private static Error ToError(GiteaException ex) => ex.Status switch
    {
        401 => Error.Validation("content.invalid-token", ex.Message),
        403 => Error.Forbidden("content.gitea-forbidden", ex.Message),
        404 => Error.NotFound("content.gitea-not-found", ex.Message),
        0 => Error.Unprocessable("content.gitea-unreachable", ex.Message),
        _ => Error.Unprocessable("content.gitea-error", ex.Message),
    };

    private static Error ToGitHubError(GitHubException ex) => ex.Status switch
    {
        401 => Error.Validation("content.invalid-token", ex.Message),
        403 => Error.Forbidden("content.github-forbidden", ex.Message),
        404 => Error.NotFound("content.github-not-found", ex.Message),
        0 => Error.Unprocessable("content.github-unreachable", ex.Message),
        _ => Error.Unprocessable("content.github-error", ex.Message),
    };

    private static Error NotConnected() => Error.Conflict("content.repository-not-connected", "尚未连接内容仓库。");

    [GeneratedRegex(@"^[A-Za-z0-9_.-]{1,100}$")]
    private static partial Regex RepoName();

    [GeneratedRegex(@"^[A-Za-z0-9_./-]{1,100}$")]
    private static partial Regex BranchName();
}
