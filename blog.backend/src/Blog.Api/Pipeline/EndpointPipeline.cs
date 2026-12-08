using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Blog.Api.Constraints;
using Blog.Api.Context;
using Blog.Api.Errors;
using Blog.Api.HumanCheck;
using Blog.Api.Moderation;
using Blog.BuildingBlocks.Context;
using Blog.Modules.Audit.Contracts;

namespace Blog.Api.Pipeline;

/// <summary>
/// 端点管线：在根路由组上注册一次（见 EndpointRegistry）。启动时根据每个端点的最终约束决定挂载哪些阶段，
/// 不需要的阶段不会出现在该端点的调用链中。
///
///   ② Normalize → ③ Validation → IfMatch → ④ HumanCheck → ⑤ Moderation → 处理函数 → ⑥ Audit
///   （① BodyLimit 在读取请求体之前由 <see cref="BodyLimitMiddleware"/> 执行）
/// </summary>
public static class EndpointPipeline
{
    public const string HumanTokenHeader = "X-Human-Token";

    /// <summary>
    /// 在根路由组上以 AddEndpointFilterFactory 注册。请求体模型在启动时解析；
    /// 各阶段在该端点首次被调用时按端点元数据组装一次并缓存（过滤器工厂阶段拿不到最终元数据）。
    /// </summary>
    public static EndpointFilterDelegate Factory(EndpointFilterFactoryContext factory, EndpointFilterDelegate next)
    {
        var bodies = Bodies(factory);
        EndpointFilterDelegate? built = null;
        return ctx =>
        {
            built ??= EffectivePolicy.From(ctx.HttpContext.GetEndpoint()?.Metadata ?? []) is { } policy
                ? Build(policy, bodies, next)
                : next;
            return built(ctx);
        };
    }

    private static List<(int Index, RequestBodyModel Model)> Bodies(EndpointFilterFactoryContext factory)
        => factory.MethodInfo.GetParameters()
            .Select((p, i) => (Parameter: p, Index: i))
            .Where(x => typeof(IRequestBody).IsAssignableFrom(x.Parameter.ParameterType))
            .Select(x => (x.Index, Model: RequestBodyModel.ForBody(x.Parameter.ParameterType)))
            .ToList();

    private static EndpointFilterDelegate Build(EffectivePolicy policy, List<(int Index, RequestBodyModel Model)> bodies, EndpointFilterDelegate next)
    {
        var pipeline = next;

        if (policy.Audit == AuditMode.On)
            pipeline = AuditStage(pipeline, policy);

        if (policy.Moderation != ModerationMode.Off && bodies.Any(b => b.Model.HasModeratedText()))
            pipeline = ModerationStage(pipeline, policy, bodies);

        if (policy.HumanCheck != HumanCheckMode.Off)
            pipeline = HumanCheckStage(pipeline, policy);

        if (policy.RequireIfMatch)
            pipeline = IfMatchStage(pipeline);

        if (bodies.Count > 0)
            pipeline = NormalizeAndValidateStage(pipeline, bodies);

        return pipeline;
    }

    private static EndpointFilterDelegate NormalizeAndValidateStage(EndpointFilterDelegate next, List<(int Index, RequestBodyModel Model)> bodies)
        => async ctx =>
        {
            foreach (var (index, model) in bodies)
            {
                // 必填请求体缺失时框架在绑定阶段已返回 400；这里为 null 只可能是可选请求体
                if (ctx.Arguments[index] is not { } body) continue;

                // 嵌套对象一并处理；错误键为 JSON 路径，如 socialLinks[0].url
                var failures = new List<(string Member, string Message)>();
                RequestBodyModel.Visit(body, model, (value, valueModel, path) =>
                {
                    TextNormalizer.NormalizeInPlace(value, valueModel);
                    foreach (var (member, message) in valueModel.Validate(value))
                        failures.Add((path + member, message));
                });

                if (failures.Count > 0)
                {
                    var errors = failures.GroupBy(f => f.Member).ToDictionary(g => g.Key, g => g.Select(f => f.Message).ToArray());
                    return ProblemWriter.Result(ctx.HttpContext, 400, "validation.failed", "One or more fields are invalid.",
                        new ProblemExtras(Errors: errors));
                }
            }
            return await next(ctx);
        };

    private static EndpointFilterDelegate IfMatchStage(EndpointFilterDelegate next)
        => async ctx => ctx.HttpContext.IfMatch() is null
            ? ProblemWriter.Result(ctx.HttpContext, 428, "concurrency.if-match-required", "Send the resource ETag in the If-Match header.")
            : await next(ctx);

