using System.Drawing.Drawing2D;

namespace Marmor;

/// <summary>
/// The whole browser chrome in one owner-drawn 38px row:
/// [◀ ▶ ⟳] [ address ] [ tabs … + ] [shield ☆ VPN ⋯] [— ▢ ✕]
/// Empty space acts as the window caption (drag / double-click / snap).
/// </summary>
sealed class TopBar : Control
{
    public enum K { Back, Fwd, Reload, Tab, TabClose, NewTab, Shield, Star, Vpn, Menu, Min, Max, Close }
    readonly record struct Hit(K Kind, Rectangle R, int I);

    const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
    const TextFormatFlags LeftText = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    static readonly Font Glyph = Theme.GlyphFont(10f);
    static readonly Font GlyphSmall = Theme.GlyphFont(7.5f);

    readonly MainForm F;
    public readonly TextBox Address;
    readonly List<Hit> _hits = new();
    readonly ToolTip _tip = new() { InitialDelay = 450, ReshowDelay = 100 };
    Hit? _hover, _down;
    Rectangle _addr, _tabsArea;

    public TopBar(MainForm f)
    {
        F = f;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Bar;
        Address = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Field, ForeColor = Theme.Text, Font = Theme.Mono };
        Controls.Add(Address);
        Height = S(38);
    }

    int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Height = S(38);
    }

    Rectangle AddrRect()
    {
        int left = S(6) + S(30) * 3 + S(6);
        int w = Math.Clamp((int)(Width * 0.34), S(180), S(560));
        return new Rectangle(left, S(6), w, Height - S(12));
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        _addr = AddrRect();
        int pad = S(28);
        Address.Bounds = new Rectangle(_addr.X + pad, _addr.Y + (_addr.Height - Address.Height) / 2, _addr.Width - pad - S(8), Address.Height);
    }

    void Rebuild()
    {
        _hits.Clear();
        int h = Height, b = S(30), y = S(4), bh = h - S(8);
        int x = S(6);
        _hits.Add(new(K.Back, new(x, y, b, bh), 0)); x += b;
        _hits.Add(new(K.Fwd, new(x, y, b, bh), 0)); x += b;
        _hits.Add(new(K.Reload, new(x, y, b, bh), 0));
        _addr = AddrRect();

        int r = Width, cw = S(46);
        _hits.Add(new(K.Close, new(r - cw, 0, cw, h), 0)); r -= cw;
        _hits.Add(new(K.Max, new(r - cw, 0, cw, h), 0)); r -= cw;
        _hits.Add(new(K.Min, new(r - cw, 0, cw, h), 0)); r -= cw + S(6);
        _hits.Add(new(K.Menu, new(r - b, y, b, bh), 0)); r -= b + S(4);
        _hits.Add(new(K.Vpn, new(r - S(46), y + S(4), S(46), bh - S(8)), 0)); r -= S(46) + S(4);
        _hits.Add(new(K.Star, new(r - b, y, b, bh), 0)); r -= b;
        _hits.Add(new(K.Shield, new(r - S(48), y, S(48), bh), 0)); r -= S(48) + S(8);

        int tx = _addr.Right + S(10), plus = S(28);
        int avail = Math.Max(0, r - tx - plus - S(2));
        _tabsArea = new Rectangle(tx, 0, avail + plus, h);
        int n = F.Tabs.Count;
        if (n > 0 && avail > 0)
        {
            int w = Math.Clamp(avail / n, S(34), S(200));
            int shown = Math.Max(1, Math.Min(n, avail / w));
            int ai = Math.Max(0, F.Tabs.IndexOf(F.Active));
            int start = ai >= shown ? ai - shown + 1 : 0;
            for (int i = 0; i < shown; i++)
            {
                var tr = new Rectangle(tx + i * w, S(5), w - S(4), h - S(10));
                if (w >= S(80)) _hits.Add(new(K.TabClose, new(tr.Right - S(24), tr.Y + (tr.Height - S(18)) / 2, S(18), S(18)), start + i));
                _hits.Add(new(K.Tab, tr, start + i));
            }
            tx += shown * w;
        }
        _hits.Add(new(K.NewTab, new(tx, y, plus, bh), 0));
    }

    bool IsHover(K k, int i = 0) => _hover is { } hv && hv.Kind == k && hv.I == i;

    protected override void OnPaint(PaintEventArgs e)
    {
        Rebuild();
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Bar);
        using (var line = new Pen(Theme.Line)) g.DrawLine(line, 0, Height - 1, Width, Height - 1);

        var t = F.Active;
        var core = t?.Core;

        // address field
        using (var p = Theme.Round(_addr, S(8)))
        {
            using var br = new SolidBrush(Theme.Field);
            g.FillPath(br, p);
            using var pen = new Pen(Address.Focused ? Theme.Accent : Theme.Line);
            g.DrawPath(pen, p);
        }
        var url = t?.Url ?? "";
        var (lockGlyph, lockColor) =
            url.StartsWith("https://") ? ("", Theme.Good) :
            url.StartsWith("http://") ? ("", Theme.Warn) : ("", Theme.Dim);
        TextRenderer.DrawText(g, lockGlyph, GlyphSmall, new Rectangle(_addr.X + S(4), _addr.Y, S(24), _addr.Height), lockColor, Center);

        // tabs first, then everything else on top
        foreach (var hit in _hits) if (hit.Kind == K.Tab) DrawTab(g, hit);

        foreach (var hit in _hits)
        {
            bool hov = IsHover(hit.Kind, hit.I);
            switch (hit.Kind)
            {
                case K.Back: Btn(g, hit.R, "", hov, core?.CanGoBack == true); break;
                case K.Fwd: Btn(g, hit.R, "", hov, core?.CanGoForward == true); break;
                case K.Reload: Btn(g, hit.R, t?.Loading == true ? "" : "", hov, core != null); break;
                case K.NewTab: Btn(g, hit.R, "", hov); break;
                case K.TabClose:
                    var tab = F.Tabs[hit.I];
                    if (tab == F.Active || IsHover(K.Tab, hit.I) || hov)
                    {
                        if (hov) using (var br = new SolidBrush(Theme.Line)) g.FillEllipse(br, hit.R);
                        TextRenderer.DrawText(g, "", GlyphSmall, hit.R, hov ? Theme.Text : Theme.Dim, Center);
                    }
                    break;
                case K.Shield:
                {
                    bool on = F.Cfg.AdBlock && !F.SiteAllowed(t);
                    if (hov) using (var p = Theme.Round(Rectangle.Inflate(hit.R, -S(2), -S(2)), S(6))) using (var br = new SolidBrush(Theme.TabHover)) g.FillPath(br, p);
                    var gr = new Rectangle(hit.R.X + S(2), hit.R.Y, S(24), hit.R.Height);
                    TextRenderer.DrawText(g, on ? "" : "", Glyph, gr, on ? Theme.Accent : Theme.Faint, Center);
                    if (on && t?.Blocked > 0)
                        TextRenderer.DrawText(g, t.Blocked > 999 ? "999+" : t.Blocked.ToString(), Theme.Small,
                            new Rectangle(gr.Right - S(2), hit.R.Y, hit.R.Right - gr.Right, hit.R.Height), Theme.Text, LeftText);
                    break;
                }
                case K.Star:
                    bool marked = F.IsBookmarked(t);
                    Btn(g, hit.R, marked ? "" : "", hov, core != null, marked ? Theme.Accent : null);
                    break;
                case K.Vpn:
                {
                    bool on = F.Cfg.VpnOn;
                    using var p = Theme.Round(hit.R, hit.R.Height / 2);
                    if (on) using (var br = new SolidBrush(Color.FromArgb(40, Theme.Good))) g.FillPath(br, p);
                    else if (hov) using (var br = new SolidBrush(Theme.TabHover)) g.FillPath(br, p);
                    using (var pen = new Pen(on ? Theme.Good : Theme.Line)) g.DrawPath(pen, p);
                    TextRenderer.DrawText(g, "VPN", Theme.Small, hit.R, on ? Theme.Good : Theme.Dim, Center);
                    break;
                }
                case K.Menu: Btn(g, hit.R, "", hov); break;
                case K.Min: Caption(g, hit.R, "", hov, false); break;
                case K.Max: Caption(g, hit.R, F.WindowState == FormWindowState.Maximized ? "" : "", hov, false); break;
                case K.Close: Caption(g, hit.R, "", hov, true); break;
            }
        }
    }

    void DrawTab(Graphics g, Hit h)
    {
        var tab = F.Tabs[h.I];
        bool act = tab == F.Active, hov = IsHover(K.Tab, h.I) || IsHover(K.TabClose, h.I);
        var r = h.R;
        if (act || hov)
        {
            using var p = Theme.Round(r, S(7));
            using var br = new SolidBrush(act ? Theme.TabActive : Theme.TabHover);
            g.FillPath(br, p);
        }
        if (act)
            using (var br = new SolidBrush(Theme.Accent))
                g.FillRectangle(br, r.X + S(12), r.Bottom - S(2), r.Width - S(24), S(2));

        int d = S(6);
        var dot = new Rectangle(r.X + S(11), r.Y + (r.Height - d) / 2, d, d);
        bool audio = false;
        try { audio = tab.Core?.IsDocumentPlayingAudio == true; } catch { }
        var dc = tab.Loading ? Theme.Accent : audio ? Theme.Good : tab.Suspended ? Theme.Faint : act ? Theme.Text : Theme.Dim;
        using (var br = new SolidBrush(dc)) g.FillEllipse(br, dot);

        if (r.Width > S(46))
        {
            int right = r.Width >= S(76) ? S(28) : S(6);
            var tr = new Rectangle(dot.Right + S(8), r.Y, r.Right - dot.Right - S(8) - right, r.Height);
            TextRenderer.DrawText(g, tab.Title, Theme.UI, tr, act ? Theme.Text : tab.Suspended ? Theme.Faint : Theme.Dim, LeftText);
        }
    }

    void Btn(Graphics g, Rectangle r, string glyph, bool hov, bool enabled = true, Color? color = null)
    {
        if (hov && enabled)
        {
            using var p = Theme.Round(Rectangle.Inflate(r, -S(2), -S(2)), S(6));
            using var br = new SolidBrush(Theme.TabHover);
            g.FillPath(br, p);
        }
        TextRenderer.DrawText(g, glyph, Glyph, r, enabled ? color ?? Theme.Text : Theme.Faint, Center);
    }

    void Caption(Graphics g, Rectangle r, string glyph, bool hov, bool close)
    {
        if (hov) using (var br = new SolidBrush(close ? Theme.Red : Theme.TabHover)) g.FillRectangle(br, r);
        TextRenderer.DrawText(g, glyph, GlyphSmall, r, hov && close ? Color.White : Theme.Text, Center);
    }

    // ---------- input ----------

    Hit? At(Point p)
    {
        foreach (var h in _hits) if (h.R.Contains(p)) return h;
        return null;
    }

    string Tip(Hit h)
    {
        var t = F.Active;
        return h.Kind switch
        {
            K.Back => "Back (Alt+Left)",
            K.Fwd => "Forward (Alt+Right)",
            K.Reload => t?.Loading == true ? "Stop" : "Reload (F5)",
            K.Tab => F.Tabs[h.I].Title + (F.Tabs[h.I].Suspended ? "  · sleeping" : ""),
            K.TabClose => "Close tab (Ctrl+W)",
            K.NewTab => "New tab (Ctrl+T)",
            K.Shield => !F.Cfg.AdBlock ? "Ad blocker is off" :
                F.SiteAllowed(t) ? "Ads allowed on this site — click to block again" :
                $"{t?.Blocked ?? 0} ads & trackers blocked on this page — click to allow this site",
            K.Star => "Bookmark this page (Ctrl+D)",
            K.Vpn => F.Cfg.VpnOn ? $"VPN on via {F.Cfg.Proxy}" : "VPN off — click to set up",
            K.Menu => "Menu",
            K.Min => "Minimize",
            K.Max => "Maximize",
            K.Close => "Close",
            _ => null,
        };
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var h = At(e.Location);
        if (Nullable.Equals(h, _hover)) return;
        _hover = h;
        _tip.SetToolTip(this, h is { } x ? Tip(x) : null);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _down = At(e.Location);
        if (_down is not { } h) return;
        if (e.Button == MouseButtons.Middle && h.Kind is K.Tab or K.TabClose) { F.CloseTab(F.Tabs[h.I]); _down = null; return; }
        if (e.Button == MouseButtons.Left && h.Kind == K.Tab) F.Activate(F.Tabs[h.I]);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var h = At(e.Location);
        if (e.Button != MouseButtons.Left || h is not { } x || !Nullable.Equals(h, _down)) return;
        _down = null;
        switch (x.Kind)
        {
            case K.Back: F.Back(); break;
            case K.Fwd: F.Forward(); break;
            case K.Reload: F.ReloadOrStop(); break;
            case K.TabClose: F.CloseTab(F.Tabs[x.I]); break;
            case K.NewTab: F.NewTabCmd(); break;
            case K.Shield: F.ToggleSiteBlock(); break;
            case K.Star: F.ToggleBookmark(); break;
            case K.Vpn: F.ShowVpn(); break;
            case K.Menu: F.ShowMenu(this, x.R); break;
            case K.Min: F.WindowState = FormWindowState.Minimized; break;
            case K.Max: F.WindowState = F.WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; break;
            case K.Close: F.Close(); break;
        }
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_tabsArea.Contains(e.Location)) F.Cycle(e.Delta > 0 ? -1 : 1);
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_NCHITTEST = 0x84, HTTRANSPARENT = -1;
        if (m.Msg == WM_NCHITTEST && !DesignMode)
        {
            var p = PointToClient(Native.LParamPoint(m.LParam));
            var hit = At(p);
            bool topEdge = p.Y < F.ResizeGrip && F.WindowState == FormWindowState.Normal && hit is not { Kind: K.Close or K.Max or K.Min };
            if (topEdge || (hit == null && !_addr.Contains(p)))
            {
                m.Result = HTTRANSPARENT;   // let the form treat it as caption / resize edge
                return;
            }
        }
        base.WndProc(ref m);
    }
}

