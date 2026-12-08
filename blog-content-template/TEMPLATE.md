# blog-content-template 维护说明

这个目录定义了博客的**内容仓库标准**。用 Obsidian 编辑后推送，博客后端会同步文章。
`README.md` 是写给内容仓库使用者的；本文件写给模板维护者，不会被复制进内容仓库。

## 包含什么

| 路径 | 用途 | 内容仓库里如何更新 |
|---|---|---|
| `README.md` | 内容仓库使用说明 | 只在缺失时写入 |
| `.obsidian/app.json`、`community-plugins.json` | Obsidian 推荐设置、启用的插件 | 只在缺失时写入 |
| `.obsidian/plugins/myblog/` | Blog 插件（来自 blog-obsidian） | **有新版本时覆盖更新** |
| `.obsidian/plugins/obsidian-git/` | [Obsidian Git](https://github.com/Vinzent03/obsidian-git)（MIT，保留原 LICENSE） | 只在缺失时写入 |
| `Posts.base` | Obsidian Bases 文章总览 | 只在缺失时写入 |
| `templates/新文章.md` | 新建文章模板 | 只在缺失时写入 |
| `posts/drafts/hello-world.md` | 示例草稿 | 仓库里还没有文章时写入 |
| `template.json` | 模板版本、打包的插件版本 | **有变化时覆盖更新** |
| `TEMPLATE.md`、`CHANGELOG.md`、`scripts/`、`.gitattributes` | 维护用 | 不进入内容仓库 |

"只在缺失时写入"是有意的：使用者可能改过 README 或 Obsidian 设置，模板更新不能覆盖这些改动。

## 怎么生成内容仓库

- **推荐**：在管理后台「内容仓库」连接 Gitea，后端自动创建仓库并写入模板，示例文章换成随机 id。
- **手动**：将上表中的内容文件复制到空白 Git 仓库并推送，再在管理后台连接这个仓库。

## 发布新版本

1. 修改模板文件。插件改动提交后，从 monorepo 根目录运行：
   ```bash
   bash blog-content-template/scripts/sync-plugin.sh [插件所在提交，默认 HEAD]
   ```
2. 修改 `template.json` 的 `version`（主版本 = 不兼容的目录 / 约定变化，次版本 = 新增内容，修订号 = 修正），更新 `CHANGELOG.md`。
3. 提交模板更新。后端构建时直接嵌入模板文件（维护用的文件除外）。
4. 后端发布后，已有的内容仓库在管理后台「内容仓库 → 补充模板文件」即可更新；使用者拉取后需要重启 Obsidian 才能加载新插件。

## 注意

- 文件必须原样提交（`.gitattributes` 已关闭换行转换）：后端按 Git blob SHA 判断插件是否需要更新。
- 示例文章的 `id` 是固定的合法 UUID，后端写入时会换成随机值；直接从 Gitea 模板生成的仓库保留这个固定值也能正常同步。
- 仓库里不要放任何个人信息（域名、账号、密钥）；博客地址等配置由后端在连接仓库时写入 `.obsidian/plugins/myblog/data.json`。
