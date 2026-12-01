using System.Security.Cryptography;
using System.Text.Json;

namespace Marmor;

public sealed class Credential
{
    public string Host { get; set; }
    public string Url { get; set; }
    public string User { get; set; }
    public string Pass { get; set; }
}

/// <summary>Password store, encrypted at rest with Windows DPAPI (bound to your Windows account).</summary>
public sealed class Vault
{
    static readonly byte[] Entropy = "marmor-vault-v1"u8.ToArray();
    static string FilePath => Path.Combine(Settings.Dir, "vault.bin");

    public List<Credential> Items { get; private set; } = new();

    public static Vault Load()
    {
        var v = new Vault();
        if (!File.Exists(FilePath)) return v;
        try
        {
            var raw = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), Entropy, DataProtectionScope.CurrentUser);
            v.Items = JsonSerializer.Deserialize<List<Credential>>(raw) ?? new();
            CryptographicOperations.ZeroMemory(raw);
        }
        catch
        {
            // Never silently overwrite an unreadable vault.
            try { File.Move(FilePath, FilePath + ".unreadable-" + DateTime.Now.ToString("yyyyMMddHHmmss")); } catch { }
        }
        return v;
    }

    public void Save()
    {
        Directory.CreateDirectory(Settings.Dir);
        var raw = JsonSerializer.SerializeToUtf8Bytes(Items);
        var tmp = FilePath + ".tmp";
        File.WriteAllBytes(tmp, ProtectedData.Protect(raw, Entropy, DataProtectionScope.CurrentUser));
        CryptographicOperations.ZeroMemory(raw);
        File.Move(tmp, FilePath, true);
    }

    public static string Norm(string host)
    {
        host = (host ?? "").ToLowerInvariant();
        return host.StartsWith("www.") ? host[4..] : host;
    }

    public IEnumerable<Credential> For(string host)
    {
        host = Norm(host);
        return host.Length == 0 ? Enumerable.Empty<Credential>() : Items.Where(c => c.Host == host);
    }

    public bool Upsert(Credential c)
    {
        c.Host = Norm(c.Host);
        c.User ??= "";
        var e = Items.FirstOrDefault(x => x.Host == c.Host && x.User == c.User);
        if (e == null) { Items.Add(c); return true; }
        if (e.Pass == c.Pass) return false;
        e.Pass = c.Pass;
        return true;
    }

    public int Merge(IEnumerable<Credential> list) => list.Count(Upsert);
}
