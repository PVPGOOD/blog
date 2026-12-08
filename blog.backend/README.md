# Blog Backend

博客 API。ASP.NET Core 10 Minimal API，**单一 HTTP 入口 + 模块化单体**，PostgreSQL 16，**NativeAOT 发布**。

写代码前先读 [docs/native-aot.md](docs/native-aot.md)：数据访问是手写 SQL，接口 JSON 必须在 `ApiJsonContext` 登记。

完整设计见 [`docs/`](docs/README.md)：架构、接口约定、安全、文章生命周期、SEO。给 AI 编程助手的约定见 [AGENTS.md](AGENTS.md)。

请检出完整的 [monorepo](../README.md)。内容仓库模板由相邻的 `blog-content-template/` 目录提供。

## 结构

```
blog.backend/
├── Directory.Build.props / Directory.Packages.props   统一编译选项与包版本
├── src/
│   ├── Blog.Api/                  唯一 HTTP 入口：管线、认证、限流、审查、验证码、路由表
│   ├── Blog.BuildingBlocks/       共享内核：Result、状态机、分页、事件、定时任务、Markdown
│   └── Modules/                   每个模块 = 实现项目（internal）+ Contracts 项目
│       ├── Identity   用户、会话、API Token、角色权限、外部登录
│       ├── Content    文章（Gitea 内容仓库：连接/模板/Webhook、校验、图片、状态推导、紧急下线）、单页
│       ├── Comments   评论与留言板、投票、审核
│       ├── Links      友链、申请与审批、分组、健康检查（跳转 / 失联自动隐藏、头像缓存到本站）
│       ├── Media      R2 预签名上传
│       ├── Analytics  访问上报与报表
│       ├── Site       站点设置、SEO 引擎（resolve / sitemap / robots / RSS / 诊断 / IndexNow）
│       └── Audit      审计日志
├── tests/
│   ├── Blog.UnitTests
│   ├── Blog.ArchitectureTests
│   └── Blog.Api.Tests             含接口清单快照 api-surface.verified.txt
├── Dockerfile                     运行时镜像（只打包 WSL 里发布好的程序）
├── scripts/build-image.sh         WSL 发布 + docker build
└── Caddyfile                      宿主机反代配置
```

## 每个接口的约束写在路由表里

```csharp
admin.MapPost("/{id:guid}/lock", LockPost)   // 紧急下线
     .Profile(AdminWrite)                     // 登录 + 限流 + 审计 + 审查
     .Permission(ContentPermissions.Lock)
     .Audit("post.lock");

api.MapPost("/api/hooks/content", ContentWebhook)  // Gitea 推送回调
   .Profile(Webhook);                              // 公网可达、匿名，处理器自己校验 HMAC 签名
```

全局能力（鉴权、限流、字段规范化与校验、验证码、内容审查、审计）由端点管线统一执行，改一处全局生效。
接口没有声明档案、请求体字符串字段没有声明约束等情况，**启动时直接失败**（`StartupChecks`）。

## 常用命令（在 `blog.backend/`）

```pwsh
wsl -d Debian -- bash -l scripts/build-image.sh   # WSL 发布并打本地镜像 blog-api:latest
docker compose up -d                              # 启动 api(127.0.0.1:5080) + postgres(127.0.0.1:55432)
docker compose logs -f api
docker compose run --rm api create-admin --email you@example.com --password '至少8位' --username 你的名字
dotnet test ../Blog.slnx                          # 完整测试（Blog.Api.Tests 需要 Docker）
```

容器命令行：`docker compose run --rm api create-admin ...`、`docker compose run --rm api migrate`。
默认启动时自动迁移（`Database:MigrateOnStartup`）。

修改表结构：在模块 `Persistence/Sql/` 下新增下一个编号的脚本（如 `002_add_post_views.sql`），启动时按文件名顺序执行一次，
执行记录在 `public.schema_migrations`。已发布的脚本不要再修改。

## 配置

compose 通过环境变量覆盖 `src/Blog.Api/appsettings.json`，变量说明见根目录 `.env.example`。

