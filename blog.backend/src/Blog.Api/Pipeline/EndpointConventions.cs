using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;

namespace Blog.Api.Pipeline;

// ───────────── 端点元数据 ─────────────

public sealed record ProfileMetadata(EndpointProfile Profile);
public sealed record PermissionMetadata(string Permission);
public sealed record AuthOverrideMetadata(AuthKind Auth);
public sealed record RateLimitOverrideMetadata(string? Policy, string? Reason);
public sealed record ModerationOverrideMetadata(ModerationMode Mode, string? Reason);
public sealed record HumanCheckOverrideMetadata(HumanCheckMode Mode);
public sealed record AuditMetadata(string? Action, AuditMode Mode);
public sealed record IfMatchRequiredMetadata;

/// <summary>由 ApplyEndpointPolicies 按档案写入，网关中间件据此判断请求能否从公网到达；没有该元数据的端点按 Admin 处理。</summary>
public sealed record SurfaceMetadata(EndpointSurface Surface);

/// <summary>档案 + 端点覆盖合并后的最终约束，供授权、限流、各阶段、启动检查、接口清单共同使用。</summary>
public sealed record EffectivePolicy(
    EndpointProfile Profile,
    AuthKind Auth,
    IReadOnlyList<string> Permissions,
    string? RateLimit,
    bool RateLimitOverridden,
    string? RateLimitDisabledReason,
    long BodyLimit,
    ModerationMode Moderation,
    string? ModerationOffReason,
    HumanCheckMode HumanCheck,
    AuditMode Audit,
    string? AuditAction,
    bool RequireIfMatch)
{
    public static EffectivePolicy? From(IEnumerable<object> source)
    {
        var metadata = source as IReadOnlyList<object> ?? source.ToList();
        // 端点级元数据在组级之后加入，因此取最后一个即「最近的声明优先」
        var profile = metadata.OfType<ProfileMetadata>().LastOrDefault()?.Profile;
        if (profile is null) return null;

        var auth = metadata.OfType<AuthOverrideMetadata>().LastOrDefault()?.Auth ?? profile.Auth;
        var rate = metadata.OfType<RateLimitOverrideMetadata>().LastOrDefault();
        var moderation = metadata.OfType<ModerationOverrideMetadata>().LastOrDefault();
        var audit = metadata.OfType<AuditMetadata>().LastOrDefault();

        return new EffectivePolicy(
            profile,
            auth,
            metadata.OfType<PermissionMetadata>().Select(p => p.Permission).Distinct().ToList(),
            rate is null ? profile.RateLimit : rate.Policy,
            rate is not null,
            rate is { Policy: null } ? rate.Reason : null,
            profile.BodyLimit,
            moderation?.Mode ?? profile.Moderation,
            moderation is { Mode: ModerationMode.Off } ? moderation.Reason : null,
            metadata.OfType<HumanCheckOverrideMetadata>().LastOrDefault()?.Mode ?? profile.HumanCheck,
            audit?.Mode ?? profile.Audit,
            audit?.Action,
            metadata.OfType<IfMatchRequiredMetadata>().Any());
    }
}

// ───────────── 路由表使用的声明式扩展 ─────────────

public static class EndpointConventionExtensions
{
    public static TBuilder Profile<TBuilder>(this TBuilder builder, EndpointProfile profile) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new ProfileMetadata(profile));

    public static TBuilder Permission<TBuilder>(this TBuilder builder, string permission) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new PermissionMetadata(permission));

    public static TBuilder Auth<TBuilder>(this TBuilder builder, AuthKind auth) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new AuthOverrideMetadata(auth));

    public static TBuilder RateLimit<TBuilder>(this TBuilder builder, string policy) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new RateLimitOverrideMetadata(policy, null));

    public static TBuilder NoRateLimit<TBuilder>(this TBuilder builder, string reason) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new RateLimitOverrideMetadata(null, reason));

    public static TBuilder NoModeration<TBuilder>(this TBuilder builder, string reason) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new ModerationOverrideMetadata(ModerationMode.Off, reason));

    public static TBuilder HumanCheck<TBuilder>(this TBuilder builder, HumanCheckMode mode) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new HumanCheckOverrideMetadata(mode));

    public static TBuilder Audit<TBuilder>(this TBuilder builder, string action) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new AuditMetadata(action, AuditMode.On));

    public static TBuilder RequireIfMatch<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new IfMatchRequiredMetadata());

    /// <summary>
    /// 在根路由组上调用一次：把最终约束转换成 ASP.NET Core 的授权与限流元数据。
    /// </summary>
    public static RouteGroupBuilder ApplyEndpointPolicies(this RouteGroupBuilder group)
    {
        ((IEndpointConventionBuilder)group).Finally(builder =>
        {
            var policy = EffectivePolicy.From(builder.Metadata);
            if (policy is null) return;

            builder.Metadata.Add(new SurfaceMetadata(policy.Profile.Surface));

            switch (policy.Auth)
            {
                case AuthKind.Anonymous:
                    builder.Metadata.Add(new AllowAnonymousAttribute());
                    break;
                case AuthKind.Authenticated:
                    builder.Metadata.Add(new AuthorizeAttribute { AuthenticationSchemes = AuthSchemes.Default });
                    foreach (var permission in policy.Permissions)
                        builder.Metadata.Add(new AuthorizeAttribute { Policy = PermissionPolicy.NameFor(permission), AuthenticationSchemes = AuthSchemes.Default });
                    break;
                case AuthKind.ApiToken:
                    builder.Metadata.Add(new AuthorizeAttribute { AuthenticationSchemes = AuthSchemes.ApiToken });
                    foreach (var permission in policy.Permissions)
                        builder.Metadata.Add(new AuthorizeAttribute { Policy = PermissionPolicy.NameFor(permission), AuthenticationSchemes = AuthSchemes.ApiToken });
                    break;
            }

            if (policy.RateLimit is { } rateLimit)
                builder.Metadata.Add(new EnableRateLimitingAttribute(rateLimit));
            else
                builder.Metadata.Add(new DisableRateLimitingAttribute());
        });
        return group;
    }
}
