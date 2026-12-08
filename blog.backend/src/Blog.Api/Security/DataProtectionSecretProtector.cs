using System.Security.Cryptography;
using Blog.BuildingBlocks.Security;
using Microsoft.AspNetCore.DataProtection;

namespace Blog.Api.Security;

/// <summary>
/// 用 ASP.NET Core DataProtection 加密落库的第三方凭据。密钥环持久化在卷里（DataProtection:KeysPath），
/// 重建容器后仍可解密；密钥环丢失时解密返回 null，调用方提示重新填写。
/// </summary>
internal sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    private const string PurposePrefix = "blog.secrets.";

    public string Protect(string purpose, string plaintext) => provider.CreateProtector(PurposePrefix + purpose).Protect(plaintext);

    public string? Unprotect(string purpose, string ciphertext)
    {
        try
        {
            return provider.CreateProtector(PurposePrefix + purpose).Unprotect(ciphertext);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
