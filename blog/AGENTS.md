# AGENTS.md — blog-frontend（博客前台）

给 AI 编程助手的工作约定。整体结构见 `README.md`，接口与 SEO 设计见后端仓库 `docs/`（api-conventions.md、seo.md）。

## 命令

```bash
npm ci          # 在 monorepo 根目录执行，再运行 npm run dev:blog
npm run dev      # http://localhost:5173，/api、/media 代理到 http://127.0.0.1:5080（VITE_API_TARGET 可改）
npm run check    # 类型检查（含未使用变量）+ knip（死代码、未用依赖）+ jscpd（重复代码，阈值见 .jscpd.json）
npm run build    # 类型检查 + 构建；改动完成的标准是 check 与 build 都通过（CI 同样执行）
```

边缘函数本地预览：`npm run build && npx wrangler pages dev dist --binding API_ORIGIN=http://127.0.0.1:5080`。

## 必须遵守

- **只用公开接口**：前台不访问 `/api/admin`，也不依赖网关头。接口类型在 `src/api/client.ts`，新增字段要兼容旧后端（可选字段）。
- **后端版本契约**：`src/api/contract.ts` 的 `ACCEPTED_BACKEND` 是本前端接受的后端版本范围；后端发布不兼容的公开接口时先改这里。
- **安全**：
  - 不写内联脚本和内联事件处理（CSP `script-src 'self'`，见 `public/_headers`），首屏脚本放 `public/`。
  - 外部来源的 URL 一律经过 `@blog/common` 的 `safeUrl` / `safeImageSrc`；Markdown 渲染用 `@blog/common` 的 `renderMarkdown`，
    访客内容（评论、留言）用 `userContent` 规则（外链 `nofollow ugc`、图片转链接）。
- **共用代码在 `@blog/common`**（本地 workspace `blog-common/`）：安全、Markdown 渲染与正文样式、格式化、主题 token、`Icon`、基础样式。
  只有前台用的代码留在此目录。
- **站点文案来自后端**：站点名称、标语、页面标题与说明等从后端读取，`src/site/defaults.ts` 只是离线兜底，不要把文案写死在组件里。
- **边缘函数**（`functions/[[path]].ts`）：只保留 `CANONICAL_HOST` 配置的正式入口；站点文件与图片代理的路径要和 `vite.config.ts` 的开发代理保持一致。

## 风格

- **不留死代码与兼容垫片**：改名、换写法时更新所有调用方并删掉旧的（可用 Serena 的 rename / 引用查找），不要留别名或转手导出。
  暂时不用但要保留的导出加 `/** @public */` 并写明原因，knip 才会放行。
- 界面文字、注释用中文；commit message 用英文（`area: summary`）。
- 不要推送 main（推送即自动部署到 Cloudflare Pages），除非用户明确要求。
