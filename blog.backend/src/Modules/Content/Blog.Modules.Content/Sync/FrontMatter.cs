using System.Globalization;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Blog.Modules.Content.Sync;

/// <summary>
/// Markdown 文件开头的 YAML front matter。只用 YamlDotNet 的节点模型读取（不做反射反序列化，兼容 NativeAOT），
/// 所有标量都按字符串取出再按字段规则解析，因此 <c>date: 2026-09-16</c> 与 <c>date: "2026-09-16"</c> 等价。
/// </summary>
internal sealed class FrontMatter
{
    private readonly Dictionary<string, YamlNode> _values;

    private FrontMatter(Dictionary<string, YamlNode> values, string raw)
    {
        _values = values;
        Raw = raw;
    }

    /// <summary>front matter 原文（不含 --- 分隔行），参与内容哈希。</summary>
    public string Raw { get; }

    public IEnumerable<string> Keys => _values.Keys;

    public bool Has(string key) => _values.ContainsKey(key) && !IsNull(_values[key]);

    /// <summary>
    /// 拆分 front matter 与正文。没有 front matter 时返回 null（正文为整个文件）；
    /// YAML 语法错误时 <paramref name="error"/> 带行号说明。
    /// </summary>
    public static FrontMatter? Parse(string text, out string body, out string? error)
    {
        error = null;
        body = text;

        var normalized = text.TrimStart('\uFEFF');
        if (!normalized.StartsWith("---", StringComparison.Ordinal)) return null;

        var firstLineEnd = normalized.IndexOf('\n');
        if (firstLineEnd < 0 || normalized[..firstLineEnd].TrimEnd('\r').Trim() != "---") return null;

        var position = firstLineEnd + 1;
        var rawStart = position;
        while (position <= normalized.Length)
        {
            var lineEnd = normalized.IndexOf('\n', position);
            var line = (lineEnd < 0 ? normalized[position..] : normalized[position..lineEnd]).TrimEnd('\r');
            if (line.Trim() is "---" or "...")
            {
                var raw = normalized[rawStart..position];
                body = lineEnd < 0 ? string.Empty : normalized[(lineEnd + 1)..];
                return Load(raw, out error);
            }
            if (lineEnd < 0) break;
            position = lineEnd + 1;
        }

        error = "front matter 缺少结束的 --- 行";
        return null;
    }

    private static FrontMatter? Load(string raw, out string? error)
    {
        error = null;
        var values = new Dictionary<string, YamlNode>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(raw)) return new FrontMatter(values, raw);

        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(raw));
            if (stream.Documents.Count == 0) return new FrontMatter(values, raw);

            if (stream.Documents[0].RootNode is not YamlMappingNode mapping)
            {
                error = "front matter 必须是「字段: 值」的形式";
                return null;
            }

            foreach (var (key, value) in mapping.Children)
            {
                if (key is YamlScalarNode { Value: { } name }) values[name.Trim()] = value;
            }
            return new FrontMatter(values, raw);
        }
        catch (YamlException ex)
        {
            error = $"front matter 格式错误（第 {ex.Start.Line} 行）：{ex.InnerException?.Message ?? ex.Message}";
            return null;
        }
    }

    public string? String(string key, out string? error)
    {
        error = null;
        if (!_values.TryGetValue(key, out var node) || IsNull(node)) return null;
        if (node is YamlScalarNode scalar)
        {
            var value = scalar.Value?.Trim();
            return string.IsNullOrEmpty(value) ? null : value;
        }
        error = "必须是文本";
        return null;
    }

    public bool? Bool(string key, out string? error)
    {
        var text = String(key, out error);
        if (text is null) return null;
        switch (text.ToLowerInvariant())
        {
            case "true" or "yes" or "on":
                return true;
            case "false" or "no" or "off":
                return false;
            default:
                error = "必须是 true 或 false";
                return null;
        }
    }

    /// <summary>列表：YAML 序列（<c>[a, b]</c> 或逐行 <c>- a</c>），也接受单个值。</summary>
    public List<string>? List(string key, out string? error)
    {
        error = null;
        if (!_values.TryGetValue(key, out var node) || IsNull(node)) return null;
        switch (node)
        {
            case YamlSequenceNode sequence:
                var items = new List<string>();
                foreach (var item in sequence.Children)
                {
                    if (item is YamlScalarNode { Value: { } v })
                    {
                        if (!string.IsNullOrWhiteSpace(v)) items.Add(v.Trim());
                    }
                    else if (!IsNull(item))
                    {
                        error = "列表里只能是文本";
                        return null;
                    }
                }
                return items;
            case YamlScalarNode { Value: { } single }:
                return string.IsNullOrWhiteSpace(single) ? [] : [single.Trim()];
            default:
                error = "必须是列表";
                return null;
        }
    }

    /// <summary>
    /// 日期时间：<c>2026-09-16</c>、<c>2026-09-16 10:00</c>、<c>2026-09-16T10:00:00+08:00</c>、<c>...Z</c>。
    /// 不带时区时按 <paramref name="defaultOffset"/> 解释。
    /// </summary>
    public DateTimeOffset? Date(string key, TimeSpan defaultOffset, out string? error)
    {
        var text = String(key, out error);
        if (text is null) return null;
        if (TryParseDate(text, defaultOffset, out var value)) return value;
        error = "日期格式不正确，例如 2026-09-16 10:00 或 2026-09-16T10:00:00+08:00";
        return null;
    }

    internal static bool TryParseDate(string text, TimeSpan defaultOffset, out DateTimeOffset value)
    {
        var normalized = text.Trim().Replace(' ', 'T');
        var styles = DateTimeStyles.AllowWhiteSpaces;
        string[] withOffset = ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mmK"];
        if (HasOffset(normalized) && DateTimeOffset.TryParseExact(normalized, withOffset, CultureInfo.InvariantCulture, styles, out value))
            return true;

        string[] local = ["yyyy-MM-dd", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"];
        if (!HasOffset(normalized) && DateTime.TryParseExact(normalized, local, CultureInfo.InvariantCulture, styles, out var dt))
        {
            value = new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Unspecified), defaultOffset);
            return true;
        }

        value = default;
        return false;
    }

    private static bool HasOffset(string text)
    {
        if (text.EndsWith('Z') || text.EndsWith('z')) return true;
        var t = text.IndexOf('T');
        if (t < 0) return false;
        var time = text[t..];
        return time.Contains('+') || time.LastIndexOf('-') > 0;
    }

    private static bool IsNull(YamlNode node)
        => node is YamlScalarNode scalar
           && scalar.Style == ScalarStyle.Plain
           && (string.IsNullOrEmpty(scalar.Value) || scalar.Value is "~" or "null" or "Null" or "NULL");
}
