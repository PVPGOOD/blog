using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Blog.Modules.Content.Repository;

/// <summary>Gitea 地址与访问令牌。</summary>
internal sealed record GiteaEndpoint(string BaseUrl, string Token)
{
    public static string NormalizeBaseUrl(string url) => url.Trim().TrimEnd('/');
}

/// <summary>Gitea 接口调用失败。Status 为 HTTP 状态码（0 = 网络错误）。</summary>
internal sealed class GiteaException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>
/// Gitea REST API（v1）的最小封装：用户、仓库、批量写文件、目录树、归档下载、提交状态、Webhook。
/// 所需令牌权限：repository 读写（写文件、Webhook、提交状态）；新建个人仓库还需要 user 写权限。
/// JSON 全部走源生成的 <see cref="GiteaJsonContext"/>，兼容 NativeAOT。
/// </summary>
internal sealed class GiteaClient(IHttpClientFactory httpFactory)
{
    public const string HttpClientName = "gitea";
    public const long MaxArchiveBytes = 200L * 1024 * 1024;

    public Task<GiteaUser> GetUserAsync(GiteaEndpoint ep, CancellationToken ct)
        => SendAsync(ep, HttpMethod.Get, "/user", null, GiteaJsonContext.Default.GiteaUser, ct)!;

