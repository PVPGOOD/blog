using System.Diagnostics;
using System.Text;
using Blog.Modules.Content.Repository;

namespace Blog.UnitTests;

public class EditorGitTests
{
    [Fact]
    public async Task Keeps_draft_history_and_records_the_squash_commit_atomically()
    {
        var directory = Directory.CreateTempSubdirectory("blog-editor-");
        var ct = CancellationToken.None;
        try
        {
            var git = new EditorGit(directory.FullName);
            await git.InitializeAsync(ct);
            Directory.CreateDirectory(Path.Combine(directory.FullName, "posts"));
            const string path = "posts/文章 [初稿], 1.md";
            const string original = "\uFEFF第一版\r\n";
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, path), original, new UTF8Encoding(false), ct);
            await LocalGitAsync(directory, ct, "--work-tree=.", "add", "--", path);
            await LocalGitAsync(directory, ct, "--work-tree=.", "commit", "-m", "Initial");
            var upstream = Assert.IsType<string>(await git.ReadRefAsync("HEAD", ct));
            Assert.Equal(original, await git.ReadFileAsync(upstream, path, ct));

            const string draftRef = "refs/heads/drafts/test";
            const string pendingRef = "refs/blog/pending/test";
            const string publishedRef = "refs/blog/published/test";
            const string changed = "\uFEFF中文草稿\r\n  保留空格\r\n";
            var draft = await git.CreateCommitAsync(upstream, path, changed, EditorGit.SaveMessage, upstream, null, ct);
            await git.SaveDraftAsync(draftRef, draft, null, pendingRef, ct);
            Assert.Equal(changed, await git.ReadFileAsync(draft, path, ct));
            Assert.Equal(original, await git.ReadFileAsync(upstream, path, ct));
            await Assert.ThrowsAsync<EditorGitException>(() => git.SaveDraftAsync(draftRef, draft, null, pendingRef, ct));

            var remoteEdit = await git.CreateCommitAsync(upstream, path, "上游修改\n", "External edit", upstream, null, ct);
            Assert.Equal(upstream, await git.MergeBaseAsync(draft, remoteEdit, ct));
            var resolved = await git.CreateCommitAsync(remoteEdit, path, changed, EditorGit.ResolveMessage, draft, remoteEdit, ct);
            await git.SaveDraftAsync(draftRef, resolved, draft, pendingRef, ct);
            Assert.Equal(remoteEdit, await git.MergeBaseAsync(resolved, remoteEdit, ct));
            Assert.Equal(new[] { resolved, draft }, (await git.ReadDraftHistoryAsync(resolved, remoteEdit, ct)).Select(x => x.Revision));

            const string prefix = "refs/heads/article-drafts/test/";
            const string otherRef = prefix + "other";
            const string otherPending = "refs/blog/pending-branches/test/other";
            var other = await git.CreateBranchStartAsync(remoteEdit, ct);
            await git.SaveDraftAsync(otherRef, other, null, otherPending, ct);
            Assert.Equal(new[] { "other" }, await git.ListBranchesAsync(prefix, ct));
            Assert.Empty(await git.ReadDraftHistoryAsync(other, remoteEdit, ct));
            Assert.True(await git.IsBranchStartAsync(other, ct));
            Assert.False(await git.IsBranchStartAsync(resolved, ct));
            Assert.Contains("+中文草稿", (await git.DiffAsync(remoteEdit, resolved, path, ct)).Replace("\uFEFF", ""));

            var squash = await git.CreateCommitAsync(remoteEdit, path, changed, "Publish", remoteEdit, null, ct);
            await git.UpdateRefAsync(pendingRef, squash, null, ct);
            Assert.True(await git.IsAncestorAsync(remoteEdit, squash, ct));
            Assert.False(await git.IsAncestorAsync(resolved, squash, ct));
            Assert.Equal(changed, Encoding.UTF8.GetString((await git.ReadArchiveAsync(squash, ct)).Get(path)!));
            await git.FinishDraftAsync(draftRef, resolved, pendingRef, publishedRef, squash, ct);
            Assert.Null(await git.ReadRefAsync(draftRef, ct));
            Assert.Null(await git.ReadRefAsync(pendingRef, ct));
            Assert.Equal(squash, await git.ReadRefAsync(publishedRef, ct));
            Assert.Equal(other, await git.ReadRefAsync(otherRef, ct));
            await Assert.ThrowsAsync<EditorGitException>(() => git.DeleteDraftAsync(otherRef, draft, otherPending, null, ct));
            await git.DeleteDraftAsync(otherRef, other, otherPending, null, ct);
            Assert.Empty(await git.ListBranchesAsync(prefix, ct));
        }
        finally
        {
            if (OperatingSystem.IsWindows())
            {
                foreach (var file in directory.EnumerateFiles("*", SearchOption.AllDirectories))
                    file.Attributes &= ~FileAttributes.ReadOnly;
            }
            directory.Delete(recursive: true);
        }
    }

    private static async Task LocalGitAsync(DirectoryInfo directory, CancellationToken ct, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = directory.FullName, UseShellExecute = false };
        foreach (var argument in new[] { "--git-dir=.", "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "-c",
                     "commit.gpgSign=false", "-c", "core.autocrlf=false" }.Concat(arguments))
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync(ct);
        Assert.Equal(0, process.ExitCode);
    }
}
