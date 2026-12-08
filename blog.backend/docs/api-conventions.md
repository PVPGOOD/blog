# 接口约定

所有接口都在 `Blog.Api/Endpoints/<模块>/` 下的路由表中声明。约束分三层：

```
  全站   EndpointProfiles.cs    档案预设 ← 改这里，所有同类接口一起变
  接口   XxxEndpoints.cs        选一个档案 + 必要的覆盖（权限、单独限流、审计动作名）
  字段   请求模型                在字段上标约束（[UserText] [HttpUrl] ...），由管线自动执行
```

## 1. 端点档案（Endpoint Profile）

每个 `/api` 端点必须**恰好选择一个**档案，否则启动失败。

| Profile | Surface | Auth | RateLimit | Body 上限 | HumanCheck | Moderation | Audit | 典型接口 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| PublicRead | public | anonymous | public.read | 0 | off | - | off | 文章列表、评论列表、SEO resolve、`/api/ready` |
| PublicWrite | public | anonymous | public.write | 64K | 预留（默认 off） | enforce | on | 发评论、投票、友链申请 |
| Tracking | public | anonymous | tracking | 4K | off | - | off | 访问上报 |
| AdminEntry | admin | anonymous | admin | 64K | off | - | off（按端点开启） | 登录、登出、当前用户、外部登录、初始化 |
| AdminRead | admin | authenticated + 权限 | admin | 0 | off | - | off | 报表、后台列表 |
| AdminWrite | admin | authenticated + 权限 | admin | 2M | off | log-only | on | 连接内容仓库、审核评论、设置 |
| Webhook | public | anonymous（处理器校验签名） | webhook | 1M | off | - | off | `POST /api/hooks/content`（签名错误时与不存在路由相同的 404） |
| Machine | admin | API Token + 作用域 | machine | 2M | off | - | on | 预留给自动化脚本（当前无端点） |

**Surface（接口面）**：`admin` 的端点只接受带正确 `X-Admin-Gateway` 头（内网 Caddy 注入）的请求，
否则返回与不存在的路由完全相同的 404。没有档案元数据的端点（如 OpenAPI）按 `admin` 处理。

```csharp
// Blog.Api/Pipeline/EndpointProfiles.cs（示意）
public static readonly EndpointProfile PublicWrite = new()
{
    Auth = AuthRequirement.Anonymous,
    RateLimit = "public.write",
    BodyLimit = 64 * KB,
    HumanCheck = HumanCheckMode.Off,
    Moderation = ModerationMode.Enforce,
    Audit = AuditMode.On,
};
```

## 2. 路由表写法

一行一个接口，接口的全部约束在同一行可见：

```csharp
// Blog.Api/Endpoints/Comments/CommentsEndpoints.cs（示意）
var pub = app.MapGroup("/api/comments").WithTags("Comments");
pub.MapGet   ("/",           List)  .Profile(PublicRead);
pub.MapPost  ("/",           Create).Profile(PublicWrite).Audit("comment.create");
pub.MapPost  ("/{id}/votes", Vote)  .Profile(PublicWrite).RateLimit("comments.vote").NoModeration("无文本字段");
pub.MapDelete("/{id}",       Delete).Profile(PublicWrite).Auth(CommentsPolicies.Owner);

var admin = app.MapGroup("/api/admin/comments").WithTags("Comments.Admin").Profile(AdminWrite);
admin.MapGet   ("/",        List)   .Profile(AdminRead).Permission(CommentsPermissions.Moderate);
admin.MapAction("hide",     Hide)   .Permission(CommentsPermissions.Moderate);
admin.MapAction("mark-spam",MarkSpam).Permission(CommentsPermissions.Moderate);
```

处理函数只做转换，不写业务：

```csharp
private static async Task<IResult> Create(CreateCommentBody body, ICommentsService svc, CancellationToken ct)
    => (await svc.CreateAsync(body.ToCommand(), ct)).ToHttp();
```

覆盖规则：

| 覆盖 | 说明 |
| --- | --- |
| `.Permission(p)` | 在档案的鉴权基础上要求具体权限 |
| `.Auth(policy)` | 替换档案的鉴权（例如资源所有者策略） |
| `.RateLimit(name)` | 替换限流策略，快照中标 `*` |
| `.NoModeration(reason)` | 关闭审查，必须写原因 |
| `.Audit(action)` | 指定审计动作名 |
| `.RequireIfMatch()` | 要求乐观并发头（见第 6 节） |
| `.HumanCheck(mode)` | 覆盖验证码策略 |

## 3. 字段约束

```csharp
public sealed record CreateCommentBody(
    [property: Scope]                                        string  Scope,
                                                             Guid?   ParentId,
    [property: UserText(Max = 10_000, Format = Markdown)]   string  Content,
    [property: UserText(Max = 40)]                           string? GuestName,
    [property: HttpUrl]                                      string? GuestWebsite);
```

| 约束 | 管线行为 |
| --- | --- |
| `[UserText]` | Normalize（Trim、Unicode NFC、去控制与零宽字符；保留全角标点）→ 长度/格式校验 → 内容审查（匹配时 NFKC 折叠全角字母防绕过） |
| `[NotUserText]` | 明确声明不是用户输入的文本（如枚举字符串），跳过审查 |
| `[HttpUrl]` | 仅允许 http/https |
| `[Slug]` `[Scope]` | 格式校验 |
| 自定义 Validator | 复杂规则（跨字段）按端点显式挂载 |

写接口（POST/PUT/PATCH）请求模型中的 `string` 字段必须标注 `[UserText]` 或 `[NotUserText]`，否则启动失败。

