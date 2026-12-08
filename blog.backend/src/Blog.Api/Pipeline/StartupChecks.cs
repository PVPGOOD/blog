using System.Reflection;
using System.Text;
using Blog.Api.Constraints;
using Blog.BuildingBlocks.Modules;
using Microsoft.AspNetCore.Routing;

namespace Blog.Api.Pipeline;

public sealed record EndpointDescription(RouteEndpoint Endpoint, string Method, string Path, EffectivePolicy? Policy, MethodInfo? Handler);

public static class EndpointInventory
{
    public static IReadOnlyList<EndpointDescription> Describe(IEnumerable<EndpointDataSource> sources)
        => sources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText is "/" || e.RoutePattern.RawText?.StartsWith("/api", StringComparison.Ordinal) == true)
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(m => new EndpointDescription(e, m, e.RoutePattern.RawText!, EffectivePolicy.From(e.Metadata.ToList()), e.Metadata.GetMetadata<MethodInfo>())))
            .OrderBy(d => d.Path, StringComparer.Ordinal).ThenBy(d => d.Method, StringComparer.Ordinal)
            .ToList();
}

/// <summary>
/// 启动检查：接口约束漏声明时直接启动失败，而不是默认放开。
/// </summary>
public static class StartupChecks
{
    private static readonly string[] WriteMethods = ["POST", "PUT", "PATCH", "DELETE"];

    public static IReadOnlyList<string> Validate(IReadOnlyList<EndpointDescription> endpoints, IPermissionCatalog catalog, IServiceProviderIsService services)
    {
        var errors = new List<string>();
        foreach (var e in endpoints)
        {
            var name = $"{e.Method} {e.Path}";
            if (e.Policy is null)
            {
                errors.Add($"{name}: 没有声明端点档案（.Profile(...)）");
                continue;
            }

            foreach (var permission in e.Policy.Permissions.Where(p => !catalog.Exists(p)))
                errors.Add($"{name}: 权限 '{permission}' 没有在任何模块中定义");

            if (e.Policy.Auth == AuthKind.ApiToken && e.Policy.Permissions.Count == 0)
                errors.Add($"{name}: Machine 档案必须用 .Permission(...) 声明 Token 作用域");

            if (e.Policy.Auth != AuthKind.Anonymous && e.Policy.Profile.Surface == EndpointSurface.Public)
                errors.Add($"{name}: 需要登录或 Token 的接口必须属于 Admin 接口面（只经内网网关访问）");

            if (e.Policy.Auth == AuthKind.Anonymous && e.Policy.Permissions.Count > 0)
                errors.Add($"{name}: 匿名端点不能声明权限");

            if (e.Policy.Profile == EndpointProfiles.PublicWrite && e.Policy.Moderation == ModerationMode.Off && string.IsNullOrWhiteSpace(e.Policy.ModerationOffReason))
                errors.Add($"{name}: 公开写接口关闭内容审查必须写明原因（.NoModeration(\"原因\")）");

            if (e.Policy.RateLimit is null && string.IsNullOrWhiteSpace(e.Policy.RateLimitDisabledReason))
                errors.Add($"{name}: 关闭限流必须写明原因（.NoRateLimit(\"原因\")）");

            if (e.Policy.RateLimit is { } rate && !RateLimitPolicies.Definitions.ContainsKey(rate))
                errors.Add($"{name}: 限流策略 '{rate}' 未定义");

            if (e.Handler is null || !WriteMethods.Contains(e.Method)) continue;
            foreach (var parameter in e.Handler.GetParameters())
            {
                var type = parameter.ParameterType;
                if (typeof(IRequestBody).IsAssignableFrom(type))
                {
                    foreach (var issue in RequestBodyModel.ForBody(type).DeclarationIssues())
                        errors.Add($"{name}: {issue}");
                }
                else if (IsLikelyBody(parameter, services))
                {
                    errors.Add($"{name}: 请求体类型 {type.Name} 必须实现 IRequestBody，才能被管线规范化、校验与审查");
                }
            }
        }
        return errors;
    }

