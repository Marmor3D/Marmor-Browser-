using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace Marmor;

/// <summary>A Chromium browser Marmor can import from (Brave, Google Chrome).</summary>
public sealed record ImportSource(string Name, string Root, string PasswordPage)
{
    public bool Installed => Directory.Exists(Root);

    static string Local(params string[] parts) => Path.Combine(
        new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) }.Concat(parts).ToArray());

    public static readonly ImportSource Brave = new("Brave", Local("BraveSoftware", "Brave-Browser", "User Data"), "brave://password-manager/settings");
    public static readonly ImportSource Chrome = new("Google Chrome", Local("Google", "Chrome", "User Data"), "chrome://password-manager/settings");
    public static readonly ImportSource[] All = { Brave, Chrome };
}

/// <summary>Reads passwords and bookmarks from the local profile(s) of Brave or Chrome for the current Windows user.
/// Marmor never needs those browsers to run; this is a one-time copy of your data.</summary>
public static class BrowserImport
{

    public sealed class PwResult
    {
        public List<Credential> Items = new();
        public int AppBound, Failed;
        public string Error;
    }

    static IEnumerable<string> Profiles(ImportSource src) => !src.Installed
        ? Enumerable.Empty<string>()
        : Directory.EnumerateDirectories(src.Root).Where(d =>
        {
            var n = Path.GetFileName(d);
            return n == "Default" || n.StartsWith("Profile ", StringComparison.Ordinal);
        });

    // ---------- passwords ----------

    public static PwResult ReadPasswords(ImportSource source)
    {
        var r = new PwResult();
        byte[] key;
        try { key = MasterKey(source); }
        catch (Exception ex) { r.Error = $"Couldn't unlock {source.Name}'s key store: " + ex.Message; return r; }

        foreach (var profile in Profiles(source))
        foreach (var name in new[] { "Login Data", "Login Data For Account" })
        {
            var src = Path.Combine(profile, name);
            if (!File.Exists(src)) continue;
            var tmp = Path.Combine(Path.GetTempPath(), "marmor-" + Guid.NewGuid().ToString("N") + ".db");
            try
            {
                CopyShared(src, tmp);
                var cs = new SqliteConnectionStringBuilder { DataSource = tmp, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
                using var con = new SqliteConnection(cs);
                con.Open();
                using var cmd = con.CreateCommand();
                cmd.CommandText = "SELECT origin_url, username_value, password_value FROM logins WHERE blacklisted_by_user = 0";
                using var rd = cmd.ExecuteReader();
                while (rd.Read())
                {
                    var url = rd.IsDBNull(0) ? "" : rd.GetString(0);
                    var user = rd.IsDBNull(1) ? "" : rd.GetString(1);
                    var blob = rd.IsDBNull(2) ? Array.Empty<byte>() : (byte[])rd.GetValue(2);
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) continue;

                    var pass = Decrypt(blob, key, out bool appBound);
                    if (appBound) { r.AppBound++; continue; }
                    if (string.IsNullOrEmpty(pass)) { r.Failed++; continue; }
                    r.Items.Add(new Credential { Host = u.Host, Url = u.GetLeftPart(UriPartial.Authority), User = user, Pass = pass });
                }
            }
            catch { r.Failed++; }
            finally { try { File.Delete(tmp); } catch { } }
        }
        CryptographicOperations.ZeroMemory(key);
        return r;
    }

    static byte[] MasterKey(ImportSource source)
    {
        var state = JsonNode.Parse(ReadShared(Path.Combine(source.Root, "Local State")));
        var b64 = state?["os_crypt"]?["encrypted_key"]?.GetValue<string>() ?? throw new InvalidDataException("no os_crypt key");
        var enc = Convert.FromBase64String(b64);
        if (enc.Length < 5 || Encoding.ASCII.GetString(enc, 0, 5) != "DPAPI") throw new InvalidDataException("unexpected key format");
        return ProtectedData.Unprotect(enc[5..], null, DataProtectionScope.CurrentUser);
    }

