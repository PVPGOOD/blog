using System.Net;
using Blog.Modules.Links;
using Blog.Modules.Links.Contracts;

namespace Blog.UnitTests;

public sealed class LinkHealthTests
{
    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("1.1.1.1", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.0.0.5", false)]
    [InlineData("172.20.1.1", false)]
    [InlineData("192.168.2.162", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("::ffff:192.168.1.1", false)]
    [InlineData("2606:4700:4700::1111", true)]
    [InlineData("192.0.2.1", false)]
    [InlineData("203.0.113.5", false)]
    [InlineData("198.18.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("::", false)]
    [InlineData("::10.0.0.1", false)]
    [InlineData("64:ff9b::a00:1", false)]
    [InlineData("64:ff9b::808:808", true)]
    [InlineData("2002:c0a8:101::", false)]
    [InlineData("2002:808:808::", true)]
    [InlineData("2001:db8::1", false)]
    [InlineData("2001:0:4136:e378::1", false)]
    [InlineData("100::1", false)]
    [InlineData("ff02::1", false)]
    public void Health_checks_only_connect_to_public_addresses(string ip, bool expected)
        => Assert.Equal(expected, LinkHealthChecker.IsPublic(IPAddress.Parse(ip)));

    [Fact]
    public void Icon_candidates_prefer_touch_icons_then_largest_icon_then_favicon()
    {
        const string html = """
            <head>
              <link rel="stylesheet" href="/style.css">
              <link rel="icon" href="/favicon-16.png" sizes="16x16">
              <link rel='icon' type='image/png' sizes='32x32 96x96' href='img/favicon-96.png'>
              <link rel="mask-icon" href="/safari.svg">
              <link href="https://cdn.friend.example/touch.png?v=1&amp;x=2" rel="apple-touch-icon">
              <link rel="shortcut icon" href="http://friend.example/insecure.ico">
            </head>
            """;

        var candidates = LinkHealthChecker.IconCandidates(html, new Uri("https://friend.example/blog/")).Select(u => u.AbsoluteUri).ToList();

        Assert.Equal(
        [
            "https://cdn.friend.example/touch.png?v=1&x=2",
            "https://friend.example/blog/img/favicon-96.png",
            "https://friend.example/favicon-16.png",
            "https://friend.example/favicon.ico",
        ], candidates);
    }

    [Fact]
    public void Icon_candidates_honor_base_href_and_fall_back_to_favicon()
    {
        Assert.Equal(["https://friend.example/favicon.ico"],
            LinkHealthChecker.IconCandidates("<p>no icons</p>", new Uri("https://friend.example/a/b")).Select(u => u.AbsoluteUri));

        var withBase = LinkHealthChecker.IconCandidates("""<base href="https://static.friend.example/v2/"><link rel=icon href=logo.svg>""",
            new Uri("https://friend.example/")).First();
        Assert.Equal("https://static.friend.example/v2/logo.svg", withBase.AbsoluteUri);
    }

    [Theory]
    [InlineData("image/png", new byte[] { 1, 2, 3, 4 }, true)]
    [InlineData("application/octet-stream", new byte[] { 0x00, 0x00, 0x01, 0x00, 0x01 }, true)]
    [InlineData("application/octet-stream", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D }, true)]
    [InlineData("text/html", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D }, false)]
    [InlineData("text/plain", new byte[] { 0x3C, 0x68, 0x74, 0x6D, 0x6C }, false)]
    [InlineData("image/png", new byte[] { 1 }, false)]
    public void Only_real_images_are_accepted_as_site_icons(string contentType, byte[] body, bool expected)
        => Assert.Equal(expected, LinkHealthChecker.IsImage(contentType, body));

    [Theory]
    [InlineData("follow", "noopener")]
    [InlineData("nofollow", "noopener nofollow")]
    [InlineData("sponsored", "noopener sponsored")]
    [InlineData("ugc", "noopener ugc")]
    public void Anchor_rel_never_strips_the_referrer(string rel, string expected)
        => Assert.Equal(expected, LinkRels.AnchorRel(rel));

    [Theory]
    [InlineData("https://friend.example/", "https://friend.example/blog/", true)]
    [InlineData("http://friend.example", "https://www.friend.example/", true)]
    [InlineData("https://www.friend.example", "https://friend.example/", true)]
    [InlineData("https://friend.example", "https://blog.friend.example/", true)]
    [InlineData("https://blog.friend.example", "https://friend.example/", true)]
    [InlineData("https://friend.example", "https://parked-domains.example/lander", false)]
    [InlineData("https://friend.example", "https://notfriend.example/", false)]
    [InlineData("https://friend.example", "https://friend.example.evil.example/", false)]
    public void Redirects_to_another_site_are_detected(string expected, string actual, bool sameSite)
        => Assert.Equal(sameSite, LinkHealthChecker.SameSite(expected, actual));

    [Theory]
    [InlineData("image/PNG", new byte[] { 1, 2 }, "image/png")]
    [InlineData("image/vnd.microsoft.icon", new byte[] { 1, 2 }, "image/x-icon")]
    [InlineData("image/jpg", new byte[] { 1, 2 }, "image/jpeg")]
    [InlineData("application/octet-stream", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D }, "image/png")]
    [InlineData("application/octet-stream", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "image/jpeg")]
    [InlineData(null, new byte[] { 0x00, 0x00, 0x01, 0x00, 0x01 }, "image/x-icon")]
    [InlineData("text/plain", new byte[] { 0x3C, 0x73, 0x76, 0x67, 0x3E }, "image/svg+xml")]
    [InlineData("text/plain", new byte[] { 0x68, 0x69 }, null)]
    public void Cached_avatars_get_a_normalized_content_type(string? header, byte[] body, string? expected)
        => Assert.Equal(expected, LinkHealthChecker.ImageContentType(header, body));

    [Fact]
    public void Approved_links_are_suspended_when_redirected_elsewhere_or_repeatedly_unreachable()
    {
        var ok = new LinkHealthResult(200, null, null, "https://www.friend.example/");
        var moved = new LinkHealthResult(200, null, null, "https://parked.example/lander?x=1");
        var down = new LinkHealthResult(0, "无法连接");

        Assert.Null(LinksService.SuspensionReason("https://friend.example", ok, 0, null));
        Assert.Equal("跳转到其他网站：parked.example", LinksService.SuspensionReason("https://friend.example", moved, 0, null));
        Assert.Null(LinksService.SuspensionReason("https://friend.example", down, LinksService.SuspendAfterFailures - 1, "无法连接"));
        Assert.StartsWith("连续 3 次无法访问", LinksService.SuspensionReason("https://friend.example", down, 3, "无法连接"));
    }

    [Fact]
    public void Suspension_is_raised_once_and_lifted_automatically()
    {
        var now = DateTimeOffset.Parse("2026-09-16T00:00:00Z");
        var link = new Link { Name = "朋友", Url = "https://friend.example", Status = LinkStatus.Approved };

        link.UpdateSuspension("跳转到其他网站：parked.example", now);
        link.UpdateSuspension("跳转到其他网站：parked.example", now.AddDays(1));
        Assert.Equal(now, link.Suspension!.At);
        Assert.Single(link.DequeueEvents());

        link.UpdateSuspension(null, now.AddDays(2));
        Assert.Null(link.Suspension);
        Assert.Equal("restore", Assert.IsType<LinkChanged>(Assert.Single(link.DequeueEvents())).ChangeAction);

        var pending = new Link { Name = "申请中", Url = "https://new.example", Status = LinkStatus.Pending };
        pending.UpdateSuspension("连续 3 次无法访问：超时", now);
        Assert.Null(pending.Suspension);
        Assert.Empty(pending.DequeueEvents());
    }
}
