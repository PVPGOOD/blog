# 安全：认证、授权、验证码、内容审查

原则：**「怎么进来」「是不是人」「内容是否合规」「能做什么」是四个独立的扩展点**，互不耦合。

## 1. 认证

```
   登录方式（可扩展）                    身份                  权限（与登录方式无关）
 ┌─────────────────────────┐
 │ 密码                     │──┐
 │ OIDC（Authentik、Google…）│──┼──► 本站 Session ──► User ──► Roles ──► Permissions
 │ OAuth（GitHub…）          │──┘                                        │
 └─────────────────────────┘                                            │
 ┌─────────────────────────┐                                            │
 │ API Token                │─────────────────► Token Scopes ───────────┤
 └─────────────────────────┘                                            ▼
                                                  接口声明：.Permission("posts.lock")
```

| 认证方案 | 位置 | 说明 |
| --- | --- | --- |
| `blog.session` | `Blog.Api/Security/Authentication/SessionAuthenticationHandler.cs` | Cookie（HttpOnly、SameSite=Lax、HTTPS 下 Secure）；数据库只存 token 的哈希 |
| `blog.apitoken` | `ApiTokenAuthenticationHandler.cs` | `Authorization: Bearer`；数据库存哈希，带作用域、过期、撤销 |
| `blog.external` | `External/` | 外部登录的临时 Cookie（5 分钟），只用于完成登录流程 |

所有登录方式成功后都调用 Identity 的同一个「签发会话」方法，接口侧只认本站 Session / Token。

## 2. 授权

- **FallbackPolicy = 要求登录**：未声明鉴权的接口默认拒绝；公开接口必须显式 `AllowAnonymous`（由档案提供）。
- 权限命名 `<模块>.<动作>`，常量定义在各模块 Contracts 中：

| 模块 | 权限 |
| --- | --- |
| Content | `posts.read-drafts` `posts.lock` `content.sync` `content.repository` `pages.write` |
| Comments | `comments.moderate` |
| Links | `links.manage` |
| Media | `media.upload` `media.delete` |
| Analytics | `analytics.read` |
| Site | `site.settings` `seo.manage` |
| Audit | `audit.read` |
| Identity | `tokens.manage` `users.manage` |

- 角色 = 权限集合，存 Identity 数据库。初始只有 `admin`（全部权限）。文章的写权限在 Gitea 仓库上控制（谁能推送 main 分支）。
- API Token 作用域映射到同一套权限（例如只读 Token 只给 `posts.read-drafts`）。
- 第三方凭据（内容仓库的 Gitea 令牌、Webhook 密钥）通过 `ISecretProtector`（DataProtection）加密后存库，接口响应永不返回。
- 内容仓库 Webhook 在 Public 接口面，只信任 `X-Gitea-Signature`（hex HMAC-SHA256，定长比较）；签名错误与不存在的路由返回相同的 404。Webhook 只触发同步，内容由后端用自己的令牌从 Gitea 读取，伪造请求无法写入任何内容。
- 仓库图片由 `/api/content/media/*` 返回，带 `Content-Security-Policy: default-src 'none'; sandbox` 与 `nosniff`，SVG 直接打开也不会执行脚本。
- 资源级授权（例如「评论作者本人可删」）用专门的授权策略（`CommentsPolicies.Owner`），不写在处理函数里。

## 3. 外部登录（OAuth，含 OIDC 服务商）

> NativeAOT 下不使用 OpenIdConnect 处理器。OIDC 服务商按 OAuth 配置：从其
> `/.well-known/openid-configuration` 抄写 `authorization_endpoint`、`token_endpoint`、`userinfo_endpoint`，
> Scopes 填 `openid profile email`；用户信息端点返回的标准 claims 由默认映射器读取。

本次重构只建好扩展点，默认仅启用密码登录。

```
 GET /api/auth/providers ─► [{id:"password"}, {id:"github"}, {id:"oidc"}]
 GET /api/auth/external/{provider}/start?returnUrl=/admin
   │  Challenge（state / nonce / PKCE 由 ASP.NET 内置处理器负责）
   ▼
 IdP 授权 ─► 回调 /api/auth/external/{provider}/callback（内置处理器接收）
   ▼
 blog.external 临时 Cookie：provider + subject + email + email_verified
   ▼
 GET /api/auth/external/{provider}/complete
   ├─ ClaimsMapper：外部 claims → 统一格式
   ├─ Identity.SignInExternalAsync
   │    ├─ 命中 ExternalLogin(provider, subject) → 对应用户
   │    └─ 未命中 → RegistrationPolicy：
   │         · 默认拒绝（不开放注册）
   │         · 已登录 → 绑定到当前账号
   │         · email_verified 且在白名单 → 创建或绑定
   │    └─ 可选：IdP groups → 本站角色（配置 RoleMap）
   ├─ 签发本站 Session
   └─ 302 → returnUrl（只允许白名单域名）
```

| 场景 | 改动 |
| --- | --- |
| 标准 OIDC | 只加配置（按 OAuth 填三个端点） |
| 非标准 OAuth（GitHub） | 配置 + `Security/External/ClaimsMappers/` 下一个映射类 |

