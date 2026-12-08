# 旧架构分析与新旧对比

记录重写前 `blog.backend/BlogApi` 的结构与问题，作为新架构的动机依据。

## 1. 旧架构

```
 浏览器
   ├──► Cloudflare Pages ── blog（前台 SPA，内含一整套后台页面）
   │                     ── blog-dashboard（拆出的后台，与前台那套重复）
   │                     ── _redirects: /sitemap.xml /rss.xml ──301──► v1.pvpgood.com
   └──► Caddy ──► BlogApi（单项目，约 5500 行）
                    ├── SQLite（EnsureCreated + Program.cs 手写 SQL 补表补列）
                    └── R2（预签名上传）
```

```
BlogApi/
├── Program.cs (358 行)   DI、9 个限流策略、手写 SQL 建表、中间件、路由注册
├── Features/<功能>/XxxEndpoints.cs
│     路由 + 鉴权 + 校验 + 业务 + 数据访问全部在一个 lambda 中
│     目录叫 Features/*，命名空间却是 Modules.* / Domain / Contracts / Mapping / Auth / Data
├── Persistence/BlogDbContext.cs   一个 DbContext 装 12 张表
└── Security/                      校验过滤器、异常处理、安全头、Markdown
（无测试项目）
```

一次请求中横切逻辑的位置：

```
POST /api/admin/posts
  ├─ 中间件：日志 → 异常 → 安全头 → ForwardedHeaders → CORS → 限流 → 解析身份
  │          （日志在 ForwardedHeaders 之前，记录的是代理 IP）
  ├─ InputValidationFilter：按命名空间前缀猜测 DTO
  └─ lambda
       ├─ CurrentUser.RequireAdmin(http)   每个接口手写（53 个路由，43 处调用）
       ├─ 手写长度/格式校验
       ├─ 直接读写 EF
       ├─ 每次请求渲染 Markdown
       └─ 抛 UnauthorizedAccessException，异常处理器靠消息含 "admin" 区分 401/403
 审计：无   内容审查：无（评论直接 visible）   SEO：规则分散五处
```

## 2. 已知问题清单

| # | 位置 | 问题 |
| --- | --- | --- |
| 1 | 管理员鉴权 | 每个处理函数自行调用 `RequireAdmin`，无路由组级策略，漏写即越权 |
| 2 | `InputValidationFilter` | 依赖命名空间前缀识别 DTO，命名空间变化时校验静默失效 |
| 3 | `GlobalExceptionHandler` | 通过异常消息字符串区分 401/403 |
| 4 | Session | Cookie 值即数据库主键，明文存储；过期会话仅在访问时删除 |
| 5 | Markdown | 文章详情、RSS、单页每次请求重新渲染 |
| 6 | 媒体上传 | 签发时即写入 Media 行，上传失败留下孤儿记录；预签名未约束大小 |
| 7 | 中间件顺序 | 请求日志先于 ForwardedHeaders，记录代理 IP |
| 8 | 错误格式 | `{error}` 与 ProblemDetails 混用 |
| 9 | 限流 | 全局每 IP 60 次/分钟同样作用于后台，分析页一次加载 6 个接口 |
| 10 | Schema | 手写 SQL 增量变更，无回滚；数据库残留代码中已不存在的 `Subscriptions` 表 |
| 11 | 文章 | 编辑直接修改线上内容；无并发控制；改 slug 旧链接失效 |
| 12 | 前端 | 前台包含完整后台页面，与 blog-dashboard 重复 |
| 13 | SEO | 见 [seo.md](seo.md) 第 1 节 |

## 3. 新旧对比

| 领域 | 旧 | 新 |
| --- | --- | --- |
| 鉴权 | 接口内手写 `RequireAdmin`；仅 admin/user | 默认拒绝 + 档案声明；按权限判断，与登录方式无关 |
| 401/403 | 异常消息字符串 | ASP.NET Core 标准授权流程 |
| 会话 | 明文主键 | 存哈希；统一签发 |
| 外部登录 | 不支持 | `ExternalLogin` + 配置驱动 |
| 限流 | Program.cs 定义 + 字符串引用，可漏写 | 档案自带；未声明启动失败 |
| 校验 | 命名空间猜测 + 手写判断 | 字段约束显式标注，管线统一执行 |
| 内容审查 | 无 | 入口唯一调用点，覆盖所有 `[UserText]` |
| 验证码 | 无 | HumanCheck 阶段 + 428 协议 |
| 审计 | 无 | 档案开关 + 领域事件 + Audit 模块 |
| 约束可见性 | 逐个 lambda 阅读 | 路由表一行一个接口 + 接口清单快照 |
| 错误格式 | 混用 | 统一 ProblemDetails，`<模块>.<代码>` |
| 代码组织 | 目录与命名空间两套体系 | 一个模块 = 实现项目 + Contracts 项目 |
| 模块边界 | 约定 | `internal` + 架构测试 |
| 数据库 | SQLite + 手写 SQL | PostgreSQL，按模块 schema + 版本化 SQL 脚本（NativeAOT，见 native-aot.md） |
| 文章 | 3 个状态，直接改线上 | 状态机 + 修订 + ETag + slug 历史 |
| 通用能力 | 各处重复实现 | BuildingBlocks 一份 |
| SEO | 五处规则、互相矛盾 | IndexPolicy 唯一来源 + 边缘注入 |
| 测试 | 无 | 架构测试 + 接口快照 + 集成测试 |

## 4. 同一需求的改动成本

| 需求 | 旧 | 新 |
| --- | --- | --- |
| 评论、友链申请加内容审查 | 每个接口手动调用，新接口易遗漏 | 实现 `IContentModerator`，自动生效 |
| 新增 admin 接口 | 复制 lambda，自行记住鉴权/限流/校验 | 路由表一行 + 档案；漏写启动失败 |
| 接入 OIDC | 改用户表、会话签发、登录逻辑 | 加配置 |
| 匿名写接口加验证码 | 挨个接口 + 每个表单 | 档案开关 + 前端 client 一处 |
| 调整标签页收录 | 改前端 + 后端 + 文档，易漏 | 改 `IndexPolicy` 一行 |
| 定时发布 | 改表、接口、自写轮询 | 状态机 + `MapAction` + `IScheduledJob` |
| 加字段 | Program.cs 探测列 + ALTER | 模块内新增编号 SQL 脚本，启动时执行一次 |

## 5. 代价

| 项 | 说明 |
| --- | --- |
| 项目数量 | 约 20 个项目（Api、BuildingBlocks、8×2 模块项目、测试） |
| 运维 | 多一个 PostgreSQL 容器，需要备份 |
| 边缘函数 | 多一个部署单元，需降级策略 |
| 严格约束 | 启动检查与快照测试会拦住不合规改动 |
| 一次性重写 | 旧 API 全部 breaking，前台、后台、发布脚本同步修改；旧数据不迁移 |
