using System.Net;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using Blog.BuildingBlocks.Domain;
using Blog.BuildingBlocks.Events;
using Blog.BuildingBlocks.Jobs;
using Blog.BuildingBlocks.Modules;
using Blog.BuildingBlocks.Paging;
using Blog.BuildingBlocks.Persistence;
using Blog.BuildingBlocks.Results;
using Blog.Modules.Content.Contracts;
using Blog.Modules.Media.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Blog.Modules.Media;

public sealed class MediaModule : IModule
{
    public string Name => "media";

    public IReadOnlyList<PermissionDefinition> Permissions { get; } =
    [
        new(MediaPermissions.Upload, "上传媒体文件"),
        new(MediaPermissions.Delete, "删除媒体文件"),
    ];

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleSchema(configuration, "media", typeof(MediaModule).Assembly);
        services.Configure<StorageOptions>(configuration.GetSection("Storage"));
        services.AddSingleton<IObjectStorage, S3ObjectStorage>();
        services.AddScoped<MediaRepository>();
        services.AddScoped<IMediaService, MediaService>();
        services.AddScoped<IMediaQueries, MediaQueries>();
        services.AddScheduledJob<PendingMediaCleanupJob>();
    }
}

internal sealed class StorageOptions
{
    public string Endpoint { get; set; } = "";
    public string Region { get; set; } = "auto";
    public string Bucket { get; set; } = "";
    public string AccessKey { get; set; } = "";
    public string SecretKey { get; set; } = "";
    public string PublicBaseUrl { get; set; } = "";
    public int PresignSeconds { get; set; } = 600;
    public long MaxUploadBytes { get; set; } = 20 * 1024 * 1024;

    /// <summary>不包含 SVG：SVG 可内嵌脚本，直接公开访问有 XSS 风险。</summary>
    public string[] AllowedContentTypes { get; set; } = ["image/jpeg", "image/png", "image/webp", "image/gif", "image/avif"];
}

// ───────────── 领域与持久化 ─────────────

internal sealed class MediaFile : AggregateRoot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ObjectKey { get; set; } = string.Empty;
    public string PublicUrl { get; set; } = string.Empty;
    public string? OriginalName { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public long Size { get; set; }
    public MediaStatus Status { get; set; } = MediaStatus.Pending;
    public Guid? PostId { get; set; }
    public Guid UploaderId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }

    public void Changed(string action) => Raise(new MediaChanged(Id, ObjectKey, action));
}

internal sealed class MediaRepository(SqlDatabase db)
{
    private const string Columns = "id, object_key, public_url, original_name, content_type, size, status, post_id, uploader_id, created_at, confirmed_at";

    public Task<MediaFile?> GetAsync(Guid id, CancellationToken ct)
        => db.QueryFirstAsync($"SELECT {Columns} FROM media.files WHERE id = @id", Map, ct, p => p.Add("id", id));

    public Task InsertAsync(MediaFile f, CancellationToken ct)
        => db.ExecuteAsync($"""
            INSERT INTO media.files ({Columns})
            VALUES (@id, @object_key, @public_url, @original_name, @content_type, @size, @status, @post_id, @uploader_id, @created_at, @confirmed_at)
            """, ct, p => p
            .Add("id", f.Id).Add("object_key", f.ObjectKey).Add("public_url", f.PublicUrl).Add("original_name", f.OriginalName)
            .Add("content_type", f.ContentType).Add("size", f.Size).Add("status", f.Status.ToString()).Add("post_id", f.PostId)
            .Add("uploader_id", f.UploaderId).Add("created_at", f.CreatedAt).Add("confirmed_at", f.ConfirmedAt));

    public Task MarkReadyAsync(MediaFile f, CancellationToken ct)
        => db.ExecuteAsync("UPDATE media.files SET status = @status, confirmed_at = @confirmed_at WHERE id = @id", ct,
            p => p.Add("id", f.Id).Add("status", f.Status.ToString()).Add("confirmed_at", f.ConfirmedAt));

    public Task DeleteAsync(Guid id, CancellationToken ct)
        => db.ExecuteAsync("DELETE FROM media.files WHERE id = @id", ct, p => p.Add("id", id));

    public Task<List<MediaFile>> ListStalePendingAsync(DateTimeOffset threshold, int limit, CancellationToken ct)
        => db.QueryAsync($"""
            SELECT {Columns} FROM media.files
            WHERE status = 'Pending' AND created_at < @threshold
            ORDER BY created_at
            LIMIT @limit
            """, Map, ct, p => p.Add("threshold", threshold).Add("limit", limit));

