// The look: PS3 World Deployer's night theme (its colour tokens, month colours, rounded flat
// surfaces, blue accent, the XMB wave), drawn in WinForms. One place to change the look.
using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using GBAForge.Core;

namespace GBAForge.UI;

static class Theme
{
    // PS3 World Deployer 3.3's :root tokens
    public static readonly Color Page = Hex("#0E1217"), Paper = Hex("#161C24"), Sunk = Hex("#11161D");
    public static readonly Color Ink = Hex("#E7ECF3"), Ink2 = Hex("#C9D1DC"), Slate = Hex("#B0BAC8"), Faint = Hex("#95A0AF");
    public static readonly Color Rule = Hex("#242C37"), Rule2 = Hex("#323C49"), Field = Hex("#5F6B7C"), Hover = Hex("#1C232D");
    public static readonly Color Blue = Hex("#8FBEFF"), BlueHi = Hex("#B3D3FF"), BlueSoft = Hex("#1A2A42"), OnBlue = Hex("#0B1422");
    public static readonly Color Live = Hex("#52C98E"), Wait = Hex("#F0B860"), Bad = Hex("#FFA39B");
    public static readonly Color WaitSoft = Hex("#2B2416"), BadSoft = Hex("#2E1C1B"), LogBg = Hex("#0A0D12");

    // the XMB's colour of the month (the deployer's MONTHS)
    static readonly string[] Months = { "#8E9AAB", "#C9A227", "#4E9F3D", "#D4729F", "#3FA06C", "#8A63C9", "#2A9D96", "#3F8FE0", "#5E55C9", "#C98F2A", "#A8673A", "#C64545" };
    public static readonly Color Month = Hex(Months[DateTime.Now.Month - 1]);

    static readonly string Family = PickFamily();
    // Fonts are made for the main display (WinForms' rule: a control's font is taken as made for it);
    // on a monitor with another scale WinForms resizes each control's font itself, when the window
    // opens there and when it's moved. So code that draws or measures text itself uses the control's
    // Font (or ForDpi), never these as they are, and re-measures in OnFontChanged.
    public static Font Body { get; private set; } = null!;
    public static Font Small { get; private set; } = null!;
    public static Font Bold { get; private set; } = null!;
    public static Font RowTitle { get; private set; } = null!;
    public static Font H2 { get; private set; } = null!;
    public static Font H1 { get; private set; } = null!;
    public static Font Brand { get; private set; } = null!;
    public static Font Mono { get; private set; } = null!;

    static readonly int MainDpi = (int)Math.Round(96 * SystemScale());
    static Font Pt(float points, FontStyle style = FontStyle.Regular, string? family = null) => new(family ?? Family, points * MainDpi / 72f, style, GraphicsUnit.Pixel);

    /// <summary>Sizes the layout for a display scale (1.0 at 100%): before the window is made.</summary>
    public static void SetScale(float scale) => Scale = Math.Clamp(scale, 1f, 4f);

    /// <summary>One of the fonts above as WinForms would size it for control c's monitor (for drawing text directly).</summary>
    public static Font ForDpi(Font f, Control c)
    {
        int dpi = c.DeviceDpi;
        if (dpi == MainDpi || dpi <= 0) return f;
        lock (scaled)
        {
            if (!scaled.TryGetValue((f, dpi), out var g)) scaled[(f, dpi)] = g = new Font(f.FontFamily, f.Size * dpi / MainDpi, f.Style, f.Unit);
            return g;
        }
    }
    static readonly Dictionary<(Font, int), Font> scaled = new();

    static Theme()
    {
        Scale = SystemScale();
        Body = Pt(10.5f); Small = Pt(9.75f); Bold = Pt(10.5f, FontStyle.Bold); RowTitle = Pt(11.5f, FontStyle.Bold);
        H2 = Pt(14.5f, FontStyle.Bold); H1 = Pt(19f, FontStyle.Bold); Brand = Pt(12f, FontStyle.Bold); Mono = Pt(9.5f, family: "Cascadia Mono");
    }


