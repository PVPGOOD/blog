using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Blog.BuildingBlocks.Text;

namespace Blog.Modules.Content.Repository;

/// <summary>写入仓库的一个模板文件：ReplaceSha 为空表示新建，否则覆盖该 blob 版本的已有文件。</summary>
internal sealed record TemplateChange(string Path, byte[] Content, string? ReplaceSha = null);

/// <summary>
/// 内容仓库模板：从工作区的 blog-content-template/ 嵌入程序集。
/// 包含 README、文章模板、示例文章、.obsidian 预置配置与插件、Posts.base、template.json。
/// 另外生成 Blog 插件的默认设置（博客地址取自站点设置）。资源名 <c>template/&lt;相对路径&gt;</c>。
/// </summary>
internal static class ContentTemplate
{
    private const string ResourcePrefix = "template/";
    public const string ExamplePostPath = "posts/drafts/hello-world.md";
    public const string PluginSettingsPath = ".obsidian/plugins/myblog/data.json";
    public const string VersionFilePath = "template.json";

    /// <summary>模板里示例文章的固定 id（直接从 Gitea 模板生成的仓库也能正常同步）；后端写入时换成随机 UUID。</summary>
    internal const string ExampleIdPlaceholder = "8f3b2d1e-6a4c-4e7b-9d2f-1c5a7e9b3d60";

    /// <summary>
    /// 由后端维护的文件（Blog 插件本体、模板版本号）：仓库里的内容与模板不同时覆盖更新，随后端升级。
    /// 其余文件只在缺失时写入，不覆盖用户的修改（包括插件设置 data.json）。
    /// 模板文件维护在工作区的 blog-content-template/。
    /// </summary>
    public static readonly IReadOnlySet<string> ManagedFiles = new HashSet<string>(StringComparer.Ordinal)
    {
        ".obsidian/plugins/myblog/main.js",
        ".obsidian/plugins/myblog/manifest.json",
        VersionFilePath,
    };

    /// <summary>模板中的全部文件（仓库路径 → 内容）。示例文章的 id 每次生成新的 UUID。</summary>
    public static IReadOnlyList<(string Path, byte[] Content)> Files(string? siteUrl = null)
    {
        var assembly = typeof(ContentTemplate).Assembly;
        var files = new List<(string, byte[])>();
        foreach (var resource in assembly.GetManifestResourceNames().Order(StringComparer.Ordinal))
        {
            var normalized = resource.Replace('\\', '/');
            if (!normalized.StartsWith(ResourcePrefix, StringComparison.Ordinal)) continue;

            var path = normalized[ResourcePrefix.Length..];
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            var content = buffer.ToArray();

            if (path == ExamplePostPath)
                content = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(content).Replace(ExampleIdPlaceholder, Guid.NewGuid().ToString()));
            files.Add((path, content));
        }
        files.Add((PluginSettingsPath, PluginSettings(siteUrl)));
        return files;
    }

    /// <summary>
    /// 需要写入仓库的模板文件：仓库里没有的文件（已经有文章时不再添加示例文章），以及内容有变化的后端维护文件。
    /// <paramref name="existing"/> 为仓库现有文件：路径 → Git blob SHA。
    /// </summary>
    public static IReadOnlyList<TemplateChange> Changes(IReadOnlyDictionary<string, string> existing, string? siteUrl = null)
    {
        var hasPosts = existing.Keys.Any(p => p.StartsWith("posts/", StringComparison.Ordinal) && p.EndsWith(".md", StringComparison.OrdinalIgnoreCase));
        var changes = new List<TemplateChange>();
        foreach (var (path, content) in Files(siteUrl))
        {
            if (!existing.TryGetValue(path, out var sha))
            {
                if (!(hasPosts && path == ExamplePostPath)) changes.Add(new TemplateChange(path, content));
            }
            else if (ManagedFiles.Contains(path) && !string.Equals(sha, GitBlobSha(content, sha.Length), StringComparison.OrdinalIgnoreCase))
            {
                changes.Add(new TemplateChange(path, content, sha));
            }
        }
        return changes;
    }

    /// <summary>Blog 插件的默认设置：博客地址（用于「在博客中打开」）与发布后自动推送。</summary>
    internal static byte[] PluginSettings(string? siteUrl)
    {
        var url = siteUrl?.Trim().TrimEnd('/');
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteString("siteUrl", url is not null && SafeUrl.IsHttpUrl(url) ? url : string.Empty);
            writer.WriteBoolean("pushAfterPublish", true);
            writer.WriteEndObject();
        }
        buffer.Write("\n"u8);
        return buffer.ToArray();
    }

    /// <summary>Git blob 对象 ID（<c>"blob &lt;长度&gt;\0" + 内容</c> 的哈希）；SHA-256 格式的仓库（64 位）用 SHA-256。</summary>
    internal static string GitBlobSha(byte[] content, int shaLength = 40)
    {
        using var hash = IncrementalHash.CreateHash(shaLength == 64 ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes($"blob {content.Length}\0"));
        hash.AppendData(content);
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
}
