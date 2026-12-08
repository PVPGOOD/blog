# TODO

设计见 [`docs/`](docs/README.md)。状态：`[x]` 完成 · `[ ]` 未开始 · `[~]` 进行中

## 阶段 0：环境与清理

- [x] 后端 Docker 化（根目录 `compose.yaml`、`.env.example`）
- [x] 镜像改为 WSL 编译，复用 Windows NuGet 缓存（`build-image.sh`）
- [x] 移除 Watchdog 代码依赖
- [x] 删除 status-worker 前端与 blog-dashboard 中的 `.js` 编译残留，tsconfig 加 `noEmit`
- [x] 修正 Caddyfile 域名拼写
- [x] 修复 WSL 环境（`.profile`、dotnet PATH、代理、`.wslconfig`）
- [x] 设计文档 `docs/`
- [x] `.wslconfig` 已生效（WSL 重启过）
- [x] 删除 `blog.backend/scripts/deploy-watchdog.ps1`、`.artifacts/`、旧日志 `logs/`
- [ ] 旧 SQLite 数据库 `blog.backend/Data/` 暂留（新后端不再使用），确认不需要后删除
- [x] 删除 `blog/public/avatar.webp.tmp`

## 阶段 1：后端骨架

- [x] 新解决方案结构 `src/` `tests/`，删除旧 `BlogApi`
- [x] BuildingBlocks：Result/Error、StateMachine、IVersioned、ISoftDeletable、Paging、领域事件、Jobs、IRequestContext、ModuleDbContext
- [x] Blog.Api 全局中间件（ProblemDetails、ForwardedHeaders、日志、安全头、CORS）
- [x] 端点档案 EndpointProfile / EndpointProfiles
- [x] 端点管线阶段：BodyLimit、Normalize、Validation、HumanCheck、Moderation、Audit
- [x] 字段约束 `[UserText]` `[NotUserText]` `[HttpUrl]` `[Slug]` `[Email]`
- [x] 启动检查 StartupChecks
- [x] 认证方案：Session、ApiToken、External（通用 OIDC 配置注册）
- [x] 权限注册表与授权策略（FallbackPolicy 要求登录）
- [x] 限流策略注册表（用户 / Token / IP 分区）
- [x] 内容审查：IContentModerator、LocalWordFilter、CompositeModerator
- [x] 验证码：IHumanVerifier、IRiskSignal、Turnstile 适配器、428 协议（默认关闭）
- [x] 模块注册与迁移执行（启动时按模块迁移）
- [x] OpenAPI

## 阶段 2：业务模块

- [x] Identity：用户、密码、ExternalLogin、会话（哈希）、API Token（作用域）、角色权限、create-admin、登录/登出/当前用户/providers/外部登录
- [x] Content：~~文章状态机、修订、Machine upsert~~（v0.3.0 起由内容仓库取代，见阶段 7）、slug 历史、定时发布任务、分类/标签、单页、Markdown 缓存
- [x] Comments：评论树、创建（审查结论 → pending）、删除（本人/匿名 token）、投票、匿名 token 同步、审核动作
- [x] Links：公开列表、申请（审查）、分组、审批动作
- [x] Media：预签名上传、确认上传、列表、删除（同步删除 R2 对象）
- [x] Analytics：访问上报、来源/设备/爬虫识别、报表、阅读量查询
- [x] Site：站点设置、SEO resolve、IndexPolicy、sitemap、robots、RSS、诊断规则、IndexNow、后台概览
- [x] Audit：审计记录、事件订阅、查询接口

## 阶段 3：测试

- [x] ArchitectureTests：依赖规则
- [x] Api.Tests：接口清单快照、未声明档案启动失败、审查拒绝 422、未登录 401、无权限 403
- [x] 集成测试（Testcontainers PostgreSQL）：文章生命周期与并发、审查拒绝/待审、字段校验、Token 作用域、SEO 一致性、限流、数据分析报表

## 阶段 4：前端

- [x] blog：API client（ProblemDetails、428 拦截、分页）、适配新接口
- [x] blog：移除后台页面与登录页
- [x] blog：`useSeo` 改为渲染 SeoDocument，删除各页面自拼 meta
- [x] blog：边缘函数 `functions/[[path]].ts`，清理 `_redirects` / `_headers` / 写死的 meta
- [x] blog-dashboard：适配新接口（文章生命周期、修订、ETag、审核、权限、审计、SEO 诊断）
- [x] ~~`publish-post.ps1` 改用 `/api/machine/posts/{slug}`~~（v0.3.0 删除，改用内容仓库）

## 阶段 5：部署与收尾

