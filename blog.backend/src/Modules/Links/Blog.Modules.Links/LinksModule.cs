using System.Runtime.CompilerServices;
using Blog.BuildingBlocks.Context;
using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Events;
using Blog.BuildingBlocks.Jobs;
using Blog.BuildingBlocks.Modules;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Results;
using Blog.BuildingBlocks.Text;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Links.Contracts;
using Blog.Modules.Site.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Blog.Modules.Links;

public sealed class LinksModule : IModule
{
    public string Name => "links";

    public IReadOnlyList<PermissionDefinition> Permissions { get; } =
    [
        new(LinksPermissions.Manage, "管理友链与分组、审批申请"),
    ];

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleSchema(configuration, "links", typeof(LinksModule).Assembly);
        services.AddScoped<LinksRepository>();
        services.AddScoped<ILinksService, LinksService>();
        services.AddScoped<ILinkQueries, LinkQueries>();
        services.AddScoped<ISeoSource, LinksSeoSource>();
        services.AddScoped<IMediaAssetReferences, LinkAvatarReferences>();
        services.AddSingleton<LinkHealthChecker>();
        services.AddSingleton<LinkCheckQueue>();
        if (configuration.GetValue("Jobs:Enabled", true))
            services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<LinkCheckQueue>());
        services.AddScheduledJob<LinkHealthJob>();
    }
}

// ───────────── 领域 ─────────────

internal sealed class Link : AggregateRoot, IVersioned, ISoftDeletable
{
    private static readonly StateMachine<LinkStatus, LinkAction> Review = new StateMachine<LinkStatus, LinkAction>("links.invalid-transition")
        .Permit([LinkStatus.Pending, LinkStatus.Rejected], LinkAction.Approve, LinkStatus.Approved)
        .Permit([LinkStatus.Pending, LinkStatus.Approved], LinkAction.Reject, LinkStatus.Rejected);

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? AvatarUrl { get; set; }
    public Guid? GroupId { get; set; }
    public LinkStatus Status { get; set; } = LinkStatus.Pending;
    public string? ContactEmail { get; set; }
    public string? ApplyMessage { get; set; }
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public long Version { get; set; }
    public string Rel { get; set; } = LinkRels.Follow;
    /// <summary>健康检查时自动识别的对方站点图标（未手动填写头像时公开展示）</summary>
    public string? SiteIconUrl { get; set; }

    /// <summary>头像来源：手动填写优先，其次自动识别的站点图标（只用于下载缓存，不直接展示）</summary>
    public string? AvatarSourceUrl => AvatarUrl ?? SiteIconUrl;

    /// <summary>缓存到本站的头像（/media/...）与缓存来源</summary>
    public string? CachedAvatarUrl { get; set; }
    public string? CachedAvatarSource { get; set; }

    public DateTimeOffset? SuspendedAt { get; set; }
    public string? SuspendedReason { get; set; }
    public LinkSuspension? Suspension => SuspendedAt is { } at ? new LinkSuspension(at, SuspendedReason ?? string.Empty) : null;

    /// <summary>健康检查结果（由检查任务单独写入，不参与版本号）</summary>
    public LinkHealthView? Health { get; set; }

    public IReadOnlyList<LinkAction> AllowedActions => Review.AllowedActions(Status);

    public Result Apply(LinkAction action, DateTimeOffset now)
    {
        var next = Review.Fire(Status, action);
        if (!next.IsSuccess) return next.Error!;
        Status = next.Value;
        if (Status == LinkStatus.Approved) ApprovedAt ??= now;
        Raise(new LinkChanged(Id, Name, action == LinkAction.Approve ? "approve" : "reject"));
        return Result.Ok();
    }

    public void Touch(string change) => Raise(new LinkChanged(Id, Name, change));

    /// <summary>
    /// 按检查结果自动隐藏或恢复：只作用于已通过的友链（待审核、已拒绝的清除隐藏状态）。
    /// reason 为 null 表示一切正常。
    /// </summary>
    public void UpdateSuspension(string? reason, DateTimeOffset now)
    {
        if (Status != LinkStatus.Approved) reason = null;

        if (reason is null)
        {
            if (SuspendedAt is null) return;
            SuspendedAt = null;
            SuspendedReason = null;
            Raise(new LinkChanged(Id, Name, "restore"));
            return;
        }

        SuspendedReason = reason.Length <= 200 ? reason : reason[..200];
        if (SuspendedAt is not null) return;
        SuspendedAt = now;
        Raise(new LinkChanged(Id, Name, "suspend"));
    }
}

