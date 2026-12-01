using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Marmor;

sealed class BrowserTab
{
    public WebView2 View;
    public string Title = "New tab";
    public string Host = "";
    public string PendingNav;
    public bool Loading;
    public int Blocked;
    public DateTime LastActive = DateTime.UtcNow;

    public CoreWebView2 Core => View == null || View.IsDisposed ? null : View.CoreWebView2;
    public string Url { get { try { return Core?.Source ?? ""; } catch { return ""; } } }
    public bool Suspended { get { try { return Core?.IsSuspended == true; } catch { return false; } } }
}

sealed class MainForm : Form
{
    public const string StartUrl = "marmor:start";

    public readonly List<BrowserTab> Tabs = new();
    public BrowserTab Active;
    public readonly Settings Cfg = Settings.Load();
    public readonly AdBlocker Blocker = new();
    public readonly Vault Vault = Vault.Load();
    public int TotalBlocked;

    readonly TopBar _bar;
    readonly InfoBar _info;
    readonly Panel _content;
    readonly Stack<string> _closed = new();
    readonly System.Windows.Forms.Timer _sweep = new() { Interval = 30_000 };
    readonly string[] _startUrls;
    CoreWebView2Environment _env;
    ContextMenuStrip _menu;
    bool _profileReady, _fullscreen, _selectOnClick;
    FormWindowState _preFullscreen;