    static string PickFamily()
    {
        using var fonts = new InstalledFontCollection();
        var names = fonts.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var n in new[] { "Atkinson Hyperlegible Next", "Atkinson Hyperlegible", "Segoe UI Variable Text", "Segoe UI" })
            if (names.Contains(n)) return n;
        return "Segoe UI";
    }

    /// <summary>The scale the layout is drawn at (1.0 at 100%, 1.5 at 150%...): the monitor the window is on
    /// (each has its own; MainForm is made again when moved to another). The layout is designed at 96 DPI.</summary>
    public static float Scale { get; private set; } = 1f;
    static float SystemScale()
    {
        try { using var g = Graphics.FromHwnd(IntPtr.Zero); return Math.Max(1f, g.DpiX / 96f); }
        catch (Exception) { return 1f; }
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    /// <summary>The scale of the monitor at (or nearest) a point on the desktop.</summary>
    public static float ScaleAt(Point p)
    {
        try
        {
            var m = MonitorFromPoint(new POINT { X = p.X, Y = p.Y }, 2);		// MONITOR_DEFAULTTONEAREST
            if (GetDpiForMonitor(m, 0, out uint x, out _) == 0 && x > 0) return Math.Max(1f, x / 96f);		// MDT_EFFECTIVE_DPI
        }
        catch (Exception) { }		// (before Windows 8.1: no per-monitor scale)
        return SystemScale();
    }

    /// <summary>The top of a line of text to its baseline, in pixels, as Windows draws it (GDI's own
    /// metrics: the font file's figures can be a pixel or two off them). For lining up two sizes of text.</summary>
    public static int Ascent(Font f) => Metrics(f).ascent;

    /// <summary>The baseline of one line of text drawn vertically centred in a box that tall (as
    /// TextFormatFlags.VerticalCenter places it): for lining other text up with it.</summary>
    public static int CentredBaseline(Font f, int boxHeight) { var (a, h) = Metrics(f); return (boxHeight - h) / 2 + a; }

    static (int ascent, int height) Metrics(Font f)
    {
        try
        {
            using var g = Graphics.FromHwnd(IntPtr.Zero);
            IntPtr hdc = g.GetHdc(), hf = f.ToHfont();
            try
            {
                IntPtr old = SelectObject(hdc, hf);
                GetTextMetricsW(hdc, out var tm);
                SelectObject(hdc, old);
                return (tm.tmAscent, tm.tmHeight);
            }
            finally { DeleteObject(hf); g.ReleaseHdc(hdc); }
        }
        catch (Exception) { int h = (int)Math.Ceiling(f.GetHeight()); return ((int)Math.Round(h * 0.8f), h); }
    }

    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool GetTextMetricsW(IntPtr hdc, out TEXTMETRICW tm);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct TEXTMETRICW
    {
        public int tmHeight, tmAscent, tmDescent, tmInternalLeading, tmExternalLeading, tmAveCharWidth, tmMaxCharWidth, tmWeight, tmOverhang, tmDigitizedAspectX, tmDigitizedAspectY;
        public char tmFirstChar, tmLastChar, tmDefaultChar, tmBreakChar;
        public byte tmItalic, tmUnderlined, tmStruckOut, tmPitchAndFamily, tmCharSet;
    }

    public static int S(float px) => (int)Math.Round(px * Scale);
    public static float F(float px) => px * Scale;

    public static Color Hex(string h) => Color.FromArgb(Convert.ToInt32(h[1..3], 16), Convert.ToInt32(h[3..5], 16), Convert.ToInt32(h[5..7], 16));
    public static Color Mix(Color a, Color b, double t) => Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // ---- right to left (Arabic). Windows mirrors the window's layout (Form.RightToLeftLayout): where
    // controls sit, the native ones' insides. What the app draws itself in a double-buffered control
    // isn't mirrored by it, so those controls mirror their own drawing: Mirror() a rectangle, and
    // TextFlags() for text that starts at the right and reads right to left.
    // (the app's language, not the control's RightToLeft: that's only inherited once the control is
    // in the window, after it's first placed; and the text boxes made left to right still sit mirrored)
    public static bool Rtl(Control c) => L.Rtl;
    public static RectangleF Mirror(Control c, RectangleF r) => Rtl(c) ? new RectangleF(c.Width - r.Right, r.Y, r.Width, r.Height) : r;
    public static Rectangle Mirror(Control c, Rectangle r) => Rtl(c) ? new Rectangle(c.Width - r.Right, r.Y, r.Width, r.Height) : r;
    /// <summary>Mirrored within an area (a list's row: its client width, not the control's, which counts the scrollbar).</summary>
    public static Rectangle Mirror(Rectangle area, Rectangle r) => L.Rtl ? new Rectangle(area.Left + area.Right - r.Right, r.Y, r.Width, r.Height) : r;
    public static TextFormatFlags TextFlags(Control c, string text, TextFormatFlags f) => Rtl(c) ? f | TextFormatFlags.Right | Reading(text) : f;

    /// <summary>Right-to-left reading for text with Arabic in it (only: "A = ✕   B = ○" read right to left comes out jumbled).</summary>
    public static TextFormatFlags Reading(string text) => L.Rtl && HasArabic(text) ? TextFormatFlags.RightToLeft : 0;
    public static bool HasArabic(string s) => s.Any(ch => ch is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFEFC');

    /// <summary>Places c x from its parent's start (the left; the right in Arabic): for the panels whose children
    /// are placed by hand (a Panel doesn't mirror them; the flow and table panels lay out right to left themselves).</summary>
    public static void PutX(Control c, int x) { var p = c.Parent; c.Left = p != null && Rtl(c) ? p.ClientSize.Width - x - c.Width : x; }
    public static void Put(Control c, int x, int y) { PutX(c, x); c.Top = y; }

    /// <summary>A text box for what's always left to right (a path, an IP address, a title ID), in either layout.</summary>
    public static void LeftToRight(TextBox b) { b.RightToLeft = RightToLeft.No; }

    /// <summary>A text box whose direction follows what's typed (the first letter: Arabic right to left, else left to right).</summary>
    public static void AutoDirection(TextBox b)
    {
        void Set() { var want = DirectionOf(b.Text); if (b.RightToLeft != want) b.RightToLeft = want; }
        b.TextChanged += (_, _) => Set();
        Set();
    }

    /// <summary>A label of what isn't the app's words (a game's title, a name found online), read in its own direction:
    /// "Pokemon (USA)" left to right in Arabic too (inherited, its ")" jumped to the front).</summary>
    public static Label OwnDirection(Label l) { l.RightToLeft = DirectionOf(l.Text); return l; }

    // (the first letter's: Arabic right to left, else left to right; no letter, the app's language's)
    static RightToLeft DirectionOf(string text)
    {
        var first = text.FirstOrDefault(char.IsLetter);
        return first != default ? (HasArabic(first.ToString()) ? RightToLeft.Yes : RightToLeft.No) : (L.Rtl ? RightToLeft.Yes : RightToLeft.No);
    }

    /// <summary>MessageBox.Show, right to left in Arabic.</summary>
    public static DialogResult Ask(IWin32Window? owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton def = MessageBoxDefaultButton.Button1)
    {
        var o = L.Rtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0;
        return owner != null ? MessageBox.Show(owner, text, caption, buttons, icon, def, o) : MessageBox.Show(text, caption, buttons, icon, def, o);
    }

    public static Label Text(string text, Font font, Color colour) => new() { Text = text, Font = font, ForeColor = colour, AutoSize = true, BackColor = Color.Transparent };

    // ---- Windows' own dark mode for what WinForms doesn't draw: the title bar and scrollbars
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string? app, string? idList);

    public static void DarkTitleBar(Form f)
    {
        int on = 1;
        try { if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref on, 4); }
        catch (Exception) { }
    }

    public static void DarkScrollbars(Control c)
    {
        void Apply(Control k) { try { SetWindowTheme(k.Handle, "DarkMode_Explorer", null); } catch (Exception) { } }
        if (c.IsHandleCreated) Apply(c);
        c.HandleCreated += (_, _) => Apply(c);
    }
}

