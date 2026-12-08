# 新架构总览

一句话：**一个 API 入口承担所有横切约束（鉴权、限流、校验、验证码、内容审查、审计），8 个业务模块只写业务；接口约束通过档案声明，改一处全局生效。文章不在后台编辑，而是写在 Gitea 内容仓库里，推送后由后端同步。**

设计目标：

1. **改一处，收益全局**：接入内容审查、验证码、换登录方式等横切能力时，只改入口层的一个位置。
2. **约束显式可见**：每个接口受哪些约束，在路由表里一行看清；漏声明会被启动检查和测试拦下。
3. **模块隔离**：业务模块之间只能通过 Contracts 交互，边界由编译器（`internal`）和架构测试强制。
4. **通用能力复用**：状态机、乐观并发、软删除、分页、定时任务、领域事件只实现一次。

## 1. 部署全景

```
 访客浏览器
   │ https://blog.example.com
   ▼
 Cloudflare Pages（blog-frontend）
   ├── functions/[[path]].ts   边缘层：SEO head 注入 · 真实 301/404/410 · 友链预渲染
   │                           /sitemap.xml /robots.txt /rss.xml 同主机代理
   │                           /media/{sha256}.{ext} 图片代理 + 边缘缓存 · *.pages.dev 301 到正式域名
   └── 静态前台（Vue 3，只有公开页面，CSP：script-src 'self'）
   │
   │ https://api.example.com（只有 Public 接口面可达）
   ▼
 Cloudflare Tunnel ──► 部署机 Docker（NAS）
                        ├── blog-api        Blog.Api + 8 个业务模块（单进程，NativeAOT）              :31080
                        ├── postgres        每个模块一个 schema
                        └── blog-dashboard  Caddy：静态后台 + /api 反代（注入 X-Admin-Gateway）+ /media  :31081
                                            ▲
 内网浏览器（管理员）──────────────────────────┘  只在内网访问，不上公网（D31）

 写作者电脑：Obsidian（Git 插件 + Blog 插件）── git push ──► Gitea（内容仓库 blog-content）
                                                                  │ Webhook（HMAC 签名）→ api.example.com/api/hooks/content
                                                                  └◄── blog-api 用令牌拉取提交归档、回写提交状态（myblog/sync）

 外部依赖（全部通过适配器接入，可替换）：Gitea · 内容审查服务 · 验证码服务 · OAuth/OIDC 提供方 · IndexNow · R2（可选）
```

| 组件 | 仓库 | 部署方式 |
| --- | --- | --- |
| blog-api | blog-backend | tag `vX.Y.Z` → Woodpecker 构建 NativeAOT 镜像 → 部署机 `docker compose up` |
| 前台 | blog-frontend | push main → Woodpecker → `wrangler pages deploy` |
| 管理后台 | blog-dashboard | push main → Woodpecker（Windows agent）→ 部署机 `docker build` + `compose up` |
| 文章 | blog-content（由后端在 Gitea 上创建） | push main → Webhook → 后端同步，数秒上线 |

## 2. 解决方案结构