    static string Decrypt(byte[] b, byte[] key, out bool appBound)
    {
        appBound = false;
        if (b.Length == 0) return null;
        try
        {
            if (b.Length > 3 && b[0] == 'v' && b[1] == '2' && b[2] == '0') { appBound = true; return null; }
            if (b.Length > 31 && b[0] == 'v' && b[1] == '1' && (b[2] == '0' || b[2] == '1'))
            {
                var nonce = b.AsSpan(3, 12);
                var tag = b.AsSpan(b.Length - 16);
                var ct = b.AsSpan(15, b.Length - 31);
                var pt = new byte[ct.Length];
                using var gcm = new AesGcm(key, 16);
                gcm.Decrypt(nonce, ct, tag, pt);
                return Encoding.UTF8.GetString(pt);
            }
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(b, null, DataProtectionScope.CurrentUser));
        }
        catch { return null; }
    }

    // ---------- CSV (brave:// or chrome://password-manager/settings → Export passwords) ----------

    public static List<Credential> ReadCsv(string path)
    {
        var rows = ParseCsv(File.ReadAllText(path));
        var list = new List<Credential>();
        if (rows.Count < 2) return list;
        var head = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Col(params string[] names) => names.Select(n => head.IndexOf(n)).FirstOrDefault(i => i >= 0, -1);
        int cu = Col("url", "login_uri", "website", "origin"), cn = Col("username", "login_username", "user", "email"), cp = Col("password", "login_password");
        if (cu < 0 || cp < 0) throw new InvalidDataException("CSV needs at least 'url' and 'password' columns.");

        foreach (var row in rows.Skip(1))
        {
            string Get(int i) => i >= 0 && i < row.Count ? row[i] : "";
            if (!Uri.TryCreate(Get(cu), UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) continue;
            var pass = Get(cp);
            if (pass.Length == 0) continue;
            list.Add(new Credential { Host = u.Host, Url = u.GetLeftPart(UriPartial.Authority), User = Get(cn), Pass = pass });
        }
        return list;
    }

    static List<List<string>> ParseCsv(string s)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var f = new StringBuilder();
        bool q = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (q)
            {
                if (c == '"') { if (i + 1 < s.Length && s[i + 1] == '"') { f.Append('"'); i++; } else q = false; }
                else f.Append(c);
            }
            else if (c == '"') q = true;
            else if (c == ',') { row.Add(f.ToString()); f.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < s.Length && s[i + 1] == '\n') i++;
                row.Add(f.ToString()); f.Clear();
                if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
                row = new List<string>();
            }
            else f.Append(c);
        }
        if (f.Length > 0 || row.Count > 0) { row.Add(f.ToString()); rows.Add(row); }
        return rows;
    }

    // ---------- bookmarks ----------

    public static List<Bookmark> ReadBookmarks(ImportSource source)
    {
        var list = new List<Bookmark>();
        foreach (var p in Profiles(source))
        {
            var file = Path.Combine(p, "Bookmarks");
            if (!File.Exists(file)) continue;
            try
            {
                if (JsonNode.Parse(ReadShared(file))?["roots"] is not JsonObject roots) continue;
                foreach (var kv in roots)
                    if (kv.Value is JsonObject root)
                        Walk(root, source.Name + " / " + ((string)root["name"] ?? kv.Key), list);
            }
            catch { }
        }
        return list;
    }

    static void Walk(JsonObject n, string folder, List<Bookmark> list)
    {
        if (n["children"] is not JsonArray children) return;
        foreach (var c in children.OfType<JsonObject>())
        {
            var type = (string)c["type"];
            if (type == "url")
            {
                var url = (string)c["url"];
                if (url != null && (url.StartsWith("http://") || url.StartsWith("https://")))
                    list.Add(new Bookmark { Title = (string)c["name"], Url = url, Folder = folder });
            }
            else if (type == "folder")
                Walk(c, folder + " / " + (string)c["name"], list);
        }
    }

    // ---------- helpers: read files the other browser may have open ----------

    static string ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs);
        return sr.ReadToEnd();
    }

    static void CopyShared(string src, string dst)
    {
        using var i = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var o = new FileStream(dst, FileMode.Create, FileAccess.Write);
        i.CopyTo(o);
    }
}