/// <summary>A button as the deployer draws them: flat, rounded, a border; primary is filled blue, ghost has none.</summary>
sealed class Btn : Control
{
    public enum Kind { Normal, Primary, Ghost, Danger }
    Kind kind;
    bool hover, down;

    public Btn(string text, Kind kind = Kind.Normal, bool small = false)
    {
        this.kind = kind;
        Text = text;
        Font = small ? Theme.Small : Theme.Bold;
        Height = Theme.S(small ? 32 : 38);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
        Margin = new Padding(0, 0, Theme.S(8), 0);
        FitWidth();
        TabStop = true;
    }

    public void PerformClick() { if (Enabled && Visible) OnClick(EventArgs.Empty); }
    public void FitWidth() => Width = TextRenderer.MeasureText(Text, Font).Width + Theme.S(Height > Theme.S(34) ? 32 : 26);
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); FitWidth(); Invalidate(); }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); FitWidth(); Invalidate(); }		// (WinForms sized it for this monitor)
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty); base.OnKeyDown(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Color fill, border, text;
        switch (kind)
        {
            case Kind.Primary:
                fill = hover && Enabled ? Theme.BlueHi : Theme.Blue; border = fill; text = Theme.OnBlue; break;
            case Kind.Ghost:
                fill = hover && Enabled ? Theme.Hover : Color.Transparent; border = fill; text = hover ? Theme.Ink : Theme.Slate; break;
            default:
                fill = hover && Enabled ? Theme.Hover : Theme.Paper; border = hover && Enabled ? Theme.Slate : Theme.Rule2;
                text = kind == Kind.Danger ? Theme.Bad : Theme.Ink; break;
        }
        if (down && Enabled) fill = Theme.Mix(fill, Color.Black, 0.12);
        if (!Enabled) { fill = Theme.Mix(fill, Theme.Page, 0.55); border = Theme.Mix(border, Theme.Page, 0.55); text = Theme.Mix(text, Theme.Page, 0.55); }
        using (var path = Theme.Rounded(r, Theme.F(8)))
        {
            if (fill.A > 0) using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            if (border.A > 0) using (var p = new Pen(border)) g.DrawPath(p, path);
        }
        if (Focused && ShowFocusCues)
            using (var path = Theme.Rounded(new RectangleF(-1, -1, Width + 1, Height + 1), 9))
            using (var p = new Pen(Theme.Blue, 2)) g.DrawPath(p, path);
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | Theme.Reading(Text));
    }
}

