using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace Blog.Modules.Identity.Application;

/// <summary>argon2id 密码哈希，格式：<c>$argon2id$v=19$m=65536,t=3,p=2$&lt;salt&gt;$&lt;hash&gt;</c>。</summary>
internal static class PasswordHasher
{
    public const int MaxPasswordLength = 200;
    public const int MinPasswordLength = 8;

    private const int SaltBytes = 16;
    private const int HashBytes = 32;
    private const int Iterations = 3;
    private const int MemoryKb = 65_536;
    private const int Parallelism = 2;

    /// <summary>账号不存在时用它做一次等价计算，避免通过响应时间判断账号是否存在。</summary>
    public static readonly string DummyHash = Hash("dummy-password-for-timing");

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Compute(password, salt, Iterations, MemoryKb, Parallelism, HashBytes);
        return $"$argon2id$v=19$m={MemoryKb},t={Iterations},p={Parallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string encoded)
    {
        if (string.IsNullOrEmpty(password) || password.Length > MaxPasswordLength || string.IsNullOrEmpty(encoded))
            return false;

        var parts = encoded.Split('$', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5 || parts[0] != "argon2id") return false;

        var map = parts[2].Split(',').Select(kv => kv.Split('=')).Where(kv => kv.Length == 2).ToDictionary(kv => kv[0], kv => kv[1]);
        if (!map.TryGetValue("m", out var m) || !int.TryParse(m, out var memory)) return false;
        if (!map.TryGetValue("t", out var t) || !int.TryParse(t, out var iterations)) return false;
        if (!map.TryGetValue("p", out var p) || !int.TryParse(p, out var parallelism)) return false;

        try
        {
            var salt = Convert.FromBase64String(parts[3]);
            var expected = Convert.FromBase64String(parts[4]);
            var actual = Compute(password, salt, iterations, memory, parallelism, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Compute(string password, byte[] salt, int iterations, int memoryKb, int parallelism, int length)
    {
        using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            DegreeOfParallelism = parallelism,
            MemorySize = memoryKb,
            Iterations = iterations,
        };
        return argon2.GetBytes(length);
    }
}
