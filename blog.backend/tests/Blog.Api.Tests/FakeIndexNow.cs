using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Blog.Api.Tests;

/// <summary>
/// 进程内的 IndexNow 与站点：记录推送请求，并模拟公网上的 /indexnow-key.txt（内容为 <see cref="PublishedKey"/>）。
/// </summary>
public sealed class FakeIndexNow : HttpMessageHandler
{
    /// <summary>收到的推送（请求体）。</summary>
    public ConcurrentQueue<JsonElement> Submissions { get; } = new();

    /// <summary>站点上密钥文件的内容；null 表示 404。</summary>
    public string? PublishedKey { get; set; }

    /// <summary>推送返回的状态码。</summary>
    public HttpStatusCode SubmitStatus { get; set; } = HttpStatusCode.OK;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        if (request.Method == HttpMethod.Post && uri.Host == "api.indexnow.org")
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Submissions.Enqueue(JsonDocument.Parse(body).RootElement.Clone());
            return new HttpResponseMessage(SubmitStatus);
        }
        if (request.Method == HttpMethod.Get && uri.AbsolutePath == "/indexnow-key.txt")
        {
            return PublishedKey is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(PublishedKey + "\n", Encoding.UTF8, "text/plain") };
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}
