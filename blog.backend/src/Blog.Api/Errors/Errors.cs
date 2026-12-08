using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Blog.Api.Composition;
using Blog.BuildingBlocks.Results;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Blog.Api.Errors;

public static class ProblemTypes
{
    public const string BaseUri = "https://blog.pvpgood.com/problems/";
}

/// <summary>
/// RFC 7807 错误响应。扩展字段是固定的具名属性（而不是字典），以便 NativeAOT 下源生成序列化；
/// 为 null 的扩展字段不输出。
/// </summary>
public sealed record ApiProblem(
    string Type,
    string Title,
    int Status,
    string Detail,
    string Instance,
    string Code,
    string TraceId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string[]>? Errors = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RetryAfterSeconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Provider = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SiteKey = null);

/// <summary>可选的错误扩展字段。</summary>
public sealed record ProblemExtras(
    IReadOnlyDictionary<string, string[]>? Errors = null,
    int? RetryAfterSeconds = null,
    string? Provider = null,
    string? SiteKey = null);

/// <summary>统一的错误响应构造：所有错误响应都带 code 与 traceId。</summary>
public static class ProblemWriter
{
    private static JsonTypeInfo<ApiProblem> TypeInfo => ApiJsonContext.Default.ApiProblem;

    public static ApiProblem Create(HttpContext http, int status, string code, string detail, ProblemExtras? extras = null)
        => new(ProblemTypes.BaseUri + code, code, status, detail, http.Request.Path, code, Activity.Current?.Id ?? http.TraceIdentifier,
            extras?.Errors, extras?.RetryAfterSeconds, extras?.Provider, extras?.SiteKey);

    public static IResult Result(HttpContext http, int status, string code, string detail, ProblemExtras? extras = null)
        => TypedResults.Json(Create(http, status, code, detail, extras), TypeInfo, "application/problem+json", status);

    public static async Task WriteAsync(HttpContext http, int status, string code, string detail, ProblemExtras? extras = null)
    {
        if (http.Response.HasStarted) return;
        http.Response.StatusCode = status;
        http.Response.ContentType = "application/problem+json";
        await JsonSerializer.SerializeAsync(http.Response.Body, Create(http, status, code, detail, extras), TypeInfo, http.RequestAborted);
    }
}

public static class ResultHttpExtensions
{
    public static int StatusFor(ErrorKind kind) => kind switch
    {
        ErrorKind.Validation => StatusCodes.Status400BadRequest,
        ErrorKind.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
        ErrorKind.NotFound => StatusCodes.Status404NotFound,
        ErrorKind.Conflict => StatusCodes.Status409Conflict,
        ErrorKind.Gone => StatusCodes.Status410Gone,
        ErrorKind.PreconditionFailed => StatusCodes.Status412PreconditionFailed,
        ErrorKind.Unprocessable => StatusCodes.Status422UnprocessableEntity,
        _ => StatusCodes.Status500InternalServerError,
    };

    public static IResult ToProblem(this Error error, HttpContext http)
        => ProblemWriter.Result(http, StatusFor(error.Kind), error.Code, error.Message,
            error.Details is null ? null : new ProblemExtras(Errors: error.Details));

    public static IResult ToHttp(this Result result, HttpContext http)
        => result.IsSuccess ? TypedResults.NoContent() : result.Error!.ToProblem(http);

    public static IResult ToHttp<T>(this Result<T> result, HttpContext http)
        => result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error!.ToProblem(http);

    public static IResult ToHttp<T>(this Result<T> result, HttpContext http, Func<T, IResult> onSuccess)
        => result.IsSuccess ? onSuccess(result.Value) : result.Error!.ToProblem(http);

    /// <summary>成功时附带 ETag（版本号），供客户端后续写入时通过 If-Match 做乐观并发。</summary>
    public static IResult ToHttpWithETag<T>(this Result<T> result, HttpContext http, Func<T, long> version, int status = StatusCodes.Status200OK)
        => result.IsSuccess ? new ETagResult<T>(result.Value, version(result.Value), status) : result.Error!.ToProblem(http);
}

public sealed class ETagResult<T>(T value, long version, int status) : IResult, IStatusCodeHttpResult, IValueHttpResult, IValueHttpResult<T>, IEndpointMetadataProvider
{
    public int? StatusCode => status;
    public T? Value => value;
    object? IValueHttpResult.Value => value;

    public Task ExecuteAsync(HttpContext http)
    {
        http.Response.Headers.ETag = ETags.Format(version);
        http.Response.StatusCode = status;
        // 使用已注册的源生成元数据（ApiJsonContext）
        var options = http.RequestServices.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;
        return http.Response.WriteAsJsonAsync(value, (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T)));
    }

    public static void PopulateMetadata(System.Reflection.MethodInfo method, EndpointBuilder builder)
        => builder.Metadata.Add(new ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(T), ["application/json"]));
}

public static class ETags
{
    public static string Format(long version) => $"\"{version}\"";

    /// <summary>解析 If-Match：支持 <c>"12"</c> 与 <c>W/"12"</c>。</summary>
    public static long? Parse(string? header)
    {
        if (string.IsNullOrWhiteSpace(header)) return null;
        var value = header.Trim();
        if (value.StartsWith("W/", StringComparison.Ordinal)) value = value[2..];
        return long.TryParse(value.Trim('"'), out var version) ? version : null;
    }

    public static long? IfMatch(this HttpContext http) => Parse(http.Request.Headers.IfMatch.ToString());
}

public static class ExceptionHandling
{
    public static IApplicationBuilder UseBlogExceptionHandler(this IApplicationBuilder app)
        => app.UseExceptionHandler(handler => handler.Run(async http =>
        {
            var exception = http.Features.Get<IExceptionHandlerFeature>()?.Error;
            var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Blog.Api.Errors");

            switch (exception)
            {
                case PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }:
                    // 并发请求同时写入同一唯一键（slug、URL 等），业务层的预检查来不及拦截
                    await ProblemWriter.WriteAsync(http, 409, "resource.conflict", "The resource conflicts with an existing one.");
                    break;
                case PostgresException { SqlState: PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.InvalidSchemaName }:
                    // 数据库还没完成迁移（见 GET /api/ready）
                    await ProblemWriter.WriteAsync(http, 503, "service.not-ready", "The service is not initialized yet.");
                    break;
                case NpgsqlException when exception is not PostgresException:
                    // 连不上数据库：后台初始化会自动重试，见 GET /api/ready
                    logger.LogWarning("Database unavailable on {Method} {Path}: {Message}", http.Request.Method, http.Request.Path, exception.Message);
                    await ProblemWriter.WriteAsync(http, 503, "service.unavailable", "The service is temporarily unavailable.");
                    break;
                case BadHttpRequestException bad:
                    await ProblemWriter.WriteAsync(http, bad.StatusCode, "request.invalid", "The request could not be read.");
                    break;
                case OperationCanceledException when http.RequestAborted.IsCancellationRequested:
                    break;
                default:
                    logger.LogError(exception, "Unhandled exception on {Method} {Path}", http.Request.Method, http.Request.Path);
                    await ProblemWriter.WriteAsync(http, 500, "server.error", "An unexpected error occurred.");
                    break;
            }
        }));
}