| 配置 | 说明 |
| --- | --- |
| `ConnectionStrings:Blog` | PostgreSQL 连接串 |
| `Site:SiteUrl` | 前台地址（canonical / sitemap 基准） |
| `AdminGateway:Key` | 内网网关密钥（`.env` 的 `ADMIN_GATEWAY_KEY`，≥32 字符）。后台接口只接受带正确 `X-Admin-Gateway` 头的请求，未配置时后台接口全部关闭 |
| `Cors:Origins` | 允许携带 Cookie 的前端来源 |
| `Auth:Providers` | 外部登录（OAuth；OIDC 服务商填授权/令牌/用户信息三个端点），默认无；`Identity:External:AllowedEmails` 限制可登录邮箱 |
| `Auth:AllowedReturnUrls` | 外部登录完成后允许回跳的地址 |
| `HumanCheck:*` | 验证码（`none` / `turnstile`） |
| `Moderation:WordListPath` | 本地审查词库（`moderation-words.txt`，`block:` 拒绝、`review:` 待审） |
| `Storage:*` | Cloudflare R2 |
| `DataProtection:KeysPath` | 密钥目录，镜像内为 `/data/keys`（卷 `apikeys`） |

## CI/CD

Woodpecker 配置在 monorepo 根目录 `.woodpecker/`，后端脚本在 `blog.backend/ci/`：

```
tag vX.Y.Z ─► build.yml   test → NativeAOT 发布(linux-x64) → buildah 打镜像推 zot
                 │         <registry>/blog/blog-api:<sha>-amd64、:X.Y.Z、:latest
                 └────► deploy.yml（Windows agent）拉取 <sha>-amd64，compose up，等待健康检查

后端/模板改动或手动运行 ──► test.yml    单元 + 架构测试（不构建、不部署）
```

- `Blog.Api.Tests`（Testcontainers）需要 Docker，CI 的 Linux agent 上不跑；**打 tag 前在本机跑一遍完整的 `dotnet test`**。
- 发布：`git tag -l 'v*' --sort=-v:refname | head` 看已有版本 → `git tag -a vX.Y.Z -m "Release vX.Y.Z"` → `git push origin vX.Y.Z`。
  只接受严格语义化版本；预发布 `vX.Y.Z-rc.N` 不会更新 `latest`。
- 镜像基于 `${ZOT_REGISTRY}/domain/domain-runtime-base:10.0-amd64`（runtime-deps + libgssapi），可用 `RUNTIME_BASE_IMAGE` 覆盖。

Woodpecker 仓库需要的 secrets：

| secret | 用途 |
| --- | --- |
| `nuget_packages` | Linux agent 的 NuGet 缓存目录 |
| `zot_registry` | 构建使用的容器镜像仓库地址 |
| `backend_deploy_dir` | Windows agent 上的后端部署目录 |
| `zot_username` / `zot_password` | 推送镜像 |

## 部署

部署目录由 Woodpecker 的 `backend_deploy_dir` 指定，目录位于 Windows agent 所在机器。

1. 把 `compose.deploy.yaml` 复制为部署目录下的 `docker-compose.yml`，按 `.env.example` 写 `.env`（设置镜像仓库 `ZOT_REGISTRY`、`POSTGRES_PASSWORD` 与 `ADMIN_GATEWAY_KEY`）。
2. 首次手动 `docker compose pull && docker compose up -d`。第一个管理员在内网管理后台的初始化页创建（也可 `docker compose run --rm api create-admin ...`）。
3. 反向代理 / Cloudflare Tunnel 把 `api.example.com` 转发到宿主机 `API_PORT`（默认 31080）。
4. 之后每次推送 `vX.Y.Z` tag 自动部署。部署后打开 <https://api.example.com/> 可看到版本号、commit 与构建时间。

版本号、commit、构建时间由 `ci/package.sh` 写进镜像环境变量（`APP_VERSION` / `GIT_COMMIT` / `BUILD_TIME`），
部署目录的 `docker-compose.yml` 里**不要**再设置这几个变量（空值会覆盖镜像里的值）。
接口改动不兼容时升 minor 版本，并同步修改前台、后台 `src/api/contract.ts` 的接受范围，见 docs/api-conventions.md。

### 公网与内网隔离

```
公网 ──► Cloudflare Tunnel ──► api.example.com ──► blog-api
                                                  ├─ Public 接口面（文章、评论、SEO、/api/ready …）  正常响应
                                                  ├─ /api/hooks/content（Gitea Webhook）签名正确才接受，否则同样 404
                                                  └─ Admin  接口面（/api/admin、/api/auth、
                                                                    /api/setup、/openapi）            一律 404
内网 ──► http://<部署机>:31081（blog-dashboard 的 Caddy，注入 X-Admin-Gateway）──► blog-api  后台接口可用
```

