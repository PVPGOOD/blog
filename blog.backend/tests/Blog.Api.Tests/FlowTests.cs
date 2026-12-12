using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Blog.Api.Tests;

/// <summary>端到端流程：真实 PostgreSQL + 完整中间件管线；文章经假 Gitea 内容仓库同步。</summary>
[Collection(ApiCollection.Name)]
public class FlowTests(BlogApiFactory factory)
{
    private static async Task<JsonElement> Json(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    private Task<JsonElement> PublishAsync(string slug, string title = "测试文章")
        => factory.PushAndSyncAsync(new Dictionary<string, string?> { [$"posts/{slug}.md"] = BlogApiFactory.PostSource(slug, title) });

    [Fact]
    public async Task Anonymous_cannot_access_admin_and_gets_problem_details()
    {
        var response = await factory.CreateBrowser().GetAsync("/api/admin/posts");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("auth.unauthenticated", (await Json(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Connecting_a_repository_creates_it_with_the_template_and_a_webhook()
    {
        await factory.EnsureContentRepositoryAsync();

        var files = factory.Gitea.Files(BlogApiFactory.ContentRepository);
        Assert.Contains("README.md", files.Keys);
        Assert.Contains(".obsidian/plugins/myblog/main.js", files.Keys);
        Assert.Contains("posts/drafts/hello-world.md", files.Keys);
        Assert.Contains("Posts.base", files.Keys);

        var repository = await Json(await factory.Admin.GetAsync("/api/admin/content/repository"));
        Assert.Equal(BlogApiFactory.ContentRepository, repository.GetProperty("name").GetString());
        Assert.Equal("https://api.example.test/api/hooks/content", repository.GetProperty("webhook").GetProperty("url").GetString());
        Assert.False(repository.ToString().Contains(FakeGitea.Token, StringComparison.Ordinal), "令牌不能出现在接口响应里");

        // 连接后立即同步：模板里的示例文章是草稿，对公开不可见
        var drafts = await Json(await factory.Admin.GetAsync("/api/admin/posts?status=draft"));
        Assert.Contains(drafts.GetProperty("items").EnumerateArray(), p => p.GetProperty("slug").GetString() == "hello-world");
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateBrowser().GetAsync("/api/posts/hello-world")).StatusCode);
    }

    [Fact]
    public async Task IndexNow_key_can_be_verified_and_submissions_are_reported()
    {
        var admin = factory.Admin;
        var status = await Json(await admin.GetAsync("/api/admin/seo/indexnow?verify=true"));
        Assert.False(status.GetProperty("configured").GetBoolean());
        Assert.Equal("尚未设置 IndexNow 密钥", (await Json(await admin.PostAsJsonAsync("/api/admin/seo/indexnow", new { }))).GetProperty("error").GetString());

        // 设置密钥（以当前设置为底整体提交）
        var current = await admin.GetAsync("/api/admin/site/settings");
        var settings = System.Text.Json.Nodes.JsonNode.Parse(await current.Content.ReadAsStringAsync())!.AsObject();
        settings.Remove("updatedAt");
        settings.Remove("version");
        settings["indexNowKey"] = "bad key!";
        async Task<HttpResponseMessage> Put(string tag)
        {
            var request = new HttpRequestMessage(HttpMethod.Put, "/api/admin/site/settings") { Content = JsonContent.Create(settings) };
            request.Headers.IfMatch.Add(new EntityTagHeaderValue(tag));
            return await admin.SendAsync(request);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(current.Headers.ETag!.Tag)).StatusCode);
        const string key = "3f2c9a6e-1b7d-4c1e-9a52-6d0f8e2b4a17";
        settings["indexNowKey"] = key;
        Assert.Equal(HttpStatusCode.OK, (await Put(current.Headers.ETag!.Tag)).StatusCode);

        // 密钥文件检查：站点上还是旧内容 → 不一致；更新后 → 通过
        factory.IndexNow.PublishedKey = null;
        status = await Json(await admin.GetAsync("/api/admin/seo/indexnow?verify=true"));
        Assert.True(status.GetProperty("configured").GetBoolean());
        Assert.EndsWith("/indexnow-key.txt", status.GetProperty("keyLocation").GetString());
        Assert.False(status.GetProperty("keyCheck").GetProperty("ok").GetBoolean());
        factory.IndexNow.PublishedKey = key;
        status = await Json(await admin.GetAsync("/api/admin/seo/indexnow?verify=true"));
        Assert.True(status.GetProperty("keyCheck").GetProperty("ok").GetBoolean());
        Assert.Equal(JsonValueKind.Null, (await Json(await admin.GetAsync("/api/admin/seo/indexnow"))).GetProperty("keyCheck").ValueKind);

        // 推送指定路径：后台异步推送，结果出现在最近记录里
        factory.IndexNow.SubmitStatus = HttpStatusCode.Forbidden;
        var submitted = await Json(await admin.PostAsJsonAsync("/api/admin/seo/indexnow", new { paths = new[] { "/about", "/about" } }));
        Assert.Equal(1, submitted.GetProperty("submitted").GetInt32());

        JsonElement attempt = default;
        for (var i = 0; i < 50; i++)
        {
            var recent = (await Json(await admin.GetAsync("/api/admin/seo/indexnow"))).GetProperty("recent");
            var manual = recent.EnumerateArray().Where(a => a.GetProperty("trigger").GetString() == "manual").ToList();
            if (manual.Count > 0)
            {
                attempt = manual[0];
                break;
            }
            await Task.Delay(100);
        }
        Assert.Equal(JsonValueKind.Object, attempt.ValueKind);
        Assert.Equal(403, attempt.GetProperty("status").GetInt32());
        Assert.False(attempt.GetProperty("success").GetBoolean());
        Assert.EndsWith("/about", Assert.Single(attempt.GetProperty("urls").EnumerateArray()).GetString());
        Assert.Contains(factory.IndexNow.Submissions, s => s.GetProperty("key").GetString() == key
            && s.GetProperty("keyLocation").GetString()!.EndsWith("/indexnow-key.txt", StringComparison.Ordinal));
        factory.IndexNow.SubmitStatus = HttpStatusCode.OK;
    }

    [Fact]
    public async Task Template_update_upgrades_the_plugin_without_touching_user_files()
    {
        await factory.EnsureContentRepositoryAsync();
        const string plugin = ".obsidian/plugins/myblog/main.js";
        var files = factory.Gitea.Files(BlogApiFactory.ContentRepository);
        var original = files[plugin];
        Assert.Contains(".obsidian/plugins/myblog/data.json", files.Keys);

        factory.Gitea.Push(BlogApiFactory.ContentRepository, new Dictionary<string, string?>
        {
            [plugin] = "// 旧版本插件",
            [".obsidian/plugins/myblog/data.json"] = "{\"siteUrl\": \"https://mine.example\"}",
        });

        var result = await Json(await factory.Admin.PostAsync("/api/admin/content/repository/template", null));
        Assert.Empty(result.GetProperty("filesAdded").EnumerateArray());
        Assert.Equal([plugin], result.GetProperty("filesUpdated").EnumerateArray().Select(f => f.GetString()));

        files = factory.Gitea.Files(BlogApiFactory.ContentRepository);
        Assert.Equal(original, files[plugin]);
        Assert.Equal("{\"siteUrl\": \"https://mine.example\"}", Encoding.UTF8.GetString(files[".obsidian/plugins/myblog/data.json"]));

        var again = await Json(await factory.Admin.PostAsync("/api/admin/content/repository/template", null));
        Assert.Empty(again.GetProperty("filesUpdated").EnumerateArray());
    }

    [Fact]
    public async Task Post_lifecycle_follows_the_repository()
    {
        var id = Guid.NewGuid();
        var browser = factory.CreateBrowser();
        string Source(string slug, bool draft = false, string extra = "", string body = "# 正文\n\n内容")
            => BlogApiFactory.PostSource(slug, "生命周期", id, draft, extra, body);

        // 发布
        var run = await factory.PushAndSyncAsync(new Dictionary<string, string?> { ["posts/lifecycle.md"] = Source("lifecycle-a") });
        Assert.Equal("succeeded", run.GetProperty("outcome").GetString());
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/posts/lifecycle-a")).StatusCode);
        Assert.Contains(factory.Gitea.Statuses, s => s.Commit == factory.Gitea.HeadCommit(BlogApiFactory.ContentRepository) && s.State == "success");

        // 改 slug：旧地址 301，文章 id 不变
        await factory.PushAndSyncAsync(new Dictionary<string, string?> { ["posts/lifecycle.md"] = Source("lifecycle-b", body: "新正文") });
        Assert.Equal(HttpStatusCode.MovedPermanently, (await browser.GetAsync("/api/posts/lifecycle-a")).StatusCode);
        var live = await Json(await browser.GetAsync("/api/posts/lifecycle-b"));
        Assert.Equal(id.ToString(), live.GetProperty("post").GetProperty("id").GetString());
        Assert.Contains("新正文", live.GetProperty("contentMd").GetString());

        // 校验失败：整次提交被拒绝，线上保持上一次成功的内容，提交状态为 failure
        var failed = await factory.PushAndSyncAsync(new Dictionary<string, string?> { ["posts/broken.md"] = "---\nslug: no-title\n---\n" });
        Assert.Equal("failed", failed.GetProperty("outcome").GetString());
        Assert.Contains(failed.GetProperty("errors").EnumerateArray(), e => e.GetProperty("path").GetString() == "posts/broken.md");
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/posts/lifecycle-b")).StatusCode);
        Assert.Contains(factory.Gitea.Statuses, s => s.State == "failure");

        // 改回草稿 → 404；紧急下线期间即使仓库里是发布状态也保持下线
        await factory.PushAndSyncAsync(new Dictionary<string, string?> { ["posts/broken.md"] = null, ["posts/lifecycle.md"] = Source("lifecycle-b", draft: true) });
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/api/posts/lifecycle-b")).StatusCode);

        var locked = await factory.Admin.PostAsJsonAsync($"/api/admin/posts/{id}/lock", new { reason = "含敏感信息" });
        Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
        await factory.PushAndSyncAsync(new Dictionary<string, string?> { ["posts/lifecycle.md"] = Source("lifecycle-b") });
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/api/posts/lifecycle-b")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await factory.Admin.PostAsync($"/api/admin/posts/{id}/unlock", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/posts/lifecycle-b")).StatusCode);