```
blog.backend/
├── src/
│   ├── Blog.Api/                       唯一的 HTTP 入口
│   │   ├── Program.cs                  只做组装（AddPlatform / AddModules / MapEndpoints）
│   │   ├── Composition/                Platform（全局服务与中间件）· Cli（create-admin / migrate）· Readiness · BuildInfo · ApiJsonContext
│   │   ├── Context/                    HttpRequestContext（IRequestContext 的 HTTP 实现）
│   │   ├── Pipeline/                   EndpointProfiles · EndpointConventions · EndpointPipeline（含审计阶段）· StartupChecks
│   │   ├── Constraints/                [UserText] [NotUserText] [HttpUrl] [Slug] [Scope] ...
│   │   ├── Security/                   认证方案（Session / ApiToken / External）· 权限策略 · AdminGateway · DataProtectionSecretProtector
│   │   ├── HumanCheck/                 IHumanVerifier · IRiskSignal · 各服务商适配器
│   │   ├── Moderation/                 IContentModerator · 各服务商适配器
│   │   ├── RateLimiting/               限流策略注册表
│   │   ├── Errors/                     Result → ProblemDetails
│   │   └── Endpoints/                  EndpointRegistry + 按领域分组的路由表（Identity / Content / Engagement / Site）
│   │
│   ├── Blog.BuildingBlocks/            与 HTTP 无关的共享内核
│   │   ├── Results/                    Result<T> · Error（<模块>.<代码>）
│   │   ├── Domain/                     StateMachine<S,A> · IVersioned · ISoftDeletable · 领域事件
│   │   ├── Paging/                     PageRequest · SortSpec · Paged<T>
│   │   ├── Jobs/                       IScheduledJob（后台服务 + PostgreSQL advisory lock 防重复）
│   │   ├── Context/                    IRequestContext（操作者、IP 哈希、审查结论）
│   │   ├── Security/                   ISecretProtector（第三方凭据加密，实现由 Blog.Api 提供）
│   │   ├── Text/                       Markdown 渲染（文章 / 访客内容 UGC 规则）· SafeUrl · Slugs · Hashing
│   │   └── Persistence/                SqlDatabase / SqlTransaction · SqlParams · SqlFilter · SQL 脚本迁移执行器
│   │
│   └── Modules/                        每个模块 = 实现项目 + Contracts 项目
│       ├── Identity/   Blog.Modules.Identity    · Blog.Modules.Identity.Contracts
│       ├── Content/    Blog.Modules.Content     · Blog.Modules.Content.Contracts
│       ├── Comments/   Blog.Modules.Comments    · Blog.Modules.Comments.Contracts
│       ├── Links/      Blog.Modules.Links       · Blog.Modules.Links.Contracts
│       ├── Media/      Blog.Modules.Media       · Blog.Modules.Media.Contracts
│       ├── Analytics/  Blog.Modules.Analytics   · Blog.Modules.Analytics.Contracts
│       ├── Site/       Blog.Modules.Site        · Blog.Modules.Site.Contracts
│       └── Audit/      Blog.Modules.Audit       · Blog.Modules.Audit.Contracts
│
└── tests/
    ├── Blog.UnitTests/                 领域规则 · 审查 · 索引策略 · 内容同步（front matter、校验、改写、状态推导、模板）
    ├── Blog.ArchitectureTests/         依赖规则
    └── Blog.Api.Tests/                 接口清单快照 · 启动检查 · 端到端流程（Testcontainers PostgreSQL + 进程内假 Gitea）
```

## 3. 依赖规则

```
                       ┌──────────────────────────────┐
                       │           Blog.Api            │
                       └──┬────────────────────────┬───┘
     调用业务：只引用 Contracts │                        │ 注册模块：引用实现项目，
                          │                        │ 只调用 XxxModule.Register()
          ┌───────────────▼──────────┐   ┌─────────▼─────────────────┐
          │ Blog.Modules.*.Contracts │◄──│ Blog.Modules.*（实现）       │
          │ 接口 · 命令 · 结果 · 事件 │   │ Application/Domain/Persistence│
          │ 权限常量                  │   │ 全部 internal                │
          └───────────────┬──────────┘   └─────────┬─────────────────┘
                          │                        │ 需要别的模块时，只能引用对方的 Contracts
                          │                        │ （Comments → Content.Contracts，
                          │                        │   Content → Site.Contracts 实现 ISeoSource）
                  ┌───────▼────────────────────────▼───┐
                  │        Blog.BuildingBlocks          │  不引用任何模块，也不引用 ASP.NET
                  └────────────────────────────────────┘
```

Contracts 拆成独立项目的原因：Content 需要实现 Site 定义的 `ISeoSource`，Site 又要查询 Content 的文章。若 Contracts 放在模块项目内部，两个项目会循环引用；拆开后 Contracts 项目不引用任何模块，从结构上杜绝循环依赖。