/// <summary>A rounded panel: the deployer's .surface (paper, 1px rule, 10px corners).</summary>
class Surface : Panel
{
    public Color Fill = Theme.Paper;
    public bool Dropping;

    public Surface()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Theme.Page;
        Padding = new Padding(Theme.S(18), Theme.S(16), Theme.S(18), Theme.S(16));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Theme.F(10));
        using (var b = new SolidBrush(Dropping ? Theme.BlueSoft : Fill)) g.FillPath(b, path);
        using (var p = new Pen(Dropping ? Theme.Blue : Theme.Rule, Dropping ? 2 : 1)) g.DrawPath(p, path);
    }

    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        // a child that isn't docked sits inside the padding (a Panel would put it at 0,0)
        if (e.Control!.Dock == DockStyle.None && e.Control.Location == Point.Empty)
            e.Control.Location = new Point(Padding.Left, Padding.Top);
        PaintChild(e.Control!);
    }

    void PaintChild(Control c)
    {
        if (c is FlowLayoutPanel or TableLayoutPanel or Label or CheckBox or Panel and not Surface) c.BackColor = Fill;
        c.ControlAdded += (_, e) => PaintChild(e.Control!);
        foreach (Control k in c.Controls) PaintChild(k);
    }
}

/// <summary>Sections side by side: as many columns as fit the width it's given (each as wide as the widest
/// section), each section in turn going under the column that's shortest so far, so no column is left
/// with a tall gap. Narrow, it's one column: a plain stack. Right to left in Arabic.</summary>
sealed class Columns : Panel
{
    readonly int gap;
    int available;
    bool arranging;

