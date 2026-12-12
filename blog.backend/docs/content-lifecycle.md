# 文章：Git 内容仓库

文章从 Gitea 或 GitHub 的内容仓库同步。GitHub 已有文章也可在内网后台编辑。
数据库里的文章是仓库某个提交的**只读投影**：数据库永远等于最后一次成功同步的提交。

## 1. 整体流程

```
Obsidian（Git 插件自动提交，手动推送）
   │ git push
   ▼
Gitea 仓库（默认 main 分支）
   │ Webhook（HMAC-SHA256 签名）              每 5 分钟兜底轮询
   ▼                                              │
POST /api/hooks/content ──► 同步队列（容量 1，连续推送合并）◄─┘
                               │
                               ▼
         读取分支最新提交 → 下载该提交的 tar.gz 归档 → 解析 posts/ 下全部文章
                               │
                  校验（任何错误 → 整次拒绝，线上保持原样）
                               │
         改写图片与内部链接 → 渲染 HTML → 与数据库匹配、推导状态 → 一个事务写入
                               │
             ┌─────────────────┼──────────────────┐
             ▼                 ▼                  ▼
   Gitea 提交状态 ✓/✗     SEO 缓存 / IndexNow     同步记录（后台可查看）
```

- 推送到可见上线通常 2～5 秒（Webhook + 同步本身不到 1 秒）。
- 同一提交重复同步结果完全一样；没有变化的提交直接跳过（手动同步、解锁、连接仓库时强制重新对齐）。
- 同步使用进程内信号量 + 事务级 advisory lock，多实例部署也只会有一个在执行。

### 网页编辑

「文章 → 编辑」从发布分支新建本地草稿；发布版始终只读。一篇文章可有多个草稿分支，每次保存生成一次草稿提交。可预览历史版本、比对提交或删除草稿。退出时未保存过的空分支会清理；还有编辑内容时先询问是否保存。

容器将草稿卷挂载到 `/data/drafts`（`Content:EditorDirectory`）。发布需单独给后端配置 `Content__EditorPublishToken`，仅授予已连接仓库的 Contents 读写权限。正式发布只将当前草稿分支的改动压缩为一个提交，快进已连接分支后同步博客；其他草稿分支继续保留。

## 2. 仓库约定

```
posts/          文章：.md 文件，可以有子目录；文件名随意，网址只看 front matter 的 slug
posts/assets/   图片（Obsidian 粘贴图片的默认位置）
templates/      新建文章模板（Blog 插件使用）
.obsidian/      预置的 Obsidian 配置与插件（Git、Blog）
README.md       写作说明
```

- 路径中任何一段以 `_` 开头、或名为 `assets` 的 `.md` 文件不是文章。
- 只同步配置的分支（默认 `main`）。

### Front matter

| 字段 | 必填 | 规则 |
| --- | --- | --- |
| `title` | ✓ | ≤ 200 字符 |
| `slug` | 建议 | 字母、数字、中文、`-`、`_`，≤ 120，全站唯一；不填按标题生成（警告） |
| `id` | | UUID；有 id 时按 id 匹配文章，改 slug、改文件名、移动目录都不会丢评论和阅读量；没有 id 时按文件路径、再按 slug 匹配（警告） |
| `date` | | `2026-09-16`、`2026-09-16 10:00`、`2026-09-16T10:00:00+08:00`；不带时区按 `Content:TimeZone`（默认 Asia/Shanghai） |
| `lastmod` | | 同上；不填时内容变化即更新 |
| `draft` | | `true` / `false` |
| `category`（或 `categories` 的第一个） | | ≤ 60 |
| `tags` | | ≤ 30 个，每个 ≤ 40 且不含逗号；开头的 `#` 自动去掉 |
| `summary`（或 `description`） | | ≤ 500；不填自动截取正文 |
| `subtitle` | | ≤ 200 |
| `cover`（或 `image`）/ `og_image` | | https 地址，或仓库内图片（相对文章或仓库根目录，也接受唯一的文件名） |
| `featured` / `noindex` | | `true` / `false` |
| `seo_title` / `seo_description` | | ≤ 200 / ≤ 500 |
| `canonical` | | http(s) 地址 |
| `redirect_from` | | 旧 slug 列表（也可写 `/post/旧slug`），≤ 20 个，不能与其他文章的 slug 冲突 |

未知字段只给警告；Obsidian 自己的 `aliases`、`cssclasses` 静默忽略。

