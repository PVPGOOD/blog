using System.Text;
using Blog.Api.Constraints;
using Blog.BuildingBlocks.Context;
using Microsoft.Extensions.Options;

namespace Blog.Api.Moderation;

public sealed record ModeratedField(string Name, string Text);

public sealed record ModerationRequest(string Endpoint, IReadOnlyList<ModeratedField> Fields, bool IsAnonymous, string? IpHash);

public sealed record ModerationResult(ModerationVerdict Verdict, IReadOnlyList<string> Reasons)
{
    public static readonly ModerationResult Pass = new(ModerationVerdict.Pass, []);

    public static ModerationResult Max(ModerationResult a, ModerationResult b)
        => a.Verdict >= b.Verdict ? a with { Reasons = [.. a.Reasons, .. b.Reasons] } : b with { Reasons = [.. b.Reasons, .. a.Reasons] };
}

/// <summary>
/// 内容审查服务商抽象。入口层 ModerationStage 是全站唯一调用点；换服务商只需修改 <see cref="ModerationRegistration"/>。
/// </summary>
public interface IContentModerator
{
    string Name { get; }
    Task<ModerationResult> ModerateAsync(ModerationRequest request, CancellationToken ct);
}

public sealed class ModerationOptions
{
    /// <summary>直接拒绝的词。</summary>
    public string[] BlockWords { get; set; } = [];

    /// <summary>放行但进入人工审核的词。</summary>
    public string[] ReviewWords { get; set; } = [];

    /// <summary>词库文件（每行一个词，以 <c>block:</c> 或 <c>review:</c> 开头，# 开头为注释）。</summary>
    public string? WordListPath { get; set; }

    /// <summary>单次提交中超过这个数量的链接进入人工审核（垃圾评论常见特征）。</summary>
    public int MaxLinksBeforeReview { get; set; } = 3;
}

/// <summary>本地敏感词过滤：同时在原文与去除空白/标点后的文本上匹配，防止用分隔符规避。</summary>
public sealed class LocalWordFilter : IContentModerator
{
    private readonly string[] _block;
    private readonly string[] _review;
    private readonly int _maxLinks;

    public LocalWordFilter(IOptions<ModerationOptions> options, IHostEnvironment environment)
    {
        var o = options.Value;
        var block = o.BlockWords.ToList();
        var review = o.ReviewWords.ToList();

        if (o.WordListPath is { } path)
        {
            var full = Path.IsPathRooted(path) ? path : Path.Combine(environment.ContentRootPath, path);
            if (File.Exists(full))
            {
                foreach (var line in File.ReadAllLines(full).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')))
                {
                    if (line.StartsWith("block:", StringComparison.OrdinalIgnoreCase)) block.Add(line[6..]);
                    else if (line.StartsWith("review:", StringComparison.OrdinalIgnoreCase)) review.Add(line[7..]);
                }
            }
        }

        _block = Prepare(block);
        _review = Prepare(review);
        _maxLinks = o.MaxLinksBeforeReview;
    }

    public string Name => "local";

    public Task<ModerationResult> ModerateAsync(ModerationRequest request, CancellationToken ct)
    {
        var reasons = new List<string>();
        var verdict = ModerationVerdict.Pass;
        var links = 0;

        foreach (var field in request.Fields)
        {
            var normalized = TextNormalizer.ForMatching(field.Text);
            var compact = Compact(normalized);
            links += CountOccurrences(normalized, "http://") + CountOccurrences(normalized, "https://");

            foreach (var word in _block.Where(w => normalized.Contains(w) || compact.Contains(w)))
            {
                verdict = ModerationVerdict.Reject;
                reasons.Add($"{field.Name}: blocked word");
            }
            foreach (var word in _review.Where(w => normalized.Contains(w) || compact.Contains(w)))
            {
                if (verdict < ModerationVerdict.Review) verdict = ModerationVerdict.Review;
                reasons.Add($"{field.Name}: review word");
            }
        }

        if (links > _maxLinks && verdict < ModerationVerdict.Review)
        {
            verdict = ModerationVerdict.Review;
            reasons.Add($"too many links ({links})");
        }

        return Task.FromResult(new ModerationResult(verdict, reasons.Distinct().ToList()));
    }

    private static string[] Prepare(IEnumerable<string> words)
        => words.Select(w => Compact(TextNormalizer.ForMatching(w.Trim()))).Where(w => w.Length > 0).Distinct().ToArray();

    private static string Compact(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        return sb.ToString();
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal)) count++;
        return count;
    }
}

/// <summary>
/// 组合审查：先跑本地词库；本地判定为 Reject 时不再调用外部服务（节省额度），否则依次调用外部服务并取最严格结论。
/// </summary>
public sealed class CompositeModerator(LocalWordFilter local, IEnumerable<IExternalContentModerator> external) : IContentModerator
{
    public string Name => "composite";

    public async Task<ModerationResult> ModerateAsync(ModerationRequest request, CancellationToken ct)
    {
        var result = await local.ModerateAsync(request, ct);
        if (result.Verdict == ModerationVerdict.Reject) return result;
        foreach (var moderator in external)
            result = ModerationResult.Max(result, await moderator.ModerateAsync(request, ct));
        return result;
    }
}

/// <summary>外部审查服务适配器（腾讯云 TMS、阿里云内容安全、OpenAI Moderation 等）实现此接口并在注册处加入。</summary>
public interface IExternalContentModerator : IContentModerator;

public static class ModerationRegistration
{
    public static IServiceCollection AddContentModeration(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ModerationOptions>(configuration.GetSection("Moderation"));
        services.AddSingleton<LocalWordFilter>();
        services.AddSingleton<IContentModerator, CompositeModerator>();

        // 接入外部服务商：实现 IExternalContentModerator 后在这里注册，例如
        // services.AddSingleton<IExternalContentModerator, TencentTmsModerator>();
        return services;
    }
}