- 404 与请求不存在的路由完全相同（状态码、响应体字段、响应头），并且在 CORS、认证、限流之前返回，外部无法探测后台接口是否存在。
- 每个端点的接口面由档案决定（`EndpointProfiles`），接口清单快照里有 SURFACE 列；需要登录或 Token 的接口若被放进 Public 接口面，启动检查直接失败。
- 网关密钥只维护一份：写在后端部署目录 `.env`，blog-dashboard 的部署脚本从这里读取注入 Caddy。改密钥后先 `docker compose up -d` 重启后端，再重新运行 blog-dashboard 流水线。

### 就绪检查与初始化

`GET /api/ready`：数据库（连接 + 迁移）与管理员账户。未就绪时 503。

| 视角 | 返回 |
| --- | --- |
| 公网 | `ready`、`scope=public`、每项检查的 `key` / `ok` / `code`（不含细节） |
| 内网网关 | 另含 `detail`（如数据库连接错误）与 `setupAvailable` |

- 启动时数据库不可用不会退出：迁移失败后每 10 秒自动重试，期间业务接口返回 503 `service.unavailable` / `service.not-ready`。
- 前台未就绪时显示「站点尚未初始化」页；管理后台进入初始化页，没有管理员时可创建第一个管理员（`POST /api/setup/admin`，只能成功一次，之后 409 `setup.completed`）。

### 文章：Git 内容仓库

文章写在 Gitea 上的内容仓库里（推荐 Obsidian），推送后几秒内自动上线，详见 [docs/content-lifecycle.md](docs/content-lifecycle.md)。

1. 在 Gitea「设置 → 应用」生成令牌：`repository` 读写 + `user` 写（只连接已有仓库时 `user` 读即可）。
2. 内网管理后台 → 内容仓库：填写 Gitea 地址、令牌、仓库名（默认 `blog-content`，私有）与 Webhook 回调地址（后端公网地址，如 `https://api.example.com`）。
   后端会创建仓库、写入模板（README、文章模板、预置 Obsidian 配置与插件、`Posts.base`）、配置 Webhook 并立即同步。
3. 克隆仓库，用 Obsidian 打开，信任并启用预置插件即可写作。

内容仓库的约定（详见内容仓库自带的 README）：

```
Posts.base      文章总览（草稿 / 已发布 / 定时 / 按分类）
posts/drafts/   草稿：这里的文件一律不发布
posts/2026/     已发布的文章，按发布年份存放（Blog「发布当前文章」自动移动）
posts/assets/   全部图片，链接只写文件名
```

- 未公开的内容不会从任何公开接口泄露：草稿 / 定时 / 下线文章的标题、正文、图片、评论，已发布文章里指向它们的链接（显示为纯文字），
  以及 Obsidian 的 `%%注释%%` 与 HTML 注释。由 `tests/Blog.Api.Tests/ContentLeakTests.cs` 扫描全部公开接口保证。
- 模板更新：提交 `blog-content-template/` 的更新并发布后端；已有内容仓库在后台「内容仓库 → 补充模板文件」更新。
  Blog 插件与 `template.json` 会被覆盖更新，其他文件只补缺失的，不覆盖使用者的修改；使用者拉取后需要**重启 Obsidian**。

- 令牌与 Webhook 密钥用 DataProtection 加密存库；密钥环在卷 `apikeys` 里，**丢失后需要重新填写令牌并重建 Webhook**。
- Gitea 必须能访问 Webhook 回调地址（`/api/hooks/content` 在 Public 接口面，签名错误时返回与不存在路由相同的 404）；即使 Webhook 不通，后端每 5 分钟也会轮询一次。
- 同步结果显示在 Gitea 的提交状态（`myblog/sync`）和后台同步记录里；校验失败时线上保持上一次成功同步的内容。
- 可选配置：`Content__TimeZone`（front matter 日期不带时区时使用，默认 `Asia/Shanghai`）、`Content__StatusTargetUrl`（提交状态的详情链接）。

`Caddyfile` 保留给「宿主机 Caddy 直接反代」的部署方式参考。
