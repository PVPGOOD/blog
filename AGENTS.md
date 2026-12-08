# AGENTS.md — Blog monorepo

根目录是统一 Git 仓库。修改某个项目时先读该目录的 `AGENTS.md`；内容模板见 `blog-content-template/TEMPLATE.md`。全站设计文档在 `blog.backend/docs/`。

- 界面文字、注释、说明用中文；提交说明用英文（`area: summary`）。
- 安装依赖在根目录执行 `npm ci`；只维护根目录 `package-lock.json`。公共前端代码放 `blog-common/`。
- 文章在独立 Gitea 内容仓库中；文章规范变动时同步后端 `Content/Sync`、Obsidian 插件和模板说明。
- 内容模板只维护 `blog-content-template/`；插件与模板保持原始字节，勿改它们的 `.gitattributes`。
- 后端接口有破坏性变动时升 minor，并核对两个前端的 `src/api/contract.ts`。
- 不自行推送、打 tag、修改线上部署或创建远端仓库。密钥通过环境变量或请求头传递。