| 规则 | 检查方式 |
| --- | --- |
| 模块实现项目只能引用 BuildingBlocks 和其他模块的 Contracts 项目 | ArchitectureTests |
| Contracts 项目只能引用 BuildingBlocks | ArchitectureTests |
| 模块（含 Contracts）不得引用 ASP.NET Core 的路由/HTTP 端点 API | ArchitectureTests |
| Blog.Api 对模块实现项目只能使用 `XxxModule` 注册入口 | ArchitectureTests + `internal` |
| BuildingBlocks 不得引用任何模块 | ArchitectureTests |
| 禁止跨模块 JOIN；跨模块数据聚合在 Api 层完成 | 每个模块独立 schema，SQL 只访问本模块 schema（代码审查） |

## 4. 请求管线

```
 ┌───────────────────────────────────────────────────────────────────────────┐
 │ 全局中间件（Program.cs 注册一次）                                            │
 │  ProblemDetails → ForwardedHeaders → 请求日志 → 安全头 → CORS                 │
 │  → Authentication → Routing                                                │
 └──────────────────────────────────┬────────────────────────────────────────┘
                                    │ 已确定端点及其档案、元数据
 ┌──────────────────────────────────▼────────────────────────────────────────┐
 │ RateLimiter ← 档案/覆盖     Authorization ← 档案 + .Permission(...)           │
 │                            FallbackPolicy：未声明即要求登录（默认拒绝）         │
 └──────────────────────────────────┬────────────────────────────────────────┘
 ┌──────────────────────────────────▼────────────────────────────────────────┐
 │ 端点管线（根路由组注册一次；启动时按元数据决定每个端点挂哪些阶段，运行时无额外开销） │
 │                                                                            │
 │ ① BodyLimit → ② Normalize → ③ Validation → ④ HumanCheck → ⑤ Moderation     │
 │    413         [UserText]     400            428            422 / 待审标记    │
 │                                                                  │         │
 │                                  ⑥ Audit（包住处理函数，执行后记录）◄─┘         │
 └──────────────────────────────────┬────────────────────────────────────────┘
                                    ▼
                 处理函数（2~3 行：HTTP 模型 ↔ 模块命令/查询，Result → HTTP）
                                    ▼
                          Blog.Modules.*.Contracts
```

- ForwardedHeaders 在请求日志之前，日志记录真实访客 IP。
- HumanCheck 在 Moderation 之前，机器人请求不会消耗付费审查额度。
- 各阶段的细节见 [api-conventions.md](api-conventions.md) 与 [security.md](security.md)。
- 实现说明：根路由组调用 `ApplyEndpointPolicies()`（按档案补 Authorize / 限流元数据）和 `AddEndpointFilterFactory(EndpointPipeline.Factory)`。
  ASP.NET 在 `Finally` 回调里追加的过滤器不会生效，且过滤器工厂上下文拿不到端点元数据，因此阶段列表在每个端点**首次请求时**按元数据构建一次并缓存，之后无额外开销。

## 5. 业务模块

| 模块 | 职责 | schema | 依赖的 Contracts |
| --- | --- | --- | --- |
| Identity | 用户、密码凭据、外部登录、会话、API Token、角色与权限、建管理员命令 | identity | - |
| Content | 文章（Gitea 内容仓库连接与同步、状态推导、紧急下线、仓库图片）、单页、分类/标签统计 | content | Site（实现 ISeoSource） |
| Comments | 评论、投票、审核、匿名身份 | comments | Content（文章是否已发布） |
| Links | 友链、分组、申请审批 | links | Site（实现 ISeoSource） |
| Media | R2 预签名上传、媒体记录（文章图片改由内容仓库提供，见 Content） | media | Content（可关联文章） |
| Analytics | 访问上报、来源与设备识别、报表、阅读量 | analytics | Content（slug → 文章） |
| Site | 站点设置、SEO 引擎、sitemap/robots、Feed、后台概览 | site | Content、Comments、Links、Analytics（只读查询） |
| Audit | 审计日志存储与查询 | audit | -（只订阅事件） |

单个模块内部：

