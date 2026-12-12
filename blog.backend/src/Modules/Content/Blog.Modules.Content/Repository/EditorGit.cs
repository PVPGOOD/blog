using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Content.Sync;

namespace Blog.Modules.Content.Repository;

internal sealed class EditorGit(string directory)
{
    public const string Upstream = "refs/blog/upstream";
    public const string EmptySha = "0000000000000000000000000000000000000000";
    public const string SaveMessage = "Save article draft";
    public const string ResolveMessage = "Resolve draft conflict";
    private const long MaxArchiveBytes = 200L * 1024 * 1024;
    private const string BranchStart = "Create article draft branch ";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public async Task InitializeAsync(CancellationToken ct)
    {
        if (!File.Exists(Path.Combine(directory, "HEAD")))
            await RunAsync(["init", "--bare", "--quiet", "--object-format=sha1", "--template="], ct);
    }

    public Task FetchAsync(string url, string branch, string token, CancellationToken ct)
        => RunAsync(["fetch", "--no-tags", "--no-recurse-submodules", "--no-write-fetch-head",
            url, $"+refs/heads/{branch}:{Upstream}"], ct, token: token);

    public Task PushAsync(string url, string branch, string commit, string token, CancellationToken ct)
        => RunAsync(["push", "--porcelain", url, $"{commit}:refs/heads/{branch}"], ct, token: token);

    public async Task<string?> ReadRefAsync(string reference, CancellationToken ct)
    {
        var result = await RunAsync(["rev-parse", "--verify", "--quiet", reference], ct, allowedExit: 1);
        return result.Exit == 0 ? result.Output.Trim() : null;
    }

    public async Task<string?> MergeBaseAsync(string first, string second, CancellationToken ct)
    {
        var result = await RunAsync(["merge-base", first, second], ct, allowedExit: 1);
        return result.Exit == 0 ? result.Output.Trim() : null;
    }

    public async Task<bool> IsAncestorAsync(string first, string second, CancellationToken ct)
        => (await RunAsync(["merge-base", "--is-ancestor", first, second], ct, allowedExit: 1)).Exit == 0;

    public async Task<string[]> ListBranchesAsync(string prefix, CancellationToken ct)
        => (await RunAsync(["for-each-ref", "--format=%(refname)", prefix], ct)).Output
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(reference => reference[prefix.Length..]).ToArray();

    public async Task<string> CreateBranchStartAsync(string upstream, CancellationToken ct)
        => (await RunAsync(["commit-tree", $"{upstream}^{{tree}}", "-p", upstream,
            "-m", BranchStart + Guid.NewGuid().ToString("N")], ct)).Output.Trim();

    public async Task<bool> IsBranchStartAsync(string revision, CancellationToken ct)
        => (await RunAsync(["show", "-s", "--format=%s", revision, "--"], ct)).Output.StartsWith(BranchStart, StringComparison.Ordinal);

    public async Task<IReadOnlyList<ArticleDraftCommit>> ReadDraftHistoryAsync(string draft, string upstream, CancellationToken ct)
    {
        var output = (await RunAsync(["log", "--first-parent", "--format=%H%x09%cI%x09%s", draft, $"^{upstream}", "--"], ct)).Output;
        // 初始分支提交不算保存；即使发布分支被改写，历史也不会越过这个边界。
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r').Split('\t', 3))
            .TakeWhile(fields => fields[2] is SaveMessage or ResolveMessage)
            .Select(fields => new ArticleDraftCommit(fields[0], DateTimeOffset.Parse(fields[1], CultureInfo.InvariantCulture), fields[2]))
            .ToArray();
    }

    public async Task<string> DiffAsync(string upstream, string draft, string path, CancellationToken ct)
        => (await RunAsync(["diff", "--no-ext-diff", "--no-textconv", "--no-color", "--text",
            upstream, draft, "--", path], ct)).Output;