    public Columns(int gap) { this.gap = gap; BackColor = Theme.Page; Margin = new Padding(0); }

    /// <summary>The width to fit the columns into (the host sets it when it's resized).</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Available { get => available; set { if (value != available) { available = value; Arrange(); } } }

    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        e.Control!.SizeChanged += (_, _) => Arrange();
        Arrange();
    }

    void Arrange()
    {
        if (arranging) return;
        arranging = true;
        try
        {
            var blocks = Controls.Cast<Control>().ToList();
            if (blocks.Count == 0) { Size = Size.Empty; return; }
            int colW = blocks.Max(b => b.Width + b.Margin.Horizontal);
            int n = Math.Clamp((available + gap) / (colW + gap), 1, blocks.Count);
            var heights = new int[n];
            var at = new List<(Control b, int col, int y)>();
            foreach (var b in blocks)
            {
                int k = Array.IndexOf(heights, heights.Min());
                at.Add((b, k, heights[k]));
                heights[k] += b.Height + b.Margin.Vertical;
            }
            int w = n * colW + (n - 1) * gap;
            Size = new Size(w, heights.Max());
            foreach (var (b, k, y) in at)
            {
                int x = k * (colW + gap) + b.Margin.Left;
                if (L.Rtl) x = w - x - b.Width;
                b.Location = new Point(x, y + b.Margin.Top);
            }
        }
        finally { arranging = false; }
    }
}

/// <summary>A text field: the deployer's input (paper, a 1px field border, a blue ring on focus).</summary>
sealed class Field : Panel
{
    public readonly TextBox Box = new() { BorderStyle = BorderStyle.None, BackColor = Theme.Paper, ForeColor = Theme.Ink, Font = Theme.Body };
    public bool Problem;

    public Field(int width)
    {
        Width = Theme.S(width);
        Height = Theme.S(40);
        Padding = new Padding(Theme.S(12), Theme.S(10), Theme.S(12), Theme.S(6));
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Theme.Paper;
        Box.Dock = DockStyle.Fill;
        Controls.Add(Box);
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
        Click += (_, _) => Box.Focus();
        Margin = new Padding(0, 0, 0, 0);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.Rounded(new RectangleF(1, 1, Width - 3, Height - 3), Theme.F(8));
        using (var b = new SolidBrush(Theme.Paper)) g.FillPath(b, path);
        if (Box.Focused)
            using (var ring = Theme.Rounded(new RectangleF(1, 1, Width - 3, Height - 3), Theme.F(8)))
            using (var p = new Pen(Theme.BlueSoft, 4)) g.DrawPath(p, ring);
        using (var p = new Pen(Problem ? Theme.Bad : Box.Focused ? Theme.Blue : Theme.Field)) g.DrawPath(p, path);
    }
}

/// <summary>The deployer's toggle switch (40x24, blue when on).</summary>
sealed class Toggle : Control
{
    bool on;
    public event EventHandler? Changed;

    public Toggle(string text)
    {
        Text = text;
        Font = Theme.Body;
        ForeColor = Theme.Ink2;
        Height = Theme.S(28);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Fit();
        TabStop = true;
    }

