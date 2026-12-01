using System.Net;

namespace Marmor;

/// <summary>Domain-based ad/tracker blocker. Lookups are allocation-free (span-based hash lookup).</summary>
public sealed class AdBlocker
{
    public const string ListUrl = "https://raw.githubusercontent.com/StevenBlack/hosts/master/hosts";
    static string CachePath => Path.Combine(Settings.Dir, "blocklist.txt");

    static readonly string[] Seed =
    {
        "doubleclick.net", "googlesyndication.com", "googleadservices.com", "google-analytics.com",
        "googletagmanager.com", "googletagservices.com", "adservice.google.com", "adnxs.com", "adsrvr.org",
        "advertising.com", "amazon-adsystem.com", "criteo.com", "criteo.net", "taboola.com", "outbrain.com",
        "scorecardresearch.com", "quantserve.com", "moatads.com", "rubiconproject.com", "pubmatic.com",
        "openx.net", "casalemedia.com", "adform.net", "smartadserver.com", "yieldmo.com", "media.net",
        "zedo.com", "hotjar.com", "mixpanel.com", "bat.bing.com", "ads.linkedin.com", "ads-twitter.com",
        "ads.yahoo.com", "analytics.yahoo.com", "adcolony.com", "applovin.com", "popads.net", "popcash.net",
        "propellerads.com", "exoclick.com", "trafficjunky.net", "adskeeper.com", "mgid.com", "revcontent.com",
        "sharethrough.com", "teads.tv", "3lift.com", "indexww.com", "bidswitch.net", "contextweb.com",
        "sovrn.com", "lijit.com", "yieldlab.net", "adition.com", "adsafeprotected.com", "doubleverify.com",
    };

    volatile HashSet<string> _set = new(Seed, StringComparer.Ordinal);

    public int Count => _set.Count;
    public int ListCount { get; private set; }

    public void LoadCached()
    {
        try
        {
            if (!File.Exists(CachePath)) return;
            var set = new HashSet<string>(Seed, StringComparer.Ordinal);
            int n = 0;
            foreach (var line in File.ReadLines(CachePath))
            {
                var d = line.Trim();
                if (d.Length > 0 && set.Add(d)) n++;
            }
            _set = set;
            ListCount = n;
        }
        catch { }
    }

    public async Task<int> UpdateAsync(string proxy = null)
    {
        var handler = new HttpClientHandler();
        if (!string.IsNullOrWhiteSpace(proxy)) { handler.Proxy = new WebProxy(proxy); handler.UseProxy = true; }
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Marmor/1.0");

        var domains = Parse(await http.GetStringAsync(ListUrl));
        if (domains.Count < 1000) throw new InvalidDataException("Blocklist looks empty.");

        Directory.CreateDirectory(Settings.Dir);
        await File.WriteAllLinesAsync(CachePath, domains);

        var set = new HashSet<string>(Seed, StringComparer.Ordinal);
        set.UnionWith(domains);
        _set = set;
        ListCount = domains.Count;
        GC.Collect(2, GCCollectionMode.Optimized, false, true);
        return set.Count;
    }

    static List<string> Parse(string text)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        char[] ends = { '^', '/', '$' };
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or '!' or '[') continue;
            int hash = line.IndexOf('#');
            if (hash > 0) line = line[..hash].Trim();

            string d = null;
            if (line.StartsWith("||"))
            {
                int end = line.IndexOfAny(ends, 2);
                d = end < 0 ? line[2..] : line[2..end];
            }
            else
            {
                var parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && (parts[0] == "0.0.0.0" || parts[0] == "127.0.0.1")) d = parts[1];
                else if (parts.Length == 1) d = parts[0];
            }
            if (d == null) continue;
            d = d.ToLowerInvariant();
            if (!d.Contains('.') || d.Contains('*') || d == "0.0.0.0" || d == "localhost.localdomain") continue;
            if (seen.Add(d)) list.Add(d);
        }
        return list;
    }

    /// <summary>True when the request URL's host (or a parent domain) is on the list and isn't first-party to the page.</summary>
    public bool ShouldBlock(string url, string pageHost)
    {
        int s = url.IndexOf("://", StringComparison.Ordinal);
        if (s < 0) return false;
        s += 3;
        var rest = url.AsSpan(s);
        int e = rest.IndexOfAny('/', '?', '#');
        var host = e < 0 ? rest : rest[..e];
        int at = host.LastIndexOf('@');
        if (at >= 0) host = host[(at + 1)..];
        if (host.Length == 0 || host[0] == '[') return false;
        int colon = host.IndexOf(':');
        if (colon >= 0) host = host[..colon];
        if (host.Length == 0) return false;

        if (!string.IsNullOrEmpty(pageHost) &&
            Site(host).Equals(Site(pageHost.AsSpan()), StringComparison.OrdinalIgnoreCase))
            return false;

        var look = _set.GetAlternateLookup<ReadOnlySpan<char>>();
        while (true)
        {
            if (look.Contains(host)) return true;
            int dot = host.IndexOf('.');
            if (dot < 0) return false;
            host = host[(dot + 1)..];
            if (host.IndexOf('.') < 0) return false;
        }
    }

    static ReadOnlySpan<char> Site(ReadOnlySpan<char> h)
    {
        int last = h.LastIndexOf('.');
        if (last <= 0) return h;
        int prev = h[..last].LastIndexOf('.');
        return prev < 0 ? h : h[(prev + 1)..];
    }
}
