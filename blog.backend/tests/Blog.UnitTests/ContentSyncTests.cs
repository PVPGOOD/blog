using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Content.Domain;
using Blog.Modules.Content.Repository;
using Blog.Modules.Content.Sync;

namespace Blog.UnitTests;

public class FrontMatterTests
{
    private static readonly TimeSpan Cst = TimeSpan.FromHours(8);

    [Fact]
    public void Splits_front_matter_and_reads_typed_values()
    {
        var fm = FrontMatter.Parse("""
            ---
            title: "标题: 带冒号"
            draft: true
            tags:
              - a
              - b
            category:
            date: 2026-09-16 10:00
            ---
            正文
            """, out var body, out var error)!;

        Assert.Null(error);
        Assert.Equal("正文", body.Trim());
        Assert.Equal("标题: 带冒号", fm.String("title", out _));
        Assert.True(fm.Bool("draft", out _));
        Assert.Equal(["a", "b"], fm.List("tags", out _));
        Assert.Null(fm.String("category", out _));
        Assert.Equal(new DateTimeOffset(2026, 9, 16, 10, 0, 0, Cst), fm.Date("date", Cst, out _));
    }

    [Theory]
    [InlineData("2026-09-16", 2026, 9, 16, 0, 0, 8)]
    [InlineData("2026-09-16T10:30:00+09:00", 2026, 9, 16, 10, 30, 9)]
    [InlineData("2026-09-16T02:30:00Z", 2026, 9, 16, 2, 30, 0)]
    public void Dates_default_to_configured_offset(string text, int y, int mo, int d, int h, int mi, int offset)
    {
        Assert.True(FrontMatter.TryParseDate(text, Cst, out var value));
        Assert.Equal(new DateTimeOffset(y, mo, d, h, mi, 0, TimeSpan.FromHours(offset)), value);
    }

    [Fact]
    public void Yaml_errors_report_the_line()
    {
        Assert.Null(FrontMatter.Parse("---\ntitle: [unclosed\n---\n", out _, out var error));
        Assert.Contains("第", error);
    }

    [Fact]
    public void Files_without_front_matter_return_null_without_error()
    {
        Assert.Null(FrontMatter.Parse("# 标题\n正文", out var body, out var error));
        Assert.Null(error);
        Assert.StartsWith("# 标题", body);
    }
}