/// <summary>Slim prompt bar under the chrome (save password, notices).</summary>
sealed class InfoBar : FlowLayoutPanel
{
    readonly Label _icon, _text;
    readonly Button _a, _b, _x;
    readonly System.Windows.Forms.Timer _auto = new();
    Action _onA, _onB;

    public InfoBar()
    {
        WrapContents = false;
        BackColor = Theme.Bar;
        Padding = new Padding(10, 3, 10, 3);
        Height = 40;
        _icon = new Label { AutoSize = true, Font = Theme.GlyphFont(10f), ForeColor = Theme.Accent, Margin = new Padding(2, 8, 6, 0) };
        _text = new Label { AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, 8, 14, 0) };
        _a = Theme.Button("OK", primary: true);
        _b = Theme.Button("Not now");
        _x = Theme.Button("");
        _x.Font = Theme.GlyphFont(7.5f);
        _x.BackColor = Theme.Bar;
        _a.Click += (_, _) => { var f = _onA; Close(); f?.Invoke(); };
        _b.Click += (_, _) => { var f = _onB; Close(); f?.Invoke(); };
        _x.Click += (_, _) => Close();
        _auto.Tick += (_, _) => Close();
        Controls.AddRange(new Control[] { _icon, _text, _a, _b, _x });
    }

    public void Ask(string glyph, string text, string a, Action onA, string b = null, Action onB = null, int autoHideMs = 0)
    {
        _auto.Stop();
        _icon.Text = glyph;
        _text.Text = text;
        _a.Text = a; _onA = onA;
        _b.Visible = b != null; _b.Text = b ?? ""; _onB = onB;
        Visible = true;
        if (autoHideMs > 0) { _auto.Interval = autoHideMs; _auto.Start(); }
    }

    public void Toast(string text) => Ask("", text, "OK", null, autoHideMs: 7000);

    void Close() { _auto.Stop(); Visible = false; _onA = _onB = null; }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Theme.Line);
        e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        using var br = new SolidBrush(Theme.Accent);
        e.Graphics.FillRectangle(br, 0, 0, 3, Height);
    }
}