```
Modules/Comments/
├── Blog.Modules.Comments.Contracts/     public
│   ├── ICommentsService.cs              CreateAsync / DeleteAsync / VoteAsync / ModerateAsync
│   ├── ICommentsQueries.cs              ListByScope / CountByPost
│   ├── Commands/ Results/               普通 record，不含 HTTP 概念
│   ├── CommentsPermissions.cs           comments.moderate ...
│   └── Events/                          CommentCreated · CommentModerated
│
└── Blog.Modules.Comments/               除注册入口外全部 internal
    ├── CommentsModule.cs                public：向 DI 注册服务、数据库脚本、事件订阅
    ├── Application/                     用例实现，从 IRequestContext 读取操作者与审查结论
    ├── Domain/                          实体与状态规则（Comment.Hide() / MarkSpam() / SoftDelete()）
    └── Persistence/                     CommentsRepository（手写 SQL）+ Sql/NNN_name.sql（schema comments）
```

Content 模块在此基础上多了内容仓库相关的目录：

```
Modules/Content/Blog.Modules.Content/
├── ContentModule.cs      注册：查询、紧急下线、Gitea 客户端、同步服务与队列、定时任务
├── Domain/Post.cs        文章投影（只由同步 / 定时发布 / 锁定修改）· Page
├── Application/          PostQueries（公开与后台读取、IPostLookup）· PostModeration（锁定/解锁）· PageService
├── Repository/           GiteaClient（REST v1，JSON 源生成）· ContentRepositoryService（连接/创建仓库、模板、Webhook）
│                         ContentRepositoryStore（连接信息，令牌经 ISecretProtector 加密）· ContentTemplate
├── Sync/                 ContentArchive（tar.gz）· FrontMatter（YamlDotNet 节点模型）· PostDocumentParser（校验）
│                         MarkdownRewriter（图片 / 相对链接 / [[wikilink]]）· ContentSyncEngine（规划 + 事务写入）
│                         ContentSyncService（Webhook 验签、同步记录、提交状态）· 队列与 Worker · ContentJobs（定时任务）
├── Seo/                  ContentSeoSource：文章、列表、分类、标签、归档、关于页
└── Persistence/          PostRepository + Sql/001_initial.sql、002_git_content.sql
```

同步流程、仓库约定与 front matter 规则见 [content-lifecycle.md](content-lifecycle.md)。

## 6. 模块协作

```
  同步查询（Contracts 接口）                   异步通知（进程内事件，事务提交后分发）
  ─────────────────────────                   ──────────────────────────────────
  Comments  ─IPostLookup──────► Content        Comments ─CommentCreated / Moderated ──┐
  Media     ─IPostLookup──────► Content        Links    ─LinkChanged ─────────────────┤
  Analytics ─IPostLookup──────► Content        Content  ─ContentSynced ───────────────┼──► Audit 落库
  Site      ─IPostQueries─────► Content        Content  ─PostPublished / PostUpdated ─┤
  Site      ─ICommentsQueries─► Comments                  PostUnpublished / Scheduled ┤
  Site      ─ILinkQueries─────► Links          Content  ─PostSlugChanged ─────────────┴──► Site/Seo
                                                                                          清缓存 · IndexNow

  跨模块聚合在 Api 层完成，例如 GET /api/posts/{slug}：
    Content.IPostQueries.GetPublished（正文） + Analytics.IAnalyticsQueries.ViewCounts（阅读量）→ 合并响应

  内容仓库（Content 模块与外部系统）：
    Gitea ─push Webhook─► POST /api/hooks/content ─验签─► 同步队列 ─► 拉取归档 ─► 规划 ─► 事务写入 ─► 事件
                                                                        └─► Gitea 提交状态 ✓ / ✗
```

锁定（紧急下线）的文章对 `IPostLookup` 表现为草稿：不能评论、不计阅读量。

## 7. 扩展点地图

