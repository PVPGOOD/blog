namespace Blog.BuildingBlocks.Paging;

public sealed record PageRequest(int Page, int PageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public int Skip => (Page - 1) * PageSize;

    public static PageRequest Create(int? page, int? pageSize, int max = MaxPageSize, int @default = DefaultPageSize)
        => new(Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? @default, 1, max));
}

public sealed record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total)
{
    public Paged<TOut> Map<TOut>(Func<T, TOut> map) => new(Items.Select(map).ToList(), Page, PageSize, Total);
}

public sealed record SortField(string Name, bool Descending);

/// <summary>
/// 排序参数：<c>-publishedAt,title</c>。只接受白名单字段，非法字段忽略并回退到默认排序。
/// </summary>
public sealed record SortSpec(IReadOnlyList<SortField> Fields)
{
    public static SortSpec Parse(string? raw, IReadOnlyCollection<string> allowed, string @default)
    {
        var fields = ParseFields(raw, allowed);
        return fields.Count > 0 ? new SortSpec(fields) : new SortSpec(ParseFields(@default, allowed));
    }

    private static List<SortField> ParseFields(string? raw, IReadOnlyCollection<string> allowed)
    {
        var result = new List<SortField>();
        if (string.IsNullOrWhiteSpace(raw)) return result;
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var desc = part.StartsWith('-');
            var name = desc ? part[1..] : part;
            var match = allowed.FirstOrDefault(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
            if (match is not null && result.All(f => f.Name != match)) result.Add(new SortField(match, desc));
        }
        return result;
    }
}
