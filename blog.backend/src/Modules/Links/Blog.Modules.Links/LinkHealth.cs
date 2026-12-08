using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Blog.BuildingBlocks.Jobs;
using Blog.BuildingBlocks.Persistence;
using Blog.Modules.Links.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Blog.Modules.Links;

/// <summary>
/// 一次检查的结果。SiteReachable 时 IconUrl 为本次在对方首页识别并验证过的图标（找不到为 null）；
/// 对方网站无法访问时不更新已有图标。FinalUrl 为跟随重定向后实际到达的地址（用于发现域名被转卖、跳转到其他网站）。
/// </summary>
internal sealed record LinkHealthResult(int Status, string? Error, string? IconUrl = null, string? FinalUrl = null)
{
    public bool SiteReachable => Status is >= 200 and < 400;
}

/// <summary>下载并确认过的图片。</summary>
internal sealed record DownloadedImage(byte[] Data, string ContentType);

/// <summary>
/// 友链检查（刻意保持宽松）：只确认对方网站可访问，并从对方首页识别站点图标
/// （apple-touch-icon → 最大的 icon → /favicon.ico），确认是真实图片后作为默认头像。
/// 不检查对方是否挂了本站链接——友链的目的是让搜索引擎经由本站发现对方站点。
///
/// 安全：只连接公网地址（ConnectCallback 拒绝回环、内网、链路本地等地址，重定向后的目标同样校验），
/// 最多跟随 5 次重定向，响应只读取前 1 MB，超时 10 秒。
/// </summary>
internal sealed partial class LinkHealthChecker
{
    private const int MaxBodyBytes = 1024 * 1024;
    private const int MaxIconCandidates = 4;
    private const string UserAgent = "Mozilla/5.0 (compatible; blog-linkcheck/1.0)";
    private const string HtmlAccept = "text/html,application/xhtml+xml;q=0.9,*/*;q=0.5";
    private const string ImageAccept = "image/avif,image/webp,image/png,image/svg+xml,image/*;q=0.8,*/*;q=0.5";

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 5,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        ConnectCallback = ConnectPublicOnlyAsync,
    })
    {
        Timeout = TimeSpan.FromSeconds(10),
    };

    public async Task<LinkHealthResult> CheckAsync(string url, CancellationToken ct)
    {
        var home = await FetchAsync(url, HtmlAccept, ct);
        var finalUrl = home.FinalUri?.AbsoluteUri;
        if (home.Status is < 200 or >= 400) return new LinkHealthResult(home.Status, home.Error, null, finalUrl);

        var icon = await FindIconAsync(Encoding.UTF8.GetString(home.Body), home.FinalUri ?? new Uri(url), ct);
        return new LinkHealthResult(home.Status, null, icon, finalUrl);
    }

    /// <summary>
    /// 下载头像用于缓存到本站：只连接公网地址，小于 1 MB，必须是支持的图片格式（按 Content-Type 或文件头判断）。失败返回 null。
    /// </summary>
    public async Task<DownloadedImage?> DownloadImageAsync(string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        var response = await FetchAsync(url, ImageAccept, ct);
        if (response.Status is < 200 or >= 300 || response.Body.Length >= MaxBodyBytes || !IsImage(response.ContentType, response.Body)) return null;
        return ImageContentType(response.ContentType, response.Body) is { } type ? new DownloadedImage(response.Body, type) : null;
    }

    /// <summary>
    /// 两个地址是否属于同一网站：主机名相同（忽略 www. 前缀），或一个是另一个的子域名。
    /// http → https、首页 → /blog 这类站内跳转视为同一网站。
    /// </summary>
    internal static bool SameSite(string expectedUrl, string actualUrl)
    {
        if (!Uri.TryCreate(expectedUrl, UriKind.Absolute, out var expected) || !Uri.TryCreate(actualUrl, UriKind.Absolute, out var actual)) return true;
        var a = BareHost(expected);
        var b = BareHost(actual);
        return a == b || a.EndsWith("." + b, StringComparison.Ordinal) || b.EndsWith("." + a, StringComparison.Ordinal);
    }

    internal static string BareHost(Uri uri)
    {
        var host = uri.IdnHost.ToLowerInvariant();
        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }

    /// <summary>图片的标准 Content-Type：优先响应头，其次文件头；不支持的格式返回 null。</summary>
    internal static string? ImageContentType(string? header, ReadOnlySpan<byte> body)
    {
        var declared = header?.ToLowerInvariant() switch
        {
            "image/png" => "image/png",
            "image/jpeg" or "image/jpg" or "image/pjpeg" => "image/jpeg",
            "image/gif" => "image/gif",
            "image/webp" => "image/webp",
            "image/avif" => "image/avif",
            "image/svg+xml" => "image/svg+xml",
            "image/bmp" => "image/bmp",
            "image/x-icon" or "image/vnd.microsoft.icon" or "image/ico" => "image/x-icon",
            _ => null,
        };
        if (declared is not null) return declared;
        if (body.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])) return "image/png";
        if (body.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return "image/jpeg";
        if (body.StartsWith("GIF8"u8)) return "image/gif";
        if (body.Length >= 12 && body.StartsWith("RIFF"u8) && body[8..12].SequenceEqual("WEBP"u8)) return "image/webp";
        if (body.StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0x01, 0x00])) return "image/x-icon";
        if (body.StartsWith("BM"u8)) return "image/bmp";
        return Encoding.UTF8.GetString(body[..Math.Min(body.Length, 512)]).Contains("<svg", StringComparison.OrdinalIgnoreCase) ? "image/svg+xml" : null;
    }

    // ───────────── 站点图标 ─────────────

    private static async Task<string?> FindIconAsync(string html, Uri pageUri, CancellationToken ct)
    {
        foreach (var candidate in IconCandidates(html, pageUri).Take(MaxIconCandidates))
        {
            var response = await FetchAsync(candidate.AbsoluteUri, ImageAccept, ct);
            if (response.Status is < 200 or >= 300 || !IsImage(response.ContentType, response.Body)) continue;

            var final = (response.FinalUri ?? candidate).AbsoluteUri;
            if (final.Length <= 512 && final.StartsWith("https://", StringComparison.Ordinal)) return final;
        }
        return null;
    }

    /// <summary>
    /// 按清晰度排序的图标候选：apple-touch-icon（通常 180px）优先，其次按 sizes 从大到小的 icon（svg / sizes="any" 视为最大），
    /// 最后是站点根目录的 /favicon.ico。只保留 https 地址（本站是 https，http 图片会被浏览器拦截或降级）。
    /// </summary>
    internal static IEnumerable<Uri> IconCandidates(string html, Uri pageUri)
    {
        var baseUri = pageUri;
        if (BaseTag().Match(html) is { Success: true } b && Uri.TryCreate(pageUri, WebUtility.HtmlDecode(b.Groups[1].Value), out var declared))
            baseUri = declared;

        var found = new List<(Uri Uri, int Score, int Order)>();
        foreach (Match tag in LinkTag().Matches(html))
        {
            string? rel = null, href = null, sizes = null, type = null;
            foreach (Match attr in Attribute().Matches(tag.Value))
            {
                var raw = attr.Groups[2].Success ? attr.Groups[2].Value : attr.Groups[3].Success ? attr.Groups[3].Value : attr.Groups[4].Value;
                var value = WebUtility.HtmlDecode(raw).Trim();
                switch (attr.Groups[1].Value.ToLowerInvariant())
                {
                    case "rel": rel = value.ToLowerInvariant(); break;
                    case "href": href = value; break;
                    case "sizes": sizes = value.ToLowerInvariant(); break;
                    case "type": type = value.ToLowerInvariant(); break;
                }
            }
            if (rel is null || string.IsNullOrEmpty(href)) continue;

            var tokens = rel.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var touch = tokens.Any(t => t.StartsWith("apple-touch-icon", StringComparison.Ordinal));
            if (!touch && !tokens.Contains("icon")) continue;   // mask-icon 是单色图，不适合作头像
            if (!Uri.TryCreate(baseUri, href, out var uri) || uri.Scheme != Uri.UriSchemeHttps) continue;

            var size = sizes == "any" || type == "image/svg+xml" || uri.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
                ? 512
                : LargestSize(sizes) ?? (touch ? 180 : 16);
            found.Add((uri, (touch ? 10_000 : 0) + size, found.Count));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (uri, _, _) in found.OrderByDescending(f => f.Score).ThenBy(f => f.Order))
            if (seen.Add(uri.AbsoluteUri)) yield return uri;

        if (pageUri.Scheme == Uri.UriSchemeHttps)
        {
            var favicon = new Uri(pageUri, "/favicon.ico");
            if (seen.Add(favicon.AbsoluteUri)) yield return favicon;
        }
    }

    private static int? LargestSize(string? sizes)
    {
        if (string.IsNullOrEmpty(sizes)) return null;
        int? best = null;
        foreach (var part in sizes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var x = part.IndexOf('x');
            if (x > 0 && int.TryParse(part[..x], out var w) && w is > 0 and <= 4096) best = Math.Max(best ?? 0, w);
        }
        return best;
    }

    /// <summary>响应确实是图片：Content-Type 为 image/*，或文件头是常见图片格式（不少站点把 favicon.ico 标成 octet-stream）。</summary>
    internal static bool IsImage(string? contentType, ReadOnlySpan<byte> body)
    {
        if (body.Length < 4) return false;
        if (contentType is not null && contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)) return false;
        if (contentType is not null && contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return true;

        return body.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])     // PNG
               || body.StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0x01, 0x00])  // ICO
               || body.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])        // JPEG
               || body.StartsWith("GIF8"u8)
               || (body.Length >= 12 && body.StartsWith("RIFF"u8) && body[8..12].SequenceEqual("WEBP"u8))
               || Encoding.UTF8.GetString(body[..Math.Min(body.Length, 512)]).Contains("<svg", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"<link\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LinkTag();

    [GeneratedRegex(@"<base\b[^>]*\bhref\s*=\s*[""']?([^""'\s>]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BaseTag();

    [GeneratedRegex(@"([a-zA-Z_:][-a-zA-Z0-9_:.]*)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'>]+))", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Attribute();

    // ───────────── HTTP ─────────────

    private readonly record struct FetchResult(int Status, byte[] Body, string? Error, Uri? FinalUri, string? ContentType);

    private static async Task<FetchResult> FetchAsync(string url, string accept, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            request.Headers.TryAddWithoutValidation("Accept", accept);
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[MaxBodyBytes];
            var read = 0;
            int n;
            while (read < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(read), ct)) > 0) read += n;
            return new FetchResult((int)response.StatusCode, buffer[..read], null, response.RequestMessage?.RequestUri,
                response.Content.Headers.ContentType?.MediaType);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or NotSupportedException or UriFormatException)
        {
            if (ct.IsCancellationRequested) throw;
            var message = ex is TaskCanceledException ? "请求超时" : ex.InnerException?.Message ?? ex.Message;
            return new FetchResult(0, [], message.Length > 200 ? message[..200] : message, null, null);
        }
    }

    internal static string DescribeStatus(int status, string? error) => status == 0 ? $"无法访问（{error}）" : $"返回 {status}";

    private static async ValueTask<Stream> ConnectPublicOnlyAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
        var target = addresses.FirstOrDefault(IsPublic)
            ?? throw new HttpRequestException("拒绝访问内网或保留地址");

        var socket = new Socket(target.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(target, context.DnsEndPoint.Port), ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;

        if (address.AddressFamily == AddressFamily.InterNetwork) return IsPublicIPv4(address.GetAddressBytes());
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return false;

        var b = address.GetAddressBytes();
        if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast) return false;
        if ((b[0] & 0xFE) == 0xFC) return false;                                                        // fc00::/7 唯一本地地址
        if (b.AsSpan(0, 12).IndexOfAnyExcept((byte)0) < 0) return false;                                 // ::、IPv4 兼容地址（已废弃）
        if (b[0] == 0x01 && b[1] == 0x00 && b.AsSpan(2, 6).IndexOfAnyExcept((byte)0) < 0) return false;   // 100::/64 丢弃前缀
        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8) return false;                   // 2001:db8::/32 文档示例
        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x00) return false;                   // 2001::/32 Teredo（内嵌地址被混淆，无法校验）

        // 内嵌 IPv4 的转换前缀：按内嵌的 IPv4 判断，防止用 NAT64 / 6to4 地址绕过内网限制
        if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B) return IsPublicIPv4(b.AsSpan(12, 4));   // 64:ff9b::/96、64:ff9b:1::/48
        if (b[0] == 0x20 && b[1] == 0x02) return IsPublicIPv4(b.AsSpan(2, 4));                                     // 2002::/16 6to4

        return true;
    }

    private static bool IsPublicIPv4(ReadOnlySpan<byte> b)
        => !(b[0] == 10
             || b[0] == 0
             || b[0] == 127
             || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)   // 100.64.0.0/10 CGNAT
             || (b[0] == 169 && b[1] == 254)                 // 链路本地
             || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
             || (b[0] == 192 && b[1] == 168)
             || (b[0] == 192 && b[1] == 0 && b[2] is 0 or 2) // 192.0.0.0/24 协议分配、192.0.2.0/24 文档
             || (b[0] == 192 && b[1] == 88 && b[2] == 99)    // 192.88.99.0/24 6to4 中继
             || (b[0] == 198 && (b[1] == 18 || b[1] == 19))  // 198.18.0.0/15 基准测试
             || (b[0] == 198 && b[1] == 51 && b[2] == 100)   // 198.51.100.0/24 文档
             || (b[0] == 203 && b[1] == 0 && b[2] == 113)    // 203.0.113.0/24 文档
             || b[0] >= 224);                                // 组播与保留
}