internal sealed class LinkGroup : IVersioned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? CoverImageUrl { get; set; }
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public long Version { get; set; }
}

// ───────────── 持久化 ─────────────

internal sealed class LinksRepository(SqlDatabase db, IEventPublisher events)
{
    private const string InsertColumns =
        "id, name, url, description, avatar_url, group_id, status, contact_email, apply_message, sort_order, created_at, approved_at, deleted_at, version, rel";
    public const string LinkColumns = InsertColumns +
        ", check_status, checked_at, check_error, site_icon_url, check_final_url, check_failures, suspended_at, suspended_reason, avatar_cached_url, avatar_cached_source";
    private const string GroupColumns = "id, name, description, cover_image_url, sort_order, created_at, updated_at, version";

    /// <summary>友链设置：links.settings 只有一行（迁移时写入）；缺失时按默认值（接受申请）。</summary>
    public static async Task<LinkSettings> GetSettingsAsync(SqlDatabase db, CancellationToken ct)
        => new(await db.ScalarAsync<bool?>("SELECT apply_enabled FROM links.settings WHERE id = 1", ct) ?? true);

    public Task<LinkSettings> GetSettingsAsync(CancellationToken ct) => GetSettingsAsync(db, ct);

    public Task SaveSettingsAsync(LinkSettings settings, DateTimeOffset now, CancellationToken ct)
        => db.ExecuteAsync("UPDATE links.settings SET apply_enabled = @apply_enabled, updated_at = @updated_at WHERE id = 1", ct,
            p => p.Add("apply_enabled", settings.ApplyEnabled).Add("updated_at", now));

    /// <summary>未删除的友链（软删除的视为不存在）。</summary>
    public Task<Link?> GetAsync(Guid id, CancellationToken ct)
        => db.QueryFirstAsync($"SELECT {LinkColumns} FROM links.links WHERE id = @id AND deleted_at IS NULL", MapLink, ct, p => p.Add("id", id));

