using System.Net;
using System.Text;
using Blog.Modules.Content.Repository;

namespace Blog.UnitTests;

public class GitHubClientTests
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";
    private const string Token = "test-read-only-token";

    [Fact]
    public async Task Reads_a_branch_head_with_the_repository_token()
    {
        var client = new GitHubClient(new StubClientFactory(request =>
        {
            Assert.Equal("https://api.github.com/repos/owner/private-blog/branches/feature%2Fposts", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal(Token, request.Headers.Authorization?.Parameter);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$$"""{"commit":{"sha":"{{{Commit}}}"}}""", Encoding.UTF8, "application/json"),
            };
        }));

        Assert.Equal(Commit, await client.GetHeadAsync(Token, "owner", "private-blog", "feature/posts", CancellationToken.None));
    }

    [Fact]
    public async Task Downloads_the_private_archive_without_forwarding_the_repository_token()
    {
        const string downloadUrl = "https://codeload.github.com/owner/private-blog/legacy.tar.gz/abc?token=temporary";
        var archiveBytes = new byte[] { 1, 2, 3 };
        var client = new GitHubClient(new StubClientFactory(request =>
        {
            if (request.RequestUri!.Host == "api.github.com")
            {
                Assert.Equal($"/repos/owner/private-blog/tarball/{Commit}", request.RequestUri.AbsolutePath);
                Assert.Equal(Token, request.Headers.Authorization?.Parameter);
                return Redirect(downloadUrl);
            }

            Assert.Equal(downloadUrl, request.RequestUri.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archiveBytes) };
        }));

        Assert.Equal(archiveBytes, await client.DownloadArchiveAsync(Token, "owner", "private-blog", Commit, CancellationToken.None));
    }

    [Theory]
    [InlineData("https://codeload.github.com.example.test/archive")]
    [InlineData("http://codeload.github.com/archive")]
    [InlineData("https://codeload.github.com:8443/archive")]
    public async Task Rejects_untrusted_archive_redirects(string location)
    {
        var client = new GitHubClient(new StubClientFactory(request =>
        {
            Assert.Equal("api.github.com", request.RequestUri!.Host);
            return Redirect(location);
        }));

        var error = await Assert.ThrowsAsync<GitHubException>(
            () => client.DownloadArchiveAsync(Token, "owner", "private-blog", Commit, CancellationToken.None));
        Assert.Equal(502, error.Status);
    }

    private static HttpResponseMessage Redirect(string location)
        => new(HttpStatusCode.Found) { Headers = { Location = new Uri(location) } };

    private sealed class StubClientFactory(Func<HttpRequestMessage, HttpResponseMessage> respond) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            Assert.Equal(GitHubClient.HttpClientName, name);
            return new HttpClient(new StubHandler(respond));
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