/// <summary>
/// 即时检查队列：访客提交申请、后台新增友链或修改网址后立刻在后台检查一次，
/// 审核时就能看到对方站点状态和自动识别的头像。队列有界，满了丢弃（定时任务会兜底）。
/// </summary>
internal sealed class LinkCheckQueue(IServiceScopeFactory scopes, ILogger<LinkCheckQueue> logger) : BackgroundService
{
    private readonly Channel<Guid> _channel = Channel.CreateBounded<Guid>(
        new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public void Enqueue(Guid linkId) => _channel.Writer.TryWrite(linkId);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var id in _channel.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ILinksService>().CheckAsync(id, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Immediate check failed for link {Id}", id);
            }
        }
    }
}

/// <summary>
/// 每天检查一次已通过的友链；待审核的申请也会被检查（通常提交时已即时检查过，这里兜底）。
/// 按上次检查时间从旧到新，每次最多 50 个。
/// </summary>
internal sealed class LinkHealthJob(TimeProvider clock, ILogger<LinkHealthJob> logger) : IScheduledJob
{
    private const int BatchSize = 50;
    private static readonly TimeSpan Stale = TimeSpan.FromHours(23);

    public string Name => "links.health-check";
    public TimeSpan Interval => TimeSpan.FromHours(1);

    public async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SqlDatabase>();
        var ids = await db.QueryAsync("""
            SELECT id FROM links.links
            WHERE status IN ('Approved', 'Pending') AND deleted_at IS NULL AND (checked_at IS NULL OR checked_at < @stale_before)
            ORDER BY checked_at NULLS FIRST
            LIMIT @limit
            """, r => r.Uuid("id"), ct, p => p.Add("stale_before", clock.GetUtcNow() - Stale).Add("limit", BatchSize));
        if (ids.Count == 0) return;

        var service = scope.ServiceProvider.GetRequiredService<ILinksService>();
        foreach (var id in ids)
        {
            var result = await service.CheckAsync(id, ct);
            if (!result.IsSuccess) logger.LogDebug("Link {Id} check skipped: {Code}", id, result.Error!.Code);
        }
        logger.LogInformation("Checked {Count} friend links", ids.Count);
    }
}
