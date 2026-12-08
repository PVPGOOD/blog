using Blog.BuildingBlocks.Paging;

namespace Blog.BuildingBlocks.Persistence;

/// <summary>
/// 拼接可选查询条件。条件文本必须是代码里的常量（用户输入只能通过参数传入）：
///
///   var filter = new SqlFilter()
///       .When(query.Status is not null, "status = @status", p => p.Add("status", query.Status))
///       .Where("deleted_at IS NULL");
///   await db.QueryAsync($"SELECT ... FROM t {filter.Sql} ORDER BY ...", Map, ct, filter.Apply);
/// </summary>
public sealed class SqlFilter
{
    private readonly List<string> _clauses = [];
    private readonly List<Action<SqlParams>> _parameters = [];

    public SqlFilter Where(string clause, Action<SqlParams>? parameters = null)
    {
        _clauses.Add(clause);
        if (parameters is not null) _parameters.Add(parameters);
        return this;
    }

    public SqlFilter When(bool condition, string clause, Action<SqlParams>? parameters = null)
        => condition ? Where(clause, parameters) : this;

    /// <summary><c>WHERE a AND b</c>；没有条件时为空串。</summary>
    public string Sql => _clauses.Count == 0 ? string.Empty : "WHERE " + string.Join(" AND ", _clauses.Select(c => $"({c})"));

    /// <summary>附加条件（已有 WHERE 时）：<c>AND a AND b</c>。</summary>
    public string AndSql => _clauses.Count == 0 ? string.Empty : "AND " + string.Join(" AND ", _clauses.Select(c => $"({c})"));

    public void Apply(SqlParams parameters)
    {
        foreach (var apply in _parameters) apply(parameters);
    }

    /// <summary>附带分页参数 @limit / @offset。</summary>
    public Action<SqlParams> WithPage(PageRequest page)
        => p =>
        {
            Apply(p);
            p.Add("limit", page.PageSize).Add("offset", page.Skip);
        };
}

public static class SqlText
{
    /// <summary>ILIKE 包含匹配的模式：转义 % _ \ 后两侧加 %。</summary>
    public static string ContainsPattern(string term)
        => "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    /// <summary>ILIKE 前缀匹配的模式。</summary>
    public static string PrefixPattern(string term)
        => term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    /// <summary>把白名单排序字段转成 ORDER BY 片段；列表达式来自代码常量映射。</summary>
    public static string OrderBy(SortSpec spec, IReadOnlyDictionary<string, string> columns, string fallback, string tieBreaker)
    {
        var parts = spec.Fields
            .Where(f => columns.ContainsKey(f.Name))
            .Select(f => $"{columns[f.Name]} {(f.Descending ? "DESC NULLS LAST" : "ASC NULLS FIRST")}")
            .ToList();
        if (parts.Count == 0) parts.Add(fallback);
        parts.Add(tieBreaker);
        return "ORDER BY " + string.Join(", ", parts);
    }
}