public class ContentSyncEngineTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 16, 12, 0, 0, TimeSpan.FromHours(8));
    private static readonly TimeSpan Cst = TimeSpan.FromHours(8);
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private static ContentArchive Archive(params (string Path, string Text)[] files)
    {
        var dict = files.ToDictionary(f => f.Path, f => Encoding.UTF8.GetBytes(f.Text));
        dict["posts/assets/cat.png"] = Png;
        return new ContentArchive(dict);
    }

    private static string PostFile(string title, string slug, string extra = "", string body = "正文")
        => $"---\ntitle: {title}\nslug: {slug}\n{extra}\n---\n{body}\n";

    [Theory]
    [InlineData("前 %%注释%% 后", "前  后")]
    [InlineData("前\n\n%%\n多行\n注释\n%%\n\n后", "前\n\n\n\n后")]
    [InlineData("前 <!-- 注释 --> 后", "前  后")]
    [InlineData("`%%行内代码%%` 与 %%注释%%", "`%%行内代码%%` 与 ")]
    [InlineData("```\n%%代码块%%\n<!-- 代码块 -->\n```\n%%注释", "```\n%%代码块%%\n<!-- 代码块 -->\n```")]
    [InlineData("前 %%没有结束", "前 ")]
    [InlineData("%%含 [链接](missing.md) 与 ![](assets/missing.png)%% 正文", " 正文")]
    public void Obsidian_and_html_comments_are_not_published(string body, string expected)
    {
        var archive = Archive(("posts/a.md", PostFile("A", "a", "", body)));
        var plan = ContentSyncEngine.Plan(archive, [], "c1", Now, Cst);
        Assert.Empty(plan.Errors);
        Assert.Equal(expected, Assert.Single(plan.Posts).Post.ContentMd.TrimEnd('\n'));
    }

    [Fact]
    public void Blank_files_are_skipped_but_emptying_an_existing_post_is_an_error()
    {
        var archive = Archive(
            ("posts/a.md", PostFile("A", "a")),
            ("posts/你好，世界.md", ""),
            ("posts/bom.md", "\uFEFF \r\n\t\n"),
            ("posts/no-front-matter.md", "只有正文"));
        var plan = ContentSyncEngine.Plan(archive, [], "c1", Now, Cst);
        Assert.Contains(plan.Errors, e => e.Path == "posts/no-front-matter.md");
        Assert.DoesNotContain(plan.Errors, e => e.Path is "posts/你好，世界.md" or "posts/bom.md");

        plan = ContentSyncEngine.Plan(Archive(("posts/a.md", PostFile("A", "a")), ("posts/你好，世界.md", "")), [], "c1", Now, Cst);
        Assert.Empty(plan.Errors);
        Assert.Contains(plan.Warnings, w => w.Path == "posts/你好，世界.md" && w.Message.Contains("已跳过"));
        var post = Assert.Single(plan.Posts).Post;

        var emptied = ContentSyncEngine.Plan(Archive(("posts/a.md", "  \n")), [post], "c2", Now, Cst);
        Assert.Contains(emptied.Errors, e => e.Path == "posts/a.md" && e.Message.Contains("文件是空的"));
    }

    [Theory]
    [InlineData("---\ntitle: A\n<<<<<<< HEAD\nslug: a\n=======\nslug: b\n>>>>>>> 1a2b3c4\n---\n正文\n", 3)]
    [InlineData("---\ntitle: A\nslug: a\n---\n前\n<<<<<<< HEAD\n我的\n=======\n他的\n>>>>>>> origin/main\n", 6)]
    [InlineData("---\r\ntitle: A\r\nslug: a\r\n---\r\n<<<<<<< ours\r\n||||||| base\r\n=======\r\n>>>>>>>\r\n", 5)]
    public void Unresolved_merge_conflicts_reject_the_file(string text, int line)
    {
        var plan = ContentSyncEngine.Plan(Archive(("posts/a.md", text)), [], "c1", Now, Cst);
        var error = Assert.Single(plan.Errors);
        Assert.Equal("posts/a.md", error.Path);
        Assert.Contains($"第 {line} 行起有未解决的 Git 冲突", error.Message);
    }

    [Fact]
    public void Conflict_markers_in_code_blocks_and_setext_headings_are_content()
    {
        const string body = "```diff\n<<<<<<< HEAD\na\n=======\nb\n>>>>>>> main\n```\n\n标题\n=======\n\n<<<<<<<< 八个不算\n>>>>>>>> 八个不算\n";
        var plan = ContentSyncEngine.Plan(Archive(("posts/a.md", PostFile("A", "a", "", body))), [], "c1", Now, Cst);
        Assert.Empty(plan.Errors);
        Assert.Contains(">>>>>>> main", Assert.Single(plan.Posts).Post.ContentMd);
    }

    [Fact]
    public void Files_in_the_drafts_folder_are_always_drafts_and_links_can_use_bare_file_names()
    {
        var archive = Archive(
            ("posts/drafts/wip.md", PostFile("WIP", "wip", "draft: false")),
            ("posts/2026/a.md", PostFile("A", "a", "", "见 [B](b.md) 与 [WIP](wip.md)\n\n![](cat.png)")),
            ("posts/2025/b.md", PostFile("B", "b")));
        var plan = ContentSyncEngine.Plan(archive, [], "c1", Now, Cst);

        Assert.Empty(plan.Errors);
        var posts = plan.Posts.ToDictionary(p => p.Post.Slug, p => p.Post);
        Assert.Equal(PostStatus.Draft, posts["wip"].Status);
        Assert.Contains(plan.Warnings, w => w.Path == "posts/drafts/wip.md" && w.Field == "draft");
        Assert.Contains("[B](/post/b)", posts["a"].ContentMd);
        Assert.Contains("见 [B](/post/b) 与 WIP", posts["a"].ContentMd);
        Assert.Contains("/media/", posts["a"].ContentMd);
    }

    [Fact]
    public void Published_post_tells_whether_the_summary_is_an_excerpt()
    {
        var archive = Archive(
            ("posts/a.md", PostFile("A", "a", "", "这是章头")),
            ("posts/b.md", PostFile("B", "b", "summary: 自己写的摘要", "这是章头")));
        var posts = ContentSyncEngine.Plan(archive, [], "c1", Now, Cst).Posts.ToDictionary(p => p.Post.Slug, p => p.Post);
        Assert.True(posts["a"].ToPublished().SummaryIsExcerpt);
        Assert.False(posts["b"].ToPublished().SummaryIsExcerpt);
    }

    [Fact]
    public void Created_comes_from_front_matter_then_date_then_first_sync()
    {
        var archive = Archive(
            ("posts/a.md", PostFile("A", "a", "date: 2026-09-01 10:00\ncreated: 2026-08-20 09:30")),
            ("posts/b.md", PostFile("B", "b", "date: 2026-09-01 10:00")),
            ("posts/c.md", PostFile("C", "c")));
        var posts = ContentSyncEngine.Plan(archive, [], "c1", Now, Cst).Posts.ToDictionary(p => p.Post.Slug, p => p.Post);

        Assert.Equal(new DateTimeOffset(2026, 8, 20, 9, 30, 0, Cst), posts["a"].CreatedAt);
        Assert.Equal(new DateTimeOffset(2026, 9, 1, 10, 0, 0, Cst), posts["b"].CreatedAt);
        Assert.Equal(Now, posts["c"].CreatedAt);
        Assert.Equal(posts["a"].CreatedAt, posts["a"].ToSummary().CreatedAt);
    }

    [Fact]
    public void Lastmod_is_used_when_changed_otherwise_content_changes_bump_the_update_time()
    {
        const string front = "date: 2026-09-01 10:00\nlastmod: 2026-09-10 08:00";
        var first = ContentSyncEngine.Plan(Archive(("posts/a.md", PostFile("A", "a", front, "v1"))), [], "c1", Now, Cst);
        var post = Assert.Single(first.Posts).Post;
        Assert.Equal(new DateTimeOffset(2026, 9, 10, 8, 0, 0, Cst), post.UpdatedAt);

        // 内容改了、lastmod 没改（没用「更新当前文章」直接提交）→ 同步时间
        var later = Now.AddHours(1);
        var edited = Assert.Single(ContentSyncEngine.Plan(Archive(("posts/a.md", PostFile("A", "a", front, "v2"))), [post], "c2", later, Cst).Posts).Post;
        Assert.Equal(later, edited.UpdatedAt);

        // lastmod 改了 → 用 lastmod
        var bumped = Assert.Single(ContentSyncEngine.Plan(
            Archive(("posts/a.md", PostFile("A", "a", "date: 2026-09-01 10:00\nlastmod: 2026-09-12 21:15", "v3"))), [edited], "c3", later.AddHours(1), Cst).Posts).Post;
        Assert.Equal(new DateTimeOffset(2026, 9, 12, 21, 15, 0, Cst), bumped.UpdatedAt);

        // 什么都没改 → 不变
        var same = Assert.Single(ContentSyncEngine.Plan(
            Archive(("posts/a.md", PostFile("A", "a", "date: 2026-09-01 10:00\nlastmod: 2026-09-12 21:15", "v3"))), [bumped], "c4", later.AddHours(2), Cst).Posts);
        Assert.Equal(PostChange.Unchanged, same.Change);
        Assert.Equal(bumped.UpdatedAt, same.Post.UpdatedAt);
    }

    [Fact]
    public void Links_to_locked_posts_are_plain_text()
    {
        var locked = new Post { Id = Guid.NewGuid(), Slug = "secret", Title = "旧", SourcePath = "posts/secret.md", LockedAt = Now, Status = PostStatus.Published };
        var archive = Archive(
            ("posts/a.md", PostFile("A", "a", "", "见 [[secret|那篇]]")),
            ("posts/secret.md", PostFile("秘密", "secret")));
        var plan = ContentSyncEngine.Plan(archive, [locked], "c1", Now, Cst);
        Assert.Contains("见 那篇", plan.Posts.Single(p => p.Post.Slug == "a").Post.ContentMd);
    }

    [Fact]
    public void New_repository_derives_status_rewrites_links_and_collects_assets()
    {
        var id = Guid.NewGuid();
        var archive = Archive(
            ("posts/a.md", PostFile("文章 A", "a", $"id: {id}\ndate: 2026-09-01\ncover: assets/cat.png",
                "![猫](assets/cat.png)\n\n见 [[文章 D]] 与 [D](d.md#小节)\n\n草稿 [[文章 B]] 与 [B](b.md#小节)、定时 [[c|C 文章]]\n\n```\n![](assets/missing.png) [[不存在]]\n```\n`[[行内]]`")),
            ("posts/b.md", PostFile("文章 B", "b", "draft: true")),
            ("posts/d.md", PostFile("文章 D", "d")),
            ("posts/c.md", PostFile("文章 C", "c", "date: 2026-10-01 09:00")),
            ("posts/_notes.md", "不是文章"),
            ("README.md", "# readme"));

        var plan = ContentSyncEngine.Plan(archive, [], "c1", Now, Cst);

        Assert.Empty(plan.Errors);
        var a = plan.Posts.Single(p => p.Post.Slug == "a").Post;
        var b = plan.Posts.Single(p => p.Post.Slug == "b").Post;
        var c = plan.Posts.Single(p => p.Post.Slug == "c").Post;
        Assert.Equal(4, plan.Posts.Count);
        Assert.All(plan.Posts, p => Assert.Equal(PostChange.Added, p.Change));

        Assert.Equal(id, a.Id);
        Assert.Equal(PostStatus.Published, a.Status);
        Assert.Equal(new DateTimeOffset(2026, 9, 1, 0, 0, 0, Cst), a.PublishedAt);
        Assert.Equal(PostStatus.Draft, b.Status);
        Assert.Equal(PostStatus.Scheduled, c.Status);
        Assert.Equal(new DateTimeOffset(2026, 10, 1, 9, 0, 0, Cst), c.PublishAt);

        var asset = Assert.Single(plan.Assets);
        Assert.Equal($"/media/{asset.Hash}.png", a.CoverImageUrl);
        Assert.Contains($"![猫](/media/{asset.Hash}.png)", a.ContentMd);
        Assert.Contains("[文章 D](/post/d)", a.ContentMd);
        Assert.Contains("[D](/post/d#", a.ContentMd);
        // 指向草稿、定时文章的链接只保留文字，不暴露 slug 与标题
        Assert.Contains("草稿 文章 B 与 B、定时 C 文章", a.ContentMd);
        Assert.DoesNotContain("/post/b", a.ContentMd);
        Assert.DoesNotContain("/post/c", a.ContentMd);
        Assert.Contains(plan.Warnings, w => w.Message.Contains("未公开的文章「文章 B」"));
        Assert.Contains("![](assets/missing.png) [[不存在]]", a.ContentMd);
        Assert.Contains("`[[行内]]`", a.ContentMd);
        Assert.Contains("<img", a.ContentHtml);

        Assert.Contains(plan.Events, e => e is PostPublished { Slug: "a" });
        Assert.Contains(plan.Events, e => e is PostScheduled { Slug: "c" });
        Assert.DoesNotContain(plan.Events, e => e is PostPublished { Slug: "b" });
    }

    [Fact]
    public void Any_error_rejects_the_whole_commit()
    {
        var archive = Archive(
            ("posts/a.md", PostFile("A", "same")),
            ("posts/b.md", PostFile("B", "same")),
            ("posts/c.md", "---\nslug: no-title\n---\n"),
            ("posts/d.md", PostFile("D", "d", body: "![](assets/nope.png)")),
            ("posts/e.md", PostFile("E", "e", "date: 16/09/2026")));

        var plan = ContentSyncEngine.Plan(archive, [], "c1", Now, Cst);

        Assert.Empty(plan.Posts);
        Assert.Contains(plan.Errors, e => e is { Path: "posts/a.md", Field: "slug" });
        Assert.Contains(plan.Errors, e => e is { Path: "posts/b.md", Field: "slug" });
        Assert.Contains(plan.Errors, e => e is { Path: "posts/c.md", Field: "title" });
        Assert.Contains(plan.Errors, e => e.Path == "posts/d.md" && e.Message.Contains("找不到图片"));
        Assert.Contains(plan.Errors, e => e is { Path: "posts/e.md", Field: "date" });
    }

    [Fact]
    public void Slug_change_keeps_identity_and_records_redirect()
    {
        var id = Guid.NewGuid();
        var first = ContentSyncEngine.Plan(Archive(("posts/a.md", PostFile("A", "old", $"id: {id}"))), [], "c1", Now, Cst);
        var existing = first.Posts.Select(p => p.Post).ToList();

        var second = ContentSyncEngine.Plan(Archive(("posts/renamed.md", PostFile("A", "new", $"id: {id}"))), existing, "c2", Now.AddHours(1), Cst);

        var planned = Assert.Single(second.Posts);
        Assert.Equal(id, planned.Post.Id);
        Assert.Equal(PostChange.Updated, planned.Change);
        Assert.Contains(second.Redirects, r => r is { OldSlug: "old", Origin: ContentSyncEngine.AutoRedirect });
        Assert.Contains(second.Events, e => e is PostSlugChanged { OldSlug: "old", NewSlug: "new" });
    }

    [Fact]
    public void Unchanged_files_are_detected_and_posts_without_id_match_by_path()
    {
        var archive = Archive(("posts/a.md", PostFile("A", "a")));
        var first = ContentSyncEngine.Plan(archive, [], "c1", Now, Cst);
        var existing = first.Posts.Select(p => p.Post).ToList();

        var second = ContentSyncEngine.Plan(archive, existing, "c2", Now.AddDays(1), Cst);

        var planned = Assert.Single(second.Posts);
        Assert.Equal(existing[0].Id, planned.Post.Id);
        Assert.Equal(PostChange.Unchanged, planned.Change);
        Assert.Empty(second.Events);
    }

    [Fact]
    public void Deleted_files_become_removed_and_free_their_slug()
    {
        var first = ContentSyncEngine.Plan(Archive(("posts/a.md", PostFile("A", "taken", $"id: {Guid.NewGuid()}"))), [], "c1", Now, Cst);
        var existing = first.Posts.Select(p => p.Post).ToList();

        var second = ContentSyncEngine.Plan(Archive(("posts/b.md", PostFile("B", "taken", $"id: {Guid.NewGuid()}"))), existing, "c2", Now, Cst);

        var removed = second.Posts.Single(p => p.Post.Id == existing[0].Id);
        Assert.Equal(PostChange.Removed, removed.Change);
        Assert.Equal(PostStatus.Removed, removed.Post.Status);
        Assert.StartsWith("__removed-", removed.Post.Slug);
        Assert.Contains(second.Events, e => e is PostUnpublished { PostId: var id } && id == existing[0].Id);
        Assert.Contains(second.Posts, p => p.Change == PostChange.Added && p.Post.Slug == "taken");
    }

    [Fact]
    public void Locked_posts_stay_hidden_across_syncs()
    {
        var first = ContentSyncEngine.Plan(Archive(("posts/a.md", PostFile("A", "a", body: "v1"))), [], "c1", Now, Cst);
        var existing = first.Posts.Select(p => p.Post).ToList();
        existing[0].LockedAt = Now;

        var second = ContentSyncEngine.Plan(Archive(("posts/a.md", PostFile("A", "a", body: "v2"))), existing, "c2", Now, Cst);

        var post = Assert.Single(second.Posts).Post;
        Assert.NotNull(post.LockedAt);
        Assert.False(post.IsPublic);
        Assert.Empty(second.Events);
    }

    [Fact]
    public void Redirect_from_conflicting_with_another_slug_is_an_error()
    {
        var plan = ContentSyncEngine.Plan(Archive(
            ("posts/a.md", PostFile("A", "a", "redirect_from: [b]")),
            ("posts/b.md", PostFile("B", "b"))), [], "c1", Now, Cst);

        Assert.Contains(plan.Errors, e => e is { Path: "posts/a.md", Field: "redirect_from" });
    }
}