    public async Task<string?> ReadFileAsync(string commit, string path, CancellationToken ct)
    {
        if (await ReadModeAsync(commit, path, ct) is null) return null;
        var objectName = $"{commit}:{path}";
        var size = (await RunAsync(["cat-file", "-s", objectName], ct)).Output.Trim();
        if (!int.TryParse(size, out var length) || length > 1_000_000)
            throw new EditorGitException("文章文件过大，无法在网页中编辑。");
        return (await RunAsync(["cat-file", "blob", objectName], ct)).Output;
    }

    private async Task<string?> ReadModeAsync(string commit, string path, CancellationToken ct)
    {
        var tree = (await RunAsync(["ls-tree", "--full-tree", commit, "--", path], ct)).Output;
        if (tree.Length == 0) return null;
        if (tree.StartsWith("100644 blob ", StringComparison.Ordinal) || tree.StartsWith("100755 blob ", StringComparison.Ordinal))
            return tree[..6];
        throw new EditorGitException("内容仓库中的文章不是普通文件。");
    }

    public async Task<string> CreateCommitAsync(string treeBase, string path, string markdown, string message,
        string parent, string? secondParent, CancellationToken ct, IReadOnlyDictionary<string, string>? images = null)
    {
        var mode = await ReadModeAsync(treeBase, path, ct) ?? throw new EditorGitException("找不到要保存的文章文件。");
        var blob = (await RunAsync(["hash-object", "-w", "--stdin"], ct, markdown)).Output.Trim();
        var index = Path.Combine(directory, "index-" + Guid.NewGuid().ToString("N"));
        try
        {
            await RunAsync(["read-tree", treeBase], ct, index: index);
            await RunAsync(["update-index", "--cacheinfo", mode, blob, path], ct, index: index);
            if (images is { Count: > 0 })
            {
                var entries = string.Join('\0', images.Select(image => $"100644 {image.Value}\t{image.Key}")) + '\0';
                await RunAsync(["update-index", "-z", "--index-info"], ct, entries, index: index);
            }
            var tree = (await RunAsync(["write-tree"], ct, index: index)).Output.Trim();
            var args = new List<string> { "commit-tree", tree, "-p", parent, "-m", message };
            if (secondParent is not null) args.AddRange(["-p", secondParent]);
            return (await RunAsync(args, ct)).Output.Trim();
        }
        finally
        {
            File.Delete(index);
        }
    }

    public async Task<string> StoreBlobAsync(byte[] bytes, CancellationToken ct)
        => (await RunAsync(["hash-object", "-w", "--stdin"], ct, binaryInput: bytes)).Output.Trim();

    public async Task<byte[]> ReadBlobAsync(string blob, CancellationToken ct)
    {
        using var bytes = new MemoryStream();
        await RunAsync(["cat-file", "blob", blob], ct, binaryOutput: bytes);
        return bytes.ToArray();
    }

    public Task UpdateRefAsync(string reference, string commit, string? expected, CancellationToken ct)
        => RunAsync(expected is null ? ["update-ref", reference, commit] : ["update-ref", reference, commit, expected], ct);

    public Task SaveDraftAsync(string draftRef, string commit, string? previous, string pendingRef, CancellationToken ct)
        => RunAsync(["update-ref", "--stdin"], ct,
            $"start\nupdate {draftRef} {commit} {previous ?? EmptySha}\ndelete {pendingRef}\nprepare\ncommit\n");

    public Task DeleteDraftAsync(string draftRef, string revision, string pendingRef, string? pending, CancellationToken ct)
        => RunAsync(["update-ref", "--stdin"], ct,
            $"start\ndelete {draftRef} {revision}\n" +
            (pending is null ? $"verify {pendingRef} {EmptySha}\n" : $"delete {pendingRef} {pending}\n") +
            "prepare\ncommit\n");

