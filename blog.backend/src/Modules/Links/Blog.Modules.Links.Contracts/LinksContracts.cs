using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Results;

namespace Blog.Modules.Links.Contracts;

public static class LinksPermissions
{
    public const string Manage = "links.manage";
}

public enum LinkStatus { Pending, Approved, Rejected }

/// <summary>
/// 友链的 rel 属性（Google / Bing 链接标注规范）：
///   follow     正常关注：人工审核过、愿意推荐的友站（输出 rel="noopener"）
///   nofollow   不为对方背书
///   sponsored  赞助、付费或交换条件换来的链接
///   ugc        用户提交、未经审核的内容
/// </summary>
public static class LinkRels
{
    public const string Follow = "follow";
    public const string Nofollow = "nofollow";
    public const string Sponsored = "sponsored";
    public const string Ugc = "ugc";

    public static readonly IReadOnlyList<string> All = [Follow, Nofollow, Sponsored, Ugc];

    /// <summary>页面上 &lt;a&gt; 的 rel 值：始终 noopener（不带 noreferrer，对方统计里能看到来源），非 follow 时追加标注</summary>
    public static string AnchorRel(string rel) => rel == Follow ? "noopener" : $"noopener {rel}";
}

public enum LinkAction { Approve, Reject }

public sealed record PublicLink(Guid Id, string Name, string Url, string? Description, string? AvatarUrl, Guid? GroupId, int SortOrder, string Rel);

/// <summary>
/// 最近一次检查：Status 为对方网站 HTTP 状态码（0 = 无法访问）；FinalUrl 为跟随重定向后实际到达的地址；
/// ConsecutiveFailures 为连续无法访问的次数（可访问时归零）。
/// </summary>
public sealed record LinkHealthView(int Status, string? Error, DateTimeOffset CheckedAt, string? FinalUrl = null, int ConsecutiveFailures = 0);

/// <summary>
/// 自动隐藏：已通过的友链跳转到其他网站，或连续多次无法访问时，前台不再展示；恢复正常后自动重新展示。
/// 对方换了域名时，在后台把网址改成新地址即可。
/// </summary>
public sealed record LinkSuspension(DateTimeOffset At, string Reason);

public sealed record LinkGroupView(Guid Id, string Name, string? Description, string? CoverImageUrl, int SortOrder, int LinkCount, long Version);

/// <summary>公开目录。ApplyEnabled 为 false 时前台不展示申请入口，申请接口也会拒绝。</summary>
public sealed record PublicLinksDirectory(IReadOnlyList<LinkGroupView> Groups, IReadOnlyList<PublicLink> Links, bool ApplyEnabled);

/// <summary>友链设置（后台友链页管理）。</summary>
public sealed record LinkSettings(bool ApplyEnabled);

public sealed record AdminLink(
    Guid Id,
    string Name,
    string Url,
    string? Description,
    string? AvatarUrl,
    Guid? GroupId,
    LinkStatus Status,
    string? ContactEmail,
    string? ApplyMessage,
    int SortOrder,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ApprovedAt,
    IReadOnlyList<LinkAction> AllowedActions,
    long Version,
    string Rel,
    LinkHealthView? Health,
    /// <summary>健康检查时自动识别的对方站点图标；AvatarUrl 为空时用它作头像来源</summary>
    string? SiteIconUrl,
    /// <summary>自动隐藏的原因；null 表示正常展示</summary>
    LinkSuspension? Suspension = null,
    /// <summary>缓存到本站的头像（/media/...）；前台只展示缓存后的头像，不直接引用外站图片</summary>
    string? CachedAvatarUrl = null);

public sealed record ApplyLinkCommand(string Name, string Url, string? Description, string? AvatarUrl, string? ContactEmail, string? Message);

public sealed record UpsertLinkCommand(string Name, string Url, string? Description, string? AvatarUrl, Guid? GroupId, int SortOrder, string? ContactEmail,
    string? Rel = null);

public sealed record UpsertLinkGroupCommand(string Name, string? Description, string? CoverImageUrl, int SortOrder);

public interface ILinksService
{
    Task<Result<AdminLink>> ApplyAsync(ApplyLinkCommand command, CancellationToken ct);
    Task<Result<AdminLink>> CreateAsync(UpsertLinkCommand command, CancellationToken ct);
    Task<Result<AdminLink>> UpdateAsync(Guid id, long? expectedVersion, UpsertLinkCommand command, CancellationToken ct);
    Task<Result<AdminLink>> ApplyActionAsync(Guid id, LinkAction action, CancellationToken ct);
    Task<Result> DeleteAsync(Guid id, CancellationToken ct);

    /// <summary>立即检查友链：是否可访问、是否跳转到其他网站、识别并缓存头像；已通过的友链会按结果自动隐藏或恢复</summary>
    Task<Result<AdminLink>> CheckAsync(Guid id, CancellationToken ct);

    Task<Result<LinkGroupView>> CreateGroupAsync(UpsertLinkGroupCommand command, CancellationToken ct);
    Task<Result<LinkGroupView>> UpdateGroupAsync(Guid id, long? expectedVersion, UpsertLinkGroupCommand command, CancellationToken ct);
    Task<Result> DeleteGroupAsync(Guid id, CancellationToken ct);

    Task<LinkSettings> UpdateSettingsAsync(LinkSettings settings, CancellationToken ct);
}

public interface ILinkQueries
{
    Task<PublicLinksDirectory> PublicDirectoryAsync(CancellationToken ct);
    Task<IReadOnlyList<AdminLink>> AdminListAsync(LinkStatus? status, CancellationToken ct);
    Task<IReadOnlyList<LinkGroupView>> AdminGroupsAsync(CancellationToken ct);
    Task<int> PendingCountAsync(CancellationToken ct);
    Task<LinkSettings> SettingsAsync(CancellationToken ct);
}

public sealed record LinkChanged(Guid LinkId, string Name, string ChangeAction) : IAuditableEvent
{
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public string Action => $"link.{ChangeAction}";
    public string TargetType => "link";
    public string TargetId => LinkId.ToString();
    public string? Summary => Name;
}
