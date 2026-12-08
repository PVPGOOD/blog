# AGENTS.md — blog-common（@blog/common）

给 AI 编程助手的工作约定。workspace 用法见 `README.md`。

## 命令

```bash
npm run check    # 类型检查 + 单元测试；改动完成的标准是这一步通过
npm run build
```

## 必须遵守

- **只放两个前端都用的代码**。只有一边用的留在那一边；从前台 / 后台迁入代码时，删掉原处的副本并改为从本包导入。
- **公开接口就是 `src/index.ts`、`src/components/index.ts` 与 `styles/`**。删除或改名导出时，在同一提交里更新使用方。
- **安全相关**（`security.ts`、`markdown/`）：新增或修改规则必须在 `test/` 里加用例，攻击向量写成测试（例如 `java\tscript:`）。
  URL 与 HTML 的策略与后端 `Infrastructure/SafeUrl.cs`、`RenderComment` 保持一致。
- **不打包 peer 依赖**：`vue`、`marked`、`highlight.js` 保持 external（`vite.config.ts`），不要加进 dependencies。
- **样式**：`markdown.css` 是全局样式（选择器以 `.markdown` 开头），不要改回 scoped / `:deep()`；站点特有的覆盖写在使用方。
- 界面文字、注释用中文；commit message 用英文（`area: summary`）。不要推送、打 tag、发布，除非用户明确要求。
