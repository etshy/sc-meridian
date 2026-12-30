using System.IO;
using System.Security.Cryptography;
using System.Text;
namespace Meridian.App;

/// <summary>Keeps the passphrase encrypted by Windows (DPAPI), readable only by this account on this PC.</summary>
public sealed class SecretStore(string file)
{
    /// <summary>The game's rule: 1 to 128 printable ASCII characters, with no space at either end.</summary>
    public static bool IsValid(string s) => s.Length is > 0 and <= 128 && s.All(c => c is >= ' ' and <= '~') && s.Trim() == s;

    public void Save(string secret)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser));
    }

    public string? Load()
    {
        try
        {
            if (!File.Exists(file)) return null;
            var s = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser));
            return IsValid(s) ? s : null;
        }
        catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void Clear() => File.Delete(file);
}
