using System.Formats.Tar;
using System.IO.Compression;

namespace Blog.Modules.Content.Sync;

/// <summary>
/// 内容仓库某个提交的全部文件（tar.gz 归档解压到内存）。
/// 路径统一为不带顶层目录的 <c>posts/xxx.md</c> 形式，区分大小写。
/// </summary>
internal sealed class ContentArchive
{
    public const int MaxFiles = 5000;
    public const long MaxFileBytes = 20L * 1024 * 1024;
    private const long MaxDownloadBytes = 200L * 1024 * 1024;

    private readonly Dictionary<string, byte[]> _files;
    private readonly ILookup<string, string> _byFileName;

    public ContentArchive(IReadOnlyDictionary<string, byte[]> files)
    {
        _files = new Dictionary<string, byte[]>(files, StringComparer.Ordinal);
        _byFileName = _files.Keys.ToLookup(p => System.IO.Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);
    }

    public IEnumerable<string> Paths => _files.Keys;

    public bool Contains(string path) => _files.ContainsKey(path);

    public byte[]? Get(string path) => _files.GetValueOrDefault(path);

    /// <summary>按文件名查找（Obsidian 的「最短路径」链接）：唯一匹配时返回路径。</summary>
    public string? FindByFileName(string fileName)
    {
        var matches = _byFileName[fileName].ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    public static async Task<byte[]> ReadDownloadAsync(HttpContent content, CancellationToken ct)
    {
        if (content.Headers.ContentLength is > MaxDownloadBytes)
            throw new InvalidDataException($"仓库归档超过 {MaxDownloadBytes / 1024 / 1024} MB");

        await using var stream = await content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxDownloadBytes)
                throw new InvalidDataException($"仓库归档超过 {MaxDownloadBytes / 1024 / 1024} MB");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>解压归档：去掉顶层目录，只保留普通文件。</summary>
    public static ContentArchive FromTarGz(byte[] archive)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var gzip = new GZipStream(new MemoryStream(archive), CompressionMode.Decompress);
        using var reader = new TarReader(gzip);

        while (reader.GetNextEntry() is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;

            var name = entry.Name.Replace('\\', '/');
            var slash = name.IndexOf('/');
            if (slash < 0) continue;
            var path = name[(slash + 1)..];
            if (path.Length == 0 || path.Split('/').Any(s => s is "" or "." or "..")) continue;

            if (files.Count >= MaxFiles) throw new InvalidDataException($"仓库文件超过 {MaxFiles} 个");
            if (entry.Length > MaxFileBytes)
            {
                // 超大文件只记录路径（内容为空），由使用方决定是否报错
                files[path] = [];
                continue;
            }

            using var buffer = new MemoryStream((int)entry.Length);
            entry.DataStream?.CopyTo(buffer);
            files[path] = buffer.ToArray();
        }
        return new ContentArchive(files);
    }
}