    public static void EnsureValid(IEndpointRouteBuilder app)
    {
        var endpoints = EndpointInventory.Describe(app.DataSources);
        var errors = Validate(endpoints, app.ServiceProvider.GetRequiredService<IPermissionCatalog>(), app.ServiceProvider.GetRequiredService<IServiceProviderIsService>());
        if (errors.Count == 0) return;

        var sb = new StringBuilder("接口约束启动检查失败：").AppendLine();
        foreach (var error in errors) sb.Append("  - ").AppendLine(error);
        throw new InvalidOperationException(sb.ToString());
    }

    private static bool IsLikelyBody(ParameterInfo parameter, IServiceProviderIsService services)
    {
        var type = parameter.ParameterType;
        if (services.IsService(type)) return false;
        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(Guid) || type == typeof(CancellationToken)) return false;
        if (Nullable.GetUnderlyingType(type) is not null) return false;
        if (type.Namespace?.StartsWith("Microsoft.", StringComparison.Ordinal) == true || type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true) return false;
        if (type.IsInterface) return false;
        if (parameter.GetCustomAttributes().Any(a => a.GetType().Name is "FromServicesAttribute" or "FromQueryAttribute" or "FromRouteAttribute" or "FromHeaderAttribute" or "AsParametersAttribute")) return false;
        return type.IsClass;
    }
}

/// <summary>接口清单：每个接口的方法、路径、档案、鉴权、限流、大小限制、审查、审计。测试中与快照文件比对。</summary>
public static class ApiSurface
{
    public static string Render(IReadOnlyList<EndpointDescription> endpoints)
    {
        var rows = endpoints.Select(e =>
        {
            var p = e.Policy;
            if (p is null) return new[] { e.Method, e.Path, "(none)", "", "", "", "", "", "", "" };
            var auth = p.Auth switch
            {
                AuthKind.Anonymous => "anonymous",
                AuthKind.ApiToken => "token:" + string.Join("+", p.Permissions),
                _ => p.Permissions.Count == 0 ? "authenticated" : string.Join("+", p.Permissions),
            };
            var rate = p.RateLimit is null ? $"off({p.RateLimitDisabledReason})" : p.RateLimit + (p.RateLimitOverridden ? "*" : "");
            var moderation = p.Moderation switch
            {
                ModerationMode.Off when p.ModerationOffReason is not null => $"off({p.ModerationOffReason})",
                ModerationMode.Off => "-",
                ModerationMode.Enforce => "enforce",
                _ => "log-only",
            };
            var audit = p.Audit == AuditMode.Off ? "off" : p.AuditAction ?? "on";
            return new[]
            {
                e.Method, e.Path, p.Profile.Name, p.Profile.Surface.ToString().ToLowerInvariant(), auth, rate, FormatBytes(p.BodyLimit), moderation,
                p.HumanCheck.ToString().ToLowerInvariant(), audit + (p.RequireIfMatch ? " if-match" : ""),
            };
        }).ToList();

        string[] header = ["METHOD", "PATH", "PROFILE", "SURFACE", "AUTH", "RATE LIMIT", "BODY", "MODERATION", "HUMAN", "AUDIT"];
        var widths = header.Select((h, i) => Math.Max(h.Length, rows.Count == 0 ? 0 : rows.Max(r => r[i].Length))).ToArray();
        var sb = new StringBuilder();
        void Line(string[] cells) => sb.AppendLine(string.Join("  ", cells.Select((c, i) => i == cells.Length - 1 ? c : c.PadRight(widths[i]))).TrimEnd());
        Line(header);
        foreach (var row in rows) Line(row);
        return sb.ToString();
    }

    private static string FormatBytes(long bytes) => bytes switch
    {
        0 => "0",
        >= 1024 * 1024 => $"{bytes / (1024 * 1024)}M",
        >= 1024 => $"{bytes / 1024}K",
        _ => bytes.ToString(),
    };
}