    public static MediaFile Map(NpgsqlDataReader r) => new()
    {
        Id = r.Uuid("id"),
        ObjectKey = r.Str("object_key"),
        PublicUrl = r.Str("public_url"),
        OriginalName = r.StrN("original_name"),
        ContentType = r.Str("content_type"),
        Size = r.Long("size"),
        Status = r.Enum<MediaStatus>("status"),
        PostId = r.UuidN("post_id"),
        UploaderId = r.Uuid("uploader_id"),
        CreatedAt = r.Time("created_at"),
        ConfirmedAt = r.TimeN("confirmed_at"),
    };
}

// ───────────── 对象存储 ─────────────

internal interface IObjectStorage
{
    bool IsConfigured { get; }
    string PublicUrlFor(string key);
    string PresignPut(string key, string contentType, TimeSpan lifetime);
    Task<long?> GetSizeAsync(string key, CancellationToken ct);
    Task DeleteAsync(string key, CancellationToken ct);
}

internal sealed class S3ObjectStorage : IObjectStorage
{
    private readonly StorageOptions _options;
    private readonly Lazy<IAmazonS3> _client;

    public S3ObjectStorage(IOptions<StorageOptions> options)
    {
        _options = options.Value;
        _client = new Lazy<IAmazonS3>(() => new AmazonS3Client(_options.AccessKey, _options.SecretKey, new AmazonS3Config
        {
            ServiceURL = _options.Endpoint,
            ForcePathStyle = true,
            AuthenticationRegion = _options.Region,
        }));
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.Endpoint) && !string.IsNullOrWhiteSpace(_options.Bucket)
                                && !string.IsNullOrWhiteSpace(_options.AccessKey) && !string.IsNullOrWhiteSpace(_options.SecretKey)
                                && !string.IsNullOrWhiteSpace(_options.PublicBaseUrl);

    public string PublicUrlFor(string key) => $"{_options.PublicBaseUrl.TrimEnd('/')}/{key}";

    public string PresignPut(string key, string contentType, TimeSpan lifetime)
        => _client.Value.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = _options.Bucket,
            Key = key,
            Verb = HttpVerb.PUT,
            ContentType = contentType,
            Expires = DateTime.UtcNow.Add(lifetime),
        });

    public async Task<long?> GetSizeAsync(string key, CancellationToken ct)
    {
        try
        {
            var metadata = await _client.Value.GetObjectMetadataAsync(_options.Bucket, key, ct);
            return metadata.ContentLength;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string key, CancellationToken ct)
    {
        try
        {
            await _client.Value.DeleteObjectAsync(_options.Bucket, key, ct);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
        }
    }
}