    public async Task<bool> UrlTakenAsync(string url, Guid? exceptId, CancellationToken ct)
        => await db.ScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM links.links WHERE url = @url AND deleted_at IS NULL AND (@except_id IS NULL OR id <> @except_id))",
            ct, p => p.Add("url", url).Add("except_id", exceptId));

    public async Task InsertAsync(Link l, CancellationToken ct)
    {
        l.Version = 1;
        await db.ExecuteAsync($"""
            INSERT INTO links.links ({InsertColumns})
            VALUES (@id, @name, @url, @description, @avatar_url, @group_id, @status, @contact_email, @apply_message, @sort_order, @created_at, @approved_at, @deleted_at, @version, @rel)
            """, ct, p => BindLink(p, l).Add("version", l.Version));
        await events.PublishAsync(l.DequeueEvents(), ct);
    }

    /// <summary>乐观并发更新：版本号不匹配（被他人修改）返回 false。</summary>
    public async Task<bool> UpdateAsync(Link l, CancellationToken ct)
    {
        var affected = await db.ExecuteAsync("""
            UPDATE links.links SET
                name = @name, url = @url, description = @description, avatar_url = @avatar_url, group_id = @group_id, status = @status,
                contact_email = @contact_email, apply_message = @apply_message, sort_order = @sort_order, created_at = @created_at,
                approved_at = @approved_at, deleted_at = @deleted_at, rel = @rel, version = version + 1
            WHERE id = @id AND version = @version
            """, ct, p => BindLink(p, l).Add("version", l.Version));
        if (affected == 0) return false;
        l.Version++;
        await events.PublishAsync(l.DequeueEvents(), ct);
        return true;
    }

    /// <summary>
    /// 写入检查结果（状态、站点图标、自动隐藏、头像缓存）；不改版本号，避免与后台正在进行的编辑冲突。
    /// 提交后发布自动隐藏 / 恢复事件（审计）。
    /// </summary>
    public async Task SaveHealthAsync(Link l, CancellationToken ct)
    {
        var health = l.Health!;
        await db.ExecuteAsync("""
            UPDATE links.links SET check_status = @status, checked_at = @checked_at, check_error = @error, site_icon_url = @site_icon_url,
                check_final_url = @final_url, check_failures = @failures, suspended_at = @suspended_at, suspended_reason = @suspended_reason,
                avatar_cached_url = @avatar_cached_url, avatar_cached_source = @avatar_cached_source
            WHERE id = @id
            """, ct, p => p.Add("id", l.Id).Add("status", health.Status).Add("checked_at", health.CheckedAt).Add("error", health.Error)
            .Add("site_icon_url", l.SiteIconUrl).Add("final_url", health.FinalUrl).Add("failures", health.ConsecutiveFailures)
            .Add("suspended_at", l.SuspendedAt).Add("suspended_reason", l.SuspendedReason)
            .Add("avatar_cached_url", l.CachedAvatarUrl).Add("avatar_cached_source", l.CachedAvatarSource));
        await events.PublishAsync(l.DequeueEvents(), ct);
    }

    /// <summary>仍在使用的缓存头像（图片清理任务不会删除它们）。</summary>
    public Task<List<string>> CachedAvatarUrlsAsync(CancellationToken ct)
        => db.QueryAsync("SELECT avatar_cached_url FROM links.links WHERE deleted_at IS NULL AND avatar_cached_url IS NOT NULL",
            r => r.GetString(0), ct);

    public Task<LinkGroup?> GetGroupAsync(Guid id, CancellationToken ct)
        => db.QueryFirstAsync($"SELECT {GroupColumns} FROM links.groups WHERE id = @id", MapGroup, ct, p => p.Add("id", id));

    public Task<bool> GroupExistsAsync(Guid id, CancellationToken ct)
        => db.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM links.groups WHERE id = @id)", ct, p => p.Add("id", id));

    public Task InsertGroupAsync(LinkGroup g, CancellationToken ct)
    {
        g.Version = 1;
        return db.ExecuteAsync($"""
            INSERT INTO links.groups ({GroupColumns})
            VALUES (@id, @name, @description, @cover_image_url, @sort_order, @created_at, @updated_at, @version)
            """, ct, p => BindGroup(p, g).Add("version", g.Version));
    }

    public async Task<bool> UpdateGroupAsync(LinkGroup g, CancellationToken ct)
    {
        var affected = await db.ExecuteAsync("""
            UPDATE links.groups SET
                name = @name, description = @description, cover_image_url = @cover_image_url, sort_order = @sort_order,
                created_at = @created_at, updated_at = @updated_at, version = version + 1
            WHERE id = @id AND version = @version
            """, ct, p => BindGroup(p, g).Add("version", g.Version));
        if (affected == 0) return false;
        g.Version++;
        return true;
    }

    /// <summary>删除分组；外键 ON DELETE SET NULL 会把组内友链改为未分组。</summary>
    public Task DeleteGroupAsync(Guid id, CancellationToken ct)
        => db.ExecuteAsync("DELETE FROM links.groups WHERE id = @id", ct, p => p.Add("id", id));

    public Task<int> CountInGroupAsync(Guid groupId, CancellationToken ct)
        => db.ScalarAsync<int>("SELECT count(*) FROM links.links WHERE group_id = @group_id AND deleted_at IS NULL", ct, p => p.Add("group_id", groupId));

    public static Link MapLink(NpgsqlDataReader r) => new()
    {
        Id = r.Uuid("id"),
        Name = r.Str("name"),
        Url = r.Str("url"),
        Description = r.StrN("description"),
        AvatarUrl = r.StrN("avatar_url"),
        GroupId = r.UuidN("group_id"),
        Status = r.Enum<LinkStatus>("status"),
        ContactEmail = r.StrN("contact_email"),
        ApplyMessage = r.StrN("apply_message"),
        SortOrder = r.Int("sort_order"),
        CreatedAt = r.Time("created_at"),
        ApprovedAt = r.TimeN("approved_at"),
        DeletedAt = r.TimeN("deleted_at"),
        Version = r.Long("version"),
        Rel = r.Str("rel"),
        SiteIconUrl = r.StrN("site_icon_url"),
        Health = r.TimeN("checked_at") is { } checkedAt
            ? new LinkHealthView(r.IntN("check_status") ?? 0, r.StrN("check_error"), checkedAt, r.StrN("check_final_url"), r.Int("check_failures"))
            : null,
        SuspendedAt = r.TimeN("suspended_at"),
        SuspendedReason = r.StrN("suspended_reason"),
        CachedAvatarUrl = r.StrN("avatar_cached_url"),
        CachedAvatarSource = r.StrN("avatar_cached_source"),
    };

    public static LinkGroup MapGroup(NpgsqlDataReader r) => new()
    {
        Id = r.Uuid("id"),
        Name = r.Str("name"),
        Description = r.StrN("description"),
        CoverImageUrl = r.StrN("cover_image_url"),
        SortOrder = r.Int("sort_order"),
        CreatedAt = r.Time("created_at"),
        UpdatedAt = r.Time("updated_at"),
        Version = r.Long("version"),
    };

    private static SqlParams BindLink(SqlParams p, Link l) => p
        .Add("id", l.Id).Add("name", l.Name).Add("url", l.Url).Add("description", l.Description).Add("avatar_url", l.AvatarUrl)
        .Add("group_id", l.GroupId).Add("status", l.Status.ToString()).Add("contact_email", l.ContactEmail).Add("apply_message", l.ApplyMessage)
        .Add("sort_order", l.SortOrder).Add("created_at", l.CreatedAt).Add("approved_at", l.ApprovedAt).Add("deleted_at", l.DeletedAt)
        .Add("rel", l.Rel);

    private static SqlParams BindGroup(SqlParams p, LinkGroup g) => p
        .Add("id", g.Id).Add("name", g.Name).Add("description", g.Description).Add("cover_image_url", g.CoverImageUrl)
        .Add("sort_order", g.SortOrder).Add("created_at", g.CreatedAt).Add("updated_at", g.UpdatedAt);
}

