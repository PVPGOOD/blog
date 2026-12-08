# 开发与构建环境

## 1. 组成

```
 Windows
 ├── Docker Desktop ─────────────── 引擎与 WSL 共用（镜像互通）
 ├── Node 20+ ───────────────────── 前端 npm run dev
 ├── dotnet SDK 10 ──────────────── 本地编译 / 测试（可选）
 └── WSL (Debian)
      ├── ~/.dotnet（最新修补版 .NET 10 SDK）─ 由 ~/.profile 加入 PATH（仅登录 shell）
      ├── /etc/profile.d/proxy.sh ── 经默认网关访问 Windows 代理 :7897（仅登录 shell）
      └── ~/.cache/blog-monorepo ── 镜像构建工作目录（源码与模板副本、增量编译产物、发布目录）
```

## 2. 后端镜像构建

```
 npm run api:build
   └─ wsl -d Debian -- bash -l blog.backend/scripts/build-image.sh
        ├─ rsync blog.backend 和 blog-content-template → ~/.cache/blog-monorepo（避免 /mnt/c 慢 IO）
        ├─ dotnet publish src/Blog.Api -r linux-x64 --self-contained
        │     NuGet 查找顺序：WSL ~/.nuget/packages → Windows 缓存（fallback folder）→ nuget.org
        └─ docker build（基于本地已有的 runtime-deps:10.0，不拉镜像）→ blog-api:latest
```

- Windows NuGet 缓存路径通过 `cmd.exe` 自动获取，可用 `WIN_NUGET_PACKAGES` 覆盖。
- 容器内访问不到代理，所以不在容器里 restore。
- 必须在仓库根目录执行（脚本路径是相对的）；构建日志末尾出现 `built blog-api:latest` 才算成功。

## 3. 运行

```pwsh
npm run api:up            # 构建镜像并启动 api + postgres
npm run api:start         # 不重新构建直接启动
npm run api:logs
npm run api:create-admin -- --email you@example.com --password '至少8位' --username 你的名字
npm run dev:blog          # http://localhost:5173
npm run dev:dashboard     # http://localhost:5174（被占用时自动顺延，以终端输出为准）
```

两个前端的 Vite 开发服务器把 `/api` 代理到 `http://127.0.0.1:5080`。

| 服务 | 地址 | 说明 |
| --- | --- | --- |
| api | `127.0.0.1:5080` | 启动时自动执行各模块迁移 |
| postgres | `127.0.0.1:55432` | 库/用户/密码默认都是 `blog`；本机 5432 常被占用所以换端口 |
| 卷 `blog_pgdata` | | 数据库数据 |
| 卷 `blog_apikeys` | | DataProtection 密钥（外部登录状态、加密 Cookie），重建容器不丢 |

不用 Docker 调试后端：`docker compose up -d postgres` 后在 `blog.backend` 下 `dotnet run --project src/Blog.Api`（`appsettings.json` 默认连 55432）。

清空本地数据：`docker compose down -v`（会删除上面两个卷），再 `npm run api:start` 与 `api:create-admin`。

本地内容仓库（不碰线上 Gitea）：先在当前 PowerShell 会话中设置 `GITEA_DEV_PASSWORD`。

```pwsh
docker run -d --name gitea-dev -p 127.0.0.1:3300:3000 `
  -e GITEA__security__INSTALL_LOCK=true -e GITEA__database__DB_TYPE=sqlite3 `
  -e GITEA__server__ROOT_URL=http://127.0.0.1:3300/ -e GITEA__webhook__ALLOWED_HOST_LIST='*' gitea/gitea:1.27.3
docker network connect blog_default gitea-dev          # 让 Gitea 与后端互相访问
docker exec -u git gitea-dev gitea admin user create --username dev --password $env:GITEA_DEV_PASSWORD --email dev@local.test --admin --must-change-password=false
docker exec -u git gitea-dev gitea admin user generate-access-token --username dev --token-name blog --scopes write:repository,write:user --raw
```

然后在本地管理后台「内容仓库」填：Gitea 地址 `http://gitea-dev:3000`、上面的令牌、Webhook 回调地址 `http://blog-api-1:8080`。
克隆：`git clone http://127.0.0.1:3300/dev/blog-content.git`，按提示输入账号和凭据。

## 4. 测试

```pwsh
dotnet test Blog.slnx
```

| 项目 | 内容 |
| --- | --- |
| `Blog.UnitTests` | 状态机、索引策略、审查、Markdown/URL 安全等纯逻辑 |
| `Blog.ArchitectureTests` | 模块依赖规则、`internal` 可见性 |
| `Blog.Api.Tests` | 接口清单快照 `api-surface.verified.txt`、启动检查、端到端流程 |

`Blog.Api.Tests` 使用 Testcontainers 启动 PostgreSQL（镜像 `postgres:16-alpine`，本地已有），需要 Docker 在运行。
新增或修改路由后快照测试会失败，确认改动符合预期后更新 `api-surface.verified.txt`。

## 5. WSL 环境备注（2026-09-14 修复）

| 项 | 状态 |
| --- | --- |
| `~/.profile` 第 28 行写死 PATH 导致语法错误 | 已移除，备份 `~/.profile.bak-20260914` |
| dotnet 不在 PATH | `~/.profile` 按目录存在加入 `~/.dotnet` |
| 代理写死网关 IP | `/etc/profile.d/proxy.sh` 动态获取网关，备份 `proxy.sh.bak-20260914` |
| 启动提示 localhost 代理未镜像 | 在 Windows 用户目录的 `.wslconfig` 中设置 `autoProxy=false` |
| `wsl -- bash -c '...'` 中的 `$变量` 被外层 shell 展开 | 写成脚本文件后用 `wsl -- bash -l script.sh` 执行 |