internal sealed class MediaService(
    MediaRepository files,
    IObjectStorage storage,
    IOptions<StorageOptions> options,
    IPostLookup posts,
    IEventPublisher events,
    Blog.BuildingBlocks.Context.IRequestContext context,
    TimeProvider clock) : IMediaService
{
    public async Task<Result<SignedUpload>> SignUploadAsync(SignUploadCommand command, CancellationToken ct)
    {
        if (!storage.IsConfigured)
            return Error.Unprocessable("media.storage-not-configured", "Object storage is not configured.");

        var o = options.Value;
        if (command.Size <= 0 || command.Size > o.MaxUploadBytes)
            return Error.Validation("media.size-out-of-range", $"File size must be between 1 and {o.MaxUploadBytes} bytes.");
        if (!o.AllowedContentTypes.Contains(command.ContentType, StringComparer.OrdinalIgnoreCase))
            return Error.Validation("media.unsupported-content-type", $"Allowed types: {string.Join(", ", o.AllowedContentTypes)}");
        if (command.PostId is { } postId && await posts.FindByIdAsync(postId, ct) is null)
            return Error.Validation("media.post-not-found", "Post not found.");

        var now = clock.GetUtcNow();
        var key = BuildObjectKey(command.Filename, command.PostId, now);
        var lifetime = TimeSpan.FromSeconds(o.PresignSeconds);
        var file = new MediaFile
        {
            ObjectKey = key,
            PublicUrl = storage.PublicUrlFor(key),
            OriginalName = command.Filename.Length > 255 ? command.Filename[..255] : command.Filename,
            ContentType = command.ContentType.ToLowerInvariant(),
            Size = command.Size,
            PostId = command.PostId,
            UploaderId = context.UserId ?? Guid.Empty,
            CreatedAt = now,
        };
        await files.InsertAsync(file, ct);

        return new SignedUpload(file.Id, storage.PresignPut(key, file.ContentType, lifetime), file.PublicUrl, key, now.Add(lifetime),
            new Dictionary<string, string> { ["Content-Type"] = file.ContentType });
    }

    public async Task<Result<MediaItem>> ConfirmAsync(Guid mediaId, CancellationToken ct)
    {
        var file = await files.GetAsync(mediaId, ct);
        if (file is null) return Error.NotFound("media.not-found", "Media not found.");
        if (file.Status == MediaStatus.Ready) return MediaMapper.ToItem(file);

        var size = await storage.GetSizeAsync(file.ObjectKey, ct);
        if (size is null) return Error.Conflict("media.object-missing", "Upload has not completed.");
        if (size != file.Size)
        {
            await storage.DeleteAsync(file.ObjectKey, ct);
            await files.DeleteAsync(file.Id, ct);
            return Error.Validation("media.size-mismatch", "Uploaded file size does not match the signed size.");
        }

        file.Status = MediaStatus.Ready;
        file.ConfirmedAt = clock.GetUtcNow();
        file.Changed("upload");
        await files.MarkReadyAsync(file, ct);
        await events.PublishAsync(file.DequeueEvents(), ct);
        return MediaMapper.ToItem(file);
    }

    public async Task<Result> DeleteAsync(Guid mediaId, CancellationToken ct)
    {
        var file = await files.GetAsync(mediaId, ct);
        if (file is null) return Error.NotFound("media.not-found", "Media not found.");
        if (storage.IsConfigured) await storage.DeleteAsync(file.ObjectKey, ct);
        file.Changed("delete");
        await files.DeleteAsync(file.Id, ct);
        await events.PublishAsync(file.DequeueEvents(), ct);
        return Result.Ok();
    }

    internal static string BuildObjectKey(string filename, Guid? postId, DateTimeOffset now)
    {
        var name = filename.Trim().ToLowerInvariant();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var safe = sb.ToString().Trim('-', '.');
        if (safe.Length == 0) safe = "file";
        if (safe.Length > 80) safe = safe[^80..];
        var prefix = postId is { } id ? $"posts/{id:N}" : "media";
        return $"{prefix}/{now:yyyy}/{now:MM}/{Guid.NewGuid():N}-{safe}";
    }
}

internal sealed class MediaQueries(SqlDatabase db) : IMediaQueries
{
    public async Task<Paged<MediaItem>> ListAsync(Guid? postId, MediaStatus? status, PageRequest page, CancellationToken ct)
    {
        var filter = new SqlFilter()
            .When(postId is not null, "post_id = @post_id", p => p.Add("post_id", postId))
            .Where("status = @status", p => p.Add("status", (status ?? MediaStatus.Ready).ToString()));

        var total = await db.ScalarAsync<int>($"SELECT count(*) FROM media.files {filter.Sql}", ct, filter.Apply);
        var rows = await db.QueryAsync($"""
            SELECT id, object_key, public_url, original_name, content_type, size, status, post_id, uploader_id, created_at, confirmed_at
            FROM media.files {filter.Sql}
            ORDER BY created_at DESC, id
            LIMIT @limit OFFSET @offset
            """, MediaRepository.Map, ct, filter.WithPage(page));
        return new Paged<MediaItem>(rows.Select(MediaMapper.ToItem).ToList(), page.Page, page.PageSize, total);
    }

    public Task<int> CountAsync(CancellationToken ct)
        => db.ScalarAsync<int>("SELECT count(*) FROM media.files WHERE status = 'Ready'", ct);
}

internal static class MediaMapper
{
    public static MediaItem ToItem(MediaFile m) => new(m.Id, m.ObjectKey, m.PublicUrl, m.OriginalName, m.ContentType, m.Size, m.Status, m.PostId, m.CreatedAt);
}

/// <summary>签发后一天仍未确认的上传：删除对象（若存在）与记录。</summary>
internal sealed class PendingMediaCleanupJob(TimeProvider clock, ILogger<PendingMediaCleanupJob> logger) : IScheduledJob
{
    public string Name => "media.pending-cleanup";
    public TimeSpan Interval => TimeSpan.FromHours(1);

    public async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        var files = services.GetRequiredService<MediaRepository>();
        var storage = services.GetRequiredService<IObjectStorage>();
        var threshold = clock.GetUtcNow().AddDays(-1);
        foreach (var file in await files.ListStalePendingAsync(threshold, 200, ct))
        {
            try
            {
                if (storage.IsConfigured) await storage.DeleteAsync(file.ObjectKey, ct);
                await files.DeleteAsync(file.Id, ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to clean pending media {Key}", file.ObjectKey);
            }
        }
    }
}