// ───────────── 应用服务 ─────────────

internal sealed class LinksService(
    LinksRepository repo,
    IRequestContext context,
    TimeProvider clock,
    LinkHealthChecker checker,
    LinkCheckQueue checkQueue,
    IMediaAssetStore mediaAssets) : ILinksService
{
    /// <summary>已通过的友链连续这么多次（定时任务每天一次）无法访问时自动隐藏。</summary>
    public const int SuspendAfterFailures = 3;

    public async Task<Result<AdminLink>> ApplyAsync(ApplyLinkCommand command, CancellationToken ct)
    {
        if (!(await repo.GetSettingsAsync(ct)).ApplyEnabled)
            return Error.Forbidden("links.apply-disabled", "Link applications are currently closed.");

        var validation = Validate(command.Name, command.Url, command.Description, command.AvatarUrl, command.ContactEmail);
        if (validation is not null) return validation;
        if (command.Message is { Length: > 1000 }) return Error.Validation("links.invalid-message", "Message must be at most 1000 characters.");

        var url = command.Url.Trim();
        if (await repo.UrlTakenAsync(url, null, ct)) return Error.Conflict("links.duplicate-url", "This site has already been submitted.");

        var link = new Link
        {
            Name = command.Name.Trim(),
            Url = url,
            Description = Blank(command.Description),
            AvatarUrl = Blank(command.AvatarUrl),
            ContactEmail = Blank(command.ContactEmail),
            ApplyMessage = Blank(command.Message),
            Status = LinkStatus.Pending,
            CreatedAt = clock.GetUtcNow(),
        };
        link.Touch(context.Moderation == ModerationVerdict.Review ? "apply-flagged" : "apply");
        await repo.InsertAsync(link, ct);
        checkQueue.Enqueue(link.Id);
        return LinkMapper.ToAdmin(link);
    }

    public async Task<Result<AdminLink>> CreateAsync(UpsertLinkCommand command, CancellationToken ct)
    {
        var error = await ValidateUpsertAsync(command, null, ct);
        if (error is not null) return error;

        var now = clock.GetUtcNow();
        var link = new Link { Status = LinkStatus.Approved, CreatedAt = now, ApprovedAt = now };
        Map(link, command);
        link.Touch("create");
        await repo.InsertAsync(link, ct);
        checkQueue.Enqueue(link.Id);
        return LinkMapper.ToAdmin(link);
    }

    public async Task<Result<AdminLink>> UpdateAsync(Guid id, long? expectedVersion, UpsertLinkCommand command, CancellationToken ct)
    {
        var link = await repo.GetAsync(id, ct);
        if (link is null) return NotFound();
        if (expectedVersion is { } v && v != link.Version) return Error.VersionMismatch();

        var error = await ValidateUpsertAsync(command, id, ct);
        if (error is not null) return error;

        var previousUrl = link.Url;
        Map(link, command);
        link.Touch("update");
        if (!await repo.UpdateAsync(link, ct)) return Error.VersionMismatch();
        if (previousUrl != link.Url) checkQueue.Enqueue(link.Id);
        return LinkMapper.ToAdmin(link);
    }

    public async Task<Result<AdminLink>> ApplyActionAsync(Guid id, LinkAction action, CancellationToken ct)
    {
        var link = await repo.GetAsync(id, ct);
        if (link is null) return NotFound();
        var result = link.Apply(action, clock.GetUtcNow());
        if (!result.IsSuccess) return result.Error!;
        if (!await repo.UpdateAsync(link, ct)) return Error.VersionMismatch();
        // 通过时立即检查一次：缓存头像、确认没有跳转到其他网站
        if (action == LinkAction.Approve) checkQueue.Enqueue(link.Id);
        return LinkMapper.ToAdmin(link);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct)
    {
        var link = await repo.GetAsync(id, ct);
        if (link is null) return NotFound();
        link.DeletedAt = clock.GetUtcNow();
        link.Touch("delete");
        return await repo.UpdateAsync(link, ct) ? Result.Ok() : Error.VersionMismatch();
    }

    public async Task<Result<AdminLink>> CheckAsync(Guid id, CancellationToken ct)
    {
        var link = await repo.GetAsync(id, ct);
        if (link is null) return NotFound();

        var now = clock.GetUtcNow();
        var result = await checker.CheckAsync(link.Url, ct);
        var reachable = result.SiteReachable;
        var error = result.Error ?? (reachable ? null : LinkHealthChecker.DescribeStatus(result.Status, null));
        var failures = reachable ? 0 : (link.Health?.ConsecutiveFailures ?? 0) + 1;
        link.Health = new LinkHealthView(result.Status, error, now, result.FinalUrl, failures);
        if (reachable) link.SiteIconUrl = result.IconUrl;

        link.UpdateSuspension(SuspensionReason(link.Url, result, failures, error), now);
        await RefreshCachedAvatarAsync(link, ct);

        await repo.SaveHealthAsync(link, ct);
        return LinkMapper.ToAdmin(link);
    }

    /// <summary>自动隐藏的原因：跳转到其他网站，或连续多次无法访问；正常时返回 null。</summary>
    internal static string? SuspensionReason(string url, LinkHealthResult result, int failures, string? error)
    {
        if (result.SiteReachable)
        {
            return result.FinalUrl is { } final && !LinkHealthChecker.SameSite(url, final)
                ? $"跳转到其他网站：{LinkHealthChecker.BareHost(new Uri(final))}"
                : null;
        }
        return failures >= SuspendAfterFailures ? $"连续 {failures} 次无法访问：{error}" : null;
    }

    /// <summary>
    /// 把头像（手动填写的优先，其次识别到的站点图标）下载到本站图片库。每次检查都重新下载，对方换了头像也能跟上；
    /// 下载失败时，来源没变就保留旧缓存，来源变了则清空（前台显示首字母头像，不热链外站图片）。
    /// </summary>
    private async Task RefreshCachedAvatarAsync(Link link, CancellationToken ct)
    {
        var source = link.AvatarSourceUrl;
        if (source is null)
        {
            link.CachedAvatarUrl = null;
            link.CachedAvatarSource = null;
            return;
        }

        var image = await checker.DownloadImageAsync(source, ct);
        var stored = image is null ? null : await mediaAssets.StoreAsync(image.Data, image.ContentType, ct);
        if (stored is not null)
        {
            link.CachedAvatarUrl = stored;
            link.CachedAvatarSource = source;
        }
        else if (source != link.CachedAvatarSource)
        {
            link.CachedAvatarUrl = null;
            link.CachedAvatarSource = null;
        }
    }

    public async Task<Result<LinkGroupView>> CreateGroupAsync(UpsertLinkGroupCommand command, CancellationToken ct)
    {
        var error = ValidateGroup(command);
        if (error is not null) return error;
        var now = clock.GetUtcNow();
        var group = new LinkGroup { CreatedAt = now };
        MapGroup(group, command, now);
        await repo.InsertGroupAsync(group, ct);
        return LinkMapper.ToGroup(group, 0);
    }

    public async Task<Result<LinkGroupView>> UpdateGroupAsync(Guid id, long? expectedVersion, UpsertLinkGroupCommand command, CancellationToken ct)
    {
        var group = await repo.GetGroupAsync(id, ct);
        if (group is null) return Error.NotFound("links.group-not-found", "Group not found.");
        if (expectedVersion is { } v && v != group.Version) return Error.VersionMismatch();
        var error = ValidateGroup(command);
        if (error is not null) return error;
        MapGroup(group, command, clock.GetUtcNow());
        if (!await repo.UpdateGroupAsync(group, ct)) return Error.VersionMismatch();
        return LinkMapper.ToGroup(group, await repo.CountInGroupAsync(id, ct));
    }

    public async Task<Result> DeleteGroupAsync(Guid id, CancellationToken ct)
    {
        if (!await repo.GroupExistsAsync(id, ct)) return Error.NotFound("links.group-not-found", "Group not found.");
        await repo.DeleteGroupAsync(id, ct);
        return Result.Ok();
    }

    public async Task<LinkSettings> UpdateSettingsAsync(LinkSettings settings, CancellationToken ct)
    {
        await repo.SaveSettingsAsync(settings, clock.GetUtcNow(), ct);
        return settings;
    }

    private async Task<Error?> ValidateUpsertAsync(UpsertLinkCommand command, Guid? id, CancellationToken ct)
    {
        var validation = Validate(command.Name, command.Url, command.Description, command.AvatarUrl, command.ContactEmail);
        if (validation is not null) return validation;
        if (command.Rel is not null && !LinkRels.All.Contains(command.Rel)) return Error.Validation("links.invalid-rel", "Rel must be follow, nofollow, sponsored or ugc.");
        if (await repo.UrlTakenAsync(command.Url.Trim(), id, ct)) return Error.Conflict("links.duplicate-url", "Another link already uses this URL.");
        if (command.GroupId is { } gid && !await repo.GroupExistsAsync(gid, ct)) return Error.Validation("links.group-not-found", "Group not found.");
        return null;
    }

    private static Error? Validate(string name, string url, string? description, string? avatarUrl, string? email)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 80) return Error.Validation("links.invalid-name", "Name must be 1-80 characters.");
        if (!SafeUrl.IsHttpUrl(url) || url.Length > 512) return Error.Validation("links.invalid-url", "URL must be an http(s) URL.");
        if (description is { Length: > 500 }) return Error.Validation("links.invalid-description", "Description must be at most 500 characters.");
        if (!string.IsNullOrWhiteSpace(avatarUrl) && !SafeUrl.IsHttpUrl(avatarUrl)) return Error.Validation("links.invalid-avatar", "Avatar must be an http(s) URL.");
        if (!string.IsNullOrWhiteSpace(email) && !System.Net.Mail.MailAddress.TryCreate(email.Trim(), out _)) return Error.Validation("links.invalid-email", "Email is invalid.");
        return null;
    }

    private static Error? ValidateGroup(UpsertLinkGroupCommand command)
    {
        if (string.IsNullOrWhiteSpace(command.Name) || command.Name.Trim().Length > 60) return Error.Validation("links.invalid-group-name", "Name must be 1-60 characters.");
        if (!string.IsNullOrWhiteSpace(command.CoverImageUrl) && !SafeUrl.IsHttpUrl(command.CoverImageUrl)) return Error.Validation("links.invalid-cover", "Cover must be an http(s) URL.");
        return null;
    }

    private static void Map(Link link, UpsertLinkCommand c)
    {
        link.Name = c.Name.Trim();
        link.Url = c.Url.Trim();
        link.Description = Blank(c.Description);
        link.AvatarUrl = Blank(c.AvatarUrl);
        link.GroupId = c.GroupId;
        link.SortOrder = c.SortOrder;
        link.ContactEmail = Blank(c.ContactEmail);
        link.Rel = c.Rel ?? link.Rel;
    }

    private static void MapGroup(LinkGroup g, UpsertLinkGroupCommand c, DateTimeOffset now)
    {
        g.Name = c.Name.Trim();
        g.Description = Blank(c.Description);
        g.CoverImageUrl = Blank(c.CoverImageUrl);
        g.SortOrder = c.SortOrder;
        g.UpdatedAt = now;
    }

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
    private static Error NotFound() => Error.NotFound("links.not-found", "Link not found.");
}

