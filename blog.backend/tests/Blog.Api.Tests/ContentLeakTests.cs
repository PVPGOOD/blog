using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;

namespace Blog.Api.Tests;

/// <summary>
/// 文章生命周期（发布 → 撤回 → 删除 → 定时 → 紧急下线）中，未公开的内容不能从任何公开接口泄露：
/// 标题、slug、正文、分类、标签、摘要、图片、评论，以及已发布文章里指向草稿的链接和 Obsidian 注释。
/// 以公网视角（不带网关头）扫描全部公开 GET 接口。
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ContentLeakTests(BlogApiFactory factory)
{
    /// <summary>
    /// 公网访客（不带网关头）。限流按 IP 分区，而测试服务器的请求都来自同一个地址：
    /// 这里给每个阶段指定不同的公网 IP，扫描大量接口也不会占用其他测试的限流额度。
    /// </summary>
    private HttpClient Visitor(int n)
        => new(new RemoteIpHandler(factory.Server, IPAddress.Parse($"198.51.100.{n}"))) { BaseAddress = new Uri("http://localhost") };

    private sealed class RemoteIpHandler(TestServer server, IPAddress ip) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            var context = await server.SendAsync(c =>
            {
                var uri = request.RequestUri!;
                c.Request.Method = request.Method.Method;
                c.Request.Scheme = uri.Scheme;
                c.Request.Host = new HostString(uri.Authority);
                c.Request.Path = PathString.FromUriComponent(uri.AbsolutePath);
                c.Request.QueryString = new QueryString(uri.Query);
                foreach (var header in request.Headers) c.Request.Headers[header.Key] = header.Value.ToArray();
                if (body is not null)
                {
                    foreach (var header in request.Content!.Headers) c.Request.Headers[header.Key] = header.Value.ToArray();
                    c.Request.Body = new MemoryStream(body);
                }
                c.Connection.RemoteIpAddress = ip;
            }, cancellationToken);

            using var buffer = new MemoryStream();
            await context.Response.Body.CopyToAsync(buffer, cancellationToken);
            var response = new HttpResponseMessage((HttpStatusCode)context.Response.StatusCode) { Content = new ByteArrayContent(buffer.ToArray()) };
            foreach (var header in context.Response.Headers)
            {
                if (!response.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray()))
                    response.Content.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
            }
            return response;
        }
    }

    private static byte[] Image(string tag) => Encoding.UTF8.GetBytes($"PNG leak-test image {tag}");

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    /// <summary>每篇文章的 id 固定：撤回、再发布是同一篇文章的状态变化，而不是删掉旧的再新增。</summary>
    private readonly Dictionary<string, Guid> _ids = new(StringComparer.Ordinal);

    private string Source(string slug, string title, string body, bool draft = false, string extra = "")
        => $"---\nid: {(_ids.TryGetValue(slug, out var id) ? id : _ids[slug] = Guid.NewGuid())}\ntitle: {title}\nslug: {slug}\ndraft: {(draft ? "true" : "false")}\n{extra}\n---\n{body}\n";

    private static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// 公网视角下所有公开 GET 接口的响应（含状态码与跳转地址），拼成一段文本用于查找标记。
    /// 每个响应里去掉请求本身带的 slug / 名称（错误详情、SEO 规范地址会回显请求路径，这不算泄露）。
    /// </summary>
    private static async Task<string> ScanPublicAsync(HttpClient client, IEnumerable<string> slugs, IEnumerable<string> taxonomies)
    {
        var probes = new List<(string Path, string? Echo)>();
        var paths = new List<string>
        {
            "/", "/api/version", "/api/site/info", "/api/site/profile", "/api/links", "/api/pages/about",
            "/api/posts?pageSize=100", "/api/posts?featured=true", "/api/archive", "/api/taxonomy/categories", "/api/taxonomy/tags",
            "/api/seo/sitemap.xml", "/api/seo/sitemaps/pages.xml", "/api/seo/sitemaps/posts.xml", "/api/seo/sitemaps/taxonomies.xml",
            "/api/feeds/rss.xml", "/api/seo/robots.txt",
            "/api/seo/resolve?path=/", "/api/seo/resolve?path=/posts", "/api/seo/resolve?path=/archives",
            "/api/seo/resolve?path=/categories", "/api/seo/resolve?path=/tags",
        };
        probes.AddRange(paths.Select(p => (p, (string?)null)));
        foreach (var slug in slugs)
        {
            var escaped = Uri.EscapeDataString(slug);
            probes.Add(($"/api/posts/{escaped}", slug));
            probes.Add(($"/api/seo/resolve?path=/post/{escaped}", slug));
            probes.Add(($"/api/comments?scope=post:{escaped}", slug));
            probes.Add(($"/api/posts?q={escaped}", slug));
        }
        foreach (var name in taxonomies)
        {
            var escaped = Uri.EscapeDataString(name);
            foreach (var path in new[] { $"/api/posts?category={escaped}", $"/api/posts?tag={escaped}", $"/api/posts?q={escaped}",
                         $"/api/seo/resolve?path=/categories/{escaped}", $"/api/seo/resolve?path=/tags/{escaped}" })
                probes.Add((path, name));
        }

        var text = new StringBuilder();
        foreach (var (path, echo) in probes)
        {
            using var response = await client.GetAsync(path);
            Assert.True(response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError), $"{path} 返回 {(int)response.StatusCode}，扫描结果不可信");
            var body = await response.Content.ReadAsStringAsync();
            try
            {
                using var json = JsonDocument.Parse(body);
                body = JsonSerializer.Serialize(json.RootElement, Readable);
            }
            catch (JsonException)
            {
            }
            body = Uri.UnescapeDataString(body + " " + response.Headers.Location);
            if (echo is not null) body = body.Replace(echo, "<请求本身>", StringComparison.Ordinal).Replace(Uri.EscapeDataString(echo), "<请求本身>", StringComparison.Ordinal);
            text.Append("### ").Append(path).Append(' ').Append((int)response.StatusCode).Append('\n').Append(body).Append('\n');
        }
        return text.ToString();
    }

    private static void AssertHidden(string scan, params string[] markers)
    {
        // 只查响应内容，不查 "### 请求路径" 行
        var lines = scan.Split('\n');
        foreach (var marker in markers)
        {
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("### ", StringComparison.Ordinal)) continue;
                var index = lines[i].IndexOf(marker, StringComparison.Ordinal);
                if (index < 0) continue;
                var header = Array.FindLastIndex(lines, i, l => l.StartsWith("### ", StringComparison.Ordinal));
                var excerpt = lines[i][Math.Max(0, index - 150)..Math.Min(lines[i].Length, index + 150)];
                Assert.Fail($"「{marker}」出现在公开接口中：{(header >= 0 ? lines[header] : "")}\n…{excerpt}…");
            }
        }
    }

    private static async Task<HttpStatusCode> MediaStatusAsync(HttpClient client, byte[] image)
        => (await client.GetAsync($"/api/content/media/{Hash(image)}.png")).StatusCode;

    private static async Task<JsonElement> Json(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task Unpublished_content_never_leaks_through_public_endpoints()
    {
        var pub = Visitor(1);
        var images = new Dictionary<string, byte[]>
        {
            ["posts/assets/leak-public.png"] = Image("public"),
            ["posts/assets/leak-draft.png"] = Image("draft"),
            ["posts/assets/leak-scheduled.png"] = Image("scheduled"),
            ["posts/assets/leak-retract.png"] = Image("retract"),
            ["posts/assets/leak-delete.png"] = Image("delete"),
        };
        byte[] Img(string name) => images[$"posts/assets/{name}.png"];

        const string draftPath = "posts/泄露测试草稿.md";
        string DraftSource(bool draft) => Source("leak-draft-slug", "草稿标题LEAKDRAFT",
            "草稿正文LEAKBODY\n\n![](assets/leak-draft.png)", draft,
            "category: 草稿分类LEAKCAT\ntags: [草稿标签LEAKTAG]\nsummary: 草稿摘要LEAKSUM\nredirect_from: [leak-draft-old]");
        const string publicBody = """
            公开正文 LEAKPUBLICBODY，引用 [[泄露测试草稿]]、[定时文章](leak-scheduled.md) 和 [[leak-scheduled|别名链接]]。

            %%私密注释LEAKMARK1%%

            <!-- 私密注释LEAKMARK2 -->

            段落里的 %%行内注释LEAKMARK3%% 也要去掉。

            %%
            多行注释LEAKMARK4
            %%

            ```
            %%代码块里的百分号KEEPCODE%%
            <!-- 代码块里的注释KEEPCODE2 -->
            ```

            行内代码 `%%KEEPINLINE%%` 保留。

            ![](assets/leak-public.png)
            """;
        string PublicSource() => Source("leak-public", "泄露测试公开文章", publicBody, extra: "category: 公开分类LEAKOK\ntags: [公开标签LEAKOK]");

        // ── 1. 初始：公开文章、草稿、定时、待撤回、待删除、待删除的草稿 ──
        var run = await factory.PushAndSyncAsync(new Dictionary<string, string?>
        {
            ["posts/leak-public.md"] = PublicSource(),
            [draftPath] = DraftSource(draft: true),
            ["posts/leak-scheduled.md"] = Source("leak-scheduled-slug", "定时标题LEAKSCHED", "定时正文LEAKSCHEDBODY\n\n![](assets/leak-scheduled.png)",
                extra: "date: 2099-01-01 08:00\ncategory: 定时分类LEAKSCHEDCAT"),
            ["posts/leak-retract.md"] = Source("leak-retract-slug", "撤回标题LEAKRETRACT", "撤回正文LEAKRETRACTBODY\n\n![](assets/leak-retract.png)",
                extra: "tags: [撤回标签LEAKRETRACTTAG]"),
            ["posts/leak-delete.md"] = Source("leak-delete-slug", "删除标题LEAKDELETE", "删除正文\n\n![](assets/leak-delete.png)"),
            ["posts/leak-draft-delete.md"] = Source("leak-draft-del-slug", "删除的草稿LEAKDRAFTDEL", "草稿", draft: true),
        }, images);
        Assert.Equal("succeeded", run.GetProperty("outcome").GetString());

        var comment = await factory.CreateBrowser().PostAsJsonAsync("/api/comments",
            new { scope = "post:leak-retract-slug", guestName = "访客", contentMd = "撤回文章下的评论LEAKCOMMENT" });
        Assert.Equal(HttpStatusCode.Created, comment.StatusCode);

        string[] slugs = ["leak-public", "leak-draft-slug", "leak-draft-old", "leak-scheduled-slug", "leak-retract-slug", "leak-delete-slug", "leak-draft-del-slug"];
        string[] taxonomies = ["草稿分类LEAKCAT", "草稿标签LEAKTAG", "定时分类LEAKSCHEDCAT", "撤回标签LEAKRETRACTTAG", "公开分类LEAKOK"];

        var scan = await ScanPublicAsync(pub, slugs, taxonomies);
        Assert.Contains("泄露测试公开文章", scan);
        Assert.Contains("撤回标题LEAKRETRACT", scan);
        Assert.Contains("KEEPCODE", scan);
        Assert.Contains("KEEPCODE2", scan);
        Assert.Contains("KEEPINLINE", scan);
        Assert.Contains("别名链接", scan);
        AssertHidden(scan,
            "LEAKDRAFT", "leak-draft-slug", "LEAKCAT", "LEAKTAG", "LEAKSUM", "LEAKBODY",
            "LEAKSCHED", "leak-scheduled-slug",
            "LEAKDRAFTDEL",
            "LEAKMARK1", "LEAKMARK2", "LEAKMARK3", "LEAKMARK4",
            Hash(Img("leak-draft")), Hash(Img("leak-scheduled")));
        Assert.Equal(HttpStatusCode.OK, await MediaStatusAsync(pub, Img("leak-public")));
        Assert.Equal(HttpStatusCode.OK, await MediaStatusAsync(pub, Img("leak-retract")));
        Assert.Equal(HttpStatusCode.NotFound, await MediaStatusAsync(pub, Img("leak-draft")));
        Assert.Equal(HttpStatusCode.NotFound, await MediaStatusAsync(pub, Img("leak-scheduled")));
        Assert.Equal(HttpStatusCode.NotFound, (await pub.GetAsync("/api/posts/leak-draft-slug")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await pub.GetAsync("/api/posts/leak-draft-old")).StatusCode);
        // 后台（经网关）仍可预览草稿里的图片
        Assert.Equal(HttpStatusCode.OK, await MediaStatusAsync(factory.Admin, Img("leak-draft")));

        // ── 2. 撤回、删除已发布文章、删除草稿 ──
        run = await factory.PushAndSyncAsync(new Dictionary<string, string?>
        {
            ["posts/leak-retract.md"] = Source("leak-retract-slug", "撤回标题LEAKRETRACT", "撤回正文LEAKRETRACTBODY\n\n![](assets/leak-retract.png)", draft: true,
                extra: "tags: [撤回标签LEAKRETRACTTAG]"),
            ["posts/leak-delete.md"] = null,
            ["posts/leak-draft-delete.md"] = null,
        });
        Assert.Equal("succeeded", run.GetProperty("outcome").GetString());

        pub = Visitor(2);
        scan = await ScanPublicAsync(pub, slugs, taxonomies);
        AssertHidden(scan, "LEAKRETRACT", "LEAKCOMMENT", "LEAKDELETE", "LEAKDRAFTDEL", "LEAKDRAFT", "LEAKSCHED",
            Hash(Img("leak-retract")), Hash(Img("leak-delete")));
        Assert.Equal(HttpStatusCode.NotFound, (await pub.GetAsync("/api/posts/leak-retract-slug")).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await pub.GetAsync("/api/posts/leak-delete-slug")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await pub.GetAsync("/api/posts/leak-draft-del-slug")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await MediaStatusAsync(pub, Img("leak-retract")));
        Assert.Equal(HttpStatusCode.NotFound, await MediaStatusAsync(pub, Img("leak-delete")));
        var hiddenComments = await factory.CreateBrowser().PostAsJsonAsync("/api/comments", new { scope = "post:leak-retract-slug", guestName = "访客", contentMd = "新评论" });
        Assert.Equal(HttpStatusCode.NotFound, hiddenComments.StatusCode);

        // ── 3. 草稿发布：已发布文章里的链接随之生效（公开文章本身没有改动） ──
        run = await factory.PushAndSyncAsync(new Dictionary<string, string?> { [draftPath] = DraftSource(draft: false) });
        Assert.Equal("succeeded", run.GetProperty("outcome").GetString());
        var detail = await Json(await pub.GetAsync("/api/posts/leak-public"));
        Assert.Contains("/post/leak-draft-slug", detail.GetProperty("contentHtml").GetString());
        Assert.Contains("/post/leak-draft-slug", detail.GetProperty("contentMd").GetString());
        Assert.DoesNotContain("leak-scheduled-slug", detail.GetProperty("contentHtml").GetString());
        Assert.Equal(HttpStatusCode.OK, await MediaStatusAsync(pub, Img("leak-draft")));

        // ── 4. 紧急下线：内容与独占的图片一起下线；解除后恢复 ──
        var id = detail.GetProperty("post").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await factory.Admin.PostAsJsonAsync($"/api/admin/posts/{id}/lock", new { reason = "泄露测试" })).StatusCode);
        pub = Visitor(3);
        scan = await ScanPublicAsync(pub, slugs, taxonomies);
        AssertHidden(scan, "泄露测试公开文章", "LEAKPUBLICBODY", "公开分类LEAKOK", Hash(Img("leak-public")));
        Assert.Equal(HttpStatusCode.NotFound, await MediaStatusAsync(pub, Img("leak-public")));
        Assert.Equal(HttpStatusCode.OK, (await factory.Admin.PostAsync($"/api/admin/posts/{id}/unlock", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await MediaStatusAsync(pub, Img("leak-public")));

        // 推送给搜索引擎的地址里也不能有未公开的文章
        foreach (var submission in factory.IndexNow.Submissions)
            AssertHidden(submission.ToString(), "leak-scheduled-slug", "leak-draft-del-slug", "leak-draft-old");
    }
}
