using System.Data;
using Npgsql;
using NpgsqlTypes;

namespace Blog.BuildingBlocks.Persistence;

/// <summary>
/// 手写 SQL 的执行入口（NativeAOT 友好：无表达式树、无运行时代码生成、无反射映射）。
///
///   await db.QueryAsync("SELECT ... WHERE id = @id", Map, ct, p => p.Add("id", id));
///
/// 映射函数用 <see cref="SqlReaderExtensions"/> 按列名读取；参数用 <see cref="SqlParams"/> 的强类型重载，
/// null 值也带着数据库类型，避免 PostgreSQL 无法推断参数类型。
/// </summary>
public interface ISqlExecutor
{
    Task<int> ExecuteAsync(string sql, CancellationToken ct, Action<SqlParams>? parameters = null);

    Task<List<T>> QueryAsync<T>(string sql, Func<NpgsqlDataReader, T> map, CancellationToken ct, Action<SqlParams>? parameters = null);

    /// <summary>读取第一行；没有结果时返回 null。</summary>
    Task<T?> QueryFirstAsync<T>(string sql, Func<NpgsqlDataReader, T> map, CancellationToken ct, Action<SqlParams>? parameters = null) where T : class;

    /// <summary>第一行第一列；没有结果或为 NULL 时返回 default。</summary>
    Task<T?> ScalarAsync<T>(string sql, CancellationToken ct, Action<SqlParams>? parameters = null);
}

/// <summary>应用级数据库入口（单例）。每次调用借用连接池里的一个连接；需要事务时用 <see cref="BeginAsync"/>。</summary>
public sealed class SqlDatabase(NpgsqlDataSource dataSource) : ISqlExecutor
{
    public NpgsqlDataSource DataSource => dataSource;

    public async Task<SqlTransaction> BeginAsync(CancellationToken ct)
    {
        var connection = await dataSource.OpenConnectionAsync(ct);
        var transaction = await connection.BeginTransactionAsync(ct);
        return new SqlTransaction(connection, transaction);
    }

    /// <summary>在事务中执行；委托正常返回即提交，抛异常则回滚。</summary>
    public async Task<T> InTransactionAsync<T>(Func<SqlTransaction, Task<T>> work, CancellationToken ct)
    {
        await using var tx = await BeginAsync(ct);
        var result = await work(tx);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<int> ExecuteAsync(string sql, CancellationToken ct, Action<SqlParams>? parameters = null)
    {
        await using var command = Create(sql, parameters);
        return await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<List<T>> QueryAsync<T>(string sql, Func<NpgsqlDataReader, T> map, CancellationToken ct, Action<SqlParams>? parameters = null)
    {
        await using var command = Create(sql, parameters);
        return await SqlCommands.ReadAllAsync(command, map, ct);
    }

    public async Task<T?> QueryFirstAsync<T>(string sql, Func<NpgsqlDataReader, T> map, CancellationToken ct, Action<SqlParams>? parameters = null) where T : class
    {
        await using var command = Create(sql, parameters);
        return await SqlCommands.ReadFirstAsync(command, map, ct);
    }

    public async Task<T?> ScalarAsync<T>(string sql, CancellationToken ct, Action<SqlParams>? parameters = null)
    {
        await using var command = Create(sql, parameters);
        return SqlCommands.ConvertScalar<T>(await command.ExecuteScalarAsync(ct));
    }

    private NpgsqlCommand Create(string sql, Action<SqlParams>? parameters)
    {
        var command = dataSource.CreateCommand(sql);
        parameters?.Invoke(new SqlParams(command.Parameters));
        return command;
    }
}

/// <summary>一个打开的事务。释放时未提交则回滚。</summary>
public sealed class SqlTransaction(NpgsqlConnection connection, NpgsqlTransaction transaction) : ISqlExecutor, IAsyncDisposable
{
    private bool _completed;

    public NpgsqlConnection Connection => connection;

    public async Task CommitAsync(CancellationToken ct)
    {
        await transaction.CommitAsync(ct);
        _completed = true;
    }

    public async Task<int> ExecuteAsync(string sql, CancellationToken ct, Action<SqlParams>? parameters = null)
    {
        await using var command = Create(sql, parameters);
        return await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<List<T>> QueryAsync<T>(string sql, Func<NpgsqlDataReader, T> map, CancellationToken ct, Action<SqlParams>? parameters = null)
    {
        await using var command = Create(sql, parameters);
        return await SqlCommands.ReadAllAsync(command, map, ct);
    }

    public async Task<T?> QueryFirstAsync<T>(string sql, Func<NpgsqlDataReader, T> map, CancellationToken ct, Action<SqlParams>? parameters = null) where T : class
    {
        await using var command = Create(sql, parameters);
        return await SqlCommands.ReadFirstAsync(command, map, ct);
    }

    public async Task<T?> ScalarAsync<T>(string sql, CancellationToken ct, Action<SqlParams>? parameters = null)
    {
        await using var command = Create(sql, parameters);
        return SqlCommands.ConvertScalar<T>(await command.ExecuteScalarAsync(ct));
    }

    public async ValueTask DisposeAsync()
    {
        if (!_completed && connection.State == ConnectionState.Open)
        {
            try { await transaction.RollbackAsync(); } catch (NpgsqlException) { /* 连接已断开 */ }
        }
        await transaction.DisposeAsync();
        await connection.DisposeAsync();
    }

    private NpgsqlCommand Create(string sql, Action<SqlParams>? parameters)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        parameters?.Invoke(new SqlParams(command.Parameters));
        return command;
    }
}

internal static class SqlCommands
{
    public static async Task<List<T>> ReadAllAsync<T>(NpgsqlCommand command, Func<NpgsqlDataReader, T> map, CancellationToken ct)
    {
        await using var reader = await command.ExecuteReaderAsync(ct);
        var list = new List<T>();
        while (await reader.ReadAsync(ct)) list.Add(map(reader));
        return list;
    }

    public static async Task<T?> ReadFirstAsync<T>(NpgsqlCommand command, Func<NpgsqlDataReader, T> map, CancellationToken ct) where T : class
    {
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, ct);
        return await reader.ReadAsync(ct) ? map(reader) : null;
    }

    public static T? ConvertScalar<T>(object? value)
        => value is null or DBNull ? default : value is T typed ? typed : (T)Convert.ChangeType(value, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T));
}

