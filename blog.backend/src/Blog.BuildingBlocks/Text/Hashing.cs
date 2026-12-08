using System.Security.Cryptography;
using System.Text;

namespace Blog.BuildingBlocks.Text;

public static class Hashing
{
    public static string Sha256Hex(string input)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();

    public static string ShortHash(string input, int length)
    {
        var hex = Sha256Hex(input);
        return hex[..Math.Clamp(length, 1, hex.Length)];
    }

    /// <summary>IP 只存 SHA-256 前 32 位十六进制，用于去重与风控，不可逆。</summary>
    public static string? HashIp(string? ip) => string.IsNullOrWhiteSpace(ip) ? null : ShortHash(ip, 32);

    public static string? Truncate(string? value, int max)
        => string.IsNullOrEmpty(value) ? null : value.Length <= max ? value : value[..max];

    /// <summary>生成 URL 安全的随机令牌。</summary>
    public static string RandomToken(int bytes = 32)
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
}
