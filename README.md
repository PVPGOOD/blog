# Blog

博客代码的 monorepo。文章和附件保存在独立的 Gitea 或 GitHub 内容仓库（支持私有仓库）：Obsidian 写作 → Git push → 后端同步到 PostgreSQL → 前台读取。Gitea 可用 Webhook 即时同步；GitHub 支持轮询和手动同步。

| 目录 | 用途 |
| --- | --- |
| `blog.backend/` | ASP.NET Core API、内容同步、数据库迁移、[全站设计文档](blog.backend/docs/README.md) |
| `blog/` | Vue 博客前台与 Cloudflare Pages 边缘函数 |
| `blog-dashboard/` | Vue 管理后台，部署到内网 Caddy |
| `blog-common/` | 两个前端共用的本地 npm workspace |
| `blog-content-template/` | 后端构建时嵌入的内容仓库模板 |
| `blog-obsidian/` | 写作插件源码与测试 |

## 本地开发

在根目录执行；前端使用 Node 24 和 npm，后端镜像使用 WSL Debian 与 Docker Desktop：

```powershell
npm ci
npm run api:up          # 构建并启动后端；已有镜像时可用 npm run api:start
npm run dev:blog        # 默认 localhost:5173
npm run dev:dashboard   # 默认 localhost:5174
```

首次启动后可以在管理后台创建管理员。Vite 的 HTTP 代理默认指向 `127.0.0.1:5080`。修改公共包后可运行 `npm run build -w blog-common`，前台和后台共用同一份构建产物。

```powershell
npm run check
npm run build:blog
npm run build:dashboard
dotnet test Blog.slnx
```

### Rider

打开根目录的 `Blog.slnx`。后端按业务模块分组，`blog`、`blog-dashboard`、`blog-common` 已作为附加目录加入 **Solution** 视图。要浏览模板和插件等其余目录，可以切到 **File System** 视图。安装依赖后，运行配置里可选 `Blog Frontend` 和 `Blog Dashboard`。

如需断点调试 API，先释放 `5080`（如果正在跑本地 Docker 版 API，可在根目录执行 `docker compose -f blog.backend/compose.yaml stop api`），让 PostgreSQL 保持运行，再在 Rider 运行 `Blog API` 启动配置。用管理后台联调时，让 API 的 `AdminGateway__Key` 与后台开发代理的 `ADMIN_GATEWAY_KEY` 取同一个本地值。

## 发布

Woodpecker 从根目录 `.woodpecker/` 读取配置：前台和后台在 `main` 有相关路径变更时分别部署；后端用 `vX.Y.Z` tag 发布。后端发布版本沿用原来的版本序列。

正式切换时，在 Woodpecker 接入新代码仓库，并配置 Cloudflare Pages、镜像仓库和部署路径（见 [后端部署说明](blog.backend/README.md) 与 [后台部署说明](blog-dashboard/README.md)）。确认部署后关闭旧代码仓库的部署流水线，避免两套流水线写同一目标。`blog-content` 连接和 Webhook 继续使用原有配置。
