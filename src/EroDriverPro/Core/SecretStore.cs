using System.Security.Cryptography;
using System.Text;

namespace EroDriverPro.Core;

/// <summary>Parolaları Windows DPAPI (geçerli kullanıcı) ile korur. Düz metin olarak diske yazılmaz.</summary>
public static class SecretStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ERO-DRIVER-PRO-v1");

    public static string Protect(string secret)
        => Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), Entropy, DataProtectionScope.CurrentUser));

    public static string? Unprotect(string? b64)
    {
        if (string.IsNullOrEmpty(b64)) return null;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(b64), Entropy, DataProtectionScope.CurrentUser)); }
        catch { return null; }
    }
}