public class ContentTemplateTests
{
    [Fact]
    public void Template_contains_obsidian_setup_with_dot_folders_and_fresh_example_id()
    {
        var files = ContentTemplate.Files().ToDictionary(f => f.Path, f => f.Content);

        Assert.Contains("README.md", files.Keys);
        Assert.Contains(".gitignore", files.Keys);
        Assert.Contains("templates/新文章.md", files.Keys);
        Assert.Contains(".obsidian/app.json", files.Keys);
        Assert.Contains(".obsidian/plugins/obsidian-git/main.js", files.Keys);
        Assert.Contains(".obsidian/plugins/myblog/main.js", files.Keys);
        Assert.DoesNotContain(files.Keys, p => p.Contains('\\') || p.Contains("_obsidian"));

        var example = Encoding.UTF8.GetString(files[ContentTemplate.ExamplePostPath]);
        Assert.DoesNotContain(ContentTemplate.ExampleIdPlaceholder, example);
        Assert.Contains("id: ", example);

        // 模板带版本号，维护用的文件不进入内容仓库
        using var version = JsonDocument.Parse(files[ContentTemplate.VersionFilePath]);
        Assert.Equal("blog-content-template", version.RootElement.GetProperty("name").GetString());
        Assert.Matches(@"^\d+\.\d+\.\d+$", version.RootElement.GetProperty("version").GetString());
        Assert.DoesNotContain(files.Keys, p => p is "TEMPLATE.md" or "CHANGELOG.md" or ".gitattributes" || p.StartsWith("scripts/", StringComparison.Ordinal));
    }

