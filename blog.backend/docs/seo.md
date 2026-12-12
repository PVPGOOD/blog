# SEO

核心：**收录规则只在 `IndexPolicy` 定义一次**，页面 meta、sitemap、robots、后台诊断全部读取同一来源。

### Podman 静态前台与抓取统计

使用 `blog.backend/Caddyfile.static-frontend` 时，把前台构建目录挂到 Caddy 的 `/srv`，并把同一份 `index.html` 只读挂到 API 容器，设置 `StaticFrontend__IndexPath` 指向容器内的绝对路径。Caddy 的 `FRONT_BIND`、`FRONT_PORT`、`BLOG_API` 分别指定监听地址、端口和 API 上游。部署时挂载包含入口文件的目录，可避免原子替换文件时容器仍读到旧文件。

Caddy 直接提供资源文件，HTML 入口从 API 返回，按原路径和实际 HTTP 状态记入抓取排行。仍按 SPA 规则返回 `index.html`，客户端显示的 404 可能对应 HTTP 200。边缘部署不需要这个设置；只有带边缘转发 UA 的 `seo/resolve` 请求才算 HTML 抓取，避免浏览器执行脚本后重复计数。

## 1. 旧实现的问题（重写要解决的）

| # | 问题 |
| --- | --- |
| 1 | 规则分散在前端 `useSeo`、各页面 ts、`_headers`、`robots.txt`、后端 sitemap 五处 |
| 2 | 策略规定「文章少于 2 篇的标签页 noindex」，sitemap 却收录全部标签页 |
| 3 | 分类页 sitemap `lastmod` 使用当前时间，每次请求都显示刚更新 |
| 4 | `/sitemap.xml` 被 301 到 API 主机，跨主机 sitemap 有被拒风险，且 API 主机统一加了 `X-Robots-Tag: noindex` |
| 5 | SPA 对不存在的文章返回 200（软 404），无法做真正的 301 |
| 6 | 不执行 JS 的爬虫只能看到 `index.html` 默认 meta，分享预览全是站点默认信息 |
| 7 | 站点验证码在 `config.ts` 与数据库重复；策略文档中 canonical 域名拼写错误 |

## 2. 结构

```
                        ┌────────────────────────────────────────────┐
                        │   Blog.Modules.Site / Seo                   │
  各模块提供数据          │  IndexPolicy（收录规则，唯一来源）            │
 ┌──────────────────┐   │  SeoDocumentBuilder（title/description/      │
 │ Content          │──►│   canonical/robots/OG/Twitter/JSON-LD/       │
 │ 文章 分类 标签 单页 │   │   lastmod/状态码/跳转）                      │
 ├──────────────────┤   │  SeoRules（诊断规则插件）                     │
 │ Links    友链页    │──►│  SeoEventHandler（清缓存 · IndexNow）          │
 ├──────────────────┤   └────────────────────┬───────────────────────┘
 │ Site  首页 关于    │──►                     │
 └──────────────────┘   ┌──────────┬─────────┼─────────┬────────────┐
   实现 ISeoSource       ▼          ▼         ▼         ▼            ▼
                     边缘注入     前端 useSeo  sitemap   robots.txt   后台诊断
```

`ISeoSource`（定义在 `Blog.Modules.Site.Contracts`）：

```csharp
public interface ISeoSource
{
    bool CanResolve(string path);
    Task<SeoSubject?> ResolveAsync(string path, CancellationToken ct);
    IAsyncEnumerable<SeoSubject> EnumerateAsync(CancellationToken ct);
}
```

## 3. 收录规则

