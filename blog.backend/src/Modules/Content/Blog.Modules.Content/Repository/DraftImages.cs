using System.Text.RegularExpressions;

namespace Blog.Modules.Content.Repository;

internal static partial class DraftImages
{
    public const int MaxImageBytes = 2 * 1024 * 1024;
    private const int MaxImages = 12;

    public static string PathFor(Guid id, string name) => $"posts/assets/editor/{id:N}/{name}";
    public static string RefFor(Guid id, string name) => $"refs/blog/images/{id:N}/{name}";

    public static string? Extension(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ".png";
        if (bytes.StartsWith(new byte[] { 255, 216, 255 })) return ".jpg";
        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8)) return ".gif";
        if (bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8)) return ".webp";
        return null;
    }

    public static async Task<Dictionary<string, string>> FindAsync(EditorGit git, Guid id, string markdown, CancellationToken ct)
    {
        var prefix = PathFor(id, "");
        var names = ImagePath().Matches(markdown).Select(match => match.Value)
            .Where(path => path.StartsWith(prefix, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal).ToArray();
        if (names.Length > MaxImages) throw new EditorGitException($"每篇文章最多粘贴 {MaxImages} 张图片。");
        var images = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in names)
        {
            if (await git.ReadRefAsync(RefFor(id, path[prefix.Length..]), ct) is { } blob)
                images.Add(path, blob);
        }
        return images;
    }

    [GeneratedRegex(@"posts/assets/editor/[a-f0-9]{32}/[a-f0-9]{64}\.(?:png|jpg|gif|webp)\b", RegexOptions.CultureInvariant)]
    private static partial Regex ImagePath();
}