    int maxWidth, textH;

    /// <summary>At most this wide (0: as wide as its words): a longer label wraps onto more lines.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int MaxWidth { get => maxWidth; set { maxWidth = value; Fit(); Invalidate(); } }

    const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

    void Fit()
    {
        var one = TextRenderer.MeasureText(Text, Font);
        if (maxWidth > 0 && Theme.S(54) + one.Width > maxWidth)
        {
            var many = TextRenderer.MeasureText(Text, Font, new Size(maxWidth - Theme.S(54), 0), Wrap | Theme.Reading(Text));
            textH = many.Height;
            Size = new Size(maxWidth, Math.Max(Theme.S(28), many.Height + Theme.S(4)));
        }
        else
        {
            textH = one.Height;
            Size = new Size(Theme.S(54) + one.Width, Theme.S(28));
        }
    }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Fit(); Invalidate(); }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool On { get => on; set { if (on != value) { on = value; Invalidate(); Changed?.Invoke(this, EventArgs.Empty); } } }

    protected override void OnClick(EventArgs e) { On = !On; base.OnClick(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) On = !On; base.OnKeyDown(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float dy = (Height - Theme.S(28)) / 2f;		// (the switch centred beside a label of one line or more)
        var track = Theme.Mirror(this, new RectangleF(0, dy + Theme.F(2), Theme.F(40), Theme.F(24)));
        using (var path = Theme.Rounded(track, Theme.F(12)))
        using (var b = new SolidBrush(on ? Theme.Blue : Theme.Field)) g.FillPath(b, path);
        // (on: the knob at the end the switch points to, the right; in Arabic the left)
        using (var b = new SolidBrush(on ? Theme.OnBlue : Color.White)) g.FillEllipse(b, Theme.Mirror(this, new RectangleF(Theme.F(on ? 19 : 3), dy + Theme.F(5), Theme.F(18), Theme.F(18))));
        TextRenderer.DrawText(g, Text, Font, Theme.Mirror(this, new Rectangle(Theme.S(54), (Height - textH) / 2, Width - Theme.S(54), textH)), ForeColor, Theme.TextFlags(this, Text, Wrap));
    }
}

/// <summary>A row of choices drawn as joined buttons; the picked one is blue.</summary>
sealed class Choice : Control
{
    readonly string[] options;
    int[] widths = Array.Empty<int>();
    Font? bold;
    Font BoldFont => bold ??= new Font(Font, FontStyle.Bold);
    int selected, hover = -1;
    public event EventHandler? Changed;

    public Choice(params string[] options)
    {
        this.options = options;
        Font = Theme.Body;
        Height = Theme.S(36);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Measure();
        TabStop = true;
    }

