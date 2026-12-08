using Blog.Api.Constraints;
using Blog.Api.Endpoints;
using Blog.Api.Errors;
using Blog.Api.Moderation;
using Blog.BuildingBlocks.Context;
using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Paging;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Analytics;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Site.Contracts;
using Blog.Modules.Site.Seo;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Blog.UnitTests;

public class StateMachineTests
{
    private enum S { A, B }
    private enum Act { Go, Back }

    [Fact]
    public void Permitted_transition_returns_next_state()
    {
        var machine = new StateMachine<S, Act>("test.invalid").Permit(S.A, Act.Go, S.B);
        Assert.Equal(S.B, machine.Fire(S.A, Act.Go).Value);
        Assert.Equal([Act.Go], machine.AllowedActions(S.A));
    }

    [Fact]
    public void Unknown_transition_is_conflict()
    {
        var result = new StateMachine<S, Act>("test.invalid").Permit(S.A, Act.Go, S.B).Fire(S.B, Act.Go);
        Assert.False(result.IsSuccess);
        Assert.Equal("test.invalid", result.Error!.Code);
        Assert.Equal(Blog.BuildingBlocks.Results.ErrorKind.Conflict, result.Error.Kind);
    }
}

public class IndexPolicyTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public void Tag_with_fewer_than_two_posts_is_noindex()
    {
        Assert.False(IndexPolicy.Decide(new TagSubject("/tags/a", "a", 1, Now)).Index);
        Assert.True(IndexPolicy.Decide(new TagSubject("/tags/a", "a", 2, Now)).Index);
    }

    [Fact]
    public void Search_result_list_is_noindex() => Assert.False(IndexPolicy.Decide(new PostListSubject("/posts", true, Now)).Index);

    [Fact]
    public void Moved_and_gone_map_to_status_codes()
    {
        Assert.Equal(301, IndexPolicy.Decide(new MovedSubject("/post/a", "/post/b")).StatusCode);
        Assert.Equal(410, IndexPolicy.Decide(new GoneSubject("/post/a")).StatusCode);
        Assert.Equal(404, IndexPolicy.Decide(new NotFoundSubject("/x")).StatusCode);
    }

    [Fact]
    public void Guestbook_is_noindex_but_links_page_is_indexed()
    {
        Assert.False(IndexPolicy.Decide(new StaticPageSubject("/guestbook", "guestbook", "留言板", null, null)).Index);
        // 友链页需要被收录，页面上的友站链接才会持续被搜索引擎跟随
        Assert.True(IndexPolicy.Decide(new StaticPageSubject("/links", "links", "友链", null, null)).Index);
    }

    [Fact]
    public void Post_can_opt_out_of_indexing()
    {
        var post = new PostSubject("/post/a", Guid.NewGuid(), "a", "A", "d", null, Now, Now, null, [], null, null, null, null, NoIndex: true);
        Assert.False(IndexPolicy.Decide(post).Index);
    }
}

public class ModerationTests
{
    private static LocalWordFilter Filter(string[] block, string[] review)
        => new(Options.Create(new ModerationOptions { BlockWords = block, ReviewWords = review, WordListPath = null }), new FakeEnvironment());

    private static ModerationRequest Request(string text) => new("/api/comments", [new ModeratedField("contentMd", text)], true, null);

    [Fact]
    public async Task Block_word_rejects_even_with_separators()
    {
        var result = await Filter(["违禁词"], []).ModerateAsync(Request("这是 违-禁 词 啊"), default);
        Assert.Equal(ModerationVerdict.Reject, result.Verdict);
    }

    [Fact]
    public async Task Review_word_and_link_spam_go_to_review()
    {
        Assert.Equal(ModerationVerdict.Review, (await Filter([], ["加微信"]).ModerateAsync(Request("请加微信"), default)).Verdict);
        var links = string.Join(" ", Enumerable.Range(0, 4).Select(i => $"https://spam{i}.example.com"));
        Assert.Equal(ModerationVerdict.Review, (await Filter([], []).ModerateAsync(Request(links), default)).Verdict);
    }

    [Fact]
    public async Task Fullwidth_letters_do_not_bypass_block_words()
        => Assert.Equal(ModerationVerdict.Reject, (await Filter(["spam"], []).ModerateAsync(Request("ＳＰＡＭ ｓｐａｍ"), default)).Verdict);

    [Fact]
    public async Task Clean_text_passes() => Assert.Equal(ModerationVerdict.Pass, (await Filter(["x1x"], ["y1y"]).ModerateAsync(Request("正常的评论"), default)).Verdict);

    private sealed class FakeEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Test";
        public string ApplicationName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

public class TextAndHttpHelperTests
{
    [Theory]
    [InlineData("  hello\u200B世界\r\n  ", "hello世界")]
    [InlineData("测试：你好，世界！（全角标点保留）", "测试：你好，世界！（全角标点保留）")]
    [InlineData("e\u0301", "\u00e9")]
    public void Normalizer_keeps_original_punctuation_and_strips_invisible_characters(string input, string expected)
        => Assert.Equal(expected, TextNormalizer.Normalize(input));

    [Fact]
    public void Undeclared_string_fields_are_detected()
    {
        Assert.Empty(RequestBodyModel.For(typeof(ConnectRepositoryBody)).UndeclaredFields);
        Assert.Single(RequestBodyModel.For(typeof(UndeclaredBody)).UndeclaredFields);
    }

    [Theory]
    [InlineData("\"12\"", 12L)]
    [InlineData("W/\"7\"", 7L)]
    [InlineData("garbage", null)]
    public void ETag_parsing(string header, long? expected) => Assert.Equal(expected, ETags.Parse(header));