    public Task FinishDraftAsync(string draftRef, string revision, string pendingRef, string publishedRef, string commit, CancellationToken ct)
        => RunAsync(["update-ref", "--stdin"], ct,
            $"start\nupdate refs/blog/history/{revision} {revision}\ncreate {publishedRef} {commit}\n" +
            $"delete {draftRef} {revision}\ndelete {pendingRef} {commit}\nprepare\ncommit\n");

    public async Task<ContentArchive> ReadArchiveAsync(string commit, CancellationToken ct)
    {
        var path = Path.Combine(directory, "preview-" + Guid.NewGuid().ToString("N") + ".tar.gz");
        try
        {
            await RunAsync(["archive", "--format=tar.gz", "--prefix=editor/", "--output", path, commit], ct);
            if (new FileInfo(path).Length > MaxArchiveBytes) throw new EditorGitException("仓库归档过大。");
            return ContentArchive.FromTarGz(await File.ReadAllBytesAsync(path, ct));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private async Task<(int Exit, string Output)> RunAsync(IReadOnlyList<string> args, CancellationToken ct,
        string? input = null, string? index = null, string? token = null, int allowedExit = 0,
        byte[]? binaryInput = null, Stream? binaryOutput = null)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = Utf8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var key in start.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        foreach (var key in start.Environment.Keys.Where(key =>
            key.Equals("Content__EditorPublishToken", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Content:EditorPublishToken", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("CONTENT_EDITOR_PUBLISH_TOKEN", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_AUTHOR_NAME"] = start.Environment["GIT_COMMITTER_NAME"] = "Blog Editor";
        start.Environment["GIT_AUTHOR_EMAIL"] = start.Environment["GIT_COMMITTER_EMAIL"] = "blog-editor@users.noreply.github.com";
        if (index is not null) start.Environment["GIT_INDEX_FILE"] = index;
        if (token is not null)
        {
            start.Environment["GIT_CONFIG_COUNT"] = "1";
            start.Environment["GIT_CONFIG_KEY_0"] = "http.https://github.com/.extraHeader";
            start.Environment["GIT_CONFIG_VALUE_0"] = "Authorization: Basic " +
                Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + token));
        }
        foreach (var option in new[] { "--literal-pathspecs", "-c", "credential.helper=", "-c", "http.followRedirects=false", "-c", "protocol.allow=never", "-c", "protocol.https.allow=always", "-c", "core.hooksPath=" + (OperatingSystem.IsWindows() ? "NUL" : "/dev/null") })
            start.ArgumentList.Add(option);
        foreach (var argument in args) start.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = start };
        try { process.Start(); }
        catch (Win32Exception) { throw new EditorGitException("后端未安装 Git。"); }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        using var stdout = new StreamReader(process.StandardOutput.BaseStream, Utf8, detectEncodingFromByteOrderMarks: false);
        var output = binaryOutput is null ? stdout.ReadToEndAsync(timeout.Token) : null;
        var copy = binaryOutput is null ? Task.CompletedTask : stdout.BaseStream.CopyToAsync(binaryOutput, timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            if (input is not null) await process.StandardInput.WriteAsync(input.AsMemory(), timeout.Token);
            if (binaryInput is not null) await process.StandardInput.BaseStream.WriteAsync(binaryInput, timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            await error;
            await copy;
            var text = output is null ? "" : await output;
            if (process.ExitCode != 0 && process.ExitCode != allowedExit)
                throw new EditorGitException(args[0] is "fetch" or "push"
                    ? "GitHub 请求失败：检查网络、令牌权限与分支保护后重试。"
                    : "Git 操作失败，请刷新编辑器后重试。");
            return (process.ExitCode, text);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new EditorGitException("Git 操作超时，请稍后重试。");
        }
        catch (DecoderFallbackException)
        {
            throw new EditorGitException("文章文件必须使用 UTF-8 编码。");
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }
}

internal sealed class EditorGitException(string message) : Exception(message);
