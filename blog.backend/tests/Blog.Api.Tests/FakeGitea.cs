using System.Collections.Concurrent;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Blog.Api.Tests;

/// <summary>
/// 进程内的 Gitea：只实现后端用到的 API（用户、仓库、分支、目录树、批量写文件、归档、提交状态、Webhook），
/// 行为参照 Gitea 1.27 实测（空仓库可直接批量写文件、归档顶层目录为仓库名、签名为 hex HMAC-SHA256）。
/// </summary>
public sealed partial class FakeGitea : HttpMessageHandler
{
    public const string BaseUrl = "https://gitea.test";
    public const string Token = "fake-gitea-token";
    public const string User = "tester";

    private sealed class Repo(string owner, string name)
    {
        public string Owner { get; } = owner;
        public string Name { get; } = name;
        public List<(string Sha, Dictionary<string, byte[]> Files, DateTimeOffset At)> Commits { get; } = [];
        public List<(long Id, string Url, string Secret)> Hooks { get; } = [];
        public Dictionary<string, byte[]>? Head => Commits.Count == 0 ? null : Commits[^1].Files;
    }

    private readonly ConcurrentDictionary<string, Repo> _repos = new(StringComparer.OrdinalIgnoreCase);
    private long _nextHookId = 1;

    /// <summary>写入的提交状态：(commit, state, description)。</summary>
    public ConcurrentQueue<(string Commit, string State, string Description)> Statuses { get; } = new();

    public string? HeadCommit(string name) => _repos.TryGetValue($"{User}/{name}", out var repo) && repo.Commits.Count > 0 ? repo.Commits[^1].Sha : null;

    public IReadOnlyDictionary<string, byte[]> Files(string name) => _repos[$"{User}/{name}"].Head ?? [];

    public string WebhookSecret(string name) => _repos[$"{User}/{name}"].Hooks.Single().Secret;

    /// <summary>模拟本地推送：在最新提交上修改文件（值为 null 表示删除），返回新提交。</summary>
    public string Push(string name, IReadOnlyDictionary<string, string?> changes, IReadOnlyDictionary<string, byte[]>? binaries = null)
    {
        var repo = _repos[$"{User}/{name}"];
        lock (repo)
        {
            var files = new Dictionary<string, byte[]>(repo.Head ?? [], StringComparer.Ordinal);
            foreach (var (path, text) in changes)
            {
                if (text is null) files.Remove(path);
                else files[path] = Encoding.UTF8.GetBytes(text);
            }
            foreach (var (path, bytes) in binaries ?? new Dictionary<string, byte[]>()) files[path] = bytes;
            return AddCommit(repo, files);
        }
    }

