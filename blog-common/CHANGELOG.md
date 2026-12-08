# 更新记录

## 1.0.0

首个版本：把前台（blog）与后台（blog-dashboard）各自复制的共用代码合并到这里。

- 安全：`escapeHtml`、`safeUrl`、`safeImageSrc`、`isHttpUrl`、`sanitizeHtml`、`safeDecode`、`safeLocalPath`。
- Markdown：`renderMarkdown`（含扩展语法：提示块、脚注、容器、定义列表、缩写、高亮 / 上下标，`userContent` 访客模式）。
  以前台版本为准；后台原来的副本缺少扩展语法，预览与线上不一致。
- 格式化：`shortDate`、`isoDate`、`relativeTime`、`avatarHue`、`avatarLetter`（去掉兼容别名 `stableHue`）。
- 主题：`themes`、`themeOrder`、`getTheme` 与类型。
- 组件：`Icon`（以后台版本为准，多 `git`、`copy` 两个图标）。
- 样式：`base.css`（设计系统）、`hljs.css`、`markdown.css`（由前台 scoped 样式改为以 `.markdown` 为根的全局样式）。