    public async Task<GiteaRepo?> GetRepoAsync(GiteaEndpoint ep, string owner, string name, CancellationToken ct)
    {
        try
        {
            return await SendAsync(ep, HttpMethod.Get, $"/repos/{Seg(owner)}/{Seg(name)}", null, GiteaJsonContext.Default.GiteaRepo, ct);
        }
        catch (GiteaException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public Task<GiteaRepo> CreateRepoAsync(GiteaEndpoint ep, string owner, bool ownerIsTokenUser, string name, bool isPrivate, string branch, CancellationToken ct)
    {
        var path = ownerIsTokenUser ? "/user/repos" : $"/orgs/{Seg(owner)}/repos";
        var body = JsonContent.Create(new GiteaCreateRepo(name, "博客内容仓库（文章由 博客后端从这里同步）", isPrivate, false, branch),
            GiteaJsonContext.Default.GiteaCreateRepo);
        return SendAsync(ep, HttpMethod.Post, path, body, GiteaJsonContext.Default.GiteaRepo, ct)!;
    }

    public async Task<GiteaBranch?> GetBranchAsync(GiteaEndpoint ep, string owner, string name, string branch, CancellationToken ct)
    {
        try
        {
            return await SendAsync(ep, HttpMethod.Get, $"/repos/{Seg(owner)}/{Seg(name)}/branches/{Seg(branch)}", null, GiteaJsonContext.Default.GiteaBranch, ct);
        }
        catch (GiteaException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    /// <summary>分支上的全部文件路径；分支不存在（空仓库）时返回空集合。</summary>
    /// <summary>分支上的全部文件：路径 → Git blob SHA。分支不存在或仓库为空时返回空。</summary>
    public async Task<IReadOnlyDictionary<string, string>> ListFilesAsync(GiteaEndpoint ep, string owner, string name, string branch, CancellationToken ct)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var page = 1; page <= 50; page++)
        {
            GiteaTree? tree;
            try
            {
                tree = await SendAsync(ep, HttpMethod.Get,
                    $"/repos/{Seg(owner)}/{Seg(name)}/git/trees/{Seg(branch)}?recursive=true&per_page=10000&page={page}", null,
                    GiteaJsonContext.Default.GiteaTree, ct);
            }
            catch (GiteaException ex) when (ex.Status is 404 or 409)
            {
                return files;
            }

            if (tree is null) break;
            foreach (var entry in tree.Tree ?? [])
                if (entry.Type == "blob") files[entry.Path] = entry.Sha ?? string.Empty;
            if (!tree.Truncated) break;
        }
        return files;
    }

    /// <summary>
    /// 一次提交写入多个文件（空仓库也可以，分支会随提交创建）：ReplaceSha 为空时新建，否则覆盖该版本的已有文件
    /// （文件在此期间被修改过时 Gitea 拒绝提交）。
    /// </summary>
    public Task CommitFilesAsync(GiteaEndpoint ep, string owner, string name, string branch, string message,
        IReadOnlyList<TemplateChange> files, CancellationToken ct)
    {
        var body = JsonContent.Create(new GiteaChangeFiles(branch, message,
            files.Select(f => new GiteaFileOperation(f.ReplaceSha is null ? "create" : "update", f.Path, Convert.ToBase64String(f.Content), f.ReplaceSha))
                .ToList()),
            GiteaJsonContext.Default.GiteaChangeFiles);
        return SendAsync(ep, HttpMethod.Post, $"/repos/{Seg(owner)}/{Seg(name)}/contents", body, GiteaJsonContext.Default.JsonElement, ct);
    }

    /// <summary>下载某个提交的 tar.gz 归档（超过 <see cref="MaxArchiveBytes"/> 时报错）。</summary>
    public async Task<byte[]> DownloadArchiveAsync(GiteaEndpoint ep, string owner, string name, string commit, CancellationToken ct)
    {
        using var request = CreateRequest(ep, HttpMethod.Get, $"/repos/{Seg(owner)}/{Seg(name)}/archive/{Seg(commit)}.tar.gz", null);
        using var response = await SendRawAsync(request, ct);
        await EnsureSuccessAsync(response, ct);

        if (response.Content.Headers.ContentLength is > MaxArchiveBytes)
            throw new GiteaException(413, $"仓库归档超过 {MaxArchiveBytes / 1024 / 1024} MB");

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxArchiveBytes)
                throw new GiteaException(413, $"仓库归档超过 {MaxArchiveBytes / 1024 / 1024} MB");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>提交状态（在 Gitea 提交列表里显示 ✓ / ✗）。description 超过 140 字符会被截断。</summary>
    public Task SetCommitStatusAsync(GiteaEndpoint ep, string owner, string name, string commit, string state, string description, string? targetUrl, CancellationToken ct)
    {
        var text = description.Length <= 140 ? description : description[..139] + "…";
        var body = JsonContent.Create(new GiteaCommitStatus(state, text, "myblog/sync", targetUrl), GiteaJsonContext.Default.GiteaCommitStatus);
        return SendAsync(ep, HttpMethod.Post, $"/repos/{Seg(owner)}/{Seg(name)}/statuses/{Seg(commit)}", body, GiteaJsonContext.Default.JsonElement, ct);
    }

    public async Task<IReadOnlyList<GiteaHook>> ListHooksAsync(GiteaEndpoint ep, string owner, string name, CancellationToken ct)
        => await SendAsync(ep, HttpMethod.Get, $"/repos/{Seg(owner)}/{Seg(name)}/hooks?limit=50", null, GiteaJsonContext.Default.ListGiteaHook, ct) ?? [];

    public Task<GiteaHook> CreateHookAsync(GiteaEndpoint ep, string owner, string name, string url, string secret, string branch, CancellationToken ct)
    {
        var body = JsonContent.Create(new GiteaCreateHook("gitea", true, ["push"], branch, new GiteaHookConfig(url, "json", secret)),
            GiteaJsonContext.Default.GiteaCreateHook);
        return SendAsync(ep, HttpMethod.Post, $"/repos/{Seg(owner)}/{Seg(name)}/hooks", body, GiteaJsonContext.Default.GiteaHook, ct)!;
    }

    public Task<GiteaHook> UpdateHookAsync(GiteaEndpoint ep, string owner, string name, long id, string url, string secret, string branch, CancellationToken ct)
    {
        var body = JsonContent.Create(new GiteaEditHook(true, ["push"], branch, new GiteaHookConfig(url, "json", secret)),
            GiteaJsonContext.Default.GiteaEditHook);
        return SendAsync(ep, HttpMethod.Patch, $"/repos/{Seg(owner)}/{Seg(name)}/hooks/{id}", body, GiteaJsonContext.Default.GiteaHook, ct)!;
    }

    public async Task DeleteHookAsync(GiteaEndpoint ep, string owner, string name, long id, CancellationToken ct)
    {
        try
        {
            await SendAsync(ep, HttpMethod.Delete, $"/repos/{Seg(owner)}/{Seg(name)}/hooks/{id}", null, GiteaJsonContext.Default.JsonElement, ct);
        }
        catch (GiteaException ex) when (ex.Status == 404)
        {
            // 已经不存在
        }
    }

    // ───────────── HTTP ─────────────

    private static string Seg(string value) => Uri.EscapeDataString(value);

    private async Task<T?> SendAsync<T>(GiteaEndpoint ep, HttpMethod method, string path, HttpContent? content,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, CancellationToken ct)
    {
        using var request = CreateRequest(ep, method, path, content);
        using var response = await SendRawAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        if (response.StatusCode == HttpStatusCode.NoContent || response.Content.Headers.ContentLength == 0) return default;
        try
        {
            return await response.Content.ReadFromJsonAsync(type, ct);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static HttpRequestMessage CreateRequest(GiteaEndpoint ep, HttpMethod method, string path, HttpContent? content)
    {
        var request = new HttpRequestMessage(method, $"{ep.BaseUrl}/api/v1{path}") { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("token", ep.Token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    private async Task<HttpResponseMessage> SendRawAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            return await httpFactory.CreateClient(HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            var reason = ex is TaskCanceledException ? "请求超时" : ex.InnerException?.Message ?? ex.Message;
            throw new GiteaException(0, $"无法连接 Gitea：{reason}");
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;

        string? message = null;
        try
        {
            var error = await response.Content.ReadFromJsonAsync(GiteaJsonContext.Default.GiteaError, ct);
            message = error?.Message;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            // 非 JSON 错误页
        }

        var status = (int)response.StatusCode;
        throw new GiteaException(status, status switch
        {
            401 => "Gitea 令牌无效或已过期",
            403 => $"Gitea 令牌权限不足{(message is null ? "" : $"：{message}")}",
            _ => $"Gitea 返回 {status}{(message is null ? "" : $"：{message}")}",
        });
    }
}

internal sealed record GiteaError([property: JsonPropertyName("message")] string? Message);

internal sealed record GiteaUser([property: JsonPropertyName("login")] string Login);

internal sealed record GiteaOwner([property: JsonPropertyName("login")] string Login);

internal sealed record GiteaPermissions(
    [property: JsonPropertyName("admin")] bool Admin,
    [property: JsonPropertyName("push")] bool Push,
    [property: JsonPropertyName("pull")] bool Pull);

internal sealed record GiteaRepo(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("owner")] GiteaOwner Owner,
    [property: JsonPropertyName("empty")] bool Empty,
    [property: JsonPropertyName("private")] bool Private,
    [property: JsonPropertyName("default_branch")] string? DefaultBranch,
    [property: JsonPropertyName("html_url")] string HtmlUrl,
    [property: JsonPropertyName("clone_url")] string CloneUrl,
    [property: JsonPropertyName("permissions")] GiteaPermissions? Permissions);

internal sealed record GiteaCreateRepo(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("private")] bool Private,
    [property: JsonPropertyName("auto_init")] bool AutoInit,
    [property: JsonPropertyName("default_branch")] string DefaultBranch);

internal sealed record GiteaCommit(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("timestamp")] DateTimeOffset? Timestamp);

internal sealed record GiteaBranch(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("commit")] GiteaCommit Commit);

internal sealed record GiteaTreeEntry(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("sha")] string? Sha = null);

internal sealed record GiteaTree(
    [property: JsonPropertyName("tree")] List<GiteaTreeEntry>? Tree,
    [property: JsonPropertyName("truncated")] bool Truncated);

internal sealed record GiteaFileOperation(
    [property: JsonPropertyName("operation")] string Operation,
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("content")] string Content,
    [property: JsonPropertyName("sha"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Sha = null);

internal sealed record GiteaChangeFiles(
    [property: JsonPropertyName("branch")] string Branch,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("files")] List<GiteaFileOperation> Files);

internal sealed record GiteaCommitStatus(
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("context")] string Context,
    [property: JsonPropertyName("target_url")] string? TargetUrl);

internal sealed record GiteaHookConfig(
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("content_type")] string ContentType,
    [property: JsonPropertyName("secret")] string? Secret);