**未解决的 Git 冲突**：代码块外先后出现以 `<<<<<<<` 与 `>>>>>>>` 开头的行（多台设备改同一处、合并后没清理）→ 错误，
报告第一个标记的行号。先于 front matter 解析检查，冲突在属性里时不会只报出难懂的 YAML 错误；
单独的 `=======`（Markdown 标题下划线）和代码块里的标记不算。Blog 插件的「检查」用同一规则。

### 正文中的引用

| 写法 | 同步后 |
| --- | --- |
| `![](assets/a.png)`、`![](../x/a.png)`、`![[a.png]]` | `![](/media/{sha256}.png)`（图片存入 `content.assets`） |
| `[文字](other.md#小节)` | `[文字](/post/{slug}#小节)` |
| `[[文章标题]]`、`[[文件名|显示文字]]`、`[[slug#小节]]` | `[文章标题](/post/{slug})` |

- 代码块、行内代码里的内容不改写。
- 引用的图片不存在、格式不支持（png jpg gif webp avif svg bmp ico）或超过 10 MB → 错误。
- 找不到的文章链接、指向草稿的链接、多篇同名的 `[[...]]` → 警告，保留原样。

## 3. 状态推导

| 仓库中的情况 | 状态 | 公开访问 |
| --- | --- | --- |
| `draft: true` | Draft | 404 |
| `date` 在未来 | Scheduled（到点由 `content.scheduled-publish` 每分钟改为 Published） | 404 |
| 其余 | Published | 200 |
| 文件被删除 | Removed（保留内容、评论、阅读量；文件恢复后文章也恢复） | 410 |
| 后台紧急下线（锁定） | 状态照常推导，但对公开不可见，同步不会让它重新上线 | 404 |

- `published_at`：Published 时为 `date`，没有则沿用已有值，再没有则为首次同步时间。
- 旧地址：slug 变化时自动记录旧 slug（origin = auto），`redirect_from` 声明的每次同步整体重建（origin = front-matter）；旧地址 301 到当前 slug。
- 被删除文章的 slug 被新文章使用时，旧文章的 slug 改为 `__removed-{id}`，新文章接管地址。

## 4. 数据结构

```
content.posts          文章投影：内容字段 + source_path / source_commit / source_hash / synced_at + removed_at + locked_at
content.slug_history   旧 slug → 文章（origin: auto | front-matter）
content.assets         图片（sha256 → 类型、内容）；不再被引用且 7 天未出现在同步中的由 content.asset-purge 清理
content.sync_runs      每次同步：触发方式、结果、提交、新增/更新/下线/未变化数量、错误与警告（jsonb）
content.repository     连接的仓库（单行）；Gitea 令牌与 Webhook 密钥经 DataProtection 加密
content_legacy.*       002 迁移前的旧文章 / 修订 / slug 历史，原样保留，可导出后删除
```

## 5. 内容仓库连接

### GitHub.com（支持私有仓库）

在后台「内容仓库」选择 GitHub.com，粘贴已初始化的仓库地址，例如 `https://github.com/owner/blog-content`；分支留空使用仓库的默认分支。
创建细粒度个人访问令牌，仅选中这个仓库，授予 **Contents: Read-only**。组织仓库的令牌如果需要审批，要等审批通过后才能同步。
令牌只用于读取 GitHub，后端加密保存。客户端下载私有归档时，只向 GitHub API 发送令牌，从 `codeload.github.com` 下载时使用 GitHub 返回的短期授权链接。

连接后立即同步，此后每 5 分钟检查一次分支，也可以点击「立即同步」。无需将手机或后台暴露到公网。
博客不会写入 GitHub：用自己的 Git 凭据推送 `posts/` 下的 Markdown；想保留草稿时放在 `posts/drafts/` 或设 `draft: true`。
**仓库是私有的，文章是否对博客访客可见仍取决于文章自身的发布状态。**

API 调用沿用 `POST /api/admin/content/repository`，`giteaUrl` 填 `https://github.com`，`owner` 必填，省略 `webhookBaseUrl`。

### Gitea

`POST /api/admin/content/repository`（后台初始化向导第二步 / 「内容仓库」页）：