**嵌套对象**：请求体里的对象或对象列表，其类型也必须实现 `IRequestBody`（否则启动失败）。管线会递归执行规范化、校验与审查，错误键为 JSON 路径：

```csharp
public sealed record SocialLinkBody([property: UserText(Max = 40, Required = true)] string Name, ...) : IRequestBody;
public sealed record SiteProfileBody(..., [property: MaxLength(12)] IReadOnlyList<SocialLinkBody>? SocialLinks) : IRequestBody;
// 400 → { "errors": { "socialLinks[0].name": ["is required"] } }
```

## 4. 错误格式

全部响应 `application/problem+json`：

```json
{
  "type": "https://blog.pvpgood.com/problems/comments.post-not-published",
  "title": "Post is not published",
  "status": 404,
  "code": "comments.post-not-published",
  "traceId": "00-..."
}
```

| Result / 情况 | HTTP | code 示例 |
| --- | --- | --- |
| Validation | 400 | `validation.failed`（附 `errors` 字段级明细，不暴露内部结构） |
| 未登录 | 401 | `auth.unauthenticated` |
| 无权限 | 403 | `auth.forbidden` |
| NotFound | 404 | `content.post-not-found` |
| Conflict / 非法状态流转 | 409 | `content.invalid-transition` |
| Gone | 410 | `content.post-deleted` |
| PreconditionFailed（版本冲突） | 412 | `concurrency.version-mismatch` |
| Body 超限 | 413 | `request.too-large` |
| 审查拒绝 | 422 | `moderation.rejected` |
| 需要人机验证 | 428 | `human-check.required`（附 provider、siteKey） |
| 限流 | 429 | `rate-limit.exceeded`（附 Retry-After） |

错误码格式统一为 `<模块或能力>.<代码>`，业务错误码定义在各模块 Contracts 中。

## 5. 分页、排序、筛选

请求：`?page=1&pageSize=20&sort=-publishedAt,title&q=...&<筛选字段>=...`

- `pageSize` 上限由档案/端点声明（默认 50）。
- `sort` 字段必须在端点声明的白名单内，`-` 表示降序。

响应统一为：

```json
{ "items": [], "page": 1, "pageSize": 20, "total": 0 }
```

## 6. 资源与动作

- 资源用 REST：`GET/POST /resources`、`GET/PUT/DELETE /resources/{id}`。
- 状态流转用动作子资源：`POST /resources/{id}/{action}`（`MapAction` 自动带上权限、审计、409 映射）。
  - 例：`/api/admin/posts/{id}/publish`、`/api/admin/comments/{id}/hide`、`/api/admin/links/{id}/approve`。
- 后台用 `id` 定位资源（slug 可变），公开接口用 `slug`。
- 实现 `IVersioned` 的资源在响应中带 `ETag`；声明 `.RequireIfMatch()` 的写接口必须带 `If-Match`，不匹配返回 412。

## 7. 路由前缀

| 前缀 | 用途 |
| --- | --- |
| `/api/<资源>` | 公开接口 |
| `/api/admin/<资源>` | 后台接口（Cookie 会话） |
| `/api/machine/<资源>` | 机器调用（API Token + 作用域） |
| `/api/auth/*` | 登录、登出、外部登录、当前用户 |
| `/api/human/*` | 自托管验证码的 challenge 接口（按需） |
| `/api/seo/*` `/api/feeds/*` | SEO 与订阅源 |
| `/api/setup/*` | 初始化向导（仅内网网关，还没有管理员时可用） |
| `/api/health` | 健康检查（不限流、匿名），带版本号与短 commit |
| `/api/ready` | 就绪检查：数据库、管理员；公网只有摘要，内网网关带详细说明。未就绪 503 |
| `/` `/api/version` | 构建信息：`version`（tag 去掉 v）、`commit`、`buildTime`、`startedAt`、`uptimeSeconds`、`runtime` |

所有响应带 `X-Api-Version: <version>+<短 commit>`（CORS 已暴露）。

**前后端版本契约**：前台与后台在 `src/api/contract.ts` 写死接受的后端版本范围（当前 `>=0.2.0 <0.3.0`）（`min <= 版本 < below`，忽略预发布后缀），
每次请求后端都读取响应头 `X-Api-Version` 核对（后台另读一次 `/api/version` 展示 commit 与构建时间）。后端做了不兼容的接口改动时升 minor（0.x 阶段）或 major，前端同步修改范围后再发布。
非 tag 构建（版本为短 SHA）或本地 `dev` 视为无法判断，只记录不拦截。

## 8. 接口清单快照

`Blog.Api.Tests` 启动应用后枚举所有端点，生成 `api-surface.verified.txt` 并纳入版本控制：

```
METHOD PATH                              PROFILE      AUTH               RATE LIMIT      BODY MODERATION   AUDIT
GET    /api/comments                     PublicRead   anonymous          public.read     0    -            off
POST   /api/comments                     PublicWrite  anonymous          public.write    64K  enforce      comment.create
POST   /api/comments/{id}/votes          PublicWrite  anonymous          comments.vote*  64K  off(无文本)   on
POST   /api/admin/comments/{id}/hide     AdminWrite   comments.moderate  admin           2M   log-only     on
```

任何变化都会让测试失败，需在代码审查中确认后更新快照。

## 9. OpenAPI

- 由 `Blog.Api` 生成 OpenAPI 文档（`/openapi/v1.json`，只能经内网网关访问），档案信息（鉴权、限流、审查）写入扩展字段。
- 前端 API 类型从 OpenAPI 生成，避免手写类型与后端漂移。