    /// <summary>生成与 Gitea 相同的 push 事件请求体与签名。</summary>
    public (byte[] Body, string Signature) PushWebhook(string name, string branch = "main")
    {
        var body = Encoding.UTF8.GetBytes(new JsonObject { ["ref"] = $"refs/heads/{branch}", ["after"] = HeadCommit(name) }.ToJsonString());
        var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(WebhookSecret(name)), body)).ToLowerInvariant();
        return (body, signature);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.Headers.Authorization is not { Scheme: "token", Parameter: Token })
            return Json(HttpStatusCode.Unauthorized, new JsonObject { ["message"] = "token is required" });

        var path = request.RequestUri!.AbsolutePath;
        var method = request.Method.Method;
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);

        if (path == "/api/v1/user" && method == "GET") return Json(HttpStatusCode.OK, new JsonObject { ["login"] = User });

        if (path == "/api/v1/user/repos" && method == "POST")
        {
            var input = JsonNode.Parse(body!)!;
            var repo = new Repo(User, input["name"]!.GetValue<string>());
            if (!_repos.TryAdd($"{User}/{repo.Name}", repo)) return Json(HttpStatusCode.Conflict, new JsonObject { ["message"] = "exists" });
            return Json(HttpStatusCode.Created, RepoJson(repo));
        }

        var match = RepoRoute().Match(path);
        if (!match.Success || !_repos.TryGetValue($"{match.Groups["owner"].Value}/{match.Groups["repo"].Value}", out var target))
            return Json(HttpStatusCode.NotFound, new JsonObject { ["message"] = "not found" });

        var rest = match.Groups["rest"].Value;
        lock (target)
        {
            switch (method, rest)
            {
                case ("GET", ""):
                    return Json(HttpStatusCode.OK, RepoJson(target));
                case ("GET", var b) when b.StartsWith("/branches/", StringComparison.Ordinal):
                    return target.Commits.Count == 0
                        ? Json(HttpStatusCode.NotFound, new JsonObject { ["message"] = "branch not found" })
                        : Json(HttpStatusCode.OK, new JsonObject
                        {
                            ["name"] = "main",
                            ["commit"] = new JsonObject { ["id"] = target.Commits[^1].Sha, ["timestamp"] = target.Commits[^1].At.ToString("O") },
                        });
                case ("GET", var t) when t.StartsWith("/git/trees/", StringComparison.Ordinal):
                    if (target.Head is null) return Json(HttpStatusCode.NotFound, new JsonObject { ["message"] = "not found" });
                    var tree = new JsonArray();
                    foreach (var (file, bytes) in target.Head) tree.Add(new JsonObject { ["path"] = file, ["type"] = "blob", ["sha"] = BlobSha(bytes) });
                    return Json(HttpStatusCode.OK, new JsonObject { ["tree"] = tree, ["truncated"] = false });
                case ("POST", "/contents"):
                    var change = JsonNode.Parse(body!)!;
                    var files = new Dictionary<string, byte[]>(target.Head ?? [], StringComparer.Ordinal);
                    foreach (var op in change["files"]!.AsArray())
                    {
                        var filePath = op!["path"]!.GetValue<string>();
                        var operation = op["operation"]!.GetValue<string>();
                        if (operation == "create" && files.ContainsKey(filePath))
                            return Json(HttpStatusCode.UnprocessableEntity, new JsonObject { ["message"] = $"{filePath} exists" });
                        if (operation == "update" && (!files.TryGetValue(filePath, out var current) || BlobSha(current) != op["sha"]?.GetValue<string>()))
                            return Json(HttpStatusCode.Conflict, new JsonObject { ["message"] = $"{filePath} sha mismatch" });
                        files[filePath] = Convert.FromBase64String(op["content"]!.GetValue<string>());
                    }
                    return Json(HttpStatusCode.Created, new JsonObject { ["commit"] = new JsonObject { ["sha"] = AddCommit(target, files) } });
                case ("GET", var a) when a.StartsWith("/archive/", StringComparison.Ordinal):
                    var sha = a["/archive/".Length..^".tar.gz".Length];
                    var commit = target.Commits.FirstOrDefault(c => c.Sha == sha);
                    return commit.Files is null
                        ? Json(HttpStatusCode.NotFound, new JsonObject { ["message"] = "not found" })
                        : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(TarGz(target.Name, commit.Files)) };
                case ("POST", var s) when s.StartsWith("/statuses/", StringComparison.Ordinal):
                    var status = JsonNode.Parse(body!)!;
                    Statuses.Enqueue((s["/statuses/".Length..], status["state"]!.GetValue<string>(), status["description"]!.GetValue<string>()));
                    return Json(HttpStatusCode.Created, new JsonObject());
                case ("GET", "/hooks"):
                    var hooks = new JsonArray();
                    foreach (var hook in target.Hooks) hooks.Add(HookJson(hook));
                    return Json(HttpStatusCode.OK, hooks);
                case ("POST", "/hooks"):
                    var created = JsonNode.Parse(body!)!["config"]!;
                    var newHook = (Interlocked.Increment(ref _nextHookId), created["url"]!.GetValue<string>(), created["secret"]!.GetValue<string>());
                    target.Hooks.Add(newHook);
                    return Json(HttpStatusCode.Created, HookJson(newHook));
                case ("PATCH", var h) when h.StartsWith("/hooks/", StringComparison.Ordinal):
                    var id = long.Parse(h["/hooks/".Length..]);
                    var config = JsonNode.Parse(body!)!["config"]!;
                    var index = target.Hooks.FindIndex(x => x.Id == id);
                    target.Hooks[index] = (id, config["url"]!.GetValue<string>(), config["secret"]!.GetValue<string>());
                    return Json(HttpStatusCode.OK, HookJson(target.Hooks[index]));
                case ("DELETE", var d) when d.StartsWith("/hooks/", StringComparison.Ordinal):
                    target.Hooks.RemoveAll(x => x.Id == long.Parse(d["/hooks/".Length..]));
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
        }
        return Json(HttpStatusCode.NotFound, new JsonObject { ["message"] = "not found" });
    }

    private static string BlobSha(byte[] content)
        => Convert.ToHexString(SHA1.HashData([.. Encoding.ASCII.GetBytes($"blob {content.Length}\0"), .. content])).ToLowerInvariant();

    private static string AddCommit(Repo repo, Dictionary<string, byte[]> files)
    {
        var sha = Convert.ToHexString(RandomNumberGenerator.GetBytes(20)).ToLowerInvariant();
        repo.Commits.Add((sha, files, DateTimeOffset.UtcNow));
        return sha;
    }

    private static JsonObject RepoJson(Repo repo) => new()
    {
        ["name"] = repo.Name,
        ["owner"] = new JsonObject { ["login"] = repo.Owner },
        ["empty"] = repo.Commits.Count == 0,
        ["private"] = true,
        ["default_branch"] = "main",
        ["html_url"] = $"{BaseUrl}/{repo.Owner}/{repo.Name}",
        ["clone_url"] = $"{BaseUrl}/{repo.Owner}/{repo.Name}.git",
        ["permissions"] = new JsonObject { ["admin"] = true, ["push"] = true, ["pull"] = true },
    };

    private static JsonObject HookJson((long Id, string Url, string Secret) hook) => new()
    {
        ["id"] = hook.Id,
        ["active"] = true,
        ["config"] = new JsonObject { ["url"] = hook.Url, ["content_type"] = "json" },
    };

    private static byte[] TarGz(string top, Dictionary<string, byte[]> files)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
        using (var writer = new TarWriter(gzip))
        {
            writer.WriteEntry(new PaxTarEntry(TarEntryType.Directory, top + "/"));
            foreach (var (path, content) in files)
                writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, $"{top}/{path}") { DataStream = new MemoryStream(content) });
        }
        return buffer.ToArray();
    }

    private static HttpResponseMessage Json(HttpStatusCode status, JsonNode body)
        => new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    [GeneratedRegex("^/api/v1/repos/(?<owner>[^/]+)/(?<repo>[^/]+)(?<rest>/.*)?$")]
    private static partial Regex RepoRoute();
}