1. 用令牌读取当前用户（`read:user`）。
2. 仓库不存在 → 创建（个人仓库需要令牌 `write:user`，组织仓库需要组织的创建权限）；令牌必须对仓库有管理权限（配置 Webhook）。
3. 一次提交写入缺失的模板文件（仓库已有文章时不写示例文章；已存在的文件不覆盖，Blog 插件与 `template.json` 除外，
   内容不同时覆盖更新）。

   模板来自同一 monorepo 的 **blog-content-template/**，插件源码在 **blog-obsidian/**。
   后端构建时嵌入模板文件（`TEMPLATE.md`、`CHANGELOG.md`、`scripts/` 等维护文件除外）。
   ```
   blog-obsidian ──sync-plugin.sh──► blog-content-template ──构建时嵌入──► 后端 ──连接 / 补充模板文件──► 内容仓库
   ```
   - 升级模板：修改 `blog-content-template/`、更新 `template.json` 的版本并随代码提交。后端发版后，现有内容仓库通过后台补充模板文件。
4. 生成新的 Webhook 密钥，在仓库上创建或更新 `push` Webhook（`{回调地址}/api/hooks/content`，只对配置的分支）。
5. 保存连接（令牌与密钥加密），立即强制同步一次。

所需令牌权限：`repository` 读写 + `user` 写（只连接已有仓库时 `user` 读即可）。

## 6. 接口

```
 公开（PublicRead）
 GET    /api/posts?category=&tag=&q=&page=&pageSize=&sort=
 GET    /api/posts/{slug}                          旧 slug → 301；已删除 → 410
 GET    /api/archive  /api/taxonomy/categories  /api/taxonomy/tags  /api/pages/{key}
 GET    /api/content/media/{sha256}.{ext}          仓库图片：immutable 缓存，沙箱 CSP（SVG 不执行脚本）

 Webhook（Public 接口面，签名错误时与不存在的路由相同的 404）
 POST   /api/hooks/content                         X-Gitea-Signature = hex(HMAC-SHA256(body, secret))，202

 后台
 GET    /api/admin/posts?status=&q=&page=&sort=    posts.read-drafts   只读列表（含来源文件、提交、锁定）
 GET    /api/admin/posts/{id}                      posts.read-drafts   详情（含正文，用于预览）
 POST   /api/admin/posts/{id}/lock                 posts.lock          紧急下线 { reason }
 POST   /api/admin/posts/{id}/unlock               posts.lock          解除锁定并立即强制同步
 GET    /api/admin/taxonomy/categories             posts.read-drafts
 GET    /api/admin/content/repository              content.repository  未连接时 404
 POST   /api/admin/content/repository              content.repository  连接 / 创建仓库
 PUT    /api/admin/content/repository/token        content.repository  更换令牌
 POST   /api/admin/content/repository/webhook      content.repository  重建 Webhook（可带新的回调地址）
 POST   /api/admin/content/repository/template     content.repository  补充缺失的模板文件
 DELETE /api/admin/content/repository              content.repository  断开：删除 Webhook 与保存的令牌，文章保留
 GET    /api/admin/content/sync/runs?limit=        posts.read-drafts
 POST   /api/admin/content/sync                    content.sync        立即强制同步，返回本次同步记录
 GET/PUT /api/admin/pages/{key}                    pages.write         单页（关于等）仍在后台编辑
```

## 7. 事件

| 事件 | 产生 | 订阅者 |
| --- | --- | --- |
| `PostPublished` | 变为公开可见（同步、定时发布、解锁） | Site/Seo（清缓存、IndexNow）、Audit |
| `PostUpdated` | 公开文章内容变化 | Site/Seo、Audit |
| `PostSlugChanged` | 公开文章改 slug | Site/Seo（新旧地址都推 IndexNow） |
| `PostUnpublished` | 改草稿 / 改定时 / 删除 / 锁定 | Site/Seo、Audit |
| `PostScheduled` | 设为定时 | Audit |
| `ContentSynced` | 每次同步（成功或失败） | Audit |

## 8. 通用能力（BuildingBlocks 与 Blog.Api 提供，所有模块复用）

| 能力 | 实现 | 复用方 |
| --- | --- | --- |
| 状态机 `StateMachine<S,A>` | BuildingBlocks/Domain | 评论 visible/pending/hidden/spam/deleted；友链 pending/approved/rejected |
| 乐观并发 `IVersioned` + ETag/If-Match | BuildingBlocks + Blog.Api | 单页、站点设置、友链分组 |
| 分页/排序/筛选 `PageRequest` `SortSpec` `Paged<T>` | BuildingBlocks/Paging | 全部列表接口 |
| 定时任务 `IScheduledJob` | BuildingBlocks/Jobs | 定时发布、内容轮询、图片清理、会话清理 |
| 领域事件（事务提交后分发） | BuildingBlocks/Events | 全部模块 |
| 凭据加密 `ISecretProtector` | BuildingBlocks/Security + Blog.Api（DataProtection） | 内容仓库令牌、Webhook 密钥 |
| `Result<T>` → ProblemDetails | BuildingBlocks + Blog.Api/Errors | 全部接口 |
