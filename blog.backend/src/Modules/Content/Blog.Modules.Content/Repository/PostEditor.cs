using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Results;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Content.Persistence;
using Blog.Modules.Content.Sync;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Blog.Modules.Content.Repository;

internal sealed class PostEditor(
    IPostQueries posts, ContentRepositoryStore store, SqlDatabase db, IContentSyncService sync,
    IConfiguration config, IOptions<ContentOptions> options, TimeProvider clock) : IPostEditor
{
    private string? PublishToken => config["Content:EditorPublishToken"];
    private string? EditorDirectory => config["Content:EditorDirectory"];

    public Task<Result<ArticleDraft>> GetAsync(Guid id, CancellationToken ct, string? draftBranch = null, bool refresh = true,
        bool published = false)
        => WithDraftAsync<ArticleDraft>(id, (_, post, state) => Task.FromResult<Result<ArticleDraft>>(
            state.MissingBranch ? MissingBranch() : View(post, state)), ct, published ? null : draftBranch, refresh, published);

    public Task<Result<ArticleDraft>> SaveAsync(Guid id, string markdown, string? revision, string? resolveAgainst, CancellationToken ct,
        string? draftBranch = null)
        => WithDraftAsync<ArticleDraft>(id, async (git, post, state) =>
        {
            if (state.MissingBranch || revision != state.Revision || (resolveAgainst is not null && resolveAgainst != state.Upstream))
                return Error.VersionMismatch();
            if (CheckMarkdown(markdown) is { } invalid) return invalid;

            var resolving = resolveAgainst is not null && state.Conflict is not null;
            if (markdown == state.Markdown && !resolving) return View(post, state);
            var images = await DraftImages.FindAsync(git, id, markdown, ct);
            var commit = await git.CreateCommitAsync(resolving ? state.Upstream : state.Revision, post.Source.Path,
                markdown, resolving ? EditorGit.ResolveMessage : EditorGit.SaveMessage,
                state.Revision, resolving ? state.Upstream : null, ct, images);
            await git.SaveDraftAsync(state.DraftRef, commit, state.Draft, state.PendingRef, ct);
            return View(post, state with
            {
                Draft = commit, Markdown = markdown,
                Conflict = resolving || markdown == state.UpstreamMarkdown ? null : state.Conflict,
            });
        }, ct, draftBranch);

    public Task<Result<string[]>> ListBranchesAsync(Guid id, CancellationToken ct)
        => WithRepositoryAsync<string[]>(id, async (git, _, _) =>
        {
            var names = await git.ListBranchesAsync(BranchPrefix(id), ct);
            return await git.ReadRefAsync(LegacyDraftRef(id), ct) is null ? names : ["", .. names];
        }, ct);

    public Task<Result<ArticleDraft>> CreateBranchAsync(Guid id, string name, string? revision, CancellationToken ct)
        => WithDraftAsync<ArticleDraft>(id, async (git, post, state) =>
        {
            if (state.Name.Length == 0)
                return Error.Validation("content.editor-branch-name", "请输入草稿分支名。");
            if (revision is not null && state.Upstream != revision) return Error.VersionMismatch();
            if (state.Draft is not null)
                return Error.Conflict("content.editor-branch-exists", "已经有同名草稿分支。");
            var commit = await git.CreateBranchStartAsync(state.Upstream, ct);
            await git.SaveDraftAsync(state.DraftRef, commit, null, state.PendingRef, ct);
            return View(post, state with { Draft = commit });
        }, ct, name);

    public Task<Result<bool>> DeleteBranchAsync(Guid id, string? draftBranch, string revision, CancellationToken ct, bool emptyOnly = false)
        => emptyOnly ? DiscardEmptyAsync(id, draftBranch, revision, ct) : WithDraftAsync<bool>(id, async (git, _, state) =>
        {
            if (state.Draft != revision) return Error.VersionMismatch();
            await git.DeleteDraftAsync(state.DraftRef, revision, state.PendingRef, state.Pending, ct);
            return true;
        }, ct, draftBranch);

    private Task<Result<bool>> DiscardEmptyAsync(Guid id, string? draftBranch, string revision, CancellationToken ct)
        => WithRepositoryAsync<bool>(id, async (git, _, _) =>
        {
            if (draftBranch is not { Length: > 0 } || !IsBranchName(draftBranch)) return InvalidBranchName();
            var draftRef = BranchPrefix(id) + draftBranch;
            if (await git.ReadRefAsync(draftRef, ct) != revision) return Error.VersionMismatch();
            if (!await git.IsBranchStartAsync(revision, ct))
                return Error.Conflict("content.editor-draft-not-empty", "已有草稿提交，已保留此分支。");
            await git.DeleteDraftAsync(draftRef, revision, PendingRef(id, draftBranch), null, ct);
            return true;
        }, ct);

    public Task<Result<IReadOnlyList<ArticleDraftCommit>>> HistoryAsync(Guid id, string? draftBranch, CancellationToken ct)
        => WithDraftAsync<IReadOnlyList<ArticleDraftCommit>>(id, async (git, _, state) =>
        {
            if (state.Draft is not { } draft) return MissingBranch();
            return Result<IReadOnlyList<ArticleDraftCommit>>.Success(await git.ReadDraftHistoryAsync(draft, state.Upstream, ct));
        }, ct, draftBranch, refresh: false);

    public Task<Result<ArticleDraftDiff>> DiffAsync(Guid id, string? draftBranch, string revision, string? from, string? to,
        CancellationToken ct)
        => WithDraftAsync<ArticleDraftDiff>(id, async (git, post, state) =>
        {
            if (state.Draft != revision) return Error.VersionMismatch();
            if (from is not null && to is not null)
            {
                var history = await git.ReadDraftHistoryAsync(revision, state.Upstream, ct);
                if (!history.Any(commit => commit.Revision == from) || !history.Any(commit => commit.Revision == to))
                    return MissingCommit();
            }
            return new ArticleDraftDiff(await git.DiffAsync(from ?? state.Upstream, to ?? revision, post.Source.Path, ct));
        }, ct, draftBranch, refresh: false);

    public Task<Result<ArticlePreview>> PreviewSavedAsync(Guid id, string? draftBranch, string revision, CancellationToken ct)
        => WithDraftAsync<ArticlePreview>(id, async (git, post, state) =>
        {
            if (state.Draft is not { } draft) return MissingBranch();
            if (revision != draft && !(await git.ReadDraftHistoryAsync(draft, state.Upstream, ct)).Any(item => item.Revision == revision))
                return MissingCommit();
            var markdown = revision == draft ? state.Markdown : await git.ReadFileAsync(revision, post.Source.Path, ct);
            return markdown is null ? MissingBranch() : await BuildPreviewAsync(git, post, revision, markdown, ct);
        }, ct, draftBranch, refresh: false);

    public Task<Result<ArticlePreview>> PreviewAsync(Guid id, string markdown, CancellationToken ct)
        => WithRepositoryAsync<ArticlePreview>(id, async (git, _, post) =>
        {
            if (CheckMarkdown(markdown) is { } invalid) return invalid;
            if (await git.ReadRefAsync(EditorGit.Upstream, ct) is not { } upstream)
                return Error.Conflict("content.editor-load-first", "请先重新加载文章。");
            return await BuildPreviewAsync(git, post, upstream, markdown, ct);
        }, ct, readOnly: true);

    private async Task<Result<ArticlePreview>> BuildPreviewAsync(EditorGit git, AdminPostSummary post, string revision,
        string markdown, CancellationToken ct)
    {
        var images = await DraftImages.FindAsync(git, post.Id, markdown, ct);
        var plan = await PlanAsync(git, post, revision, ct, markdown, images);
        if (plan.Errors.Count > 0) return Invalid(plan.Errors);
        var model = plan.Posts.First(p => p.Post.Id == post.Id).Post;
        var hashes = images.Keys.Select(path => Path.GetFileNameWithoutExtension(path)).ToHashSet(StringComparer.Ordinal);
        var sources = plan.Assets.Where(asset => hashes.Contains(asset.Hash)).DistinctBy(asset => asset.Url)
            .ToDictionary(asset => asset.Url, asset => $"data:{asset.ContentType};base64,{Convert.ToBase64String(asset.Data)}");
        return new ArticlePreview(model.Slug, model.Title, model.Subtitle, model.Summary,
            (model.PublishedAt ?? clock.GetUtcNow()).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            model.UpdatedAt.ToString("O", CultureInfo.InvariantCulture), model.Category, model.Tags,
            model.Featured, model.ReadingMinutes, model.CoverImageUrl, model.ContentMd, sources);
    }

    public Task<Result<ArticleImageLink>> StageImageAsync(Guid id, byte[] bytes, CancellationToken ct)
        => WithRepositoryAsync<ArticleImageLink>(id, async (git, _, _) =>
        {
            if (bytes.Length > DraftImages.MaxImageBytes || DraftImages.Extension(bytes) is not { } extension)
                return Error.Validation("content.editor-image", "请使用不超过 2 MB 的 PNG、JPG、GIF 或 WebP 图片。");
            var name = Convert.ToHexStringLower(SHA256.HashData(bytes)) + extension;
            var blob = await git.StoreBlobAsync(bytes, ct);
            await git.UpdateRefAsync(DraftImages.RefFor(id, name), blob, null, ct);
            return new ArticleImageLink(DraftImages.PathFor(id, name));
        }, ct);

    public async Task<Result<ArticlePublish>> PublishAsync(Guid id, string? revision, CancellationToken ct, string? draftBranch = null)
    {
        var token = PublishToken;
        if (string.IsNullOrWhiteSpace(token))
            return Error.Conflict("content.editor-no-publish-token", "后端尚未配置 GitHub 发布令牌。");

        var published = await WithDraftAsync<string>(id, async (git, post, state) =>
        {
            if (revision is not null && await git.ReadRefAsync(PublishedRef(id, state.Name, revision), ct) is { } publishedCommit)
                return publishedCommit;
            if (state.Draft is not { } draft || draft != revision)
                return Error.VersionMismatch();
            if (post.Lock is not null)
                return Error.Conflict("content.editor-locked", "请先解除文章锁定。");
            if (state.Conflict is not null)
                return Error.Conflict("content.editor-conflict", "仓库里的文章已变化，请先解决冲突。");
            if (!state.HasChanges)
                return Error.Validation("content.editor-no-changes", "草稿没有可发布的改动。");

            var images = await DraftImages.FindAsync(git, id, state.Markdown, ct);
            var commit = await git.CreateCommitAsync(state.Upstream, post.Source.Path, state.Markdown,
                $"Publish article {id:N}", state.Upstream, null, ct, images);
            var plan = await PlanAsync(git, post, commit, ct);
            if (plan.Errors.Count > 0) return Invalid(plan.Errors);
            var candidate = plan.Posts.First(p => p.Post.Id == id).Post;
            if (candidate.Status == PostStatus.Draft)
                return Error.Validation("content.editor-draft", "请取消 draft 标记，并确保文件不在 posts/drafts/ 下。");

            var current = await store.GetAsync(ct);
            if (current is not { IsGitHub: true } || RepositoryUrl(current) != state.Url || current.Branch != state.Branch)
                return Error.Conflict("content.editor-repository-changed", "内容仓库已切换，请重新打开编辑器。");
            if ((await posts.AdminGetAsync(id, ct))?.Post is not { Lock: null } currentPost
                || currentPost.Status == PostStatus.Removed || currentPost.Source.Path != post.Source.Path)
                return Error.Conflict("content.editor-post-changed", "文章已锁定、移动或移除，请重新打开编辑器。");
            await git.UpdateRefAsync(state.PendingRef, commit, null, ct);
            await git.PushAsync(state.Url, state.Branch, commit, token, ct);
            await git.FinishDraftAsync(state.DraftRef, draft, state.PendingRef, PublishedRef(id, state.Name, draft), commit, ct);
            return commit;
        }, ct, draftBranch);

        if (!published.IsSuccess) return published.Error!;
        var run = await sync.SyncNowAsync(SyncTrigger.Manual, force: true, ct);
        if (!run.IsSuccess || run.Value.Outcome != SyncOutcome.Succeeded) sync.Request(SyncTrigger.Manual);
        return new ArticlePublish(published.Value, run.IsSuccess && run.Value.Outcome == SyncOutcome.Succeeded);
    }

    private async Task<SyncPlan> PlanAsync(EditorGit git, AdminPostSummary post, string revision, CancellationToken ct,
        string? markdown = null, IReadOnlyDictionary<string, string>? images = null)
    {
        var archive = await git.ReadArchiveAsync(revision, ct);
        if (markdown is not null)
        {
            var files = archive.Paths.ToDictionary(path => path, path => archive.Get(path)!, StringComparer.Ordinal);
            files[post.Source.Path] = Encoding.UTF8.GetBytes(markdown);
            if (images is not null)
                foreach (var (path, blob) in images)
                    files[path] = await git.ReadBlobAsync(blob, ct);
            archive = new ContentArchive(files);
        }
        var existing = await PostRepository.ListAllAsync(db, ct);
        var now = clock.GetUtcNow();
        var plan = ContentSyncEngine.Plan(archive, existing, revision, now, options.Value.DefaultOffset(now));
        if (plan.Errors.Count == 0 && !plan.Posts.Any(p => p.Post.Id == post.Id && p.Post.SourcePath == post.Source.Path))
            plan.Errors.Add(new SyncIssue(post.Source.Path, "id", "编辑已有文章时不能更换 ID 或清空文件。"));
        return plan;
    }

    private Task<Result<T>> WithDraftAsync<T>(Guid id,
        Func<EditorGit, AdminPostSummary, State, Task<Result<T>>> action, CancellationToken ct, string? draftBranch = null,
        bool refresh = true, bool upstreamOnly = false)
        => WithRepositoryAsync(id, async (git, repository, post) =>
        {
            var name = draftBranch ?? "";
            if (name.Length > 0 && !IsBranchName(name)) return InvalidBranchName();
            var url = RepositoryUrl(repository);
            var path = post.Source.Path;
            if (!PostDocumentParser.IsPostPath(path) || path.Contains('\\') || path.Split('/').Any(part => part is "" or "." or ".."))
                return Error.Validation("content.editor-path", "文章路径不受支持。");
            var draftRef = name.Length == 0 ? LegacyDraftRef(id) : BranchPrefix(id) + name;
            var pendingRef = PendingRef(id, name);
            var upstream = refresh ? null : await git.ReadRefAsync(EditorGit.Upstream, ct);
            if (upstream is null)
            {
                await git.FetchAsync(url, repository.Branch, repository.Token, ct);
                upstream = await git.ReadRefAsync(EditorGit.Upstream, ct)
                    ?? throw new EditorGitException("无法读取仓库发布分支。");
            }
            if (upstreamOnly)
            {
                var publishedMarkdown = await git.ReadFileAsync(upstream, path, ct);
                return publishedMarkdown is null ? MissingUpstreamFile() : await action(git, post,
                    new State(url, repository.Branch, name, draftRef, pendingRef, upstream, null, null, publishedMarkdown, publishedMarkdown, null));
            }
            var draftRead = git.ReadRefAsync(draftRef, ct);
            var pendingRead = git.ReadRefAsync(pendingRef, ct);
            var upstreamRead = git.ReadFileAsync(upstream, path, ct);
            await Task.WhenAll(draftRead, pendingRead, upstreamRead);
            var draft = await draftRead;
            var pending = await pendingRead;
            if (draft is not null && pending is not null && await git.IsAncestorAsync(pending, upstream, ct))
            {
                await git.FinishDraftAsync(draftRef, draft, pendingRef, PublishedRef(id, name, draft), pending, ct);
                draft = pending = null;
                sync.Request(SyncTrigger.Manual);
            }

            var upstreamFile = await upstreamRead;
            if (upstreamFile is null)
                return MissingUpstreamFile();

            var markdown = upstreamFile;
            ArticleConflict? conflict = null;
            if (draft is not null)
            {
                var draftFile = git.ReadFileAsync(draft, path, ct);
                var baseRead = git.MergeBaseAsync(draft, upstream, ct);
                await Task.WhenAll(draftFile, baseRead);
                markdown = await draftFile ?? throw new EditorGitException("草稿文件不存在。");
                var mergeBase = await baseRead;
                var original = mergeBase == upstream ? upstreamFile : mergeBase is null ? null : await git.ReadFileAsync(mergeBase, path, ct);
                if (original != upstreamFile && markdown != upstreamFile)
                    conflict = new ArticleConflict(original ?? "", upstreamFile);
            }
            return await action(git, post,
                new State(url, repository.Branch, name, draftRef, pendingRef, upstream, draft, pending, markdown, upstreamFile, conflict));
        }, ct);

    private async Task<Result<T>> WithRepositoryAsync<T>(Guid id,
        Func<EditorGit, RepositorySettings, AdminPostSummary, Task<Result<T>>> action, CancellationToken ct, bool readOnly = false)
    {
        if (await posts.AdminGetAsync(id, ct) is not { Post: { } post } || post.Status == PostStatus.Removed)
            return Error.NotFound("content.post-not-found", "文章不存在或已移除。");
        var repository = await store.GetAsync(ct);
        var root = EditorDirectory;
        if (repository is not { IsGitHub: true } || string.IsNullOrWhiteSpace(root))
            return Error.Conflict("content.editor-unavailable", "请连接 GitHub 仓库，并配置后端草稿目录。");
        var directory = Path.GetFullPath(Path.Combine(root, Hashing.Sha256Hex($"{RepositoryUrl(repository)}:{repository.Branch}")));
        try
        {
            var git = new EditorGit(directory);
            if (readOnly)
                return File.Exists(Path.Combine(directory, "HEAD"))
                    ? await action(git, repository, post)
                    : Error.Conflict("content.editor-load-first", "请先重新加载文章。");
            Directory.CreateDirectory(directory);
            await using var lease = new FileStream(Path.Combine(directory, "editor.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            await git.InitializeAsync(ct);
            return await action(git, repository, post);
        }
        catch (EditorGitException ex)
        {
            return Error.Conflict("content.editor-git", ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Error.Conflict("content.editor-busy", "草稿库正在使用或无法访问，请稍后重试。");
        }
    }

    private ArticleDraft View(AdminPostSummary post, State state)
        => new(post.Title, post.Source.Path, state.Branch, state.Markdown, state.Revision,
            state.Upstream, state.Draft is not null, post.Lock is null && !string.IsNullOrWhiteSpace(PublishToken),
            state.Conflict, state.Name, state.HasChanges);

    private static Error Invalid(IReadOnlyList<SyncIssue> issues)
        => Error.Validation("content.editor-invalid", string.Join("；", issues.Take(4).Select(issue => $"{issue.Path}：{issue.Message}")));

    private static Error? CheckMarkdown(string markdown)
        => string.IsNullOrWhiteSpace(markdown) || Encoding.UTF8.GetByteCount(markdown) > 1_000_000
            ? Error.Validation("content.editor-content", "文章不能为空，且不能超过 1 MB。") : null;

    private static string RepositoryUrl(RepositorySettings repository)
        => $"{GitHubClient.WebBaseUrl}/{Uri.EscapeDataString(repository.Owner)}/{Uri.EscapeDataString(repository.Name)}.git";

    private static string BranchPrefix(Guid id) => $"refs/heads/article-drafts/{id:N}/";
    private static string LegacyDraftRef(Guid id) => $"refs/heads/drafts/{id:N}";
    private static string PendingRef(Guid id, string name) => name.Length == 0
        ? $"refs/blog/pending/{id:N}"
        : $"refs/blog/pending-branches/{id:N}/{name}";

    private static string PublishedRef(Guid id, string name, string revision) => name.Length == 0
        ? $"refs/blog/published/{id:N}/{revision}"
        : $"refs/blog/published-branches/{id:N}/{name}/{revision}";

    private static Error MissingBranch() => Error.NotFound("content.editor-branch-not-found", "此草稿分支已不存在。");
    private static Error MissingCommit() => Error.NotFound("content.editor-draft-commit", "此分支没有这个草稿提交。");
    private static Error MissingUpstreamFile() => Error.Conflict("content.editor-moved", "仓库已移除或移动此文件，请先同步内容仓库。");
    private static Error InvalidBranchName() => Error.Validation("content.editor-branch-name",
        "分支名须以中文、小写字母或数字开头，可包含连字符和下划线，最多 40 位。");
    private static bool IsBranchName(string name) => name.Length <= 40 && IsBranchLetter(name.EnumerateRunes().First())
        && name.EnumerateRunes().All(rune => IsBranchLetter(rune) || rune.Value is '-' or '_');
    private static bool IsBranchLetter(Rune rune) => rune.Value is >= 'a' and <= 'z' or >= '0' and <= '9'
        || Rune.GetUnicodeCategory(rune) == UnicodeCategory.OtherLetter;

    private sealed record State(string Url, string Branch, string Name, string DraftRef, string PendingRef, string Upstream,
        string? Draft, string? Pending, string Markdown, string UpstreamMarkdown, ArticleConflict? Conflict)
    {
        public string Revision => Draft ?? Upstream;
        public bool MissingBranch => Name.Length > 0 && Draft is null;
        public bool HasChanges => Markdown != UpstreamMarkdown;
    }
}
