using System.Net.Http.Json;
using System.Threading.Channels;
using Blog.BuildingBlocks.Events;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Site.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Blog.Modules.Site.Seo;

/// <summary>
/// IndexNow 推送队列：发布请求只入队，后台逐批推送，失败不影响发布。
/// 同时保留最近 <see cref="MaxRecent"/> 次推送结果（内存中，重启后清空），供后台查看。
/// </summary>
internal sealed class IndexNowQueue(IServiceScopeFactory scopes, ILogger<IndexNowQueue> logger, TimeProvider clock) : BackgroundService
{
    public const int MaxRecent = 20;
    public const string ManualTrigger = "manual";
    public const string ContentTrigger = "content";

    private readonly Channel<(IReadOnlyList<string> Paths, string Trigger)> _channel = Channel.CreateBounded<(IReadOnlyList<string>, string)>(
        new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly LinkedList<IndexNowAttempt> _recent = new();

    public void Enqueue(IReadOnlyList<string> paths, string trigger)
    {
        if (paths.Count > 0) _channel.Writer.TryWrite((paths, trigger));
    }

    /// <summary>最近的推送记录，新的在前。</summary>
    public IReadOnlyList<IndexNowAttempt> Recent
    {
        get
        {
            lock (_recent) return _recent.ToList();
        }
    }

    internal void Record(IndexNowAttempt attempt)
    {
        lock (_recent)
        {
            _recent.AddFirst(attempt);
            while (_recent.Count > MaxRecent) _recent.RemoveLast();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (paths, trigger) in _channel.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (await scope.ServiceProvider.GetRequiredService<IndexNowClient>().SubmitAsync(paths, trigger, stoppingToken) is { } attempt)
                    Record(attempt);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "IndexNow submission failed for {Count} urls", paths.Count);
                Record(new IndexNowAttempt(clock.GetUtcNow(), trigger, paths.Count, paths.Take(5).ToList(), 0, false, $"请求失败：{ex.Message}"));
            }
        }
    }
}

internal sealed class IndexNowClient(IHttpClientFactory httpFactory, ISiteSettingsReader settings, ILogger<IndexNowClient> logger, TimeProvider clock)
{
    public const string HttpClientName = "indexnow";
    public const string Endpoint = "https://api.indexnow.org/indexnow";
    public const string KeyFilePath = "/indexnow-key.txt";

    /// <summary>推送一批站内路径；没有密钥、SEO 已关闭或站点地址无效时不推送，返回 null。</summary>
    public async Task<IndexNowAttempt?> SubmitAsync(IReadOnlyList<string> paths, string trigger, CancellationToken ct)
    {
        var site = await settings.GetAsync(ct);
        if (site.IndexNowKey is null || !site.SeoEnabled || !Uri.TryCreate(site.SiteUrl, UriKind.Absolute, out var siteUri)) return null;

        var urls = paths.Distinct().Take(10_000).Select(p => site.SiteUrl + (p == "/" ? "/" : p)).ToList();
        var payload = new IndexNowPayload(siteUri.Host, site.IndexNowKey, site.SiteUrl + KeyFilePath, urls);

        using var response = await httpFactory.CreateClient(HttpClientName).PostAsJsonAsync(Endpoint, payload, IndexNowJsonContext.Default.IndexNowPayload, ct);
        var status = (int)response.StatusCode;
        if (!response.IsSuccessStatusCode)
            logger.LogWarning("IndexNow responded {Status} for {Count} urls", status, urls.Count);
        return new IndexNowAttempt(clock.GetUtcNow(), trigger, urls.Count, urls.Take(5).ToList(), status, response.IsSuccessStatusCode, DescribeStatus(status));
    }

    /// <summary>从公网读取密钥文件（与搜索引擎验证时的路径相同），确认内容与密钥一致。</summary>
    public async Task<IndexNowKeyCheck> CheckKeyAsync(SiteSettingsView site, CancellationToken ct)
    {
        if (site.IndexNowKey is null) return new IndexNowKeyCheck(false, "尚未设置密钥");
        var location = site.SiteUrl + KeyFilePath;
        try
        {
            using var response = await httpFactory.CreateClient(HttpClientName).GetAsync(location, ct);
            if (!response.IsSuccessStatusCode) return new IndexNowKeyCheck(false, $"返回 HTTP {(int)response.StatusCode}");
            var body = (await response.Content.ReadAsStringAsync(ct)).Trim();
            return body == site.IndexNowKey
                ? new IndexNowKeyCheck(true, "密钥文件可访问，内容与密钥一致")
                : new IndexNowKeyCheck(false, "密钥文件内容与当前密钥不一致（刚修改过密钥时，等边缘缓存过期后再检查）");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new IndexNowKeyCheck(false, $"无法访问：{ex.Message}");
        }
    }

    /// <summary>IndexNow 返回码说明（https://www.indexnow.org/documentation）。</summary>
    internal static string DescribeStatus(int status) => status switch
    {
        200 => "已提交",
        202 => "已接收，搜索引擎稍后验证密钥（首次推送时正常）",
        400 => "请求格式错误",
        403 => "密钥无效：搜索引擎读取不到密钥文件，或内容与密钥不一致",
        422 => "网址不属于该站点，或密钥与网址不匹配",
        429 => "推送过于频繁，稍后再试",
        _ => $"HTTP {status}",
    };
}

internal sealed class ContentChangedSeoHandler(SeoCache cache, IndexNowQueue indexNow, ISiteSettingsReader settings) : IDomainEventHandler<ContentEvent>
{
    public async Task HandleAsync(ContentEvent @event, CancellationToken ct)
    {
        cache.Invalidate();

        var site = await settings.GetAsync(ct);
        if (site.IndexNowKey is null || !site.SeoEnabled) return;
        var paths = @event switch
        {
            PostSlugChanged changed => new[] { $"/post/{Uri.EscapeDataString(changed.OldSlug)}", $"/post/{Uri.EscapeDataString(changed.NewSlug)}" },
            PostScheduled => [],
            _ => [$"/post/{Uri.EscapeDataString(@event.Slug)}", "/"],
        };
        indexNow.Enqueue(paths, IndexNowQueue.ContentTrigger);
    }
}

internal sealed class PageChangedSeoHandler(SeoCache cache) : IDomainEventHandler<PageUpdated>
{
    public Task HandleAsync(PageUpdated @event, CancellationToken ct)
    {
        cache.Invalidate();
        return Task.CompletedTask;
    }
}

internal sealed class SettingsChangedSeoHandler(SeoCache cache) : IDomainEventHandler<SiteSettingsUpdated>, IDomainEventHandler<SiteProfileUpdated>
{
    public Task HandleAsync(SiteSettingsUpdated @event, CancellationToken ct)
    {
        cache.Invalidate();
        return Task.CompletedTask;
    }

    /// <summary>页面文案同时用于 SEO 标题与描述，修改后同样失效。</summary>
    public Task HandleAsync(SiteProfileUpdated @event, CancellationToken ct)
    {
        cache.Invalidate();
        return Task.CompletedTask;
    }
}

internal sealed record IndexNowPayload(string Host, string Key, string KeyLocation, IReadOnlyList<string> UrlList);

[System.Text.Json.Serialization.JsonSourceGenerationOptions(System.Text.Json.JsonSerializerDefaults.Web)]
[System.Text.Json.Serialization.JsonSerializable(typeof(IndexNowPayload))]
internal sealed partial class IndexNowJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