```
            OIDC / OAuth ─配置──►┌──────────────┐◄── IContentModerator  内容审查服务商
            IHumanVerifier ────►│   Blog.Api   │◄── EndpointProfiles   全站接口约束预设
                                │              │◄── Pipeline Stage     新横切能力
                                └──────┬───────┘
            ISeoSource ─模块实现──► Site/Seo ◄── ISeoRule / IndexPolicy / IOgImageGenerator
            Gitea（GiteaClient）──► Content/Sync ◄── 仓库模板（Template/）· front matter 规则（PostDocumentParser）
                                       │
   StateMachine · IVersioned · ISoftDeletable · IScheduledJob · ISecretProtector · 领域事件（BuildingBlocks，全模块共用）
```

## 8. 护栏

| 护栏 | 拦截内容 |
| --- | --- |
| 启动检查（开发/测试环境不通过则启动失败） | 端点没选档案；写接口的 string 字段未标 `[UserText]`/`[NotUserText]`；公开写接口关闭审查未写原因；Machine 档案未声明 Token 作用域；授权需要的权限未在任何模块中定义；需要登录的端点被放进 Public 接口面 |
| 接口面隔离（AdminGatewayMiddleware） | 公网请求 Admin 接口面一律返回与不存在路由相同的 404；Webhook 签名错误同样返回 404 |
| 接口清单快照 `api-surface.verified.txt` | 任何接口的方法、路径、档案、鉴权、限流、大小限制、审查、审计变化都会让测试失败，需审阅后重新确认 |
| 架构测试 | 第 3 节的依赖规则 |
| 集成测试 | 每个模块基于 WebApplicationFactory + Testcontainers PostgreSQL；内容仓库用进程内假 Gitea 覆盖连接、同步、改名、删除、锁定、Webhook 验签 |
| 内容同步校验 | 任何文章校验失败（缺字段、slug 冲突、图片不存在…）整次提交拒绝，线上保持上一次成功同步的状态 |

## 9. 改哪里

| 需求 | 改动位置 | 影响范围 |
| --- | --- | --- |
| 换内容审查服务商 | `Blog.Api/Moderation/ModerationRegistration.cs` | 所有 `[UserText]` 字段 |
| 收紧所有匿名写接口 | `EndpointProfiles.PublicWrite` | 使用该档案的全部接口 |
| 匿名写接口加验证码 | `PublicWrite.HumanCheck` + 前端 `api/client.ts` | 同上 |
| 新增横切能力（幂等键、签名校验…） | `Blog.Api/Pipeline/Stages/` + 档案新增字段 | 按档案批量开启 |
| 接入标准 OIDC | 配置（按 OAuth 填三个端点） | 不改代码 |
| 接入 GitHub 等非标准 OAuth | 配置 + `Security/External/ClaimsMappers/` | 不改业务 |
| 新增角色 | Identity 角色-权限表 | 不改接口 |
| 文章新增 front matter 字段 | `Sync/PostDocumentParser.cs`（解析与校验）+ `Domain/Post.cs` + 新 SQL 脚本；同步修改模板 README 与 Blog 插件的检查规则 | 文章模块、内容仓库模板 |
| 调整文章状态推导（草稿 / 定时 / 删除） | `Sync/ContentSyncEngine.cs` 的 `Plan` | 文章模块 |
| 更新内容仓库模板（README、Obsidian 配置、插件） | 根目录 `blog-content-template/`；已连接的仓库在后台「内容仓库 → 维护 → 补充模板文件」更新 | 新建 / 补充的仓库 |
| 换内容仓库托管（非 Gitea） | 新增与 `GiteaClient` 能力相同的客户端（归档下载、提交状态、Webhook） | 文章模块 |
| 调整页面收录规则 | `Blog.Modules.Site/Seo/IndexPolicy.cs` | 页面 robots + sitemap + 诊断 |
| 新模块有公开页面 | 模块实现 `ISeoSource` | 自动进入 sitemap、meta、诊断 |
| 新增一个业务模块 | `Modules/` 新项目 + `Blog.Api/Endpoints/` 新路由表 + `ApiJsonContext` 登记类型 | - |
| 修改表结构 | 模块 `Persistence/Sql/` 新增下一个编号的 SQL 脚本 | 启动时执行一次 |
