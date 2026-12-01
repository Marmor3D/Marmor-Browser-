using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Marmor;

static class Theme
{
    public static readonly Color Bg = Color.FromArgb(14, 15, 18);
    public static readonly Color Bar = Color.FromArgb(22, 23, 28);
    public static readonly Color Field = Color.FromArgb(11, 12, 15);
    public static readonly Color TabHover = Color.FromArgb(34, 36, 43);
    public static readonly Color TabActive = Color.FromArgb(42, 44, 52);
    public static readonly Color Line = Color.FromArgb(42, 44, 52);
    public static readonly Color Text = Color.FromArgb(220, 222, 228);
    public static readonly Color Dim = Color.FromArgb(138, 142, 155);
    public static readonly Color Faint = Color.FromArgb(80, 83, 94);
    public static readonly Color Accent = Color.FromArgb(255, 138, 61);
    public static readonly Color Good = Color.FromArgb(94, 214, 150);
    public static readonly Color Warn = Color.FromArgb(229, 192, 123);
    public static readonly Color Red = Color.FromArgb(196, 43, 28);

    public static readonly Font UI = new("Segoe UI", 9f);
    public static readonly Font Small = new("Segoe UI Semibold", 7.5f);
    public static readonly Font Mono = Pick(9.5f, "Cascadia Mono", "Consolas");
    public static Font GlyphFont(float size) => Pick(size, "Segoe Fluent Icons", "Segoe MDL2 Assets");

    static Font Pick(float size, params string[] names)
    {
        foreach (var n in names)
        {
            var f = new Font(n, size);
            if (f.Name == n) return f;
            f.Dispose();
        }
        return new Font(FontFamily.GenericMonospace, size);
    }

    /// <summary>The Marmor crescent logo (logo.ico, embedded; also the .exe icon).</summary>
    public static readonly Icon AppIcon = LoadIcon();

    static Icon LoadIcon()
    {
        using var s = typeof(Theme).Assembly.GetManifestResourceStream("logo.ico");
        return s != null ? new Icon(s) : SystemIcons.Application;
    }

    public static GraphicsPath Round(Rectangle r, int radius)
    {
        int d = Math.Max(1, radius * 2);
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static Button Button(string text, bool primary = false)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlatStyle = FlatStyle.Flat,
            UseVisualStyleBackColor = false,
            BackColor = primary ? Accent : TabActive,
            ForeColor = primary ? Color.FromArgb(20, 12, 6) : Text,
            Font = UI,
            Cursor = Cursors.Hand,
            Padding = new Padding(8, 1, 8, 1),
            Margin = new Padding(4, 3, 4, 3),
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(255, 165, 100) : TabHover;
        return b;
    }

    public static void DarkWindow(IntPtr h)
    {
        int on = 1;
        Native.DwmSetWindowAttribute(h, 20, ref on, 4);           // immersive dark mode
        int border = Line.R | Line.G << 8 | Line.B << 16;
        Native.DwmSetWindowAttribute(h, 34, ref border, 4);       // border color (Win11)
    }

    public static void DarkScrollbars(Control c) => Native.SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
}

static class Native
{
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetSystemMetricsForDpi(int index, uint dpi);

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] public struct NCCALCSIZE_PARAMS { public RECT r0, r1, r2; public IntPtr pos; }

    public static Point LParamPoint(IntPtr lp)
    {
        long v = lp.ToInt64();
        return new Point((short)(v & 0xFFFF), (short)((v >> 16) & 0xFFFF));
    }
}

sealed class DarkColors : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground => Theme.Bar;
    public override Color ImageMarginGradientBegin => Theme.Bar;
    public override Color ImageMarginGradientMiddle => Theme.Bar;
    public override Color ImageMarginGradientEnd => Theme.Bar;
    public override Color MenuBorder => Theme.Line;
    public override Color MenuItemBorder => Theme.TabActive;
    public override Color MenuItemSelected => Theme.TabActive;
    public override Color MenuItemSelectedGradientBegin => Theme.TabActive;
    public override Color MenuItemSelectedGradientEnd => Theme.TabActive;
    public override Color MenuItemPressedGradientBegin => Theme.TabActive;
    public override Color MenuItemPressedGradientEnd => Theme.TabActive;
    public override Color SeparatorDark => Theme.Line;
    public override Color SeparatorLight => Theme.Bar;
    public override Color CheckBackground => Theme.TabHover;
    public override Color CheckSelectedBackground => Theme.TabHover;
    public override Color CheckPressedBackground => Theme.TabHover;
}

sealed class DarkRenderer : ToolStripProfessionalRenderer
{
    public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Dim;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Theme.Dim;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r = e.ImageRectangle;
        TextRenderer.DrawText(e.Graphics, "", Theme.GlyphFont(8f), r, Theme.Accent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

class DarkForm : Form
{
    public DarkForm()
    {
        BackColor = Theme.Bar;
        ForeColor = Theme.Text;
        Font = Theme.UI;
        Icon = Theme.AppIcon;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
    }

    protected int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkWindow(Handle);
    }
}