    [Fact]
    public void Missing_files_skip_existing_ones_and_the_example_when_posts_exist()
    {
        var changes = ContentTemplate.Changes(new Dictionary<string, string> { ["README.md"] = "x", ["posts/mine.md"] = "y" });
        var missing = changes.Select(f => f.Path).ToList();
        Assert.DoesNotContain("README.md", missing);
        Assert.DoesNotContain(ContentTemplate.ExamplePostPath, missing);
        Assert.Contains(".obsidian/app.json", missing);
        Assert.All(changes, c => Assert.Null(c.ReplaceSha));
    }

    [Fact]
    public void Plugin_files_are_updated_when_they_differ_but_user_files_are_never_overwritten()
    {
        var template = ContentTemplate.Files().ToDictionary(f => f.Path, f => f.Content);
        var existing = template.ToDictionary(f => f.Key, f => ContentTemplate.GitBlobSha(f.Value));
        Assert.Empty(ContentTemplate.Changes(existing));

        existing[".obsidian/plugins/myblog/main.js"] = "0123456789abcdef0123456789abcdef01234567";
        existing["README.md"] = "fedcba9876543210fedcba9876543210fedcba98";
        existing[ContentTemplate.PluginSettingsPath] = "fedcba9876543210fedcba9876543210fedcba98";

        var change = Assert.Single(ContentTemplate.Changes(existing));
        Assert.Equal(".obsidian/plugins/myblog/main.js", change.Path);
        Assert.Equal("0123456789abcdef0123456789abcdef01234567", change.ReplaceSha);
        Assert.Equal(template[change.Path], change.Content);
    }