internal sealed record GiteaHook(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("active")] bool Active,
    [property: JsonPropertyName("config")] GiteaHookConfig Config);

internal sealed record GiteaCreateHook(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("active")] bool Active,
    [property: JsonPropertyName("events")] string[] Events,
    [property: JsonPropertyName("branch_filter")] string BranchFilter,
    [property: JsonPropertyName("config")] GiteaHookConfig Config);

internal sealed record GiteaEditHook(
    [property: JsonPropertyName("active")] bool Active,
    [property: JsonPropertyName("events")] string[] Events,
    [property: JsonPropertyName("branch_filter")] string BranchFilter,
    [property: JsonPropertyName("config")] GiteaHookConfig Config);

/// <summary>Webhook push 事件里用到的字段。</summary>
internal sealed record GiteaPushEvent(
    [property: JsonPropertyName("ref")] string? Ref,
    [property: JsonPropertyName("after")] string? After);

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(GiteaError))]
[JsonSerializable(typeof(GiteaUser))]
[JsonSerializable(typeof(GiteaRepo))]
[JsonSerializable(typeof(GiteaCreateRepo))]
[JsonSerializable(typeof(GiteaBranch))]
[JsonSerializable(typeof(GiteaTree))]
[JsonSerializable(typeof(GiteaChangeFiles))]
[JsonSerializable(typeof(GiteaCommitStatus))]
[JsonSerializable(typeof(GiteaHook))]
[JsonSerializable(typeof(List<GiteaHook>))]
[JsonSerializable(typeof(GiteaCreateHook))]
[JsonSerializable(typeof(GiteaEditHook))]
[JsonSerializable(typeof(GiteaPushEvent))]
[JsonSerializable(typeof(JsonElement))]
internal sealed partial class GiteaJsonContext : JsonSerializerContext;
