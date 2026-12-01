namespace Marmor;

sealed class VpnForm : DarkForm
{
    static readonly (string Name, string Url)[] Presets =
    {
        ("Tor (service, port 9050)", "socks5://127.0.0.1:9050"),
        ("Tor Browser running (port 9150)", "socks5://127.0.0.1:9150"),
        ("Mullvad SOCKS5 (while Mullvad is connected)", "socks5://10.64.0.1:1080"),
        ("Custom SOCKS5 / HTTP proxy", ""),
    };

    readonly CheckBox _on;
    readonly ComboBox _preset;
    readonly TextBox _proxy;

    public bool On => _on.Checked;
    public string Proxy => _proxy.Text.Trim();

    public VpnForm(bool on, string proxy)
    {
        Text = "VPN / Proxy";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var flow = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
            Padding = new Padding(S(16)), Dock = DockStyle.Fill,
        };
        int w = S(420);

        _on = new CheckBox { Text = "Route all browser traffic through the VPN / proxy", Checked = on, AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, 0, 0, S(12)) };
        _preset = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = w, BackColor = Theme.Field, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat };
        foreach (var p in Presets) _preset.Items.Add(p.Name);
        _proxy = new TextBox { Width = w, Text = proxy, BackColor = Theme.Field, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Theme.Mono, Margin = new Padding(0, S(6), 0, S(10)) };
        int match = Array.FindIndex(Presets, p => p.Url == proxy);
        _preset.SelectedIndex = match >= 0 ? match : Presets.Length - 1;
        _preset.SelectedIndexChanged += (_, _) =>
        {
            var url = Presets[_preset.SelectedIndex].Url;
            if (url.Length > 0) _proxy.Text = url; else _proxy.Focus();
        };

        var note = new Label
        {
            MaximumSize = new Size(w, 0), AutoSize = true, ForeColor = Theme.Dim,
            Text = "Marmor sends every tab through this SOCKS5/HTTP endpoint (DNS is resolved by the proxy, WebRTC leaks are blocked). " +
                   "Use Tor, your VPN provider's SOCKS5 server, or your own. Format: socks5://host:port or http://host:port\n\n" +
                   "Changing this restarts Marmor and reopens your tabs.",
        };

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Width = w, Margin = new Padding(0, S(14), 0, 0) };
        var ok = Theme.Button("Save & restart", primary: true);
        var cancel = Theme.Button("Cancel");
        ok.Click += (_, _) =>
        {
            bool valid = Uri.TryCreate(Proxy.Contains("://") ? Proxy : "http://" + Proxy, UriKind.Absolute, out var u)
                         && u.Host.Length > 0 && u.Port > 0;
            if (On && !valid)
            {
                MessageBox.Show(this, "Enter a proxy like socks5://127.0.0.1:9050", "VPN");
                return;
            }
            DialogResult = DialogResult.OK;
        };
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;
        buttons.Controls.AddRange(new Control[] { ok, cancel });
        AcceptButton = ok;
        CancelButton = cancel;

        flow.Controls.AddRange(new Control[] { _on, _preset, _proxy, note, buttons });
        Controls.Add(flow);
    }
}

sealed class PasswordsForm : DarkForm
{
    readonly MainForm F;
    readonly ListView _list;
    readonly TextBox _filter;
    readonly HashSet<Credential> _revealed = new();

    public PasswordsForm(MainForm f)
    {
        F = f;
        Text = "Passwords";
        Size = new Size(S(760), S(500));
        MinimumSize = new Size(S(520), S(300));

        _filter = new TextBox
        {
            Dock = DockStyle.Top, PlaceholderText = "Filter sites or usernames…",
            BackColor = Theme.Field, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Theme.UI,
        };
        _filter.TextChanged += (_, _) => Fill();

        _list = new ListView
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false,
            BorderStyle = BorderStyle.None, BackColor = Theme.Field, ForeColor = Theme.Text, OwnerDraw = true,
        };
        _list.Columns.Add("Site", S(280));
        _list.Columns.Add("Username", S(240));
        _list.Columns.Add("Password", S(180));
        _list.DrawColumnHeader += (_, e) =>
        {
            using (var br = new SolidBrush(Theme.Bar)) e.Graphics.FillRectangle(br, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, Theme.UI, Rectangle.Inflate(e.Bounds, -S(6), 0), Theme.Dim,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        };
        _list.DrawItem += (_, e) => e.DrawDefault = true;
        _list.DrawSubItem += (_, e) => e.DrawDefault = true;
        _list.HandleCreated += (_, _) => Theme.DarkScrollbars(_list);
        _list.DoubleClick += (_, _) => CopySelected(pass: true);

        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(S(6)), BackColor = Theme.Bar };
        Button B(string text, Action a, bool primary = false) { var b = Theme.Button(text, primary); b.Click += (_, _) => a(); bar.Controls.Add(b); return b; }
        B("Copy password", () => CopySelected(pass: true), primary: true);
        B("Copy username", () => CopySelected(pass: false));
        B("Show / hide", ToggleReveal);
        B("Delete", DeleteSelected);
        foreach (var src in ImportSource.All.Where(s => s.Installed))
        {
            var s = src;
            B("Import from " + s.Name, async () => { await F.ImportAsync(s, true, false); Fill(); });
        }
        B("Import CSV…", () => { F.ImportCsv(); Fill(); });

        Controls.Add(_list);
        Controls.Add(_filter);
        Controls.Add(bar);
        Fill();
    }

    IEnumerable<Credential> Selected() => _list.SelectedItems.Cast<ListViewItem>().Select(i => (Credential)i.Tag);

    void Fill()
    {
        var q = _filter.Text.Trim();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var c in F.Vault.Items.OrderBy(c => c.Host).ThenBy(c => c.User))
        {
            if (q.Length > 0 && !c.Host.Contains(q, StringComparison.OrdinalIgnoreCase) && !(c.User ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            _list.Items.Add(new ListViewItem(new[] { c.Host, c.User, _revealed.Contains(c) ? c.Pass : "••••••••" }) { Tag = c });
        }
        _list.EndUpdate();
        Text = $"Passwords ({F.Vault.Items.Count})";
    }

    void CopySelected(bool pass)
    {
        var c = Selected().FirstOrDefault();
        if (c == null) return;
        var v = pass ? c.Pass : c.User;
        if (!string.IsNullOrEmpty(v)) Clipboard.SetText(v);
    }

    void ToggleReveal()
    {
        foreach (var c in Selected()) if (!_revealed.Remove(c)) _revealed.Add(c);
        Fill();
    }

    void DeleteSelected()
    {
        var sel = Selected().ToList();
        if (sel.Count == 0) return;
        if (MessageBox.Show(this, $"Delete {sel.Count} saved password(s)? This can't be undone.", "Delete",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        foreach (var c in sel) F.Vault.Items.Remove(c);
        F.Vault.Save();
        Fill();
    }
}