配置示例：

```
# 标准 OIDC 服务商（例：Authentik），三个端点来自 /.well-known/openid-configuration
Auth__Providers__oidc__DisplayName=Authentik
Auth__Providers__oidc__AuthorizationEndpoint=https://auth.example.com/application/o/authorize/
Auth__Providers__oidc__TokenEndpoint=https://auth.example.com/application/o/token/
Auth__Providers__oidc__UserInformationEndpoint=https://auth.example.com/application/o/userinfo/
Auth__Providers__oidc__Scopes__0=openid
Auth__Providers__oidc__Scopes__1=profile
Auth__Providers__oidc__Scopes__2=email
Auth__Providers__oidc__ClientId=...
Auth__Providers__oidc__ClientSecret=...
Auth__Providers__oidc__RoleClaim=groups
Auth__Providers__oidc__RoleMap__blog-admins=admin

# GitHub（非标准用户信息，用 github 映射器）
Auth__Providers__github__AuthorizationEndpoint=https://github.com/login/oauth/authorize
Auth__Providers__github__TokenEndpoint=https://github.com/login/oauth/access_token
Auth__Providers__github__UserInformationEndpoint=https://api.github.com/user
Auth__Providers__github__ClaimsMapper=github
Auth__Providers__github__Scopes__0=read:user
Auth__Providers__github__Scopes__1=user:email
```

Identity 数据模型从一开始就包含：`User`、`PasswordCredential`、`ExternalLogin(provider, subject 唯一)`、`Session`、`ApiToken`、`Role`、`RolePermission`、`UserRole`。

## 4. 验证码（HumanCheck）

令牌通过请求头 `X-Human-Token` 传递，不进入请求体，业务模块与请求模型不感知。

```
 Profile.HumanCheck：Off | Always | Adaptive（有风险时才要求）

 ... → Validation → ④ HumanCheckStage → ⑤ Moderation → ...
                         │
          Adaptive 由 IRiskSignal 判断：
            同 IP 接近限流阈值 · 近期登录失败多次 · 同会话近期被判 Review · 匿名高频写入
                         │
          需要但缺少令牌 ─► 428 ProblemDetails
                            { code:"human-check.required", provider:"turnstile", siteKey:"..." }
                         │
 前端 api/client.ts 统一拦截 428 ─► 渲染验证组件 ─► 带 X-Human-Token 自动重试
                         │
                  IHumanVerifier ◄─ HumanCheckRegistration.cs（换服务商只改这里）
          ┌──────────┬───┴──────┬────────────┬──────────────────────────────┐
       Turnstile  hCaptcha  reCAPTCHA   自托管（图形/PoW，额外提供 GET /api/human/challenge）
```

- 本次重构实现阶段、428 协议与前端拦截，默认 `Off`，不接具体服务商。
- 登录接口单独覆盖为 `.HumanCheck(Adaptive)`，连续失败后要求验证码。

## 5. 内容审查（Moderation）

```
 请求体中所有 [UserText] 字段 + 上下文（接口、匿名/登录、IP 哈希）
        ▼
 ModerationStage（全站唯一调用点）
        ▼
 IContentModerator ◄─ ModerationRegistration.cs（换服务商只改这里）
   ├─ LocalWordFilter      本地敏感词库
   ├─ 外部服务适配器        腾讯云 TMS / 阿里云内容安全 / OpenAI Moderation
   └─ CompositeModerator   本地先筛，疑似再调外部，控制成本
        ▼
 ┌─────────┬─────────────────────────────────────────────────┐
 │ Pass    │ 放行                                             │
 │ Reject  │ 422 moderation.rejected，处理函数不执行             │
 │ Review  │ 放行，IRequestContext.Moderation = Review          │
 └─────────┴─────────────────────────────────────────────────┘
        ▼
 模块只读取这一个结论：Comments → pending；Links → 保持 pending
```

| 档案 | 审查模式 |
| --- | --- |
| PublicWrite | enforce（Reject 拦截、Review 标记） |
| AdminWrite | log-only（只记录，不拦截） |
| 其他 | 不审查 |

服务商选择待定，见 [decisions.md](decisions.md)。

## 6. 限流

- 全局兜底：按真实访客 IP 分区（ForwardedHeaders 只信任配置的代理网段）。
- 档案提供默认策略，端点可覆盖；策略集中定义在 `Blog.Api/RateLimiting/`。
- 已登录用户按用户 ID 分区，匿名按 IP 分区，API Token 按 Token ID 分区。
- 429 响应带 `Retry-After`。

## 7. 其他

| 项 | 做法 |
| --- | --- |
| 安全响应头 | CSP、X-Frame-Options、nosniff、Referrer-Policy、HTTPS 下 HSTS（全局中间件） |
| 密码 | argon2id |
| 隐私 | IP 只存哈希；UA 截断存储 |
| 审计 | 审计记录不可修改，只能追加；`audit.read` 权限查询 |
| 密钥 | 只通过环境变量 / `.env` 注入，不进入仓库和镜像 |