| 页面 | 规则 |
| --- | --- |
| 首页 | index，priority 1.0 |
| 已发布文章 | index，lastmod = 文章更新时间 |
| 未发布/不存在的文章 | 404 |
| 已移入回收站的文章 | 410 |
| 改过 slug 的旧地址 | 301 → 新地址 |
| 文章列表（无搜索词） | index |
| 文章列表（有搜索词） | noindex |
| 分类页：0 篇 | noindex |
| 分类页：≥1 篇 | index，lastmod = 该分类最新文章更新时间 |
| 标签页：< 2 篇 | noindex |
| 标签页：≥ 2 篇 | index |
| 归档、关于 | index |
| 留言板、友链 | noindex |
| 登录、后台、404 | noindex |
| 未列出的路径 | noindex（默认不收录） |
| 非正式域名（`*.pages.dev`、预览） | 边缘层强制 noindex |

## 4. 边缘层（`blog/functions/[[path]].ts`）

```
 请求 https://blog.example.com/post/hello
   │
   ├─ 静态资源 ─────────────────────────► 直接返回
   ├─ /sitemap.xml /sitemaps/* /robots.txt /rss.xml
   │     ─► 反向代理到 API（200，同主机），去掉 X-Robots-Tag
   └─ HTML 路由 ─► GET {API}/api/seo/resolve?path=/post/hello（边缘缓存）
         ├─ document  ─► HTMLRewriter 改写 index.html <head>
         │               + <script id="seo-data" type="application/json">
         ├─ redirect  ─► 301
         ├─ notFound  ─► 404 + index.html（前端渲染 404 页）
         ├─ gone      ─► 410 + index.html
         └─ API 不可用 ─► 原样返回 index.html（降级，不影响访问）
```

- 前端首屏从 `#seo-data` 读取，站内路由跳转后再请求 `/api/seo/resolve`。
- 正文预渲染保留为开关 `SEO_PRERENDER_BODY`，默认关闭（见 decisions.md）。

## 5. 接口

```
 公开（PublicRead）
 GET  /api/seo/resolve?path=           SeoDocument | redirect | notFound | gone
 GET  /api/seo/sitemap.xml             sitemap 索引
 GET  /api/seo/sitemaps/{part}.xml     pages · posts · taxonomies
 GET  /api/seo/robots.txt
 GET  /api/feeds/rss.xml
 GET  /api/site/info                   站点公开信息（标题、描述、验证码等）

 后台
 GET  /api/admin/site/settings         site.settings
 PUT  /api/admin/site/settings         site.settings（If-Match）
 GET  /api/admin/seo/diagnostics       seo.manage
 GET  /api/admin/seo/preview?path=     seo.manage
 POST /api/admin/seo/indexnow          seo.manage
```

## 6. 事件驱动

| 事件 | 动作 |
| --- | --- |
| PostPublished / Updated / Unpublished / Trashed | 失效 sitemap、feed、resolve 缓存；IndexNow 推送（已配置时） |
| PostSlugChanged | 记录 SlugHistory，resolve 返回 301 |

## 7. 诊断规则（`ISeoRule`）

| 规则 | 检查 |
| --- | --- |
| SiteUrlConfiguredRule | 站点 URL 已配置且为 https |
| VerificationCodesRule | Google / Bing 验证码 |
| TitleLengthRule | 标题长度（中文按显示宽度） |
| DescriptionRule | 缺失、过短、过长 |
| DuplicateTitleRule | 标题重复 |
| MissingCoverRule | 缺封面 |
| SitemapConsistencyRule | sitemap 是否混入 noindex 页面 |
| BrokenInternalLinkRule | 正文站内链接是否指向不存在的文章 |

输出：`{ key, severity, category, status, detail, fixHint, target? }`，`target` 指向具体文章。

## 8. 改哪里

| 需求 | 改动位置 |
| --- | --- |
| 调整收录规则 | `Blog.Modules.Site/Seo/IndexPolicy.cs` |
| 全站标题模板、默认 OG 图、验证码 | 后台站点设置（数据库） |
| 新增结构化数据类型 | `Blog.Modules.Site/Seo/JsonLd/` |
| 新模块有公开页面 | 模块实现 `ISeoSource` |
| 新增诊断 | `Blog.Modules.Site/Seo/Rules/` 加一个 `ISeoRule` |
| 预览环境防收录 | 边缘函数环境判断 |