        // 删除文件 → 410，文章记录保留
        await factory.PushAndSyncAsync(new Dictionary<string, string?> { ["posts/lifecycle.md"] = null });
        Assert.Equal(HttpStatusCode.Gone, (await browser.GetAsync("/api/posts/lifecycle-b")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await factory.Admin.GetAsync($"/api/admin/posts/{id}")).StatusCode);
    }

    [Fact]
    public async Task Repository_images_are_served_with_immutable_caching()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 9, 9];
        await factory.PushAndSyncAsync(
            new Dictionary<string, string?> { ["posts/with-image.md"] = BlogApiFactory.PostSource("with-image", body: "![图](assets/pic.png)") },
            new Dictionary<string, byte[]> { ["posts/assets/pic.png"] = png });

        var post = await Json(await factory.CreateBrowser().GetAsync("/api/posts/with-image"));
        var url = System.Text.RegularExpressions.Regex.Match(post.GetProperty("contentMd").GetString()!, @"/media/[0-9a-f]{64}\.png").Value;
        Assert.NotEmpty(url);

        var image = await factory.CreatePublic().GetAsync("/api/content" + url);
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);
        Assert.Equal(png, await image.Content.ReadAsByteArrayAsync());
        Assert.Contains("immutable", image.Headers.CacheControl!.ToString());
        Assert.Contains("sandbox", image.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task Webhook_requires_a_valid_signature_and_otherwise_looks_like_a_missing_route()
    {
        await factory.EnsureContentRepositoryAsync();
        var client = factory.CreatePublic();
        var (body, signature) = factory.Gitea.PushWebhook(BlogApiFactory.ContentRepository);

        async Task<HttpResponseMessage> Send(string? sig)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/hooks/content") { Content = new ByteArrayContent(body) };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            request.Headers.Add("X-Gitea-Event", "push");
            if (sig is not null) request.Headers.Add("X-Gitea-Signature", sig);
            return await client.SendAsync(request);
        }

        var missing = await client.PostAsync("/api/definitely-not-a-route", new ByteArrayContent(body));
        foreach (var bad in new[] { null, "deadbeef", new string('0', 64) })
        {
            var rejected = await Send(bad);
            Assert.Equal(HttpStatusCode.NotFound, rejected.StatusCode);
            Assert.Equal(await missing.Content.ReadAsStringAsync().ContinueWith(t => JsonDocument.Parse(t.Result).RootElement.GetProperty("code").GetString()),
                (await Json(rejected)).GetProperty("code").GetString());
        }

        Assert.Equal(HttpStatusCode.Accepted, (await Send(signature)).StatusCode);
    }

    [Fact]
    public async Task Moderation_rejects_blocked_words_and_holds_review_words()
    {
        await PublishAsync("moderation-post");

        var guest = factory.CreateBrowser();
        var rejected = await guest.PostAsJsonAsync("/api/comments", new { scope = "post:moderation-post", guestName = "访客", contentMd = "含有违禁测试词" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);

        var held = await guest.PostAsJsonAsync("/api/comments", new { scope = "post:moderation-post", guestName = "访客", contentMd = "请 加 微 信" });
        Assert.Equal(HttpStatusCode.Created, held.StatusCode);
        Assert.True((await Json(held)).GetProperty("isPending").GetBoolean());

        var ownView = await Json(await guest.GetAsync("/api/comments?scope=post:moderation-post"));
        Assert.Equal(1, ownView.GetProperty("items").GetArrayLength());
        var otherView = await Json(await factory.CreateBrowser().GetAsync("/api/comments?scope=post:moderation-post"));
        Assert.Equal(0, otherView.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Validation_errors_are_reported_per_field()
    {
        var response = await factory.Admin.PostAsJsonAsync("/api/admin/content/repository",
            new { giteaUrl = "javascript:alert(1)", token = "t", @private = true, webhookBaseUrl = "https://api.example.test" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await Json(response)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("giteaUrl", out _));
        Assert.True(errors.TryGetProperty("name", out _));
    }

    [Fact]
    public async Task Api_token_scopes_are_enforced()
    {
        var token = (await Json(await factory.Admin.PostAsJsonAsync("/api/admin/tokens", new { name = "ci", scopes = new[] { "posts.read-drafts" }, expiresInDays = 1 })))
            .GetProperty("rawToken").GetString();

        var machine = factory.CreateClient();
        machine.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await machine.GetAsync("/api/admin/posts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await machine.PostAsync("/api/admin/content/sync", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await machine.GetAsync("/api/admin/comments")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/admin/posts")).StatusCode);
    }

    [Fact]
    public async Task Seo_policy_is_consistent_between_resolve_and_sitemap()
    {
        await PublishAsync("seo-post");

        var browser = factory.CreateBrowser();
        var doc = await Json(await browser.GetAsync("/api/seo/resolve?path=/post/seo-post"));
        Assert.Equal("document", doc.GetProperty("kind").GetString());
        Assert.StartsWith("index", doc.GetProperty("robots").GetString());

        var tag = await Json(await browser.GetAsync("/api/seo/resolve?path=/tags/t1"));
        var sitemap = await (await browser.GetAsync("/api/seo/sitemaps/taxonomies.xml")).Content.ReadAsStringAsync();
        var tagIndexed = tag.GetProperty("robots").GetString()!.StartsWith("index");
        Assert.Equal(tagIndexed, sitemap.Contains("/tags/t1"));

        var missing = await Json(await browser.GetAsync("/api/seo/resolve?path=/definitely/missing"));
        Assert.Equal(404, missing.GetProperty("statusCode").GetInt32());

        // 首页：每个页面都有 og:image（没有专门分享图时用头像），WebSite 带品牌别名
        var home = await Json(await browser.GetAsync("/api/seo/resolve?path=/"));
        Assert.Contains(home.GetProperty("meta").EnumerateArray(), m => m.TryGetProperty("property", out var p) && p.GetString() == "og:image"
            && m.GetProperty("content").GetString()!.StartsWith("http", StringComparison.Ordinal));
        var website = home.GetProperty("jsonLd").EnumerateArray().Single(j => j.GetProperty("@type").GetString() == "WebSite");
        Assert.True(website.GetProperty("alternateName").GetArrayLength() > 0);
    }

    [Fact]
    public async Task Rate_limit_returns_problem_with_retry_after()
    {
        var client = factory.CreateBrowser();
        HttpResponseMessage? last = null;
        for (var i = 0; i < 12; i++)
            last = await client.PostAsJsonAsync("/api/auth/login", new { email = "nobody@example.com", password = "wrong-password" });
        Assert.Equal(HttpStatusCode.TooManyRequests, last!.StatusCode);
        Assert.True(last.Headers.RetryAfter is not null);
        Assert.Equal("rate-limit.exceeded", (await Json(last)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Site_profile_is_editable_with_nested_validation()
    {
        var browser = factory.CreateBrowser();
        var initial = await Json(await browser.GetAsync("/api/site/profile"));
        Assert.Equal("写代码，也记下值得留下的想法。", initial.GetProperty("heroTitle").GetString());
        Assert.True(initial.GetProperty("series").GetArrayLength() > 0);

        var admin = factory.Admin;
        var current = await admin.GetAsync("/api/admin/site/profile");
        var etag = current.Headers.ETag!.Tag;

        async Task<HttpResponseMessage> Put(object body, string tag)
        {
            var request = new HttpRequestMessage(HttpMethod.Put, "/api/admin/site/profile") { Content = JsonContent.Create(body) };
            request.Headers.IfMatch.Add(new EntityTagHeaderValue(tag));
            return await admin.SendAsync(request);
        }

        // 嵌套字段的校验错误带 JSON 路径
        var invalid = await Put(new { heroTitle = "新标语", socialLinks = new[] { new { name = "   ", url = "https://github.com/", icon = "github" } } }, etag);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.True((await Json(invalid)).GetProperty("errors").TryGetProperty("socialLinks[0].name", out _));

        var badUrl = await Put(new { heroTitle = "新标语", socialLinks = new[] { new { name = "X", url = "javascript:alert(1)", icon = "twitter" } } }, etag);
        Assert.Equal("site.invalid-social-link", (await Json(badUrl)).GetProperty("code").GetString());

        var ok = await Put(new
        {
            heroTitle = "新的首页标语：保留全角标点，不被改写",
            heroSubtitle = "副标题",
            socialLinks = new[] { new { name = "  Git\u200BHub  ", url = "https://github.com/example", icon = "github" } },
            seriesTitle = "系列",
            series = new[] { new { category = "编程", name = "编程", description = "代码" } },
            aboutSubtitle = "关于",
            pages = new[] { new { key = "tags", title = "关键词", intro = "按关键词浏览", seoDescription = "{site}的关键词索引" } },
            blocks = new[] { new { key = "link-apply", contentMd = "**申请**前请先添加本站" } },
            postsPerPage = 10,
        }, etag);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        var unknownPage = await Put(new { heroTitle = "x", pages = new[] { new { key = "nope", title = "x" } } }, ok.Headers.ETag!.Tag);
        Assert.Equal("site.unknown-page", (await Json(unknownPage)).GetProperty("code").GetString());

        var updated = await Json(await browser.GetAsync("/api/site/profile"));
        Assert.Equal("新的首页标语：保留全角标点，不被改写", updated.GetProperty("heroTitle").GetString());
        Assert.Equal("GitHub", updated.GetProperty("socialLinks")[0].GetProperty("name").GetString());
        Assert.Equal(10, updated.GetProperty("postsPerPage").GetInt32());

        // 页面文案按键合并：只提交了 tags，其余键仍由默认值补齐
        var pages = updated.GetProperty("pages").EnumerateArray().ToList();
        Assert.True(pages.Count >= 9);
        Assert.Equal("关键词", pages.Single(p => p.GetProperty("key").GetString() == "tags").GetProperty("title").GetString());
        Assert.Equal("文章", pages.Single(p => p.GetProperty("key").GetString() == "posts").GetProperty("title").GetString());
        var linkApply = updated.GetProperty("blocks").EnumerateArray().Single(b => b.GetProperty("key").GetString() == "link-apply");
        Assert.Contains("<strong>申请</strong>", linkApply.GetProperty("contentHtml").GetString());

        // SEO 标题与描述和前台页面标题同源
        var seo = await Json(await browser.GetAsync("/api/seo/resolve?path=/tags"));
        Assert.StartsWith("关键词", seo.GetProperty("title").GetString());
        Assert.Equal("博客的关键词索引", seo.GetProperty("description").GetString());

        Assert.Equal((HttpStatusCode)412, (await Put(new { heroTitle = "过期版本" }, etag)).StatusCode);

        var cleared = await Put(new { heroTitle = "", heroSubtitle = "" }, ok.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        var withoutSlogan = await Json(await browser.GetAsync("/api/site/profile"));
        Assert.Equal("", withoutSlogan.GetProperty("heroTitle").GetString());
        Assert.Equal("", withoutSlogan.GetProperty("heroSubtitle").GetString());
    }

    [Fact]
    public async Task Discussion_switches_are_independent_and_keep_existing_entries()
    {
        const string profilePath = "/api/admin/site/profile";
        const string postScope = "post:discussion-switches";
        const string guestScope = "guestbook";
        await PublishAsync("discussion-switches");
        var visitor = factory.CreateBrowser();
        var admin = factory.Admin;

        Task<HttpResponseMessage> List(string scope) => visitor.GetAsync($"/api/comments?scope={scope}");
        Task<HttpResponseMessage> Create(string scope) => visitor.PostAsJsonAsync("/api/comments",
            new { scope, guestName = "读者", contentMd = "谢谢分享。" });

        async Task SetAsync(bool? commentsEnabled, bool? guestbookEnabled)
        {
            var current = await admin.GetAsync(profilePath);
            var body = System.Text.Json.Nodes.JsonNode.Parse(await current.Content.ReadAsStringAsync())!.AsObject();
            body.Remove("commentsEnabled");
            body.Remove("guestbookEnabled");
            if (commentsEnabled is { } comments) body["commentsEnabled"] = comments;
            if (guestbookEnabled is { } guestbook) body["guestbookEnabled"] = guestbook;
            using var request = new HttpRequestMessage(HttpMethod.Put, profilePath) { Content = JsonContent.Create(body) };
            request.Headers.IfMatch.Add(current.Headers.ETag!);
            Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(request)).StatusCode);
        }

        var existing = await Create(guestScope);
        Assert.Equal(HttpStatusCode.Created, existing.StatusCode);
        var id = (await Json(existing)).GetProperty("id").GetGuid();
        try
        {
            await SetAsync(null, false);
            Assert.Equal(HttpStatusCode.Forbidden, (await List(guestScope)).StatusCode);
            Assert.Equal("comments.closed", (await Json(await Create(guestScope))).GetProperty("code").GetString());
            Assert.Equal(HttpStatusCode.Forbidden,
                (await visitor.PostAsJsonAsync($"/api/comments/{id}/votes", new { vote = "like" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await List(postScope)).StatusCode);

            await SetAsync(false, null);
            Assert.Equal(HttpStatusCode.Forbidden, (await List(postScope)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Create(postScope)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await List(guestScope)).StatusCode);

            await SetAsync(null, true);
            var reopened = await Json(await List(guestScope));
            Assert.Contains(reopened.GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetGuid() == id);
            Assert.Equal(HttpStatusCode.Forbidden, (await List(postScope)).StatusCode);
        }
        finally
        {
            await SetAsync(true, true);
        }
    }

    [Fact]
    public async Task Analytics_reports_are_queryable_after_tracking()
    {
        var human = factory.CreateBrowser();
        human.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/140.0 Safari/537.36");
        var track = await human.PostAsJsonAsync("/api/analytics/page-views", new { path = "/post/analytics", title = "A", referrer = "https://www.google.com/search?q=x" });
        Assert.True(track.IsSuccessStatusCode, await track.Content.ReadAsStringAsync());

        var bot = factory.CreateBrowser();
        bot.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html) with a very long tail to exceed sixty chars");
        await bot.PostAsJsonAsync("/api/analytics/page-views", new { path = "/post/analytics" });

        foreach (var report in new[] { "overview", "timeline", "top-posts", "sources", "referrers", "bots" })
        {
            var response = await factory.Admin.GetAsync($"/api/admin/analytics/{report}?days=30&limit=10");
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{report}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        }
    }

    [Fact]
    public async Task Analytics_deduplicates_concurrent_tabs_but_keeps_same_network_browsers_separate()
    {
        using var browser = factory.CreateBrowser();
        browser.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Linux; Android 14; Pixel 8) Chrome/140.0 Mobile Safari/537.36");
        var path = $"/analytics-dedup-{Guid.NewGuid():N}";

        async Task<JsonElement> TrackAsync(string visitorId)
        {
            using var response = await browser.PostAsJsonAsync("/api/analytics/page-views", new { path, visitorId });
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return await Json(response);
        }

        var first = $"c:{Guid.NewGuid():N}";
        var sameBrowser = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => TrackAsync(first)));
        Assert.Single(sameBrowser, row => row.GetProperty("recorded").GetBoolean());
        Assert.Single(sameBrowser, row => row.GetProperty("unique").GetBoolean());

        var anotherBrowser = await TrackAsync($"c:{Guid.NewGuid():N}");
        Assert.True(anotherBrowser.GetProperty("unique").GetBoolean());
        var invalid = await TrackAsync("c:not-a-browser-id");
        Assert.False(invalid.GetProperty("recorded").GetBoolean());
    }

    [Fact]
    public async Task Friend_links_keep_rel_and_links_page_is_in_the_sitemap()
    {
        var created = await factory.Admin.PostAsJsonAsync("/api/admin/links", new
        {
            name = "赞助友站", url = "https://sponsor-friend.example/", description = "测试", avatarUrl = (string?)null,
            groupId = (Guid?)null, sortOrder = 0, contactEmail = (string?)null, rel = "sponsored",
        });
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        var admin = await Json(created);
        Assert.Equal("sponsored", admin.GetProperty("rel").GetString());

        var bad = await factory.Admin.PostAsJsonAsync("/api/admin/links", new { name = "x", url = "https://bad-rel.example/", groupId = (Guid?)null, sortOrder = 0, rel = "dofollow" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var directory = await Json(await factory.CreatePublic().GetAsync("/api/links"));
        Assert.Contains(directory.GetProperty("links").EnumerateArray(),
            l => l.GetProperty("url").GetString() == "https://sponsor-friend.example/" && l.GetProperty("rel").GetString() == "sponsored");

        var pages = await (await factory.CreatePublic().GetAsync("/api/seo/sitemaps/pages.xml")).Content.ReadAsStringAsync();
        Assert.Contains("/links</loc>", pages);
    }

    [Fact]
    public async Task Closed_link_applications_are_rejected_by_the_server()
    {
        var application = new { name = "申请测试", url = "https://apply-test.example/", description = "测试申请", contactEmail = "owner@apply-test.example" };
        Assert.True((await Json(await factory.Admin.GetAsync("/api/admin/links/settings"))).GetProperty("applyEnabled").GetBoolean());

        // 开关只能通过后台接口修改：公网看不到这个接口
        var fromPublic = await factory.CreatePublic().PutAsJsonAsync("/api/admin/links/settings", new { applyEnabled = false });
        Assert.Equal(HttpStatusCode.NotFound, fromPublic.StatusCode);

        try
        {
            var closed = await factory.Admin.PutAsJsonAsync("/api/admin/links/settings", new { applyEnabled = false });
            Assert.True(closed.IsSuccessStatusCode, await closed.Content.ReadAsStringAsync());
            Assert.False((await Json(await factory.CreatePublic().GetAsync("/api/links"))).GetProperty("applyEnabled").GetBoolean());

            // 前台不展示入口之外，直接调用接口也会被拒绝
            var rejected = await factory.CreatePublic().PostAsJsonAsync("/api/links/applications", application);
            Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
            Assert.Equal("links.apply-disabled", (await Json(rejected)).GetProperty("code").GetString());

            // 开关归友链设置所有：站点信息不再带这个字段
            Assert.False((await Json(await factory.CreatePublic().GetAsync("/api/site/info"))).TryGetProperty("linkApplyEnabled", out _));
        }
        finally
        {
            await factory.Admin.PutAsJsonAsync("/api/admin/links/settings", new { applyEnabled = true });
        }

        Assert.True((await Json(await factory.CreatePublic().GetAsync("/api/links"))).GetProperty("applyEnabled").GetBoolean());
        var accepted = await factory.CreatePublic().PostAsJsonAsync("/api/links/applications", application);
        Assert.True(accepted.StatusCode == HttpStatusCode.Accepted, await accepted.Content.ReadAsStringAsync());
    }
}
