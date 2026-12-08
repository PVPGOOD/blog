# AGENTS.md — blog-backend（博客 API）

给 AI 编程助手的工作约定。架构与设计以 `docs/` 为准，改动前先读相关文档：
`docs/architecture.md`、`docs/api-conventions.md`、`docs/native-aot.md`（必读）、`docs/content-lifecycle.md`、`docs/security.md`。

## 命令

```bash
dotnet build ../Blog.slnx
dotnet test ../Blog.slnx                     # 完整测试；Blog.Api.Tests 用 Testcontainers，需要 Docker 在运行
bash ci/test.sh                              # 只跑单元 + 架构测试（不需要 Docker）
wsl -d Debian -- bash -l scripts/build-image.sh   # 在工作区根目录运行：NativeAOT 发布 + 本地镜像 blog-api:latest
docker compose up -d --force-recreate api    # 用新镜像重建本地 api 容器
```

改动完成的标准：`dotnet build` 零警告（警告视为错误）、`dotnet test` 全部通过；涉及 NativeAOT 的改动还要跑一次镜像构建。

## 必须遵守

- **模块边界**（架构测试强制）：模块只能引用 BuildingBlocks、自己的 Contracts 和其他模块的 Contracts；模块里唯一的 public 类型是
  `XxxModule` 注册入口；模块不依赖 ASP.NET Core；`Blog.Api` 只通过 `IModule` 使用模块。
- **NativeAOT**：数据访问是手写 SQL（`SqlDatabase` / `SqlParams`），不用 EF / 反射；接口请求与响应类型必须在
  `src/Blog.Api/Composition/ApiJsonContext.cs` 登记；枚举以 camelCase 字符串收发。
- **端点**：每个端点必须声明档案（`.Profile(PublicRead / AdminWrite / Webhook …)`）；请求体的字符串字段必须声明约束
  （`[UserText]`、`[NotUserText]`、`[HttpUrl]` 等），否则启动检查（`StartupChecks`）直接失败。
  Admin 接口面只接受带 `X-Admin-Gateway` 的请求，公网访问一律返回与不存在的路由相同的 404。
- **接口清单快照**：增删接口或改动鉴权、限流、审计后，`ApiSurfaceTests` 会失败并生成 `api-surface.received.txt`；
  确认变化符合预期后覆盖到 `tests/Blog.Api.Tests/api-surface.verified.txt`。
- **数据库迁移**：在模块 `Persistence/Sql/` 下新增下一个编号的脚本（`00N_描述.sql`），已提交的脚本不要修改。
- **接口兼容**：不兼容的接口改动升 minor 版本，并同步修改 blog、blog-dashboard 的 `src/api/contract.ts`。

## 内容仓库（Content 模块）

- 规则集中在 `Sync/PostDocumentParser.cs`（front matter 校验）、`Sync/FrontMatter.cs`（类型与日期）、
  `Sync/MarkdownRewriter.cs`（图片、链接、注释改写）、`Sync/ContentSyncEngine.cs`（匹配、状态推导、事件）。
  **改动这些规则时，同步修改 blog-obsidian 插件的检查逻辑**，两边必须一致。
- 内容仓库模板在根目录的 `blog-content-template/`，构建后端时直接嵌入。由后端覆盖更新的文件见 `ContentTemplate.ManagedFiles`。
- 未公开内容不能从公开接口泄露（标题、slug、正文、图片、评论、指向草稿的链接、注释）。改动公开查询、SEO、图片、评论时，
  `tests/Blog.Api.Tests/ContentLeakTests.cs` 必须继续通过，新增公开接口也要加进它的扫描列表。

## 风格

- 代码注释、错误提示、文档用中文；commit message 用英文（`area: summary`）。
- 保持与周围代码一致的命名与注释密度；XML 注释写"为什么"和约束，不复述代码。
- 不要推送、打 tag、改动线上部署，除非用户明确要求。密钥只放环境变量，不写进仓库文件。
