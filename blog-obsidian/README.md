# Blog for Obsidian

博客内容仓库的 Obsidian 插件：在 Obsidian 里新建、检查、发布和整理博客文章。
文章存放在 Git 仓库里，推送后由 博客后端同步上线；插件负责让本地的写法与服务器的同步规则保持一致。

插件是一个不需要构建的 CommonJS 文件（`main.js`），直接复制进仓库即可使用。给 AI 编程助手的约定见 [AGENTS.md](AGENTS.md)。

## 功能

| 命令 | 说明 |
|---|---|
| 新建文章 | 填写标题、slug、分类、标签，在 `posts/drafts/` 生成文章，自动写入 `id`、`date`、`created` |
| 检查当前文章 | 按服务器同步规则检查 front matter、图片、全仓库 slug / id 重复 |
| 发布当前文章 | 检查通过后设为发布，移到 `posts/<发布年份>/`，调用 Git 插件提交推送 |
| 更新当前文章 | 把 `lastmod` 改为当前时间并提交推送 |
| 转为草稿（下线） | 设为草稿，移回 `posts/drafts/`，提交推送 |
| 修改 slug | 旧 slug 自动加入 `redirect_from`，旧地址 301 到新地址 |
| 在博客中打开 | 打开线上文章页 |
| 整理全部文章 | 按状态把文章移到 `posts/drafts/` 或年份文件夹，并应用推荐的附件与链接设置 |

状态栏显示当前文章是草稿、定时还是公开，点击弹出以上操作。有未解决的 Git 冲突标记时显示「有未解决的 Git 冲突」，以上命令都不会修改文件。
「发布」「更新」「转为草稿」的自动推送依赖 [Obsidian Git](https://github.com/Vinzent03/obsidian-git) 插件；
桌面端在启动时和推送前检查 git 是否安装、是否设置了提交者身份（`user.name` / `user.email`），缺失时提示设置方法。

## 仓库约定

```
posts/drafts/     草稿：这里的文件一律不发布
posts/2026/       已发布的文章，按发布年份存放
posts/assets/     全部图片（链接只写文件名）
templates/新文章.md 新建文章模板（可选）
```

完整的内容仓库标准（Obsidian 配置、文章总览 `Posts.base`、说明文档）见 blog-content-template。

## 安装

- **推荐**：使用 博客后端连接内容仓库，插件会随仓库模板自动写入，并由后台「补充模板文件」更新。
- **手动**：把 `main.js`、`manifest.json` 复制到 `<仓库>/.obsidian/plugins/myblog/`，
  在 Obsidian **设置 → 第三方插件** 里启用 Blog。

更新插件文件后需要**重启 Obsidian**（关闭再打开插件不会重新读取 `manifest.json`）。
插件显示名为 Blog；现有插件 ID `myblog` 保留，用于继续读取已有设置及快捷键。

## 开发

```bash
npm test          # 用模拟的 obsidian 模块运行全部用例（只需要 Node.js，不需要安装依赖）
```

- 校验规则必须与 博客后端 `Blog.Modules.Content/Sync/PostDocumentParser.cs`、`FrontMatter.cs`、`ContentSyncEngine.cs` 保持一致。
- 本地调试：把 `main.js`、`manifest.json` 复制到测试仓库的 `.obsidian/plugins/myblog/`，
  在开发者工具（`Ctrl+Shift+I`）里执行 `app.plugins.disablePlugin('myblog'); app.plugins.enablePlugin('myblog')` 重新加载代码。

## 发布新版本

1. 修改 `manifest.json` 的 `version`，在 `versions.json` 里加上对应的最低 Obsidian 版本，更新 `CHANGELOG.md`。
2. `npm test` 通过后提交。
3. 在 monorepo 根目录运行 `bash blog-content-template/scripts/sync-plugin.sh <commit>`，同步插件文件并提交模板版本更新。