internal sealed class LinkQueries(SqlDatabase db) : ILinkQueries
{
    private const string LinkColumns = LinksRepository.LinkColumns;

    public async Task<PublicLinksDirectory> PublicDirectoryAsync(CancellationToken ct)
    {
        var links = await db.QueryAsync($"""
            SELECT {LinkColumns} FROM links.links
            WHERE status = 'Approved' AND deleted_at IS NULL AND suspended_at IS NULL
            ORDER BY sort_order, name
            """, LinksRepository.MapLink, ct);
        var groups = await ListGroupsAsync(ct);
        var counts = links.Where(l => l.GroupId is not null).GroupBy(l => l.GroupId!.Value).ToDictionary(g => g.Key, g => g.Count());

        return new PublicLinksDirectory(
            groups.Select(g => LinkMapper.ToGroup(g, counts.GetValueOrDefault(g.Id))).ToList(),
            links.Select(l => new PublicLink(l.Id, l.Name, l.Url, l.Description, l.CachedAvatarUrl, l.GroupId, l.SortOrder, l.Rel)).ToList(),
            (await LinksRepository.GetSettingsAsync(db, ct)).ApplyEnabled);
    }

    public async Task<IReadOnlyList<AdminLink>> AdminListAsync(LinkStatus? status, CancellationToken ct)
    {
        var filter = new SqlFilter()
            .Where("deleted_at IS NULL")
            .When(status is not null, "status = @status", p => p.Add("status", status.ToString()));
        var links = await db.QueryAsync($"SELECT {LinkColumns} FROM links.links {filter.Sql} ORDER BY created_at DESC, id",
            LinksRepository.MapLink, ct, filter.Apply);
        return links.Select(LinkMapper.ToAdmin).ToList();
    }

