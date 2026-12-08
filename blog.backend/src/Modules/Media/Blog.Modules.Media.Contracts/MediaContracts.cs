using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Paging;
using Blog.BuildingBlocks.Results;

namespace Blog.Modules.Media.Contracts;

public static class MediaPermissions
{
    public const string Upload = "media.upload";
    public const string Delete = "media.delete";
}

public enum MediaStatus { Pending, Ready }

public sealed record MediaItem(
    Guid Id,
    string ObjectKey,
    string PublicUrl,
    string? OriginalName,
    string ContentType,
    long Size,
    MediaStatus Status,
    Guid? PostId,
    DateTimeOffset CreatedAt);

public sealed record SignUploadCommand(string Filename, string ContentType, long Size, Guid? PostId);

public sealed record SignedUpload(Guid MediaId, string UploadUrl, string PublicUrl, string ObjectKey, DateTimeOffset ExpiresAt, IReadOnlyDictionary<string, string> RequiredHeaders);

public interface IMediaService
{
    Task<Result<SignedUpload>> SignUploadAsync(SignUploadCommand command, CancellationToken ct);

    /// <summary>浏览器直传完成后确认：服务端检查对象确实存在且大小一致，才标记为可用。</summary>
    Task<Result<MediaItem>> ConfirmAsync(Guid mediaId, CancellationToken ct);

    Task<Result> DeleteAsync(Guid mediaId, CancellationToken ct);
}

public interface IMediaQueries
{
    Task<Paged<MediaItem>> ListAsync(Guid? postId, MediaStatus? status, PageRequest page, CancellationToken ct);
    Task<int> CountAsync(CancellationToken ct);
}

public sealed record MediaChanged(Guid MediaId, string ObjectKey, string ChangeAction) : IAuditableEvent
{
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public string Action => $"media.{ChangeAction}";
    public string TargetType => "media";
    public string TargetId => MediaId.ToString();
    public string? Summary => ObjectKey;
}
