# 文档索引

后端已从单项目 `BlogApi`（SQLite）重写为「单一 API 入口 + 模块化单体」（PostgreSQL）。本目录描述现行架构与约定，任务进度见仓库根目录 [`TODO.md`](../TODO.md)。

| 文档 | 内容 |
| --- | --- |
| [architecture.md](architecture.md) | 新架构总览：部署、分层、依赖规则、请求管线、模块、扩展点、护栏 |
| [api-conventions.md](api-conventions.md) | 接口约定：端点档案、路由表写法、字段约束、错误格式、分页、动作端点、并发控制 |
| [security.md](security.md) | 认证与授权、外部登录（OAuth，含 OIDC 服务商）、验证码、内容审查 |
| [content-lifecycle.md](content-lifecycle.md) | 文章的 Git 内容仓库：仓库约定、front matter、同步与状态推导、接口，以及可复用的通用能力 |
| [seo.md](seo.md) | SEO 策略引擎、收录规则、边缘注入、sitemap/robots/feed、诊断规则 |
| [legacy.md](legacy.md) | 旧架构分析、已知问题、新旧对比与取舍 |
| [decisions.md](decisions.md) | 决策记录与待决项 |
| [dev-environment.md](dev-environment.md) | 本地开发与构建环境（WSL、Docker、代理、NuGet 缓存） |
| [native-aot.md](native-aot.md) | NativeAOT 发布的硬约束：手写 SQL、JSON 源生成、路由写法、依赖选择 |

## 当前状态（2026-09-17）

- 8 个模块、端点档案与统一管线、权限认证、SEO 引擎；以 NativeAOT 发布（手写 SQL、JSON 源生成，见 [native-aot.md](native-aot.md)）。
- **文章改由 Git 内容仓库管理（v0.3.0，D35）**：后端在 Gitea 上创建仓库并写入 Obsidian 模板，推送经 Webhook 同步，
  后台只做预览、紧急下线与同步记录，详见 [content-lifecycle.md](content-lifecycle.md)。旧的文章表保留在 `content_legacy` schema。
  - 内容仓库约定：`posts/drafts/` 草稿、`posts/<年份>/` 已发布、`posts/assets/` 图片、`Posts.base` 总览；支持 `created` / `lastmod`。
  - 模板来自 monorepo 的 **blog-content-template/**；Obsidian 插件源码在 **blog-obsidian/**。
  - 未公开内容（草稿、定时、下线、删除）不会从公开接口泄露，由 `ContentLeakTests` 扫描全部公开接口保证。
- 友链健康检查：跳转到其他网站或连续 3 次无法访问时自动隐藏，恢复后自动显示；头像缓存到本站图片库。
- 后台接通 IndexNow：密钥设置、密钥文件检查、推送全站 / 指定地址、最近推送记录。
- 线上：后端 api.example.com（Cloudflare Tunnel，只开放 Public 接口面），前台 blog.example.com（Cloudflare Pages），
  管理后台只在内网（Docker + Caddy，:31081）。以上 v0.3.0 的内容尚未发布，线上仍为 v0.2.6。
- 测试：单元 172、架构 42、接口集成 46，共 260 项通过（集成测试用 Testcontainers PostgreSQL + 进程内假 Gitea / IndexNow）。