    public async Task<IReadOnlyList<LinkGroupView>> AdminGroupsAsync(CancellationToken ct)
    {
        var groups = await ListGroupsAsync(ct);
        var counts = (await db.QueryAsync("""
                SELECT group_id, count(*) AS count FROM links.links
                WHERE group_id IS NOT NULL AND deleted_at IS NULL
                GROUP BY group_id
                """, r => (Id: r.Uuid("group_id"), Count: (int)r.Long("count")), ct))
            .ToDictionary(x => x.Id, x => x.Count);
        return groups.Select(g => LinkMapper.ToGroup(g, counts.GetValueOrDefault(g.Id))).ToList();
    }

    public Task<int> PendingCountAsync(CancellationToken ct)
        => db.ScalarAsync<int>("SELECT count(*) FROM links.links WHERE status = 'Pending' AND deleted_at IS NULL", ct);

    public Task<LinkSettings> SettingsAsync(CancellationToken ct) => LinksRepository.GetSettingsAsync(db, ct);

    private Task<List<LinkGroup>> ListGroupsAsync(CancellationToken ct)
        => db.QueryAsync("SELECT id, name, description, cover_image_url, sort_order, created_at, updated_at, version FROM links.groups ORDER BY sort_order, name",
            LinksRepository.MapGroup, ct);
}