- [x] compose 增加 postgres 服务与数据卷，api 等待数据库就绪
- [x] `build-image.sh` 改为发布 `src/Blog.Api`
- [x] 端到端验证：镜像构建、容器启动、前端代理、主要流程
- [x] 更新 `README.md`、`blog.backend/README.md`，删除旧 SEO 文档
- [x] 更新 `docs/` 与本文件状态
- [x] DataProtection 密钥持久化（卷 `apikeys`）
- [x] NativeAOT：EF Core → 手写 SQL + SQL 脚本迁移；JSON 源生成；去掉 Serilog 与 OpenIdConnect；CI 与本地镜像改为 AOT 发布
- [x] 后台「首页与资料」：头像、首页标语、社交链接、系列、关于页副标题、页脚文字可编辑（站点资料 SiteProfile）
- [x] 管线支持嵌套请求体（递归规范化 / 校验 / 审查，错误键为 JSON 路径）
- [x] 修复：用户文本规范化不再把全角标点改成半角
- [x] 首次启动写入默认「关于」页
- [x] 清理全站硬编码：各页面标题 / 简介（与 SEO 同源）、说明文字（评论准则、留言说明、友链申请、版权协议、维护页）、每页文章数移入后台「页面文案」；删除前台与后台的废弃 config.ts；index.html 不再写死站点信息
- [x] 前台缓存最近一次站点资料，后端不可用时维护页仍显示最新名称与联系方式

## 阶段 6：上线（需要你操作）

- [ ] 服务器上 `.env` 按 `.env.example` 填写，**修改 `POSTGRES_PASSWORD`**
- [ ] 服务器构建或导入 `blog-api:latest` 镜像后 `docker compose up -d`，再 `create-admin`
- [ ] 在后台「内容仓库」连接自己的 Gitea 实例（新建专用令牌），把文章写进内容仓库并推送
- [ ] Cloudflare Pages：`blog` 项目部署时带上 `functions/`，确认 `wrangler.toml` 中 `API_ORIGIN` / `CANONICAL_HOST`
- [ ] Dashboard 的 SEO 页填写站点信息、搜索引擎验证码，按需生成 IndexNow Key
- [ ] 可选：配置 R2（媒体上传）、Turnstile（`HUMAN_CHECK_*`）、外部登录（`Auth:Providers`）

## 阶段 7：Git 内容仓库（v0.3.0）

- [x] 文章改为内容仓库的只读投影：Webhook（HMAC）+ 5 分钟轮询 → 拉取归档 → 校验 → 改写图片与链接 → 一个事务对齐（D35）
- [x] front matter 规则、状态推导（草稿 / 定时 / 发布 / 删除 410）、redirect_from 与自动旧地址、紧急下线
- [x] 连接仓库：不存在则创建，写入模板（README、文章模板、示例、Obsidian 配置、Git + Blog 插件），配置 Webhook
- [x] 令牌与 Webhook 密钥 DataProtection 加密（ISecretProtector）；Gitea 提交状态 `myblog/sync`；同步记录
- [x] 仓库图片 `/api/content/media`（immutable、沙箱 CSP），前台边缘函数与后台 Caddy 代理 `/media/*`
- [x] 迁移 002：旧文章 / 修订 / slug 历史移入 `content_legacy`
- [x] 后台：连接向导、内容仓库页、只读文章页（预览、在 Gitea 编辑、紧急下线）、只读分类页
- [x] 测试：单元 115、架构 42、集成 43（进程内假 Gitea）；本地 Gitea 1.27.3 端到端验证
- [ ] 发布：合并 `feat/git-content-repo`，打 `v0.3.0`，推送 blog 与 blog-dashboard，在后台连接线上仓库
- [ ] 确认不再需要后 `DROP SCHEMA content_legacy CASCADE`

## 后续可做

- [x] 友链：检查时记录跳转后的最终域名；跳到其他域名或连续多次无法访问时自动在前台隐藏，后台提示
- [x] 友链：头像通过审核后缓存到本站，不再热链外站图片
- [x] 友链检查的外部请求：补全 NAT64、6to4、测试网段等保留地址
- [x] 后台接通 IndexNow（密钥设置、密钥文件检查、推送全站 / 指定地址、最近推送记录）
- [ ] 首页、关于、文章列表在边缘函数里预渲染正文

- [ ] 接入外部内容审查服务（实现 `IContentModerator` 并注册，见 docs/security.md）
- [ ] 前台登录后发表评论（接外部登录）
- [ ] 开启 SEO 正文预渲染（`SEO_PRERENDER_BODY`）