    [Fact]
    public void Git_blob_sha_matches_git()
    {
        Assert.Equal("e69de29bb2d1d6434b8b29ae775ad8c2e48c5391", ContentTemplate.GitBlobSha([]));
        Assert.Equal("ce013625030ba8dba906f756967f9e9ca394464a", ContentTemplate.GitBlobSha("hello\n"u8.ToArray()));
    }

    [Theory]
    [InlineData("https://blog.example.com/", "https://blog.example.com")]
    [InlineData("javascript:alert(1)", "")]
    [InlineData(null, "")]
    public void Plugin_settings_carry_the_site_url(string? siteUrl, string expected)
    {
        using var json = JsonDocument.Parse(ContentTemplate.PluginSettings(siteUrl));
        Assert.Equal(expected, json.RootElement.GetProperty("siteUrl").GetString());
        Assert.True(json.RootElement.GetProperty("pushAfterPublish").GetBoolean());
    }

    [Fact]
    public void Template_example_post_passes_validation()
    {
        var files = ContentTemplate.Files().ToDictionary(f => f.Path, f => f.Content);
        var plan = ContentSyncEngine.Plan(new ContentArchive(files), [], "c1", DateTimeOffset.UtcNow, TimeSpan.FromHours(8));
        Assert.Empty(plan.Errors);
        Assert.Equal(PostStatus.Draft, Assert.Single(plan.Posts).Post.Status);
    }
}

public class ContentArchiveTests
{
    [Fact]
    public void Gitea_archive_top_level_directory_is_stripped()
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
        using (var writer = new TarWriter(gzip))
        {
            writer.WriteEntry(new PaxTarEntry(TarEntryType.Directory, "blog-content/"));
            var file = new PaxTarEntry(TarEntryType.RegularFile, "blog-content/posts/a.md") { DataStream = new MemoryStream(Encoding.UTF8.GetBytes("hi")) };
            writer.WriteEntry(file);
        }

        var archive = ContentArchive.FromTarGz(buffer.ToArray());

        Assert.Equal(["posts/a.md"], archive.Paths);
        Assert.Equal("hi", Encoding.UTF8.GetString(archive.Get("posts/a.md")!));
    }

    [Theory]
    [InlineData("posts/a.md", true)]
    [InlineData("posts/sub/b.md", true)]
    [InlineData("posts/_draft-notes.md", false)]
    [InlineData("posts/assets/readme.md", false)]
    [InlineData("templates/新文章.md", false)]
    [InlineData("README.md", false)]
    public void Only_markdown_under_posts_are_posts(string path, bool expected) => Assert.Equal(expected, PostDocumentParser.IsPostPath(path));
}