    // (measured with its own font, bold as the picked one is drawn: again when WinForms resizes it for a monitor)
    void Measure() { widths = options.Select(o => TextRenderer.MeasureText(o, BoldFont).Width + Theme.S(30)).ToArray(); Width = widths.Sum() + 1; }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); bold?.Dispose(); bold = null; Measure(); Invalidate(); }
    protected override void Dispose(bool disposing) { if (disposing) { bold?.Dispose(); bold = null; } base.Dispose(disposing); }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Selected { get => selected; set { if (value >= 0 && value < options.Length && value != selected) { selected = value; Invalidate(); Changed?.Invoke(this, EventArgs.Empty); } } }

    int At(int x) { if (Theme.Rtl(this)) x = Width - 1 - x; int a = 0; for (int i = 0; i < widths.Length; i++) { if (x < a + widths[i]) return i; a += widths[i]; } return -1; }
    protected override void OnMouseMove(MouseEventArgs e) { int h = At(e.X); if (h != hover) { hover = h; Invalidate(); } base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { int i = At(e.X); if (i >= 0) Selected = i; Focus(); base.OnMouseDown(e); }
    protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        // (the arrow's way on screen: in Arabic the first choice is on the right)
        int back = Theme.Rtl(this) ? (int)Keys.Right : (int)Keys.Left;
        if (e.KeyCode is Keys.Left or Keys.Right) Selected = (int)e.KeyCode == back ? Math.Max(0, selected - 1) : Math.Min(options.Length - 1, selected + 1);
        base.OnKeyDown(e);
    }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var all = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Theme.Rounded(all, Theme.F(8)))
        {
            using (var b = new SolidBrush(Theme.Sunk)) g.FillPath(b, path);
            using (var p = new Pen(Focused ? Theme.Blue : Theme.Rule2)) g.DrawPath(p, path);
        }
        int x = 0;
        for (int i = 0; i < options.Length; i++)
        {
            float m = Theme.F(3);
            var cell = Theme.Mirror(this, new RectangleF(x + m, m, widths[i] - 2 * m, Height - 2 * m - 1));
            if (i == selected)
                using (var path = Theme.Rounded(cell, Theme.F(6))) using (var b = new SolidBrush(Theme.Blue)) g.FillPath(b, path);
            else if (i == hover)
                using (var path = Theme.Rounded(cell, Theme.F(6))) using (var b = new SolidBrush(Theme.Hover)) g.FillPath(b, path);
            TextRenderer.DrawText(g, options[i], i == selected ? BoldFont : Font, Rectangle.Round(cell), i == selected ? Theme.OnBlue : Theme.Ink2,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | Theme.Reading(options[i]));
            x += widths[i];
        }
    }
}

/// <summary>The deployer's thin progress bar (6px, rounded, blue on rule).</summary>
sealed class Progress : Control
{
    double value;
    public Progress() { Height = Theme.S(6); SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true); BackColor = Color.Transparent; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double Value { get => value; set { this.value = Math.Clamp(value, 0, 1); Invalidate(); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.Rounded(new RectangleF(0, 0, Width, Height), Height / 2f)) using (var b = new SolidBrush(Theme.Rule)) g.FillPath(b, path);
        if (value > 0)
            using (var path = Theme.Rounded(Theme.Mirror(this, new RectangleF(0, 0, Math.Max(Height, (float)(Width * value)), Height)), Height / 2f)) using (var b = new SolidBrush(Theme.Blue)) g.FillPath(b, path);
    }
}

/// <summary>The XMB wave behind the headline, in the month's colour, drifting slowly (as the deployer's hero).</summary>
sealed class Hero : Panel
{
    // 10 times a second is smooth for waves that take a minute to drift across
    readonly System.Windows.Forms.Timer timer = new() { Interval = 100 };
    double t;

    public Hero()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        timer.Tick += (_, _) => { t += 0.1; Invalidate(true); };
        timer.Start();
    }

    // The headline, text and buttons on the waves have transparent backgrounds: painted one by
    // one after the waves, they flickered at each redraw. WS_EX_COMPOSITED has Windows paint the
    // hero and everything on it off-screen, bottom to top, and show the frame whole.
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x02000000;	// WS_EX_COMPOSITED
            return cp;
        }
    }

    protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        var top = Theme.Mix(Theme.Paper, Theme.Month, 0.16);
        using (var b = new LinearGradientBrush(ClientRectangle, top, Theme.Page, 90f)) g.FillRectangle(b, ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        DrawWave(g, 0.70, 0.25, t / 60.0, 2.0f, 128);
        DrawWave(g, 0.80, 0.20, -t / 90.0, 1.5f, 77);
        using var rule = new Pen(Theme.Rule);
        g.DrawLine(rule, 0, Height - 1, Width, Height - 1);
    }

    void DrawWave(Graphics g, double baseY, double amp, double phase, float width, int alpha)
    {
        var pts = new PointF[121];
        for (int i = 0; i <= 120; i++)
        {
            double x = i / 120.0;
            double y = baseY + amp * 0.5 * Math.Sin((x * 2 + phase) * Math.PI * 2) * (0.6 + 0.4 * Math.Sin((x + phase * 0.5) * Math.PI));
            pts[i] = new PointF((float)(x * Width), (float)(y * Height));
        }
        using var p = new Pen(Color.FromArgb(alpha, Theme.Month), width);
        g.DrawCurve(p, pts, 0.5f);
    }
}