internal static class LinkMapper
{
    public static AdminLink ToAdmin(Link l) => new(l.Id, l.Name, l.Url, l.Description, l.AvatarUrl, l.GroupId, l.Status,
        l.ContactEmail, l.ApplyMessage, l.SortOrder, l.CreatedAt, l.ApprovedAt, l.AllowedActions, l.Version, l.Rel, l.Health, l.SiteIconUrl,
        l.Suspension, l.CachedAvatarUrl);

    public static LinkGroupView ToGroup(LinkGroup g, int count) => new(g.Id, g.Name, g.Description, g.CoverImageUrl, g.SortOrder, count, g.Version);
}

/// <summary>友链头像缓存在内容图片库里，告诉图片清理任务哪些还在使用。</summary>
internal sealed class LinkAvatarReferences(LinksRepository repo) : IMediaAssetReferences
{
    public async Task<IReadOnlyCollection<string>> ReferencedHashesAsync(CancellationToken ct)
        => (await repo.CachedAvatarUrlsAsync(ct))
            .Select(url => Path.GetFileNameWithoutExtension(url))
            .Where(hash => hash.Length == 64)
            .ToList();
}

internal sealed class LinksSeoSource : ISeoSource
{
    public bool CanResolve(string path) => path == "/links";

    public Task<SeoSubject?> ResolveAsync(SeoRequest request, CancellationToken ct)
        => Task.FromResult<SeoSubject?>(new StaticPageSubject("/links", SitePageKeys.Links, "友链", null, null));

    public async IAsyncEnumerable<SeoSubject> EnumerateAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask;
        yield return new StaticPageSubject("/links", SitePageKeys.Links, "友链", null, null);
    }
}
