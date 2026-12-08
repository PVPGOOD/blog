using System.Security.Cryptography;
using Blog.BuildingBlocks.Persistence;
using Blog.Modules.Content.Contracts;

namespace Blog.Modules.Content.Application;

/// <summary>其他模块写入图片库：与同步写入的文章图片共用 content.assets 表。</summary>
internal sealed class MediaAssetStore(SqlDatabase db, TimeProvider clock) : IMediaAssetStore
{
    public const int MaxBytes = 10 * 1024 * 1024;

    private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/png"] = ".png",
        ["image/jpeg"] = ".jpg",
        ["image/gif"] = ".gif",
        ["image/webp"] = ".webp",
        ["image/avif"] = ".avif",
        ["image/svg+xml"] = ".svg",
        ["image/bmp"] = ".bmp",
        ["image/x-icon"] = ".ico",
    };

    public async Task<string?> StoreAsync(byte[] data, string contentType, CancellationToken ct)
    {
        if (data.Length is 0 or > MaxBytes || !Extensions.TryGetValue(contentType, out var extension)) return null;

        var hash = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        var now = clock.GetUtcNow();
        await db.ExecuteAsync("""
            INSERT INTO content.assets (hash, content_type, size, data, created_at, last_seen_at)
            VALUES (@hash, @content_type, @size, @data, @now, @now)
            ON CONFLICT (hash) DO UPDATE SET last_seen_at = excluded.last_seen_at
            """, ct, p => p.Add("hash", hash).Add("content_type", contentType.ToLowerInvariant()).Add("size", data.Length)
            .Add("data", data).Add("now", now));
        return $"/media/{hash}{extension}";
    }
}
