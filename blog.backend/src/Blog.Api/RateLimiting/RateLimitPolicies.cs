using System.Security.Claims;
using System.Threading.RateLimiting;
using Blog.Api.Errors;
using Microsoft.AspNetCore.RateLimiting;

namespace Blog.Api.Pipeline;

/// <summary>限流策略集中定义。档案引用这里的策略名，端点可用 .RateLimit(...) 覆盖。</summary>
public static class RateLimitPolicies
{
    public const string PublicRead = "public.read";
    public const string PublicWrite = "public.write";
    public const string Tracking = "tracking";
    public const string Admin = "admin";
    public const string Machine = "machine";
    public const string Webhook = "webhook";
    public const string AuthLogin = "auth.login";
    public const string CommentsVote = "comments.vote";
    public const string LinksApply = "links.apply";
    public const string MediaSign = "media.sign";

    public static readonly IReadOnlyDictionary<string, (int Permits, TimeSpan Window)> Definitions = new Dictionary<string, (int, TimeSpan)>
    {
        [PublicRead] = (240, TimeSpan.FromMinutes(1)),
        [PublicWrite] = (10, TimeSpan.FromMinutes(1)),
        [Tracking] = (60, TimeSpan.FromMinutes(1)),
        [Admin] = (600, TimeSpan.FromMinutes(1)),
        [Machine] = (120, TimeSpan.FromMinutes(1)),
        [Webhook] = (60, TimeSpan.FromMinutes(1)),
        [AuthLogin] = (10, TimeSpan.FromMinutes(5)),
        [CommentsVote] = (30, TimeSpan.FromMinutes(1)),
        [LinksApply] = (5, TimeSpan.FromHours(1)),
        [MediaSign] = (30, TimeSpan.FromMinutes(1)),
    };

    public static IServiceCollection AddBlogRateLimiting(this IServiceCollection services)
        => services.AddRateLimiter(options =>
        {
            // 兜底：同一来源每分钟 1200 次，防止单个客户端压垮服务
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                RateLimitPartition.GetFixedWindowLimiter("global:" + PartitionKey(http),
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 1200, Window = TimeSpan.FromMinutes(1) }));

            foreach (var (name, (permits, window)) in Definitions)
            {
                options.AddPolicy(name, http => RateLimitPartition.GetFixedWindowLimiter(
                    $"{name}:{PartitionKey(http)}",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0 }));
            }

            options.OnRejected = async (context, ct) =>
            {
                ProblemExtras? extras = null;
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    var seconds = (int)Math.Ceiling(retryAfter.TotalSeconds);
                    context.HttpContext.Response.Headers.RetryAfter = seconds.ToString();
                    extras = new ProblemExtras(RetryAfterSeconds: seconds);
                }
                await ProblemWriter.WriteAsync(context.HttpContext, StatusCodes.Status429TooManyRequests, "rate-limit.exceeded", "Too many requests.", extras);
            };
        });

    /// <summary>已登录按用户、API Token 按 Token、匿名按访客 IP 分区。</summary>
    private static string PartitionKey(HttpContext http)
    {
        var user = http.User;
        if (user.Identity?.IsAuthenticated == true)
        {
            var token = user.FindFirstValue(BlogClaims.TokenId);
            return token is not null ? "t:" + token : "u:" + user.FindFirstValue(ClaimTypes.NameIdentifier);
        }
        return "ip:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown");
    }
}
