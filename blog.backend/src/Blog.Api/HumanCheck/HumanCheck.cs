using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Blog.Api.Pipeline;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Blog.Api.HumanCheck;

public sealed class HumanCheckOptions
{
    /// <summary>none 或 turnstile。</summary>
    public string Provider { get; set; } = "none";
    public string? SiteKey { get; set; }
    public string? SecretKey { get; set; }

    /// <summary>Adaptive 模式下，同一来源 10 分钟内写请求超过该数量即要求验证。</summary>
    public int WriteBurstThreshold { get; set; } = 20;

    /// <summary>Adaptive 模式下，同一来源 15 分钟内登录失败超过该次数即要求验证。</summary>
    public int LoginFailureThreshold { get; set; } = 3;
}

/// <summary>人机验证服务商抽象。令牌通过请求头 <c>X-Human-Token</c> 传递，业务模块不感知。</summary>
public interface IHumanVerifier
{
    string Provider { get; }
    bool Enabled { get; }
    string? SiteKey { get; }
    Task<bool> VerifyAsync(string token, string? remoteIp, CancellationToken ct);
}

/// <summary>风险信号：Adaptive 模式下任一信号命中即要求人机验证。</summary>
public interface IRiskSignal
{
    Task<bool> IsRiskyAsync(HttpContext http, EffectivePolicy policy, CancellationToken ct);
}

internal sealed class DisabledHumanVerifier : IHumanVerifier
{
    public string Provider => "none";
    public bool Enabled => false;
    public string? SiteKey => null;
    public Task<bool> VerifyAsync(string token, string? remoteIp, CancellationToken ct) => Task.FromResult(true);
}

internal sealed class TurnstileVerifier(IHttpClientFactory httpFactory, IOptions<HumanCheckOptions> options) : IHumanVerifier
{
    public const string HttpClientName = "turnstile";

    public string Provider => "turnstile";
    public bool Enabled => !string.IsNullOrEmpty(options.Value.SecretKey) && !string.IsNullOrEmpty(options.Value.SiteKey);
    public string? SiteKey => options.Value.SiteKey;

    public async Task<bool> VerifyAsync(string token, string? remoteIp, CancellationToken ct)
    {
        var form = new Dictionary<string, string> { ["secret"] = options.Value.SecretKey!, ["response"] = token };
        if (remoteIp is not null) form["remoteip"] = remoteIp;
        using var response = await httpFactory.CreateClient(HttpClientName)
            .PostAsync("https://challenges.cloudflare.com/turnstile/v0/siteverify", new FormUrlEncodedContent(form), ct);
        if (!response.IsSuccessStatusCode) return false;
        var body = await response.Content.ReadFromJsonAsync(TurnstileJsonContext.Default.TurnstileResponse, ct);
        return body?.Success == true;
    }
}

internal sealed record TurnstileResponse([property: JsonPropertyName("success")] bool Success);

[JsonSerializable(typeof(TurnstileResponse))]
internal sealed partial class TurnstileJsonContext : JsonSerializerContext;

/// <summary>记录风险行为（内存计数，单实例足够；多实例部署可替换为分布式实现）。</summary>
public sealed class RiskTracker(IMemoryCache cache)
{
    public int Increment(string kind, string key, TimeSpan window)
    {
        var cacheKey = $"risk:{kind}:{key}";
        var count = cache.GetOrCreate(cacheKey, e =>
        {
            e.AbsoluteExpirationRelativeToNow = window;
            return new Counter();
        })!;
        return Interlocked.Increment(ref count.Value);
    }

    public int Get(string kind, string key) => cache.TryGetValue($"risk:{kind}:{key}", out Counter? c) ? c!.Value : 0;

    public void Reset(string kind, string key) => cache.Remove($"risk:{kind}:{key}");

    private sealed class Counter
    {
        public int Value;
    }
}

internal sealed class LoginFailureSignal(RiskTracker tracker, IOptions<HumanCheckOptions> options) : IRiskSignal
{
    public const string Kind = "login-failure";

    public Task<bool> IsRiskyAsync(HttpContext http, EffectivePolicy policy, CancellationToken ct)
        => Task.FromResult(tracker.Get(Kind, Ip(http)) >= options.Value.LoginFailureThreshold);

    public static string Ip(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}

internal sealed class WriteBurstSignal(RiskTracker tracker, IOptions<HumanCheckOptions> options) : IRiskSignal
{
    public Task<bool> IsRiskyAsync(HttpContext http, EffectivePolicy policy, CancellationToken ct)
    {
        if (HttpMethods.IsGet(http.Request.Method)) return Task.FromResult(false);
        var count = tracker.Increment("write-burst", LoginFailureSignal.Ip(http), TimeSpan.FromMinutes(10));
        return Task.FromResult(count > options.Value.WriteBurstThreshold);
    }
}

public static class HumanCheckRegistration
{
    public static IServiceCollection AddHumanCheck(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("HumanCheck");
        services.Configure<HumanCheckOptions>(section);
        services.AddSingleton<RiskTracker>();
        services.AddSingleton<IRiskSignal, LoginFailureSignal>();
        services.AddSingleton<IRiskSignal, WriteBurstSignal>();
        services.AddHttpClient(TurnstileVerifier.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(10));

        // 换验证码服务商只改这里
        if (string.Equals(section["Provider"], "turnstile", StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IHumanVerifier, TurnstileVerifier>();
        else
            services.AddSingleton<IHumanVerifier, DisabledHumanVerifier>();
        return services;
    }
}
