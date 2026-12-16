using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Password store: a JSON array encrypted with Windows DPAPI, so only this Windows user can read it.
static class Vault
{
    public static string FilePath;

    public static string Load()
    {
        if (!File.Exists(FilePath)) return "[]";
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(bytes);
    }

    public static void Save(string json)
    {
        using (var doc = JsonDocument.Parse(json))
            if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException("vault must be an array");

        var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(json), null, DataProtectionScope.CurrentUser);
        var tmp = FilePath + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, FilePath, true); // write-then-rename so a crash never leaves a half-written vault
    }
}
