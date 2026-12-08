# NativeAOT 约束

后端以 **NativeAOT** 发布（单个约 35 MB 的原生可执行文件，启动约 1 秒、常驻内存约 30 MB）。
没有 JIT、没有运行时代码生成，反射只能访问编译期可分析的元数据。所有 `src/` 项目开启了
`IsAotCompatible`（AOT / 裁剪分析器，警告即错误），不兼容的写法在普通 `dotnet build` 时就会报错。

## 硬约束

| 规则 | 做法 | 违反时 |
| --- | --- | --- |
| 数据访问不用 EF Core | 手写 SQL：`SqlDatabase` / `SqlTransaction`、`SqlParams` 强类型参数、`SqlReaderExtensions` 按列名读取、`SqlFilter` 拼可选条件 | — |
| 表结构变更写 SQL 脚本 | 模块 `Persistence/Sql/NNN_name.sql`，按文件名顺序执行一次，记录在 `public.schema_migrations` | 启动时执行 |
| 接口 JSON 只用源生成 | 请求体与响应类型登记在 `Blog.Api/Composition/ApiJsonContext.cs`；列表按声明类型登记（`IReadOnlyList<T>`、`Paged<T>`） | 运行时 `NotSupportedException`；`ApiSurfaceTests` 会把所有 GET 接口请求一遍 |
| 不返回匿名类型 | 用具名 record（见 `Endpoints/PlatformResponses.cs`） | 请求委托生成器（RDG）生成的代码编译失败 |
| 路由处理函数必须可静态分析 | `MapGet/MapPost(...)` 直接传 lambda 或方法组；不要传 `Delegate` 变量、不要用返回委托的工厂方法 | IL2026 / IL3050 |
| 枚举序列化 | 在 `ApiJsonEnums` 注册 `JsonStringEnumConverter<TEnum>`（camelCase） | 非泛型转换器 IL3050 |
| jsonb 列 | 模块内定义 `JsonSerializerContext`（例：`SiteJsonContext`），用 `JsonTypeInfo` 序列化 | IL2026 |
| 配置绑定 | 已开启 `EnableConfigurationBindingGenerator`，`Configure<T>` / `Get<T>` 在编译期生成 | — |
| DI 按类型注册 | 用泛型 `AddScoped<TService, TImpl>()`；自定义的泛型注册方法要给类型参数加 `[DynamicallyAccessedMembers(PublicConstructors)]` | IL2091 / IL2072 |
| 事件处理器 | `services.AddDomainEventHandler<TEvent, THandler>()`（编译期闭合泛型，不用 `MakeGenericType`） | — |
| 请求体校验 | 请求体实现 `IRequestBody`（接口上的 `DynamicallyAccessedMembers` 保留属性元数据）；长度用 `[MaxSize]` 而不是 `[MaxLength]` | `MaxLength` IL2026 |
| 外部登录 | 只用 `AddOAuth`；OIDC 服务商按 OAuth 配置三个端点 | OpenIdConnect 处理器不支持 AOT |
| 日志 | `Microsoft.Extensions.Logging` 控制台（不用 Serilog） | — |

## 本地验证

```bash
# 普通编译即运行 AOT 分析器（0 warning / 0 error）
dotnet build ../Blog.slnx

# 完整测试（服务端 JSON 在 JIT 下也只用源生成元数据，行为与 AOT 一致）
dotnet test ../Blog.slnx

# 真正的 AOT 发布与镜像（WSL，需要 clang）
wsl -d Debian -- bash -l scripts/build-image.sh
```

新增依赖前确认其 AOT 兼容性；发布日志（`Generating native code` 阶段）不应出现任何 `IL` 警告。
