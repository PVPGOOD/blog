# blog-dashboard

博客管理后台：Vue 3 + Vite + TypeScript，以 Docker（Caddy）部署在内网，与后端同机。

- 后端与全站设计文档：[`blog.backend/docs/`](../blog.backend/docs/)
- 前台：[`blog/`](../blog/)
- 给 AI 编程助手的约定：[AGENTS.md](AGENTS.md)

## 功能

| 页面 | 内容 |
| --- | --- |
| 概览 | 文章、评论、友链、访问量等统计，待处理事项 |
| 文章 | 只读列表与预览（文章在 Git 内容仓库里编辑，可跳转 Gitea 编辑）、紧急下线 / 解除 |
| 内容仓库 | 连接 Gitea 或 GitHub 私有仓库、立即同步、同步记录、更换令牌；Gitea 支持创建仓库、配置 Webhook 和补充模板 |
| 分类 | 分类统计（只读，分类写在文章 front matter） |
| 评论 | 审核、删除 |
| 友链 | 申请审批、分组、健康检查（跳转 / 失联时显示自动隐藏原因）、头像优先显示本站缓存 |
| SEO | 站点设置、健康分诊断、IndexNow（密钥、检查密钥文件、推送全站 / 指定地址、最近推送记录） |
| 访问分析、审计、令牌、首页与资料、页面文案、关于 | 对应后端同名功能 |

## 开发

```bash
# 从 monorepo 根目录执行
npm ci
npm run dev:dashboard    # 默认 localhost:5174，代理到 127.0.0.1:5080
npm run build:dashboard  # 构建公共包，再进行类型检查与后台打包
```

开发期 Vite 代理给 `/api` 和 `/media` 注入 `X-Admin-Gateway`（`ADMIN_GATEWAY_KEY`，默认与后端 `compose.yaml` 的本地值一致），模拟内网 Caddy。
`/media` 也要带网关头：草稿、已撤回文章的图片对公网返回 404，后台预览经网关才能看到。

首次使用：后端还没有管理员时，打开后台会自动进入**初始化页**创建第一个管理员（`POST /api/setup/admin`）。
初始化页同样会提示「数据库未就绪」「网关密钥未生效」等状态（读取 `GET /api/ready`），路由守卫在就绪前不允许进入其它页面。
连接 Gitea 时可用 `VITE_GITEA_URL` 提供构建时的预填地址。GitHub.com 使用仅授权给指定内容仓库的细粒度令牌（`Contents: Read-only`），不需要 Webhook。详见[内容仓库连接](../blog.backend/docs/content-lifecycle.md#5-内容仓库连接)。

## 后端版本契约

`src/api/contract.ts` 的 `ACCEPTED_BACKEND` 写死本前端接受的后端版本范围（后端 tag 去掉 v，`min <= 版本 < below`）。
每次请求后端都读取响应头 `X-Api-Version` 核对（`api/http.ts` 调用 `api/contract.ts`）；后端发布了不兼容的 minor/major 版本时，先改这里再发布前端。
构建信息（commit、tag、构建时间）由 `vite.config.ts` 注入为 `__APP_BUILD__`。
侧栏底部显示后台与后端的版本（悬停看 commit 与构建时间）；不兼容时页面顶部显示警告。

## 部署（内网 Docker）

```
浏览器 ──► http://<部署机内网 IP>:31081 ──► blog-dashboard 容器（Caddy）
                                             ├─ 静态页面（try_files 回落 index.html）
                                             └─ /api/* ──► blog-api:8080（后端栈的 Docker 网络 blog_default）
```

- Caddy 反代 `/api/*` 与 `/media/*` 时写入 `X-Admin-Gateway: $ADMIN_GATEWAY_KEY`（覆盖客户端自带的同名头）。后端只接受带正确密钥的后台请求，公网直连后端时后台接口一律 404。
  部署脚本从后端部署目录的 `.env`（默认 `..log-backend\.env`，可用 `BACKEND_ENV_FILE` 覆盖）读取 `ADMIN_GATEWAY_KEY`，并在部署后确认 `/api/ready` 返回 `scope=admin`。
- 后台不暴露到公网（不使用 Cloudflare Pages）。同源访问 `/api/*`，会话 Cookie 正常；`.env.production` 的 `VITE_API_BASE` 留空。
- Caddy 转发时带 `X-Forwarded-For`，后端信任 Docker 网段，因此审计与限流看到的是真实内网客户端 IP。
- 文件：`Dockerfile`（Node 构建 → Caddy）、`Caddyfile`、`compose.deploy.yaml`、`ci/deploy-local.ps1`。
- 依赖后端栈先部署（它创建 `blog_default` 网络与 `blog-api` 容器）。

CI（`../.woodpecker/dashboard.yml`）：推送到 `main` 且后台或共享依赖变更时，Windows agent 在部署机上执行 `blog-dashboard/ci/deploy-local.ps1`：
`docker build` → 复制 compose 到配置的部署目录 → `docker compose up -d` → 检查页面与 `/api/health`。
镜像只在部署机本地（`blog-dashboard:<短 SHA>` 与 `:latest`），不推送 registry。

手动部署（在部署机上的 monorepo 根目录）：

```pwsh
$env:DEPLOY_DIR = 'C:\deploy\blog-dashboard'
./blog-dashboard/ci/deploy-local.ps1
```

可选环境变量：`DASHBOARD_PORT`（默认 31081）、`BACKEND_NETWORK`（默认 blog_default）、`API_UPSTREAM`（默认 blog-api:8080）。

仓库 secret：`dashboard_deploy_dir`（后台部署目录）。