/// <summary>强类型参数。每个重载都显式指定 PostgreSQL 类型，null 也能正确推断。</summary>
public readonly struct SqlParams(NpgsqlParameterCollection parameters)
{
    public SqlParams Add(string name, string? value) => Typed(name, value, NpgsqlDbType.Text);
    public SqlParams Add(string name, Guid value) => Typed(name, value, NpgsqlDbType.Uuid);
    public SqlParams Add(string name, Guid? value) => Typed(name, value, NpgsqlDbType.Uuid);
    public SqlParams Add(string name, int value) => Typed(name, value, NpgsqlDbType.Integer);
    public SqlParams Add(string name, int? value) => Typed(name, value, NpgsqlDbType.Integer);
    public SqlParams Add(string name, long value) => Typed(name, value, NpgsqlDbType.Bigint);
    public SqlParams Add(string name, long? value) => Typed(name, value, NpgsqlDbType.Bigint);
    public SqlParams Add(string name, bool value) => Typed(name, value, NpgsqlDbType.Boolean);
    public SqlParams Add(string name, bool? value) => Typed(name, value, NpgsqlDbType.Boolean);
    public SqlParams Add(string name, DateTimeOffset value) => Typed(name, value.ToUniversalTime(), NpgsqlDbType.TimestampTz);
    public SqlParams Add(string name, DateTimeOffset? value) => Typed(name, value?.ToUniversalTime(), NpgsqlDbType.TimestampTz);

    /// <summary>text[]：标签、作用域、IN 查询（<c>= ANY(@names)</c>）。</summary>
    public SqlParams Add(string name, IEnumerable<string> values)
    {
        parameters.Add(new NpgsqlParameter<string[]>(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { TypedValue = values.ToArray() });
        return this;
    }

    /// <summary>uuid[]：<c>= ANY(@ids)</c>。</summary>
    public SqlParams Add(string name, IEnumerable<Guid> values)
    {
        parameters.Add(new NpgsqlParameter<Guid[]>(name, NpgsqlDbType.Array | NpgsqlDbType.Uuid) { TypedValue = values.ToArray() });
        return this;
    }

    /// <summary>bytea：二进制内容（如图片）。</summary>
    public SqlParams Add(string name, byte[]? value) => Typed(name, value, NpgsqlDbType.Bytea);

    /// <summary>jsonb：传入已序列化的 JSON 文本（序列化用源生成的 JsonTypeInfo）。</summary>
    public SqlParams Json(string name, string json) => Typed(name, json, NpgsqlDbType.Jsonb);

    private SqlParams Typed<T>(string name, T value, NpgsqlDbType type)
    {
        parameters.Add(value is null
            ? new NpgsqlParameter(name, type) { Value = DBNull.Value }
            : new NpgsqlParameter<T>(name, type) { TypedValue = value });
        return this;
    }
}

/// <summary>按列名读取。列名与 SELECT 中的别名一致（snake_case）。</summary>
public static class SqlReaderExtensions
{
    public static string Str(this NpgsqlDataReader r, string column) => r.GetString(r.GetOrdinal(column));

    public static string? StrN(this NpgsqlDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? null : r.GetString(i);
    }

    public static Guid Uuid(this NpgsqlDataReader r, string column) => r.GetGuid(r.GetOrdinal(column));

    public static Guid? UuidN(this NpgsqlDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? null : r.GetGuid(i);
    }

    public static int Int(this NpgsqlDataReader r, string column) => r.GetInt32(r.GetOrdinal(column));

    public static int? IntN(this NpgsqlDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? null : r.GetInt32(i);
    }

    public static long Long(this NpgsqlDataReader r, string column) => r.GetInt64(r.GetOrdinal(column));

    public static bool Bool(this NpgsqlDataReader r, string column) => r.GetBoolean(r.GetOrdinal(column));

    public static byte[] Bytes(this NpgsqlDataReader r, string column) => r.GetFieldValue<byte[]>(r.GetOrdinal(column));

    public static DateTimeOffset Time(this NpgsqlDataReader r, string column)
        => r.GetFieldValue<DateTimeOffset>(r.GetOrdinal(column));

    public static DateTimeOffset? TimeN(this NpgsqlDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? null : r.GetFieldValue<DateTimeOffset>(i);
    }

    public static List<string> Strings(this NpgsqlDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? [] : [.. r.GetFieldValue<string[]>(i)];
    }

    /// <summary>以字符串存储的枚举（与 EF 时代的 HasConversion&lt;string&gt; 一致）。</summary>
    public static TEnum Enum<TEnum>(this NpgsqlDataReader r, string column) where TEnum : struct, System.Enum
        => System.Enum.Parse<TEnum>(r.GetString(r.GetOrdinal(column)));
}