    [Theory]
    [InlineData("/admin", "/admin")]
    [InlineData("//evil.com", "/")]
    [InlineData("https://evil.com", "/")]
    [InlineData("https://dash.pvpgood.com/posts", "https://dash.pvpgood.com/posts")]
    public void Return_url_is_restricted(string input, string expected)
        => Assert.Equal(expected, IdentityEndpoints.SafeReturnUrl(input, new Blog.Api.AuthOptions { AllowedReturnUrls = ["https://dash.pvpgood.com"] }));

    [Fact]
    public void Slugs_accept_cjk_and_reject_symbols()
    {
        Assert.True(Slugs.IsValid("模块化-单体_1"));
        Assert.False(Slugs.IsValid("a/b"));
        Assert.Equal("hello-world", Slugs.FromTitle("Hello, World!"));
    }

    [Fact]
    public void Markdown_strips_dangerous_links()
    {
        var html = MarkdownRenderer.RenderComment("[x](javascript:alert(1)) <script>alert(1)</script>");
        Assert.DoesNotContain("javascript:", html);
        Assert.DoesNotContain("<script>", html);
    }

    [Fact]
    public void Comment_links_are_marked_as_user_content_and_images_become_links()
    {
        var html = MarkdownRenderer.RenderComment("[spam](https://spam.example/) https://auto.example/x [站内](/post/a) [邮件](mailto:a@b.c) ![追踪](https://tracker.example/p.gif) ![](https://tracker.example/q.gif)");

        Assert.Contains("""<a href="https://spam.example/" rel="nofollow ugc noopener" target="_blank">spam</a>""", html);
        Assert.Contains("""<a href="https://auto.example/x" rel="nofollow ugc noopener" target="_blank">""", html);
        Assert.Contains("""<a href="/post/a">站内</a>""", html);
        Assert.Contains("""<a href="mailto:a@b.c">邮件</a>""", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("""<a href="https://tracker.example/p.gif" rel="nofollow ugc noopener" target="_blank">追踪</a>""", html);
        Assert.Contains(""">图片</a>""", html);
    }

    [Fact]
    public void Site_blocks_and_articles_keep_normal_links_and_images()
    {
        var block = MarkdownRenderer.RenderSiteBlock("[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) ![logo](https://img.example/a.png)");
        Assert.DoesNotContain("nofollow", block);
        Assert.Contains("<img", block);

        var article = MarkdownRenderer.RenderArticle("[x](https://friend.example/)");
        Assert.DoesNotContain("ugc", article);
    }

    [Fact]
    public void Sort_spec_ignores_unknown_fields()
    {
        var spec = SortSpec.Parse("-title,password", ["title", "publishedAt"], "-publishedAt");
        Assert.Equal([new SortField("title", true)], spec.Fields);
    }

    [Fact]
    public void Traffic_classifier_detects_search_and_bots()
    {
        Assert.Equal("search", TrafficClassifier.ClassifySource("https://www.google.com/search?q=x", "blog.pvpgood.com", null, null).Type);
        Assert.Equal("internal", TrafficClassifier.ClassifySource("https://blog.pvpgood.com/posts", "blog.pvpgood.com", null, null).Type);
        Assert.True(TrafficClassifier.ClassifyUserAgent("Mozilla/5.0 (compatible; Googlebot/2.1)").IsBot);
        Assert.Equal("mobile", TrafficClassifier.ClassifyUserAgent("Mozilla/5.0 (iPhone; CPU iPhone OS 17_0) Safari/604.1").Device);
    }

    [Fact]
    public void Nested_bodies_are_checked_recursively()
    {
        var issues = RequestBodyModel.For(typeof(OuterBody)).DeclarationIssues().ToList();
        Assert.Contains(issues, i => i.Contains("InnerBody.Missing"));
        Assert.Contains(issues, i => i.Contains("OuterBody.Plain") && i.Contains("IRequestBody"));
        Assert.True(RequestBodyModel.For(typeof(OuterBody)).HasModeratedText());
        Assert.Empty(RequestBodyModel.For(typeof(SiteProfileBody)).DeclarationIssues());
    }

    [Fact]
    public void Visit_walks_nested_objects_with_json_paths()
    {
        var body = new OuterBody("top", [new InnerBody("a", "x"), new InnerBody("b", "y")], null);
        var paths = new List<string>();
        RequestBodyModel.Visit(body, RequestBodyModel.For(typeof(OuterBody)), (_, _, path) => paths.Add(path));
        Assert.Equal(["", "items[0].", "items[1]."], paths);
    }

    [Theory]
    [InlineData("/avatar.jpg", "mailto:me@example.com", "编程", "随想", true)]
    [InlineData("//evil.example/a.png", "https://github.com/", "编程", "随想", false)]
    [InlineData(null, "javascript:alert(1)", "编程", "随想", false)]
    [InlineData(null, "https://github.com/", "编程", "编程", false)]
    public void Site_profile_validation(string? avatar, string socialUrl, string seriesA, string seriesB, bool valid)
    {
        var command = new UpdateSiteProfileCommand(avatar, "标题", "", [new SocialLinkItem("GitHub", socialUrl, "github")], "系列", "",
            [new SeriesItem(seriesA, seriesA, ""), new SeriesItem(seriesB, seriesB, "")], "", null);
        Assert.Equal(valid, Blog.Modules.Site.SiteProfile.Validate(command) is null);
    }

    private sealed record UndeclaredBody([property: UserText] string Ok, string Missing) : IRequestBody;
    private sealed record InnerBody([property: UserText] string Text, string Missing) : IRequestBody;
    private sealed class PlainObject { public string? Value { get; set; } }
    private sealed record OuterBody([property: UserText] string Title, IReadOnlyList<InnerBody>? Items, PlainObject? Plain) : IRequestBody;
}
