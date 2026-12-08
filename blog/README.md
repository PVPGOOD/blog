# blog-frontend

博客前台：Vue 3 + Vite + TypeScript，部署在 Cloudflare Pages。

- 后端与全站设计文档：[`blog.backend/docs/`](../blog.backend/docs/)
- 管理后台：[`blog-dashboard/`](../blog-dashboard/)
- 文章：Gitea 上的内容仓库 `blog-content`（Obsidian 写作，推送后由后端同步），前台只读取公开接口
- 给 AI 编程助手的约定：[AGENTS.md](AGENTS.md)

## 结构

```
blog/
├── functions/[[path]].ts   Cloudflare Pages 边缘函数：SEO 注入、301/404/410、站点文件与图片代理
├── public/                 静态资源、_headers（CSP 等安全头）、theme-init.js（首屏主题，外链脚本）
├── src/
│   ├── api/                client.ts（公开接口）· contract.ts（接受的后端版本）
│   ├── views/              首页、文章、归档、分类、标签、友链、留言板、关于、维护、未初始化
│   ├── components/         文章渲染、评论、通用组件
│   ├── composables/        useSeo、useBackendHealth、主题与字体
│   ├── site/               站点资料的离线兜底（defaults.ts）
│   └── utils/              前台内容辅助函数；Markdown 与 URL 安全规则来自 @blog/common
└── vite.config.ts          开发代理（/api、/media、sitemap、rss、robots）与构建信息注入
```

## 开发

```bash
# 从 monorepo 根目录执行
npm ci
npm run dev:blog         # 默认 localhost:5173，代理到 127.0.0.1:5080（VITE_API_TARGET 可改）
npm run build:blog       # 构建公共包，再进行类型检查与前台打包
npm run preview -w blog   # http://localhost:4173，本地跑打包产物（转发规则与 dev 相同）
```

打包（`vite.config.ts`）：

- **分块**：`vendor`（vue / vue-router / unhead，内容更新时哈希不变，回访命中缓存）、`markdown`（marked + highlight.js，约 115KB，
  主要供文章页、关于页、留言板使用）。
  **不要从首屏会用到的模块（如 `utils/content.ts`）再导出 `renderMarkdown`**，否则 markdown 相关代码会被拉回首屏包。
- 构建目标 `es2022`、不生成 modulePreload polyfill、去掉 `index.html` 里的注释与第三方许可证注释。

站点名称、首页标语、社交链接、各页面标题与说明文字等全部来自后端（后台「首页与资料」「页面文案」），
`src/site/defaults.ts` 只是离线兜底；接口不可用时显示维护页（使用上次缓存的站点资料）。

文章内容（含图片、内部链接）来自内容仓库，由后端同步并改写：图片地址为 `/media/{sha256}.{ext}`，文章链接为 `/post/{slug}`。

文章页显示发布日期、创建时间（`createdAt`）与最后修改时间（`updatedAt`，精确到分钟）。
摘要是从正文开头自动截取的（`summaryIsExcerpt`）时，标题下不再重复显示摘要；首页卡片、列表照常使用。

## 边缘函数

`functions/[[path]].ts` 在 Cloudflare Pages 上运行：

| 路径 | 处理 |
| --- | --- |
| HTML 路由 | 调用后端 `/api/seo/resolve` 注入 title / meta / canonical / JSON-LD；处理 301 / 404 / 410；友链页预渲染列表 |
| `/sitemap.xml` `/sitemaps/*` `/robots.txt` `/rss.xml` `/indexnow-key.txt` | 同主机反向代理到后端 |
| `/media/{sha256}.{ext}` | 内容仓库图片：代理到 `/api/content/media`，按后端的 `Cache-Control` 写入 Cloudflare 边缘缓存（边缘 1 小时、浏览器长期缓存）；只被未公开文章使用的图片后端返回 404，不缓存；保留沙箱 CSP |
| `*.pages.dev` 等非正式域名 | 301 到配置的正式域名，只保留一个入口 |
| 缺失的静态资源 | 返回不缓存的 404（避免 SPA 回退的 HTML 被当成 JS/CSS 长期缓存） |

变量见 `wrangler.toml`。本地预览：`npm run build && npx wrangler pages dev dist --binding API_ORIGIN=http://127.0.0.1:5080`。

## 安全

- `public/_headers`：CSP（`script-src 'self'` + Cloudflare Web Analytics）、`X-Frame-Options: DENY`、`Referrer-Policy` 等。
  首屏脚本放在 `public/theme-init.js`，不使用内联脚本与内联事件。
- 访客内容（评论、留言）由后端按 UGC 规则渲染：外链 `rel="nofollow ugc noopener"`、图片转为链接；评论预览在前端用同一规则。
- `@blog/common` 的 `safeUrl` 负责过滤外部 URL。

## 后端版本契约

`src/api/contract.ts` 的 `ACCEPTED_BACKEND` 写死本前端接受的后端版本范围（后端 tag 去掉 v，`min <= 版本 < below`），当前为 `>=0.2.0 <0.4.0`
（前台只用公开接口，v0.3.0 的不兼容改动只涉及后台接口）。
每次请求后端都读取响应头 `X-Api-Version` 核对（`api/client.ts`、健康检查、访问上报）；后端发布了影响公开接口的不兼容版本时，先改这里再发布前端。
构建信息（commit、tag、构建时间）由 `vite.config.ts` 注入为 `__APP_BUILD__`。
不兼容时只在浏览器控制台警告（`[contract] ...`），不打扰访客。

## 部署（CI）

Woodpecker（`../.woodpecker/frontend.yml`）：推送到 `main` 且前台或共享依赖变更时，自动安装、检查和构建，之后运行 `wrangler pages deploy`。也可在 Woodpecker 手动重发 main。

边缘函数把 `*.pages.dev`（含每次部署的预览地址）301 到 `CANONICAL_HOST` 配置的正式域名。

仓库 secrets：`cloudflare_account_id`、`cloudflare_api_token`（Cloudflare Pages: Edit）。
