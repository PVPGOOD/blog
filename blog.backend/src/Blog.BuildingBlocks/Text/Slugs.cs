using System.Text;
using System.Text.RegularExpressions;

namespace Blog.BuildingBlocks.Text;

public static partial class Slugs
{
    public const int MaxLength = 120;

    /// <summary>slug：1-120 个字符，只允许字母、数字、中划线、下划线与 CJK。</summary>
    public static bool IsValid(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug) || slug.Length > MaxLength) return false;
        foreach (var ch in slug)
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_' || IsCjk(ch)) continue;
            return false;
        }
        return true;
    }

    /// <summary>页面 key：小写字母、数字、中划线，1-60 个字符。</summary>
    public static bool IsValidKey(string? key)
        => !string.IsNullOrEmpty(key) && key.Length <= 60 && KeyRegex().IsMatch(key);

    public static string FromTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return Guid.NewGuid().ToString("N")[..8];
        var sb = new StringBuilder(title.Length);
        foreach (var ch in title.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch) || IsCjk(ch)) sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        if (slug.Length > MaxLength) slug = slug[..MaxLength].Trim('-');
        return string.IsNullOrEmpty(slug) ? Guid.NewGuid().ToString("N")[..8] : slug;
    }

    public static bool IsCjk(char c)
        => c is (>= '一' and <= '鿿') or (>= '㐀' and <= '䶿') or (>= '぀' and <= 'ヿ') or (>= '가' and <= '힯');

    [GeneratedRegex("^[a-z0-9-]+$")]
    private static partial Regex KeyRegex();
}