    public MainForm(string[] urls)
    {
        _startUrls = urls.Length > 0 ? urls : new[] { StartUrl };
        Text = "Marmor";
        Icon = Theme.AppIcon;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(S(1240), S(780));
        MinimumSize = new Size(S(640), S(360));

        _content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
        _info = new InfoBar { Dock = DockStyle.Top, Visible = false, Height = S(40) };
        _bar = new TopBar(this) { Dock = DockStyle.Top };
        Controls.Add(_content);
        Controls.Add(_info);
        Controls.Add(_bar);

        var a = _bar.Address;
        a.AutoCompleteMode = AutoCompleteMode.Suggest;
        a.AutoCompleteSource = AutoCompleteSource.CustomSource;
        RefreshAutocomplete();
        a.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Go(a.Text); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; a.Text = DisplayUrl(Active); Active?.View.Focus(); }
        };
        a.Enter += (_, _) => { _selectOnClick = true; a.SelectAll(); _bar.Invalidate(); };
        a.MouseUp += (_, _) => { if (_selectOnClick && a.SelectionLength == 0) a.SelectAll(); _selectOnClick = false; };
        a.Leave += (_, _) => { a.Text = DisplayUrl(Active); _bar.Invalidate(); };

        _sweep.Tick += async (_, _) => await SleepIdleTabsAsync(force: false);
        _sweep.Start();
    }

    int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    /// <summary>Height of the grab zone along the top edge for resizing (the sides/bottom use the normal invisible border).</summary>
    public int ResizeGrip => S(7);

    // ================= startup / engine =================

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _ = Task.Run(async () =>
        {
            Blocker.LoadCached();
            if (Blocker.ListCount == 0)
                try { await Blocker.UpdateAsync(Cfg.VpnOn ? Cfg.Proxy : null); } catch { }
        });

        try
        {
            _env = await CreateEnvironmentAsync();
            for (int i = 0; i < _startUrls.Length; i++)
                await NewTab(_startUrls[i], activate: i == 0, at: Tabs.Count);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this, "Marmor needs the Microsoft Edge WebView2 Runtime.\nGet it from https://go.microsoft.com/fwlink/p/?LinkId=2124703",
                "Marmor", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    async Task<CoreWebView2Environment> CreateEnvironmentAsync()
    {
        var args = new List<string>
        {
            // GPU acceleration stays on (engine default: GPU compositing, raster and video decode
            // on every driver the engine trusts). Forcing it past the driver blocklist is opt-in
            // because it can make text disappear or pages render garbled on some GPUs.
            "--enable-accelerated-video-decode",
            // memory diet
            "--renderer-process-limit=4", "--disable-background-networking", "--disable-sync",
            "--no-first-run", "--disable-breakpad", "--dns-prefetch-disable",
            "--disable-features=BackForwardCache,Translate,MediaRouter,OptimizationHints,AutofillServerCommunication,msEdgeShoppingAssistant",
        };
        if (Cfg.ForceGpu)
            args.AddRange(new[] { "--enable-gpu-rasterization", "--enable-zero-copy", "--ignore-gpu-blocklist" });
        if (Cfg.VpnOn && !string.IsNullOrWhiteSpace(Cfg.Proxy))
        {
            args.Add("--proxy-server=" + Cfg.Proxy.Trim());
            args.Add("--force-webrtc-ip-handling-policy=disable_non_proxied_udp"); // no WebRTC IP leaks
            args.Add("--webrtc-ip-handling-policy=disable_non_proxied_udp");
        }
        var opts = new CoreWebView2EnvironmentOptions(string.Join(' ', args))
        {
            AllowSingleSignOnUsingOSPrimaryAccount = false,
            EnableTrackingPrevention = true,
        };
        return await CoreWebView2Environment.CreateAsync(null, Path.Combine(Settings.Dir, "Profile"), opts);
    }

    // ================= tabs =================

    public async Task<BrowserTab> NewTab(string url, bool activate = true, CoreWebView2NewWindowRequestedEventArgs req = null, int? at = null)
    {
        if (_env == null) return null;
        var t = new BrowserTab
        {
            View = new WebView2 { Dock = DockStyle.Fill, Visible = false, DefaultBackgroundColor = Theme.Bg },
        };
        _content.Controls.Add(t.View);
        int idx = at ?? (Active == null ? Tabs.Count : Tabs.IndexOf(Active) + 1);
        Tabs.Insert(Math.Clamp(idx, 0, Tabs.Count), t);
        if (activate) Activate(t); else _bar.Invalidate();

        try
        {
            await t.View.EnsureCoreWebView2Async(_env);
            await WireAsync(t);
        }
        catch (ObjectDisposedException) { return null; }
        catch (Exception ex) when (ex is not WebView2RuntimeNotFoundException)
        {
            _info.Toast("Couldn't start tab: " + ex.Message);
            return null;
        }

        if (req != null) req.NewWindow = t.Core;
        else if (!string.IsNullOrEmpty(url)) Open(t, url);
        if (t == Active && (string.IsNullOrEmpty(url) || url == StartUrl)) FocusAddress();
        return t;
    }

    async Task WireAsync(BrowserTab t)
    {
        var c = t.Core;
        var s = c.Settings;
        s.IsPasswordAutosaveEnabled = false;   // Marmor manages passwords itself
        s.IsStatusBarEnabled = true;
        s.AreDevToolsEnabled = true;

        if (!_profileReady)
        {
            _profileReady = true;
            try
            {
                c.Profile.PreferredTrackingPreventionLevel = CoreWebView2TrackingPreventionLevel.Strict;
                c.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
            }
            catch { }
        }

        c.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        c.WebResourceRequested += (_, e) => OnRequest(t, e);
        c.NavigationStarting += (_, e) =>
        {
            t.Loading = true;
            t.PendingNav = e.Uri;
            t.Host = HostOf(e.Uri);
            // Real web pages assume a white canvas; only Marmor's own start page is dark.
            try { t.View.DefaultBackgroundColor = e.Uri.StartsWith("http") || e.Uri.StartsWith("file:") ? Color.White : Theme.Bg; } catch { }
            if (!e.IsRedirected) t.Blocked = 0;
            RefreshChrome(t);
        };
        c.NavigationCompleted += async (_, e) =>
        {
            t.Loading = false;
            t.PendingNav = null;
            RefreshChrome(t);
            if (e.IsSuccess) await TryAutofillAsync(t);
        };
        c.SourceChanged += (_, _) => { t.Host = HostOf(t.Url); RefreshChrome(t); };
        c.HistoryChanged += (_, _) => RefreshChrome(t);
        c.DocumentTitleChanged += (_, _) =>
        {
            var title = c.DocumentTitle;
            t.Title = string.IsNullOrWhiteSpace(title) || title == "about:blank" ? "New tab" : title;
            RefreshChrome(t);
        };
        c.IsDocumentPlayingAudioChanged += (_, _) => _bar.Invalidate();
        c.NewWindowRequested += async (_, e) =>
        {
            if (!e.IsUserInitiated) { e.Handled = true; return; }   // pop-up / pop-under blocker
            var d = e.GetDeferral();
            try { await NewTab(null, activate: true, req: e); }
            finally { d.Complete(); }
        };
        c.WindowCloseRequested += (_, _) => CloseTab(t);
        c.ContainsFullScreenElementChanged += (_, _) => SetFullscreen(c.ContainsFullScreenElement);
        c.WebMessageReceived += (_, e) => OnPageMessage(t, e);
        await c.AddScriptToExecuteOnDocumentCreatedAsync(Pages.PageScript);
    }

    public void Activate(BrowserTab t)
    {
        if (t == null) return;
        var prev = Active;
        Active = t;
        t.View.Visible = true;
        t.View.BringToFront();
        if (prev != null && prev != t && !prev.View.IsDisposed)
        {
            prev.View.Visible = false;
            prev.LastActive = DateTime.UtcNow;
            SetMemory(prev, CoreWebView2MemoryUsageTargetLevel.Low);
        }
        SetMemory(t, CoreWebView2MemoryUsageTargetLevel.Normal);
        t.LastActive = DateTime.UtcNow;
        RefreshChrome(t);
        if (string.IsNullOrEmpty(DisplayUrl(t)) && t.Core == null) FocusAddress();
        else if (!_bar.Address.Focused || prev != t) t.View.Focus();
    }

    public void CloseTab(BrowserTab t)
    {
        int i = Tabs.IndexOf(t);
        if (i < 0) return;
        var url = t.Url;
        if (!string.IsNullOrEmpty(url) && url != "about:blank") _closed.Push(url);
        Tabs.RemoveAt(i);
        if (Active == t)
        {
            Active = null;
            if (Tabs.Count > 0) Activate(Tabs[Math.Min(i, Tabs.Count - 1)]);
        }
        _content.Controls.Remove(t.View);
        t.View.Dispose();
        if (Tabs.Count == 0) _ = NewTab(StartUrl);
        _bar.Invalidate();
    }

    public void Cycle(int dir)
    {
        if (Tabs.Count < 2) return;
        int i = Tabs.IndexOf(Active);
        Activate(Tabs[((i + dir) % Tabs.Count + Tabs.Count) % Tabs.Count]);
    }

    public void NewTabCmd() => _ = NewTab(StartUrl);

    void ReopenClosed() { if (_closed.Count > 0) _ = NewTab(_closed.Pop()); }

    static void SetMemory(BrowserTab t, CoreWebView2MemoryUsageTargetLevel level)
    {
        try { if (t.Core != null) t.Core.MemoryUsageTargetLevel = level; } catch { }
    }

    /// <summary>Puts background tabs to sleep (renderer frozen, memory trimmed). They wake when clicked.</summary>
    async Task SleepIdleTabsAsync(bool force)
    {
        foreach (var t in Tabs.ToList())
        {
            if (t == Active || t.Core == null || t.Suspended || t.Loading) continue;
            if (!force && DateTime.UtcNow - t.LastActive < TimeSpan.FromMinutes(Math.Max(1, Cfg.SleepAfterMinutes))) continue;
            try
            {
                if (t.Core.IsDocumentPlayingAudio) continue;
                await t.Core.TrySuspendAsync();
            }
            catch { }
        }
        _bar.Invalidate();
    }

    // ================= navigation =================

    public void Go(string input)
    {
        var url = ToUrl(input);
        if (url == null || Active?.Core == null) return;
        Open(Active, url);
        Active.View.Focus();
    }

    void Open(BrowserTab t, string url)
    {
        if (t.Core == null) return;
        if (url == StartUrl) { t.Core.NavigateToString(StartPage()); return; }
        try { t.Core.Navigate(url); }
        catch (ArgumentException) { t.Core.Navigate(Cfg.Search + Uri.EscapeDataString(url)); }
    }

    string ToUrl(string s)
    {
        s = (s ?? "").Trim();
        if (s.Length == 0) return null;
        if (s.Equals(StartUrl, StringComparison.OrdinalIgnoreCase)) return StartUrl;
        if (Regex.IsMatch(s, @"^[a-zA-Z][a-zA-Z0-9+.-]*://") || s.StartsWith("about:") || s.StartsWith("edge://") || s.StartsWith("data:"))
            return s;
        bool looksLikeHost = !s.Contains(' ') && (s.Contains('.') || s.StartsWith("localhost"));
        if (!looksLikeHost) return Cfg.Search + Uri.EscapeDataString(s);
        if (s.StartsWith("localhost") || Regex.IsMatch(s, @"^\d{1,3}(\.\d{1,3}){3}")) return "http://" + s;
        return "https://" + s;
    }

    public void Back() { if (Active?.Core?.CanGoBack == true) Active.Core.GoBack(); }
    public void Forward() { if (Active?.Core?.CanGoForward == true) Active.Core.GoForward(); }

    public void ReloadOrStop()
    {
        var t = Active;
        if (t?.Core == null) return;
        if (t.Loading) t.Core.Stop();
        else if (t.Url == "about:blank") Open(t, StartUrl);
        else t.Core.Reload();
    }

    void FocusAddress()
    {
        _bar.Address.Focus();
        _bar.Address.SelectAll();
    }

    static string HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") ? Vault.Norm(u.Host) : "";

    static string DisplayUrl(BrowserTab t)
    {
        var u = t?.Url ?? "";
        return u == "about:blank" ? "" : u;
    }

    void RefreshChrome(BrowserTab t)
    {
        if (t != Active) { _bar.Invalidate(); return; }
        if (!_bar.Address.Focused) _bar.Address.Text = DisplayUrl(t);
        Text = t.Title + " — Marmor";
        _bar.Invalidate();
    }

    string StartPage()
    {
        var tiles = new StringBuilder();
        foreach (var b in Cfg.Bookmarks.Take(12))
        {
            var title = string.IsNullOrWhiteSpace(b.Title) ? b.Url : b.Title;
            tiles.Append("<a href=\"").Append(WebUtility.HtmlEncode(b.Url)).Append("\">")
                 .Append(WebUtility.HtmlEncode(title)).Append("</a>");
        }
        var stats = $"{TotalBlocked:N0} blocked this session · {Blocker.Count:N0} domains on blocklist · VPN {(Cfg.VpnOn ? "on" : "off")}";
        return Pages.Start.Replace("{{tiles}}", tiles.ToString()).Replace("{{stats}}", WebUtility.HtmlEncode(stats));
    }

    // ================= ad blocking =================

    void OnRequest(BrowserTab t, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (!Cfg.AdBlock) return;
        var uri = e.Request.Uri;
        if (e.ResourceContext == CoreWebView2WebResourceContext.Document && uri == t.PendingNav) return; // the page you asked for
        if (t.Host.Length > 0 && Cfg.AdAllow.Contains(t.Host)) return;
        if (!Blocker.ShouldBlock(uri, t.Host)) return;
        e.Response = _env.CreateWebResourceResponse(null, 403, "Blocked", "");
        t.Blocked++;
        TotalBlocked++;
        if (t == Active) _bar.Invalidate();
    }

    public bool SiteAllowed(BrowserTab t) => t != null && t.Host.Length > 0 && Cfg.AdAllow.Contains(t.Host);

    public void ToggleSiteBlock()
    {
        var t = Active;
        if (t == null || t.Host.Length == 0) return;
        if (!Cfg.AdBlock) { Cfg.AdBlock = true; }
        else if (!Cfg.AdAllow.Remove(t.Host)) Cfg.AdAllow.Add(t.Host);
        Cfg.Save();
        t.Core?.Reload();
        _bar.Invalidate();
    }

    async void UpdateBlocklist()
    {
        _info.Toast("Updating blocklist…");
        try
        {
            int n = await Blocker.UpdateAsync(Cfg.VpnOn ? Cfg.Proxy : null);
            _info.Toast($"Blocklist updated — {n:N0} domains.");
        }
        catch (Exception ex) { _info.Toast("Blocklist update failed: " + ex.Message); }
    }

    // ================= passwords =================

    void OnPageMessage(BrowserTab t, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string raw;
        try { raw = e.TryGetWebMessageAsString(); } catch { return; }
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            var type = root.GetProperty("t").GetString();
            if (type == "go" && e.Source == "about:blank")
            {
                Go(root.GetProperty("q").GetString());
                return;
            }
            if (type != "cred" || !Cfg.OfferSavePasswords) return;

            var host = HostOf(e.Source);
            if (host.Length == 0 || Cfg.NeverSave.Contains(host)) return;
            var user = root.GetProperty("u").GetString() ?? "";
            var pass = root.GetProperty("p").GetString() ?? "";
            if (pass.Length == 0) return;
            var existing = Vault.For(host).FirstOrDefault(c => c.User == user);
            if (existing?.Pass == pass) return;

            var cred = new Credential { Host = host, Url = new Uri(e.Source).GetLeftPart(UriPartial.Authority), User = user, Pass = pass };
            var who = user.Length > 0 ? $" ({user})" : "";
            _info.Ask("",
                existing == null ? $"Save password for {host}{who}?" : $"Update saved password for {host}{who}?",
                existing == null ? "Save" : "Update",
                () => { Vault.Upsert(cred); Vault.Save(); },
                "Never for this site",
                () => { Cfg.NeverSave.Add(host); Cfg.Save(); });
        }
        catch { }
    }

    async Task TryAutofillAsync(BrowserTab t)
    {
        var url = t.Url;
        if (!url.StartsWith("https://") && !url.StartsWith("http://localhost")) return;
        var cred = Vault.For(t.Host).FirstOrDefault();
        if (cred == null || t.Core == null) return;
        try
        {
            await t.Core.ExecuteScriptAsync(
                $"window.__marmorFill && window.__marmorFill({JsonSerializer.Serialize(cred.User)},{JsonSerializer.Serialize(cred.Pass)})");
        }
        catch { }
    }

    public void ShowPasswords()
    {
        using var f = new PasswordsForm(this);
        f.ShowDialog(this);
    }

    public async Task ImportAsync(ImportSource src, bool passwords, bool bookmarks)
    {
        var title = "Import from " + src.Name;
        if (!src.Installed)
        {
            MessageBox.Show(this, $"No {src.Name} profile found for this Windows user.", title);
            return;
        }
        UseWaitCursor = true;
        var (pw, bms) = await Task.Run(() => (passwords ? BrowserImport.ReadPasswords(src) : null, bookmarks ? BrowserImport.ReadBookmarks(src) : null));
        UseWaitCursor = false;

        var sb = new StringBuilder();
        if (pw != null)
        {
            if (pw.Error != null) sb.AppendLine(pw.Error);
            else
            {
                int n = Vault.Merge(pw.Items);
                Vault.Save();
                sb.AppendLine($"Passwords: {pw.Items.Count} found, {n} new or updated.");
            }
            if (pw.AppBound > 0)
                sb.AppendLine().AppendLine($"{pw.AppBound} passwords are locked by {src.Name}'s app-bound encryption and can't be read by other apps. " +
                    $"To bring them over: in {src.Name} open {src.PasswordPage} → Export passwords, then here use Menu → Import → Passwords from CSV.");
            if (pw.Failed > 0) sb.AppendLine($"{pw.Failed} entries couldn't be decrypted.");
        }
        if (bms != null)
        {
            var have = Cfg.Bookmarks.Select(b => b.Url).ToHashSet();
            int added = 0;
            foreach (var b in bms) if (have.Add(b.Url)) { Cfg.Bookmarks.Add(b); added++; }
            Cfg.Save();
            RefreshAutocomplete();
            sb.AppendLine($"Bookmarks: {bms.Count} found, {added} added.");
        }
        MessageBox.Show(this, sb.ToString().Trim(), title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        _bar.Invalidate();
    }

    public void ImportCsv()
    {
        using var d = new OpenFileDialog { Filter = "Password export (*.csv)|*.csv", Title = "Import passwords exported from Brave or Chrome" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var list = BrowserImport.ReadCsv(d.FileName);
            int n = Vault.Merge(list);
            Vault.Save();
            var res = MessageBox.Show(this,
                $"Imported {n} new or updated passwords ({list.Count} in file).\n\n" +
                "That CSV holds your passwords in plain text. Delete it permanently now?",
                "Import passwords", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (res == DialogResult.Yes) File.Delete(d.FileName);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Import failed", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    // ================= bookmarks =================

    public bool IsBookmarked(BrowserTab t)
    {
        var u = DisplayUrl(t);
        return u.Length > 0 && Cfg.Bookmarks.Any(b => b.Url == u);
    }

    public void ToggleBookmark()
    {
        var u = DisplayUrl(Active);
        if (u.Length == 0) return;
        int removed = Cfg.Bookmarks.RemoveAll(b => b.Url == u);
        if (removed == 0) Cfg.Bookmarks.Insert(0, new Bookmark { Title = Active.Title, Url = u, Folder = "Marmor" });
        Cfg.Save();
        RefreshAutocomplete();
        _bar.Invalidate();
    }

    void RefreshAutocomplete()
    {
        var src = new AutoCompleteStringCollection();
        src.AddRange(Cfg.Bookmarks.Select(b => b.Url).Distinct().ToArray());
        _bar.Address.AutoCompleteCustomSource = src;
    }

    // ================= VPN / proxy =================

    public void ShowVpn()
    {
        using var f = new VpnForm(Cfg.VpnOn, Cfg.Proxy);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        bool changed = f.On != Cfg.VpnOn || (f.On && f.Proxy != Cfg.Proxy);
        Cfg.VpnOn = f.On;
        if (f.Proxy.Length > 0) Cfg.Proxy = f.Proxy;
        Cfg.Save();
        if (changed) Restart();
    }

    /// <summary>The proxy is fixed per browser engine instance, so switching restarts Marmor and reopens the tabs.</summary>
    async void Restart()
    {
        var urls = Tabs.Select(DisplayUrl).Where(u => u.Length > 0).ToList();
        uint pid = 0;
        try { pid = Tabs.FirstOrDefault(x => x.Core != null)?.Core.BrowserProcessId ?? 0; } catch { }
        foreach (var t in Tabs) t.View.Dispose();
        Tabs.Clear();
        Active = null;
        if (pid != 0)
            await Task.Run(() => { try { Process.GetProcessById((int)pid).WaitForExit(6000); } catch { } });
        var psi = new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = false };
        foreach (var u in urls) psi.ArgumentList.Add(u);
        Process.Start(psi);
        Close();
    }

    // ================= menu =================

    static ToolStripMenuItem Item(string text, Action a, string keys = null, bool chk = false, bool enabled = true)
    {
        var i = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = keys, Checked = chk, Enabled = enabled };
        if (a != null) i.Click += (_, _) => a();
        return i;
    }

    public void ShowMenu(Control owner, Rectangle r)
    {
        _menu?.Dispose();
        var m = _menu = new ContextMenuStrip { Font = Theme.UI, ShowImageMargin = false, ShowCheckMargin = true };
        var host = Active?.Host ?? "";

        m.Items.Add(Item("New tab", NewTabCmd, "Ctrl+T"));
        m.Items.Add(Item("Reopen closed tab", ReopenClosed, "Ctrl+Shift+T", enabled: _closed.Count > 0));
        m.Items.Add(new ToolStripSeparator());

        var bm = new ToolStripMenuItem("Bookmarks");
        bm.DropDownItems.Add(Item(IsBookmarked(Active) ? "Remove bookmark" : "Bookmark this page", ToggleBookmark, "Ctrl+D"));
        if (Cfg.Bookmarks.Count > 0) bm.DropDownItems.Add(new ToolStripSeparator());
        foreach (var grp in Cfg.Bookmarks.GroupBy(b => b.Folder ?? "Bookmarks"))
        {
            var folder = new ToolStripMenuItem(grp.Key);
            foreach (var b in grp)
            {
                var title = string.IsNullOrWhiteSpace(b.Title) ? b.Url : b.Title;
                if (title.Length > 70) title = title[..70] + "…";
                var url = b.Url;
                folder.DropDownItems.Add(Item(title, () => Go(url)));
            }
            bm.DropDownItems.Add(folder);
        }
        m.Items.Add(bm);
        m.Items.Add(Item("Passwords…", ShowPasswords));

        var imp = new ToolStripMenuItem("Import");
        foreach (var src in ImportSource.All)
        {
            var s = src;
            var sub = new ToolStripMenuItem("From " + s.Name + (s.Installed ? "" : "  (not found)")) { Enabled = s.Installed };
            sub.DropDownItems.Add(Item("Passwords + bookmarks", () => _ = ImportAsync(s, true, true)));
            sub.DropDownItems.Add(Item("Bookmarks only", () => _ = ImportAsync(s, false, true)));
            imp.DropDownItems.Add(sub);
        }
        imp.DropDownItems.Add(Item("Passwords from CSV…", ImportCsv));
        m.Items.Add(imp);

        var se = new ToolStripMenuItem("Search engine");
        foreach (var (name, url) in Settings.Engines)
        {
            var u = url;
            se.DropDownItems.Add(Item(name, () => { Cfg.Search = u; Cfg.Save(); }, chk: Cfg.Search == u));
        }
        m.Items.Add(se);
        m.Items.Add(new ToolStripSeparator());

        m.Items.Add(Item("Ad & tracker blocker", () => { Cfg.AdBlock = !Cfg.AdBlock; Cfg.Save(); Active?.Core?.Reload(); _bar.Invalidate(); }, chk: Cfg.AdBlock));
        if (host.Length > 0)
            m.Items.Add(Item($"Allow ads on {host}", ToggleSiteBlock, chk: Cfg.AdAllow.Contains(host), enabled: Cfg.AdBlock));
        m.Items.Add(Item($"Update blocklist  ({Blocker.Count:N0} domains)", UpdateBlocklist));
        m.Items.Add(Item($"{TotalBlocked:N0} requests blocked this session", null, enabled: false));
        m.Items.Add(Item(Cfg.VpnOn ? "VPN: on  — settings…" : "VPN: off — set up…", ShowVpn));
        m.Items.Add(Item("Force GPU on all drivers (may glitch)", () =>
        {
            if (MessageBox.Show(this, (Cfg.ForceGpu ? "Turn off" : "Turn on") + " forced GPU rendering? Marmor will restart.\n\n" +
                    "Normal GPU acceleration is always on. Forcing it also uses the GPU on drivers the engine distrusts, " +
                    "which can be faster but can make text vanish or pages look broken.",
                    "GPU", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Cfg.ForceGpu = !Cfg.ForceGpu;
            Cfg.Save();
            Restart();
        }, chk: Cfg.ForceGpu));
        m.Items.Add(new ToolStripSeparator());

        m.Items.Add(Item("Sleep background tabs now", () => _ = SleepIdleTabsAsync(force: true)));
        m.Items.Add(Item("Task manager (memory per process)", () => Active?.Core?.OpenTaskManagerWindow(), "Shift+Esc"));
        m.Items.Add(Item("Developer tools", () => Active?.Core?.OpenDevToolsWindow(), "F12"));
        m.Items.Add(Item("Clear browsing data…", ClearData, "Ctrl+Shift+Del"));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Item("Exit", Close));

        m.Show(owner, new Point(r.Right, r.Bottom + S(2)), ToolStripDropDownDirection.BelowLeft);
    }

    async void ClearData()
    {
        if (Active?.Core == null) return;
        if (MessageBox.Show(this, "Clear history, cookies, cache and site data?\nYou'll be signed out of websites. Saved passwords and bookmarks are kept.",
                "Clear browsing data", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        await Active.Core.Profile.ClearBrowsingDataAsync();
        _info.Toast("Browsing data cleared.");
    }

    // ================= window chrome =================

    void SetFullscreen(bool on)
    {
        if (on == _fullscreen) return;
        _fullscreen = on;
        if (on)
        {
            _preFullscreen = WindowState;
            _bar.Visible = false;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal;
            WindowState = FormWindowState.Maximized;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            // make Windows re-run our frame calculation so the resize borders come back
            Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x20 | 0x2 | 0x1 | 0x4);
            WindowState = _preFullscreen;
            _bar.Visible = true;
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys k)
    {
        switch (k)
        {
            case Keys.Control | Keys.T: NewTabCmd(); return true;
            case Keys.Control | Keys.W: case Keys.Control | Keys.F4: if (Active != null) CloseTab(Active); return true;
            case Keys.Control | Keys.Shift | Keys.T: ReopenClosed(); return true;
            case Keys.Control | Keys.L: case Keys.Alt | Keys.D: case Keys.F6: FocusAddress(); return true;
            case Keys.Control | Keys.Tab: Cycle(1); return true;
            case Keys.Control | Keys.Shift | Keys.Tab: Cycle(-1); return true;
            case Keys.Control | Keys.D: ToggleBookmark(); return true;
            case Keys.F5: case Keys.Control | Keys.R: ReloadOrStop(); return true;
            case Keys.Alt | Keys.Left: Back(); return true;
            case Keys.Alt | Keys.Right: Forward(); return true;
            case Keys.F11: SetFullscreen(!_fullscreen); return true;
            case Keys.Shift | Keys.Escape: Active?.Core?.OpenTaskManagerWindow(); return true;
            case Keys.Control | Keys.Shift | Keys.Delete: ClearData(); return true;
        }
        if (k is >= (Keys.Control | Keys.D1) and <= (Keys.Control | Keys.D9))
        {
            int n = (int)(k & Keys.KeyCode) - (int)Keys.D1;
            if (Tabs.Count > 0) Activate(n == 8 ? Tabs[^1] : Tabs[Math.Min(n, Tabs.Count - 1)]);
            return true;
        }
        return base.ProcessCmdKey(ref msg, k);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkWindow(Handle);
        const uint SWP_FRAMECHANGED = 0x20, SWP_NOMOVE = 0x2, SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4;
        Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, SWP_FRAMECHANGED | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        _info.Height = S(40);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Active != null)
            SetMemory(Active, WindowState == FormWindowState.Minimized ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal);
        _bar?.Invalidate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        Cfg.Save();
        _sweep.Stop();
        base.OnFormClosing(e);
    }

    static readonly bool Safe = Environment.GetEnvironmentVariable("MARMOR_SAFE") == "1";

    protected override void WndProc(ref Message m)
    {
        const int WM_NCCALCSIZE = 0x83, WM_NCHITTEST = 0x84;
        const int HTCLIENT = 1, HTCAPTION = 2, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14;

        // Remove the system caption but keep the resize frame → tabs live in the title bar.
        if (!Safe && m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero && FormBorderStyle == FormBorderStyle.Sizable)
        {
            var p = Marshal.PtrToStructure<Native.NCCALCSIZE_PARAMS>(m.LParam);
            int top = p.r0.T;
            base.WndProc(ref m);
            p = Marshal.PtrToStructure<Native.NCCALCSIZE_PARAMS>(m.LParam);
            int inset = 0;
            if (Native.IsZoomed(Handle))
            {
                uint dpi = Native.GetDpiForWindow(Handle);
                inset = Native.GetSystemMetricsForDpi(33, dpi) + Native.GetSystemMetricsForDpi(92, dpi); // SM_CYFRAME + SM_CXPADDEDBORDER
            }
            p.r0.T = top + inset;
            Marshal.StructureToPtr(p, m.LParam, false);
            m.Result = IntPtr.Zero;
            return;
        }

        if (!Safe && m.Msg == WM_NCHITTEST && FormBorderStyle == FormBorderStyle.Sizable)
        {
            base.WndProc(ref m);
            if ((int)m.Result == HTCLIENT)
            {
                var pt = PointToClient(Native.LParamPoint(m.LParam));
                if (WindowState == FormWindowState.Normal && pt.Y < ResizeGrip)
                    m.Result = pt.X < S(12) ? HTTOPLEFT : pt.X > ClientSize.Width - S(12) ? HTTOPRIGHT : HTTOP;
                else if (_bar.Visible && pt.Y < _bar.Height)
                    m.Result = HTCAPTION;
            }
            return;
        }
        base.WndProc(ref m);
    }
}