/// <summary>A small message in the corner that goes by itself (the deployer's toasts).</summary>
sealed class Toast : Control
{
    readonly Color mark;
    public Toast(string text, bool ok)
    {
        Text = text;
        mark = ok ? Theme.Live : Theme.Bad;
        Font = Theme.Body;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        Fit();
        FontChanged += (_, _) => Fit();		// (sized for this monitor once it's on the window)
        BackColor = Theme.Page;
    }

    // (the text's box: measured and drawn the same width, so a line that fits one fits the other)
    Rectangle TextArea() => new(Theme.S(34), Theme.S(12), Width - Theme.S(46), Height - Theme.S(20));

    void Fit()
    {
        Width = Theme.S(420);
        var size = TextRenderer.MeasureText(Text, Font, new Size(TextArea().Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | Theme.Reading(Text));
        Height = Math.Max(Theme.S(48), size.Height + Theme.S(26));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Theme.F(10)))
        {
            using (var b = new SolidBrush(Theme.Paper)) g.FillPath(b, path);
            using (var p = new Pen(Theme.Rule2)) g.DrawPath(p, path);
        }
        using (var b = new SolidBrush(mark)) g.FillEllipse(b, Theme.Mirror(this, new RectangleF(Theme.F(14), Height / 2f - Theme.F(5), Theme.F(10), Theme.F(10))));
        TextRenderer.DrawText(g, Text, Font, Theme.Mirror(this, TextArea()), Theme.Ink, Theme.TextFlags(this, Text, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix));
    }
}

/// <summary>A tab in the top bar (the deployer's .nav): slate text, the active one ink with a blue underline.</summary>
sealed class Tab : Control
{
    bool active, hover;

    public Tab(string text)
    {
        Text = text;
        Font = Theme.Bold;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        BackColor = Theme.Paper;
        Height = Theme.S(58);
        Width = TextRenderer.MeasureText(text, Font).Width + Theme.S(28);
        Margin = new Padding(0);
        FontChanged += (_, _) => Width = TextRenderer.MeasureText(Text, Font).Width + Theme.S(28);		// (sized for this monitor)
        TabStop = true;
    }

    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Active { get => active; set { active = value; Invalidate(); } }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty); base.OnKeyDown(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Paper);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height - Theme.S(3)), active || hover ? Theme.Ink : Theme.Slate,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | Theme.Reading(Text));
        if (active) using (var b = new SolidBrush(Theme.Blue)) g.FillRectangle(b, Theme.S(8), Height - Theme.S(3), Width - Theme.S(16), Theme.S(3));
        if (Focused && ShowFocusCues) using (var p = new Pen(Theme.Blue, 2)) g.DrawRectangle(p, 1, Theme.S(12), Width - 3, Height - Theme.S(26));
    }
}

/// <summary>Drop-down menus in the night theme.</summary>
sealed class DarkMenuColors : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground => Theme.Paper;
    public override Color MenuBorder => Theme.Rule2;
    public override Color MenuItemBorder => Theme.Hover;
    public override Color MenuItemSelected => Theme.Hover;
    public override Color ImageMarginGradientBegin => Theme.Paper;
    public override Color ImageMarginGradientMiddle => Theme.Paper;
    public override Color ImageMarginGradientEnd => Theme.Paper;
    public override Color SeparatorDark => Theme.Rule;
    public override Color SeparatorLight => Theme.Rule;
    public override Color CheckBackground => Theme.BlueSoft;
    public override Color CheckSelectedBackground => Theme.BlueSoft;
}