    private static EndpointFilterDelegate HumanCheckStage(EndpointFilterDelegate next, EffectivePolicy policy)
        => async ctx =>
        {
            var http = ctx.HttpContext;
            var verifier = http.RequestServices.GetRequiredService<IHumanVerifier>();
            if (!verifier.Enabled) return await next(ctx);

            var required = policy.HumanCheck == HumanCheckMode.Always;
            if (!required)
            {
                foreach (var signal in http.RequestServices.GetServices<IRiskSignal>())
                {
                    if (await signal.IsRiskyAsync(http, policy, http.RequestAborted))
                    {
                        required = true;
                        break;
                    }
                }
            }
            if (!required) return await next(ctx);

            var extensions = new ProblemExtras(Provider: verifier.Provider, SiteKey: verifier.SiteKey);
            var token = http.Request.Headers[HumanTokenHeader].ToString();
            if (string.IsNullOrEmpty(token))
                return ProblemWriter.Result(http, 428, "human-check.required", "Complete the human verification and retry.", extensions);
            if (!await verifier.VerifyAsync(token, http.Connection.RemoteIpAddress?.ToString(), http.RequestAborted))
                return ProblemWriter.Result(http, 428, "human-check.failed", "Human verification failed, please retry.", extensions);

            return await next(ctx);
        };

    private static EndpointFilterDelegate ModerationStage(EndpointFilterDelegate next, EffectivePolicy policy, List<(int Index, RequestBodyModel Model)> bodies)
        => async ctx =>
        {
            var http = ctx.HttpContext;
            var fields = new List<ModeratedField>();
            foreach (var b in bodies)
            {
                if (ctx.Arguments[b.Index] is not { } body) continue;
                RequestBodyModel.Visit(body, b.Model, (value, model, path) =>
                {
                    foreach (var f in model.UserTextFields.Where(f => f.UserText!.Moderate))
                    {
                        switch (f.Property.GetValue(value))
                        {
                            case string s when s.Length > 0:
                                fields.Add(new ModeratedField(path + f.JsonName, s));
                                break;
                            case IEnumerable<string> items:
                                fields.AddRange(items.Select(i => new ModeratedField(path + f.JsonName, i)));
                                break;
                        }
                    }
                });
            }
            if (fields.Count == 0) return await next(ctx);

            var context = (HttpRequestContext)http.RequestServices.GetRequiredService<IRequestContext>();
            var moderator = http.RequestServices.GetRequiredService<IContentModerator>();
            var result = await moderator.ModerateAsync(
                new ModerationRequest(RouteName(http), fields, !context.IsAuthenticated, context.IpHash), http.RequestAborted);

            if (result.Verdict != ModerationVerdict.Pass)
            {
                http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Blog.Api.Moderation")
                    .LogInformation("Moderation {Verdict} on {Endpoint}: {Reasons}", result.Verdict, RouteName(http), string.Join("; ", result.Reasons));
            }

            if (policy.Moderation == ModerationMode.LogOnly)
            {
                context.Moderation = ModerationVerdict.Pass;
                return await next(ctx);
            }

            if (result.Verdict == ModerationVerdict.Reject)
                return ProblemWriter.Result(http, 422, "moderation.rejected", "The submitted content was rejected by content moderation.");

            context.Moderation = result.Verdict;
            return await next(ctx);
        };

    private static EndpointFilterDelegate AuditStage(EndpointFilterDelegate next, EffectivePolicy policy)
        => async ctx =>
        {
            var result = await next(ctx);
            var http = ctx.HttpContext;
            if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method)) return result;

            try
            {
                var status = result is IStatusCodeHttpResult { StatusCode: { } code } ? code : StatusCodes.Status200OK;
                var routeValues = http.Request.RouteValues;
                var targetId = (routeValues.TryGetValue("id", out var id) ? id : routeValues.TryGetValue("slug", out var slug) ? slug : routeValues.GetValueOrDefault("key"))?.ToString();
                var action = policy.AuditAction ?? $"{http.Request.Method.ToLowerInvariant()} {RouteName(http)}";
                await http.RequestServices.GetRequiredService<IAuditLog>().WriteAsync(
                    new AuditEntryInput(AuditSource.Http, action, TargetTypeOf(http), targetId, null, status, http.Request.Method, http.Request.Path),
                    http.RequestAborted);
            }
            catch (Exception ex)
            {
                http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Blog.Api.Audit").LogError(ex, "Failed to write audit entry");
            }
            return result;
        };

    private static string RouteName(HttpContext http)
        => (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? http.Request.Path.ToString();

    private static string? TargetTypeOf(HttpContext http)
    {
        var segments = RouteName(http).Split('/', StringSplitOptions.RemoveEmptyEntries).Where(s => s is not "api" and not "admin" and not "machine").ToArray();
        return segments.FirstOrDefault(s => !s.StartsWith('{'))?.TrimEnd('s');
    }
}

/// <summary>① BodyLimit：在模型绑定读取请求体之前生效，超过档案上限返回 413。</summary>
public sealed class BodyLimitMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext http)
    {
        if (http.GetEndpoint()?.Metadata is { } metadata && EffectivePolicy.From(metadata.ToList()) is { } policy)
        {
            var limit = policy.BodyLimit;
            if (http.Request.ContentLength is { } length && length > limit)
            {
                await ProblemWriter.WriteAsync(http, 413, "request.too-large", $"Request body must be at most {limit} bytes.");
                return;
            }
            if (http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
                feature.MaxRequestBodySize = Math.Max(limit, 1);
        }
        await next(http);
    }
}
