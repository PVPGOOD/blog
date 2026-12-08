using Microsoft.AspNetCore.Http;

namespace Blog.UnitTests;

public sealed class SessionCookieTests
{
    [Fact]
    public void Remember_me_writes_a_persistent_cookie()
    {
        var http = new DefaultHttpContext();
        Blog.Api.SessionCookie.Write(http, "token", DateTimeOffset.UtcNow.AddDays(30), persistent: true);
        Assert.Contains("expires=", http.Response.Headers.SetCookie.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Without_remember_me_the_cookie_ends_with_the_browser_session()
    {
        var http = new DefaultHttpContext();
        Blog.Api.SessionCookie.Write(http, "token", DateTimeOffset.UtcNow.AddHours(12), persistent: false);
        var header = http.Response.Headers.SetCookie.ToString();
        Assert.StartsWith("blog_session=token", header, StringComparison.Ordinal);
        Assert.DoesNotContain("expires=", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", header, StringComparison.OrdinalIgnoreCase);
    }
}
