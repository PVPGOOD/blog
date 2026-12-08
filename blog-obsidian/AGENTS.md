# AGENTS.md — blog-obsidian（Blog Obsidian 插件）

给 AI 编程助手的工作约定。功能与发版流程见 `README.md`。

## 命令

```bash
npm test     # test/run.js：用模拟的 obsidian 模块加载 main.js，跑全部用例（只需要 Node.js，无依赖）
node --check main.js
```

改动完成的标准：`node --check` 与 `npm test` 通过；新功能、修复都要在 `test/run.js` 里加用例。

## 必须遵守

- **无构建**：`main.js` 就是发布文件，纯 CommonJS（`require('obsidian')`），不引入打包工具和依赖。
- **与后端规则一致**：检查逻辑（front matter 字段、布尔值写法、日期格式、slug、图片解析、`posts/drafts/` 强制草稿、空白文件跳过）
  必须与 博客后端 `Blog.Modules.Content/Sync/PostDocumentParser.cs`、`FrontMatter.cs`、`ContentSyncEngine.cs` 保持一致；
  改规则时两边一起改。
- **不丢用户内容**：
  - 移动文章前先改写链接（`relinkForMove`），读取文件的最新内容，不要依赖可能还没更新的元数据缓存位置；代码块里的内容不改。
  - 只移动 `posts/` 根目录、`posts/drafts/` 与年份文件夹里的文章，用户自建的文件夹不动。
  - 重新发布时保留原来的发布时间；只有 `date` 仍等于「新建文章」写入的 `created` 时才改为发布时间。
- **Obsidian 内部 API**（`app.commands`、`app.vault.setConfig`、`app.setting`）要做存在性判断，缺失时降级提示。
- **发布文件原样提交**：`.gitattributes` 关闭了换行转换，博客后端按 Git blob SHA 判断内容仓库里的插件是否需要更新。
- **发版**：改 `manifest.json` 的 `version`、`versions.json`、`CHANGELOG.md` 并提交；
  然后从根目录运行 `bash blog-content-template/scripts/sync-plugin.sh <commit>`。更新插件文件后用户需要重启 Obsidian。

## 风格

- 界面文字、注释用中文；commit message 用英文。
- 不要推送、打 tag，除非用户明确要求。
