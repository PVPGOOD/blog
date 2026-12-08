# @blog/common

博客前台（[`blog/`](../blog/)）与管理后台（[`blog-dashboard/`](../blog-dashboard/)）共用的代码。
两边只从这个包导入，不再各自保留副本，避免安全规则、Markdown 渲染和样式在两个项目里分叉。

| 导入 | 内容 |
| --- | --- |
| `@blog/common` | URL / HTML 安全（`safeUrl`、`safeImageSrc`、`sanitizeHtml`、`safeLocalPath` …）、`renderMarkdown`、日期与头像格式化、主题 token |
| `@blog/common/components` | `Icon` |
| `@blog/common/styles/base.css` | 设计系统（CSS 变量、排版、通用元素） |
| `@blog/common/styles/markdown.css` | 文章正文样式：渲染结果放进 `class="markdown"` 的容器（前台文章页、后台预览共用） |
| `@blog/common/styles/hljs.css` | 代码高亮配色 |

`vue`、`marked`、`highlight.js` 是 peerDependencies，由使用方安装，包里不打包，页面里只有一份 Vue。

## 开发

两个前端通过 npm workspace 使用同一份包。修改了导出时，可以在同一提交里更新两个使用方。
从 monorepo 根目录运行：

```bash
npm ci
npm run check -w blog-common
npm run build -w blog-common     # dist/：ES 模块 + 类型声明
```
