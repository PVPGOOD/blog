using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Blog.Modules.Content.Sync;

namespace Blog.Modules.Content.Repository;

internal sealed class GitHubException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>GitHub.com 内容仓库只读客户端；所有带令牌的请求只发往 api.github.com。</summary>
internal sealed class GitHubClient(IHttpClientFactory httpFactory)
{
    public const string WebBaseUrl = "https://github.com";
    public const string HttpClientName = "github-content";
    internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(60);

    public static bool IsGitHub(string baseUrl)
        => string.Equals(baseUrl, WebBaseUrl, StringComparison.OrdinalIgnoreCase);

    public Task<GitHubUser> GetUserAsync(string token, CancellationToken ct)
        => ReadJsonAsync("/user", token, GitHubJsonContext.Default.GitHubUser, ct);

    public Task<GitHubRepository> GetRepositoryAsync(string token, string owner, string name, CancellationToken ct)
        => ReadJsonAsync(RepoPath(owner, name), token, GitHubJsonContext.Default.GitHubRepository, ct);

    public async Task<string> GetHeadAsync(string token, string owner, string name, string branch, CancellationToken ct)
    {
        var result = await ReadJsonAsync($"{RepoPath(owner, name)}/branches/{Uri.EscapeDataString(branch)}",
            token, GitHubJsonContext.Default.GitHubBranch, ct);
        return result.Commit?.Sha is { Length: 40 } sha && sha.All(Uri.IsHexDigit)
            ? sha
            : throw new GitHubException(502, "GitHub 未返回有效的分支提交。");
    }

    public async Task<byte[]> DownloadArchiveAsync(string token, string owner, string name, string commit, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(RequestTimeout);
        using var client = httpFactory.CreateClient(HttpClientName);
        using var request = CreateRequest($"{RepoPath(owner, name)}/tarball/{Uri.EscapeDataString(commit)}", token);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            EnsureSuccess(response, HttpStatusCode.Found);
            var location = response.Headers.Location;
            // 私有归档的重定向已包含短期授权；不转发 PAT，也不继续跟随其他重定向。
            if (location is not { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true, UserInfo.Length: 0 }
                || !string.Equals(location.Host, "codeload.github.com", StringComparison.OrdinalIgnoreCase))
                throw new GitHubException(502, "GitHub 未返回可信的归档下载地址。");

            using var download = new HttpRequestMessage(HttpMethod.Get, location);
            download.Headers.UserAgent.ParseAdd("Blog.Content");
            using var archive = await client.SendAsync(download, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            EnsureSuccess(archive, HttpStatusCode.OK);
            return await ContentArchive.ReadDownloadAsync(archive.Content, deadline.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new GitHubException(0, "无法下载 GitHub 仓库归档，请检查网络后重试。");
        }
    }

    private async Task<T> ReadJsonAsync<T>(string path, string token,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, CancellationToken ct) where T : class
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(RequestTimeout);
        using var client = httpFactory.CreateClient(HttpClientName);
        using var request = CreateRequest(path, token);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            EnsureSuccess(response, HttpStatusCode.OK);
            return await response.Content.ReadFromJsonAsync(type, deadline.Token)
                ?? throw new GitHubException(502, "GitHub 返回了空响应。");
        }
        catch (JsonException)
        {
            throw new GitHubException(502, "无法读取 GitHub 的响应。");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new GitHubException(0, "无法连接 GitHub，请检查后端网络后重试。");
        }
    }

    private static string RepoPath(string owner, string name)
        => $"/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}";

    private static HttpRequestMessage CreateRequest(string path, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.UserAgent.ParseAdd("Blog.Content");
        return request;
    }

    private static void EnsureSuccess(HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode == expected) return;
        var status = (int)response.StatusCode;
        throw new GitHubException(status, status switch
        {
            401 => "GitHub 令牌无效或已过期。",
            403 => "GitHub 拒绝访问，请检查仓库授权、组织审批及令牌权限，或稍后重试。",
            404 => "GitHub 仓库或分支不存在，或令牌没有读取权限。",
            409 => "GitHub 仓库还没有提交，请先初始化仓库。",
            429 => "已达到 GitHub 请求频率限制，请稍后重试。",
            _ => $"GitHub 返回 HTTP {status}。",
        });
    }
}

internal sealed record GitHubUser([property: JsonPropertyName("login")] string Login);

internal sealed record GitHubRepository([property: JsonPropertyName("default_branch")] string? DefaultBranch);

internal sealed record GitHubCommit([property: JsonPropertyName("sha")] string? Sha);

internal sealed record GitHubBranch([property: JsonPropertyName("commit")] GitHubCommit? Commit);

[JsonSerializable(typeof(GitHubUser))]
[JsonSerializable(typeof(GitHubRepository))]
[JsonSerializable(typeof(GitHubBranch))]
internal sealed partial class GitHubJsonContext : JsonSerializerContext;
