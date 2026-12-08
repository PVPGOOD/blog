# AGENTS.md — blog-dashboard（管理后台）

给 AI 编程助手的工作约定。部署与网关见 `README.md`，接口约定见后端仓库 `docs/api-conventions.md`。

## 命令

```bash
npm ci          # 在 monorepo 根目录执行，再运行 npm run dev:dashboard
npm run dev      # http://localhost:5174（被占用时自动顺延），/api 与 /media 代理到 127.0.0.1:5080 并注入网关头
npm run check    # 类型检查（含未使用变量）+ knip（死代码、未用依赖）+ jscpd（重复代码，阈值见 .jscpd.json）
npm run build    # 类型检查 + 构建；改动完成的标准是 check 与 build 都通过（部署时同样执行）
```

本地没有管理员时，打开后台会进入初始化页；也可以在后端用 `docker compose run --rm api create-admin ...` 创建。

## 必须遵守

- **网关**：后台接口只接受带 `X-Admin-Gateway` 的请求。开发代理（`vite.config.ts`）与部署的 `Caddyfile` 都要给 `/api/*`、`/media/*` 注入，
  新增需要后端的路径时两处一起改。后台不对公网开放，不要改成 Cloudflare Pages 部署。
- **接口**：`src/api/` 按后端模块分文件（`auth`、`content`、`comments`、`links`、`analytics`、`seo`、`site`、`overview`、`audit`），
  公共的请求、错误与 ETag 处理在 `http.ts`，新接口放进对应领域的文件，不要再建一个大而全的 client；带版本的资源保存时通过 `If-Match` 回传版本（`etagOf`），冲突返回 412 要提示刷新。
  错误信息统一经 `formatApiError` 转成中文。
- **后端版本契约**：`src/api/contract.ts` 的 `ACCEPTED_BACKEND` 是本后台接受的后端版本范围；后端发布不兼容版本时先改这里。
- **文章只读**：文章在 Git 内容仓库里编辑，后台只做预览、紧急下线与同步管理，不要加回文章编辑功能。
- **外站资源**：外站图片一律 `referrerpolicy="no-referrer"`；未审核友链的头像默认不加载（防止追踪像素），优先用本站缓存的头像。
- **安全**：CSP 在 `Caddyfile` 里，不写内联脚本；外部 URL 经过 `@blog/common` 的 `safeUrl` / `safeImageSrc`。
- **共用代码在 `@blog/common`**（本地 workspace `blog-common/`）：安全、Markdown 渲染与正文样式、格式化、主题 token、`Icon`、基础样式。
  Markdown 预览的容器要加 `markdown` 类，使用与线上相同的正文样式，不要在页面里另写一套。

## 风格

- **不留死代码与兼容垫片**：改名、换写法时更新所有调用方并删掉旧的（可用 Serena 的 rename / 引用查找），不要留别名或转手导出。
  暂时不用但要保留的导出加 `/** @public */` 并写明原因，knip 才会放行。
- 界面文字、注释用中文；commit message 用英文（`area: summary`）。
- **通用控件的外观只在 `src/styles/ui.css` 定义**：按钮（`.btn-primary`、`.btn-ghost`、`.op`，修饰类 `.sm`、`.danger`）、`.field` 里的输入框、`.head` / `.title` 页头、`.err`。
  页面的 `<style scoped>` 只写本页布局（位置、间距、宽度），不要重新定义这些类的颜色、字号、内边距；需要新外观时在 ui.css 加修饰类。
- 其余样式跟随现有页面（CSS 变量 `--accent`、`--border`、`card-block` 等），新组件同时适配浅色与深色主题、窄屏。
- 不要推送 main（推送即部署），除非用户明确要求。
