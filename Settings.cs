using System.Text.Json;

namespace Marmor;

public sealed class Bookmark
{
    public string Title { get; set; }
    public string Url { get; set; }
    public string Folder { get; set; }
}

public sealed class Settings
{
    public static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Marmor");
    static string FilePath => Path.Combine(Dir, "settings.json");

    public static readonly (string Name, string Url)[] Engines =
    {
        ("DuckDuckGo", "https://duckduckgo.com/?q="),
        ("Google", "https://www.google.com/search?q="),
        ("Bing", "https://www.bing.com/search?q="),
        ("Startpage", "https://www.startpage.com/do/search?q="),
    };

    public string Search { get; set; } = Engines[0].Url;
    public bool AdBlock { get; set; } = true;
    public HashSet<string> AdAllow { get; set; } = new();
    public bool VpnOn { get; set; }
    public string Proxy { get; set; } = "socks5://127.0.0.1:9050";
    public bool OfferSavePasswords { get; set; } = true;
    public HashSet<string> NeverSave { get; set; } = new();
    public int SleepAfterMinutes { get; set; } = 5;
    public bool ForceGpu { get; set; }
    public List<Bookmark> Bookmarks { get; set; } = new();

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
                if (string.IsNullOrWhiteSpace(s.Search) || s.Search.Contains("search.brave.com")) s.Search = Engines[0].Url;
                return s;
            }
        }
        catch { }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
