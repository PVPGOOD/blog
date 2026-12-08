namespace Blog.BuildingBlocks.Security;

/// <summary>
/// 加密需要落库的第三方凭据（如 Gitea 令牌、Webhook 密钥）。
/// 实现由入口层提供（ASP.NET Core DataProtection，密钥持久化在卷里），模块只依赖这个接口。
/// </summary>
public interface ISecretProtector
{
    /// <summary>加密。<paramref name="purpose"/> 区分用途，不同用途的密文不能互相解密。</summary>
    string Protect(string purpose, string plaintext);

    /// <summary>解密；密文被篡改或密钥丢失时返回 null。</summary>
    string? Unprotect(string purpose, string ciphertext);
}
