// The window, in PS3 World Deployer's night theme: a top bar with a status pill, the XMB-wave
// hero with the headline and the Build button, your games as rows on the left (drop .gba files
// anywhere), the picked game's sections on the right, the output folder and the activity below
// the games, and toasts for results. Problems show on the game they belong to before building.
using System.Diagnostics;
using GBAForge.Core;

namespace GBAForge.UI;

enum ItemStatus { Ready, Warning, Error, Building, Built, Failed, Sending, OnPs3 }

sealed class GameItem
{
    public required RomInfo Rom;
    public required GameJob Job;
    public Image? Thumb;
    public int ThumbVersion;				// (a newer thumbnail asked for: an older one finishing late is dropped)
    public GameJob? Built;				// the job its PKG (Output) was built from
    public ItemStatus Status = ItemStatus.Ready;
    public string Message = "";
    public string? Output;
    public double Progress;
}

public sealed partial class MainForm : Form
{
    // top bar and hero
    readonly Label pillText = Theme.Text(L.T("Idle"), Theme.Small, Theme.Slate);
    readonly Panel pill = new() { Height = Theme.S(32) };
    Color pillDot = Theme.Faint;
    double pillProgress = -1;
    readonly Label headline = Theme.Text(L.T("Games"), Theme.H1, Theme.Ink);
    readonly Label lead = Theme.Text("", Theme.Body, Theme.Slate);
    readonly Btn addButton = new(L.T("Add games…"));
    readonly Btn buildAll = new(L.T("Build all"), Btn.Kind.Primary);
    readonly Btn sendAll = new(L.T("Send all to PS3"));
    readonly Btn artAll = new(L.T("Find art for all games"), small: true);
    CancellationTokenSource? artCts;		// Find art for all, while it runs
    readonly Btn cancel = new(L.T("Cancel"), Btn.Kind.Danger) { Visible = false };		// (while a build or send runs)

    // left: games, output, activity
    readonly ListBox list = new() { DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Theme.S(74), BorderStyle = BorderStyle.None, IntegralHeight = false, Dock = DockStyle.Fill, BackColor = Theme.Paper };
    readonly Label empty = new() { Text = L.T("Drop .gba, .gb or .gbc files anywhere on this window\nor click Add games"), Font = Theme.Body, ForeColor = Theme.Slate, TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill, BackColor = Theme.Paper, Cursor = Cursors.Hand };
    readonly Label countLabel = Theme.Text("", Theme.Small, Theme.Slate);
    readonly Field output = new(268);
    readonly Field ps3 = new(200);
    readonly Label ps3Note = Theme.Text("", Theme.Small, Theme.Faint);
    readonly TextBox log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.LogBg, ForeColor = Theme.Hex("#C9D2DE"), Font = Theme.Mono };
    int hoverIndex = -1;

    // right: the picked game
    readonly Panel right = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Page, Padding = new Padding(0, 0, Theme.S(18), Theme.S(24)) };
    // (the space below the last section is the content's own: a scrolling panel's bottom padding is lost once scrolled)
    readonly FlowLayoutPanel sections = new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Theme.Page, Padding = new Padding(0, 0, 0, Theme.S(36)) };
    readonly Columns detail = new(Theme.S(26));		// the picked game's sections: side by side when there's room
    Control? startBlock;		// "How it works": the right column while there are no games
    readonly Label sendHint = new() { AutoSize = true, Font = Theme.Small, ForeColor = Theme.Blue, Cursor = Cursors.Hand, Margin = new Padding(Theme.S(2), Theme.S(10), 0, 0),
        Text = L.T("To send to a PS3, type its IP address in Settings.") };
    readonly Label pickHint = Theme.Text(L.T("Add a game, then pick it to check its name, art and options."), Theme.Body, Theme.Slate);
    readonly Label romFile = Theme.Text("", Theme.RowTitle, Theme.Ink);
    readonly Dictionary<string, Label> facts = new();
    readonly ToolTip kindTip = new();
    readonly SemaphoreSlim thumbGate = new(2);
    readonly Label romWarn = Theme.Text("", Theme.Small, Theme.Wait);
    readonly Field titleField = new(310);
    readonly Label titleNote = Theme.Text("", Theme.Small, Theme.Slate);
    readonly Field idField = new(140);
    readonly Label idNote = Theme.Text("", Theme.Small, Theme.Slate);
    readonly PictureBox icon0 = new() { Width = Theme.S(288), Height = Theme.S(162), SizeMode = PictureBoxSizeMode.Zoom, AllowDrop = true, BackColor = Theme.Sunk, Cursor = Cursors.Hand };		// (the background's height: the rows under the two line up)
    readonly PictureBox pic1 = new() { Width = Theme.S(288), Height = Theme.S(162), SizeMode = PictureBoxSizeMode.Zoom, AllowDrop = true, BackColor = Theme.Sunk, Cursor = Cursors.Hand };
    readonly Label icon0Note = Theme.Text("", Theme.Small, Theme.Slate);
    readonly Label pic1Note = Theme.Text("", Theme.Small, Theme.Slate);
    readonly Label musicNote = Theme.Text("", Theme.Small, Theme.Slate);
    readonly Choice scale = new(L.T("Fit"), L.T("Integer"), L.T("Stretch"));
    readonly Choice filter = new(L.T("Sharp"), L.T("Smooth"), L.T("LCD grid"));
    readonly Choice buttons = new("A = ✕   B = ○", "A = ○   B = ✕");
    readonly Choice resume = new(L.T("Ask"), L.T("Always"), L.T("Off"));
    readonly Choice rtc = new(L.T("Automatic"), L.T("On"), L.T("Off"));
    readonly Btn saveType = new("", small: true);
    Control[] cartRows = Array.Empty<Control>();		// save type and clock: a GBA game's only
    static string SaveTypeName(SaveType t) => t switch
    {
        SaveType.Sram => "SRAM (32 KB)", SaveType.Eeprom => "EEPROM (8 KB)", SaveType.Eeprom512 => "EEPROM (512 B)",
        SaveType.Flash512 => "Flash (64 KB)", SaveType.Flash1M => "Flash (128 KB)", _ => L.T("Automatic"),
    };
    readonly Toggle blend = new(L.T("Frame blending  ·  stops the flicker some games use for water and shadows"));
    readonly Btn buildOne = new(L.T("Build this game"));
    readonly Btn sendOne = new(L.T("Send to PS3"), Btn.Kind.Primary);
    readonly List<Control> gameOnly = new();

    readonly List<GameItem> items = new();
    readonly TitleRegistry registry = new(TitleRegistry.DefaultPath());
    readonly Settings settings;
    readonly System.Windows.Forms.Timer artTimer = new() { Interval = 350 };
    LauncherBundle? launcher;
    GameItem? current;
    bool loading, busy, relisting, sendingAfterBuild, closeWhenDone;
    int addingNow;		// AddRoms calls running (a drop while one reads is another)
    int modal;		// a dialog or menu about the picked game is open: adding games doesn't pick another meanwhile
    readonly ToolTip markTip = new();
    /// <summary>Anything running that a new window (another language, another monitor's scale) would lose or cut off.</summary>
    bool Working => busy || addingNow > 0 || artCts != null || ps3Working;

    /// <summary>A drop-down menu in the app's look. Disposed once it closes (each holds a window); while it's
    /// open, adding games doesn't pick another game under it.</summary>
    ContextMenuStrip NewMenu(bool checks = false)
    {
        var menu = new ContextMenuStrip { RightToLeft = L.Rtl ? RightToLeft.Yes : RightToLeft.No, Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors()), ShowImageMargin = false, ShowCheckMargin = checks, Font = Theme.Body, BackColor = Theme.Paper, ForeColor = Theme.Ink };
        modal++;
        menu.Closed += (_, _) => { modal--; BeginInvoke(menu.Dispose); };		// (after the clicked item's handler)
        return menu;
    }

    /// <summary>A pending window change (another monitor's scale) made once nothing's running.</summary>
    void WorkDone() { if (pendingScale > 0 && !Working && !IsDisposed) BeginInvoke(RescaleIfMoved); }
    CancellationTokenSource? jobCts;		// the build or send going on (Cancel, or closing the window, stops it)
    readonly HashSet<string> adding = new(StringComparer.OrdinalIgnoreCase);		// ROMs being read, not in the list yet
    int artVersion;		// (the art previews: only the newest render is shown)

    /// <summary>Set when the window should be built again (a language change): makes the new one.</summary>
    public Func<MainForm>? Relaunch { get; private set; }
    public string? Language => settings.Language;

    public MainForm() : this(null, null) { }

    // (a language change: the games and the settings in memory carried over, saved to disk or not)
    MainForm(List<GameItem>? carry, Settings? keepSettings)
    {
        settings = keepSettings ?? Settings.Load();
        string ver = Application.ProductVersion.Split('+')[0];
        Text = $"GBA Forge for PS3 {ver}";
        Font = Theme.Body;
        ForeColor = Theme.Ink2;
        BackColor = Theme.Page;
        AutoScaleMode = AutoScaleMode.None;		// (sizes are scaled by Theme.S: the layout is drawn for 96 DPI)
        if (L.Rtl) { RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; }		// (Arabic: Windows mirrors the window)
        AllowDrop = true;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        // never bigger than the screen it's on (a small or very scaled one), and able to shrink to it
        var saved = new Rectangle(settings.WindowX, settings.WindowY, settings.WindowW, settings.WindowH);
        bool useSaved = settings.WindowW > 0 && settings.WindowH > 0 && Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(saved));
        var area = (useSaved ? Screen.FromRectangle(saved) : Screen.FromPoint(Cursor.Position)).WorkingArea;
        MinimumSize = new Size(Math.Min(Theme.S(1180), area.Width), Math.Min(Theme.S(760), area.Height));
        Size = new Size(Math.Min(Theme.S(1360), area.Width * 19 / 20), Math.Min(Theme.S(900), area.Height * 19 / 20));
        if (useSaved)
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(saved.X, saved.Y, Math.Min(saved.Width, area.Width), Math.Min(saved.Height, area.Height));
            if (settings.Maximized) WindowState = FormWindowState.Maximized;
        }
        FormClosing += (_, e) =>
        {
            if (busy && e.CloseReason == CloseReason.UserClosing && Relaunch == null)
            {
                // stopped first, cleanly (no half-written PKG, no temporary files on the PS3); the window closes once it has
                e.Cancel = true;
                if (closeWhenDone || Theme.Ask(this, L.T("A build or a send to the PS3 is still going. Closing now stops it half way. Close anyway?"), "GBA Forge for PS3",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                closeWhenDone = true;
                CancelJob();
                return;
            }
            if (ps3Working && e.CloseReason == CloseReason.UserClosing && Relaunch == null)
            {
                // (restoring, removing or backing up on the PS3: stopped half way, a save could be left swapped out)
                e.Cancel = true;
                Toast(L.T("Wait for the PS3 to finish first: closing now would stop it half way."), false);
                return;
            }
            if (busy) jobCts?.Cancel();		// (Windows shutting down: no waiting)
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            (settings.WindowX, settings.WindowY, settings.WindowW, settings.WindowH) = (b.X, b.Y, b.Width, b.Height);
            settings.Maximized = WindowState == FormWindowState.Maximized;
            settings.OutputFolder = output.Box.Text.Trim();
            settings.Ps3Address = ps3.Box.Text.Trim();
            if (!settings.Save() && Relaunch == null)
                Theme.Ask(null, L.T("Your settings couldn't be saved to {0}, so they'll be back to how they were next time. The details are in {1}.", Settings.Path_(), ErrorLog.Path_()),
                    "GBA Forge for PS3", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };
        FormClosed += (_, _) => { kindTip.Dispose(); markTip.Dispose(); };		// (a ToolTip is a window of its own: not one more left behind each time the window's made again)
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

        LoadLauncher();
        gamesPage.Controls.Add(Body());
        gamesPage.Controls.Add(HeroBar());
        Controls.Add(gamesPage);
        Controls.Add(guidePage = GuidePage());
        Controls.Add(settingsPage = SettingsPage());
        Controls.Add(ps3Page = Ps3Page());
        Controls.Add(creditsPage = CreditsPage(ver));
        Controls.Add(TopBar(ver));
        ShowPage(gamesPage);
        HandleCreated += (_, _) => Theme.DarkTitleBar(this);
        Theme.DarkScrollbars(list);
        Theme.DarkScrollbars(right);
        Theme.DarkScrollbars(log);

        DragEnter += (_, e) => e.Effect = Files(e).Any(IsRom) ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += async (_, e) => await AddRoms(Files(e).Where(IsRom).ToArray());
        KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.O) { addButton.PerformClick(); e.Handled = true; }
            if (e.Control && e.KeyCode == Keys.B && buildAll.Enabled) { buildAll.PerformClick(); e.Handled = true; }
        };
        list.DrawItem += DrawRow;
        list.SelectedIndexChanged += (_, _) => { if (!relisting && list.SelectedItem != current) Pick(list.SelectedItem as GameItem); };
        list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
        list.MouseUp += (_, e) => { if (e.Button == MouseButtons.Right) RowMenu(e.Location); };
        list.MouseMove += (_, e) => { int i = list.IndexFromPoint(e.Location); if (i != hoverIndex) { hoverIndex = i; list.Invalidate(); } };
        list.MouseLeave += (_, _) => { hoverIndex = -1; list.Invalidate(); };
        titleField.Box.TextChanged += (_, _) => { if (!loading && current != null) { current.Job.Title = titleField.Box.Text; Edited(art: true); } };
        idField.Box.CharacterCasing = CharacterCasing.Upper;
        // (in Arabic: the ID, the folder and the address read left to right; a title as it's typed)
        Theme.LeftToRight(idField.Box);
        Theme.LeftToRight(output.Box);
        Theme.LeftToRight(ps3.Box);
        Theme.AutoDirection(titleField.Box);
        idField.Box.MaxLength = 9;
        idField.Box.TextChanged += (_, _) => { if (!loading && current != null) { current.Job.TitleId = idField.Box.Text.Trim(); Edited(art: false); } };
        // an option changed by the player (not by picking a game): this game needs building again, and
        // the choice is what new games start with
        void SetOption(Action<GameOptions> set) { if (loading || current == null) return; set(current.Job.Options); settings.RememberOptions(current.Job.Options); Edited(art: false); }
        scale.Changed += (_, _) => SetOption(o => o.Scale = new[] { ScaleMode.Fit, ScaleMode.Integer, ScaleMode.Stretch }[scale.Selected]);
        filter.Changed += (_, _) => SetOption(o => o.Filter = (FilterMode)filter.Selected);
        buttons.Changed += (_, _) => SetOption(o => o.Layout = (ButtonLayout)buttons.Selected);
        blend.Changed += (_, _) => SetOption(o => o.FrameBlend = blend.On);
        resume.Changed += (_, _) => SetOption(o => o.Resume = (ResumeMode)resume.Selected);
        // (the cartridge's: this game's alone, not the next game's starting point)
        void SetCart(Action<GameOptions> set) { if (loading || current == null) return; set(current.Job.Options); Edited(art: false); }
        rtc.Changed += (_, _) => SetCart(o => o.Rtc = (RtcMode)rtc.Selected);
        saveType.Click += (_, _) =>
        {
            if (current == null) return;
            var self = current;
            var menu = NewMenu(checks: true);
            foreach (var t in Enum.GetValues<SaveType>())
            {
                var item = new ToolStripMenuItem(SaveTypeName(t)) { ForeColor = Theme.Ink, Checked = self.Job.Options.Save == t, Padding = new Padding(0, Theme.S(3), 0, Theme.S(3)) };
                // (the game it was opened for: if that isn't the picked one any more, nothing's changed)
                item.Click += (_, _) => { if (current != self) return; SetCart(o => o.Save = t); saveType.Text = SaveTypeName(t) + "   ▾"; };
                menu.Items.Add(item);
            }
            menu.Show(saveType, new Point(0, saveType.Height + Theme.S(2)));
        };
        artTimer.Tick += (_, _) => { artTimer.Stop(); _ = RefreshArt(); };
        addButton.Click += async (_, _) =>
        {
            using var d = new OpenFileDialog { Filter = L.T("GBA, Game Boy and Game Boy Color ROMs") + " (*.gba; *.gb; *.gbc; *.mb)|*.gba;*.gb;*.gbc;*.mb", Multiselect = true, Title = L.T("Add games") };
            if (d.ShowDialog(this) == DialogResult.OK) await AddRoms(d.FileNames);
        };
        buildAll.Click += async (_, _) => await Build(items.ToList());
        sendAll.Click += async (_, _) => await Send(items.ToList());
        sendOne.Click += async (_, _) => { if (current != null) await Send(new List<GameItem> { current }); };
        buildOne.Click += async (_, _) => { if (current != null) await Build(new List<GameItem> { current }); };
        cancel.Click += (_, _) => CancelJob();

        output.Box.Text = !string.IsNullOrWhiteSpace(settings.OutputFolder) ? settings.OutputFolder : PackJob.DefaultOutputFolder();
        ps3.Box.Text = settings.Ps3Address ?? "";
        ps3.Box.TextChanged += (_, _) => Refresh_();
        Activity(L.T("GBA Forge for PS3. App icon: \"Game boy advance\" by Marcus Christensen, Flaticon (flaticon.com)."));
        Pick(null);
        Refresh_();
        if (carry != null)
        {
            items.AddRange(carry);
            foreach (var it in items) _ = MakeThumb(it);
            Refresh_();
            if (items.Count > 0) Pick(items[0]);
        }
    }

    // ---- another monitor, another scale: the window is made again for it (as for a language), the games
    // carried over. WinForms resizes the fonts itself; the layout (Theme.S) is the app's, so it's rebuilt.
    // While it's being dragged, that waits for the drag to end; while building or sending, for that to end
    float pendingScale;
    bool dragging;

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        e.Cancel = true;		// (not WinForms' stretching of the window: the rebuild)
        base.OnDpiChanged(e);
        pendingScale = e.DeviceDpiNew / 96f;
        if (!dragging) BeginInvoke(RescaleIfMoved);
    }

    protected override void OnResizeBegin(EventArgs e) { dragging = true; base.OnResizeBegin(e); }
    protected override void OnResizeEnd(EventArgs e) { dragging = false; base.OnResizeEnd(e); if (pendingScale > 0) BeginInvoke(RescaleIfMoved); }

    void RescaleIfMoved()
    {
        float s = pendingScale;
        if (s <= 0 || Working || Relaunch != null || dragging || IsDisposed) return;		// (WorkDone tries again)
        pendingScale = 0;
        if (Math.Abs(s - Theme.Scale) < 0.01f) return;
        bool max = WindowState == FormWindowState.Maximized;
        var b = max ? RestoreBounds : Bounds;
        float k = s / Theme.Scale;
        var r = new Rectangle(b.X, b.Y, (int)(b.Width * k), (int)(b.Height * k));
        var keep = items.ToList();
        var st = settings;
        Relaunch = () =>
        {
            // (the scale where its middle lands: so the new window isn't on the fence and made again)
            Theme.SetScale(Theme.ScaleAt(new Point(r.X + r.Width / 2, r.Y + r.Height / 2)));
            (st.WindowX, st.WindowY, st.WindowW, st.WindowH, st.Maximized) = (r.X, r.Y, r.Width, r.Height, max);
            return new MainForm(keep, st);
        };
        Close();
    }

    void RebuildInLanguage(string code)
    {
        if (busy) { Toast(L.T("Wait for the build or send to finish, then change the language."), false); return; }
        if (Working) { Toast(L.T("Wait for what's running to finish (adding games, finding art, the PS3), then change the language."), false); return; }
        settings.Language = code;
        var keep = items.ToList();
        var s = settings;
        Relaunch = () => new MainForm(keep, s);
        Close();		// (FormClosing saves the settings; Program builds the window again)
    }

    // ================================================================ layout
    Control TopBar(string ver)
    {
        var bar = new Panel { Dock = DockStyle.Top, Height = Theme.S(58), BackColor = Theme.Paper };
        bar.Paint += (_, e) => { using var p = new Pen(Theme.Rule); e.Graphics.DrawLine(p, 0, bar.Height - 1, bar.Width, bar.Height - 1); };
        var mark = new PictureBox { Size = new Size(Theme.S(30), Theme.S(30)), BackColor = Theme.Paper, SizeMode = PictureBoxSizeMode.Zoom };
        try
        {
            using var s = typeof(MainForm).Assembly.GetManifestResourceStream("app-256.png");
            if (s != null) mark.Image = Image.FromStream(s);
        }
        catch (ArgumentException) { }
        markTip.SetToolTip(mark, L.T("App icon: Game boy advance icon by Marcus Christensen, Flaticon"));
        var name = Theme.Text("GBA Forge for PS3", Theme.Brand, Theme.Ink);
        var verLabel = Theme.Text(ver, Theme.Small, Theme.Faint);
        bar.Controls.Add(mark);
        bar.Controls.Add(name);
        bar.Controls.Add(verLabel);
        var tabs = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Theme.Paper, Height = Theme.S(58), Margin = new Padding(0) };
        foreach (var (label, page) in new (string, Func<Control>)[] { (L.T("Games"), () => gamesPage), (L.T("Install guide"), () => guidePage!), (L.T("On your PS3"), () => ps3Page!), (L.T("Settings"), () => settingsPage!), (L.T("Credits"), () => creditsPage!) })
        {
            var t = new Tab(label);
            t.Click += (_, _) => ShowPage(page());
            navTabs.Add((t, page));
            tabs.Controls.Add(t);
        }
        bar.Controls.Add(tabs);
        // the mark, the name, the version, the tabs, from the start of the bar (the right in Arabic)
        void PlaceBar()
        {
            // the name, the version and the tabs' words on one baseline: the tabs' (each tab centres its
            // word above its underline), the others put on it by their fonts' ascents
            int baseline = Theme.CentredBaseline(tabs.Controls.Count > 0 ? tabs.Controls[0].Font : Theme.Bold, Theme.S(58) - Theme.S(3));
            Theme.Put(mark, Theme.S(22), (bar.Height - mark.Height) / 2);
            Theme.Put(name, Theme.S(62), baseline - Theme.Ascent(name.Font));
            int vx = Theme.S(62) + name.PreferredWidth + Theme.S(8);
            Theme.Put(verLabel, vx, baseline - Theme.Ascent(verLabel.Font));
            Theme.Put(tabs, vx + verLabel.PreferredWidth + Theme.S(28), 0);
        }
        foreach (Control c in new Control[] { name, verLabel, tabs }) c.SizeChanged += (_, _) => PlaceBar();
        bar.Resize += (_, _) => PlaceBar();
        PlaceBar();

        // the status pill (the deployer's .runpill)
        pill.BackColor = Theme.Paper;
        pill.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = Theme.Rounded(new RectangleF(0, 0, pill.Width - 1, pill.Height - 1), (pill.Height - 1) / 2f);
            using (var b = new SolidBrush(busy ? Theme.BlueSoft : Theme.Sunk)) g.FillPath(b, path);
            using (var b = new SolidBrush(pillDot)) g.FillEllipse(b, Theme.Mirror(pill, new RectangleF(Theme.F(13), pill.Height / 2f - Theme.F(4), Theme.F(8), Theme.F(8))));
            if (pillProgress >= 0)
            {
                var r = new RectangleF(pill.Width - Theme.F(84), pill.Height / 2f - Theme.F(2), Theme.F(70), Theme.F(4));
                using (var tp = Theme.Rounded(Theme.Mirror(pill, r), Theme.F(2))) using (var b = new SolidBrush(Theme.Rule)) g.FillPath(b, tp);
                if (pillProgress > 0) using (var fp = Theme.Rounded(Theme.Mirror(pill, new RectangleF(r.X, r.Y, Math.Max(Theme.F(4), r.Width * (float)pillProgress), r.Height)), Theme.F(2))) using (var b = new SolidBrush(Theme.Blue)) g.FillPath(b, fp);
            }
        };
        pill.Controls.Add(pillText);
        pillText.SizeChanged += (_, _) => LayoutPill(bar);
        bar.Controls.Add(pill);
        bar.Resize += (_, _) => LayoutPill(bar);
        return bar;
    }

    void LayoutPill(Control bar)
    {
        pill.Width = pillText.Width + Theme.S(44) + (pillProgress >= 0 ? Theme.S(86) : 0);
        Theme.Put(pill, bar.Width - pill.Width - Theme.S(24), (bar.Height - pill.Height) / 2);
        Theme.Put(pillText, Theme.S(28), (pill.Height - pillText.Height) / 2);
        pill.Invalidate();
    }

    Control HeroBar()
    {
        var hero = new Hero { Dock = DockStyle.Top, Height = Theme.S(136) };
        lead.MaximumSize = new Size(Theme.S(760), 0);
        hero.Controls.Add(headline);
        hero.Controls.Add(lead);
        var acts = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Color.Transparent };
        buildAll.Margin = new Padding(0);
        acts.Controls.Add(cancel);
        acts.Controls.Add(addButton);
        acts.Controls.Add(sendAll);
        acts.Controls.Add(buildAll);
        hero.Controls.Add(acts);
        void Place()
        {
            Theme.Put(headline, Theme.S(28), Theme.S(26));
            Theme.Put(lead, Theme.S(30), Theme.S(68));
            Theme.Put(acts, hero.Width - acts.Width - Theme.S(24), Theme.S(44));
        }
        hero.Resize += (_, _) => Place();
        foreach (Control c in new Control[] { acts, headline, lead }) c.SizeChanged += (_, _) => Place();
        Place();
        foreach (Control c in hero.Controls) c.BackColor = Color.Transparent;
        return hero;
    }

    Control Body()
    {
        var cols = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.Page, Padding = new Padding(Theme.S(24), Theme.S(22), Theme.S(6), 0) };
        cols.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(440)));
        cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        cols.Controls.Add(LeftColumn(), 0, 0);
        cols.Controls.Add(RightColumn(), 1, 0);
        return cols;
    }

    static Control SecHead(string title, Control? extra = null, Control? act = null)
    {
        var row = new Panel { Dock = DockStyle.Top, Height = Theme.S(40), BackColor = Theme.Page };
        var h = Theme.Text(title, Theme.H2, Theme.Ink);
        row.Controls.Add(h);
        if (extra != null) row.Controls.Add(extra);
        if (act != null) row.Controls.Add(act);
        // the heading at the start (the right in Arabic), then the extra; the actions at the end
        void At()
        {
            Theme.Put(h, 0, Theme.S(2));
            if (extra != null)
            {
                Theme.Put(extra, h.PreferredWidth + Theme.S(10), Theme.S(10));
                // (where it would run into the actions it steps aside: the hero says the same)
                extra.Visible = act == null || h.PreferredWidth + Theme.S(10) + extra.PreferredSize.Width + Theme.S(12) <= row.Width - act.Width;
            }
            if (act != null) Theme.Put(act, row.Width - act.Width, Theme.S(2));
        }
        foreach (var c in new[] { h, extra, act }) if (c != null) c.SizeChanged += (_, _) => At();
        row.Resize += (_, _) => At();
        At();
        return row;
    }

    Control LeftColumn()
    {
        var col = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Theme.Page, Margin = new Padding(0, 0, Theme.S(26), 0) };
        col.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(40)));
        col.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        col.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(50)));
        col.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(150)));

        var acts = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Theme.Page };
        var open = new Btn(L.T("Open PKG folder"), Btn.Kind.Ghost, small: true);
        open.Click += (_, _) => OpenFolder(output.Box.Text);
        var clear = new Btn(L.T("Clear"), Btn.Kind.Ghost, small: true);
        clear.Margin = new Padding(0);
        clear.Click += (_, _) =>
        {
            if (busy || items.Count == 0) return;
            if (Theme.Ask(this, L.N(items.Count, "Clear the list? Its {0} game goes, with everything set for it here (title, ID, art, options). The ROM files and the PKGs already built stay.",
                "Clear the list? Its {0} games go, with everything set for them here (titles, IDs, art, options). The ROM files and the PKGs already built stay."), "GBA Forge for PS3",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes || busy) return;
            foreach (var it in items) Forget(it);
            items.Clear();
            Pick(null);
            Refresh_();
        };
        acts.Controls.Add(open);
        acts.Controls.Add(clear);
        col.Controls.Add(SecHead(L.T("Your games"), countLabel, acts), 0, 0);

        var games = new Surface { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(1), Theme.S(6), Theme.S(1), Theme.S(6)), Margin = new Padding(0) };
        games.Controls.Add(list);
        games.Controls.Add(empty);
        empty.Click += (_, _) => addButton.PerformClick();
        foreach (Control c in new Control[] { list, empty, games })
        {
            c.AllowDrop = true;
            c.DragEnter += (_, e) => { e.Effect = Files(e).Any(IsRom) ? DragDropEffects.Copy : DragDropEffects.None; games.Dropping = e.Effect != DragDropEffects.None; games.Invalidate(); };
            c.DragLeave += (_, _) => { games.Dropping = false; games.Invalidate(); };
            c.DragDrop += async (_, e) => { games.Dropping = false; games.Invalidate(); await AddRoms(Files(e).Where(IsRom).ToArray()); };
        }
        col.Controls.Add(games, 0, 1);

        var actHead = SecHead(L.T("Activity"));
        actHead.Dock = DockStyle.Fill;
        col.Controls.Add(Pad(actHead, 12), 0, 2);
        var logCard = new Surface { Dock = DockStyle.Fill, Fill = Theme.LogBg, Padding = new Padding(Theme.S(12), Theme.S(10), Theme.S(4), Theme.S(10)), Margin = new Padding(0, 0, 0, Theme.S(34)) };
        logCard.Controls.Add(log);
        col.Controls.Add(logCard, 0, 3);
        return col;
    }

    void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or ArgumentException) { Toast(e.Message, false); }
    }

    static Control Pad(Control c, int top)
    {
        var p = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, Theme.S(top), 0, 0), BackColor = Theme.Page, Margin = new Padding(0) };
        c.Dock = DockStyle.Fill;
        p.Controls.Add(c);
        return p;
    }

    Control RightColumn()
    {
        int W = 660;		// (two fit side by side beside the games on a 1080p screen)
        pickHint.Margin = new Padding(Theme.S(2), Theme.S(10), 0, 0);
        sections.Controls.Add(pickHint);
        sections.Controls.Add(detail);
        void Fit() => detail.Available = right.ClientSize.Width - right.Padding.Horizontal;
        right.Resize += (_, _) => Fit();
        Fit();

        // ---- Game
        var game = Section(detail, L.T("Game"), W);
        var g = Stack();
        g.Controls.Add(romFile);
        var grid = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 4, Margin = new Padding(0, Theme.S(10), 0, 0) };
        foreach (var (k, shown) in new[] { ("Internal title", L.T("Internal title")), ("Game code", L.T("Game code")), ("Size", L.T("Size")),
            ("CRC32", "CRC32"), ("Maker", L.T("Maker")), ("Header checksum", L.T("Header checksum")), ("System", L.T("System")), ("Kind", L.T("Kind")) })
        {
            grid.Controls.Add(new Label { Text = shown, AutoSize = true, ForeColor = Theme.Slate, Font = Theme.Small, Margin = new Padding(0, Theme.S(4), Theme.S(12), Theme.S(4)), MaximumSize = new Size(Theme.S(130), 0) });		// (a long one wraps)
            var v = new Label { AutoSize = true, ForeColor = Theme.Ink, Font = Theme.Bold, Margin = new Padding(0, Theme.S(3), Theme.S(24), Theme.S(3)), MinimumSize = new Size(Theme.S(140), 0) };
            facts[k] = v;
            grid.Controls.Add(v);
        }
        g.Controls.Add(grid);
        romWarn.MaximumSize = new Size(Theme.S(W - 40), 0);
        romWarn.Margin = new Padding(0, Theme.S(6), 0, 0);
        g.Controls.Add(romWarn);
        var names = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = new Padding(0, Theme.S(16), 0, 0) };
        names.Controls.Add(FieldLabel(L.T("Title on the XMB")), 0, 0);
        names.Controls.Add(FieldLabel(L.T("Title ID")), 1, 0);
        names.Controls.Add(titleField, 0, 1);
        var idRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(Theme.S(16), 0, 0, 0) };
        var reset = new Btn(L.T("Reset"), Btn.Kind.Ghost, small: true);
        reset.Margin = new Padding(Theme.S(6), Theme.S(4), 0, 0);
        reset.Click += (_, _) => { if (current != null) idField.Box.Text = SuggestId(current.Rom, current); };
        var random = new Btn(L.T("Random"), Btn.Kind.Ghost, small: true);
        random.Margin = new Padding(Theme.S(2), Theme.S(4), 0, 0);
        random.Click += (_, _) =>
        {
            if (current == null) return;
            var self = current;
            idField.Box.Text = TitleIds.Random(id => registry.Has(id) || items.Any(o => !ReferenceEquals(o, self) && o.Job.TitleId == id));
        };
        idRow.Controls.Add(idField);
        idRow.Controls.Add(reset);
        idRow.Controls.Add(random);
        // the title box takes what the title ID and its buttons leave of the section (their words' length varies)
        void TitleWidth()
        {
            titleField.Width = Math.Max(Theme.S(220), Theme.S(W - 44) - idRow.Width - idRow.Margin.Horizontal - Theme.S(8));
            titleNote.MaximumSize = new Size(titleField.Width, 0);		// (a long note wraps under the box, not widening its column)
        }
        idRow.SizeChanged += (_, _) => TitleWidth();
        TitleWidth();
        names.Controls.Add(idRow, 1, 1);
        titleNote.Margin = new Padding(Theme.S(2), Theme.S(6), 0, 0);
        idNote.Margin = new Padding(Theme.S(18), Theme.S(6), 0, 0);
        idNote.MaximumSize = new Size(Theme.S(300), 0);
        names.Controls.Add(titleNote, 0, 2);
        names.Controls.Add(idNote, 1, 2);
        g.Controls.Add(names);
        game.Controls.Add(g);

        // ---- Art
        var art = Section(detail, L.T("Art"), W, L.T("Drop an image on a picture, or keep GBA Forge for PS3's own. The background is cropped to fill the screen."));
        var a = Stack();
        var artRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        artRow.Controls.Add(ArtColumn(L.T("Icon  ·  ICON0  320 × 176"), icon0, icon0Note, isIcon: true));
        artRow.Controls.Add(ArtColumn(L.T("Background  ·  PIC1  1920 × 1080"), pic1, pic1Note, isIcon: false));
        a.Controls.Add(artRow);
        // every game's at once (not in the list's heading: there's no room there in most languages)
        var allRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, Theme.S(16), 0, 0) };
        artAll.Click += async (_, _) => await ArtForAll();
        allRow.Controls.Add(artAll);
        var allNote = Theme.Text(L.T("Every game in the list without its own icon or background gets art found online for its ROM (libretro's, and SteamGridDB's with a key in Settings)."), Theme.Small, Theme.Faint);
        allNote.Margin = new Padding(Theme.S(4), Theme.S(1), 0, 0);
        allNote.MaximumSize = new Size(Theme.S(W - 44) - artAll.Width - Theme.S(12), 0);
        allRow.Controls.Add(allNote);
        a.Controls.Add(allRow);
        // XMB music
        var music = Stack();
        music.Margin = new Padding(0, Theme.S(18), 0, 0);
        music.AllowDrop = true;
        music.Controls.Add(FieldLabel("XMB music  ·  SND0.AT3  (plays while the icon is highlighted)"));
        var mrow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        var mchoose = new Btn("Choose .at3…", small: true);
        mchoose.Click += (_, _) =>
        {
            using var d = new OpenFileDialog { Filter = "ATRAC3 audio (*.at3)|*.at3|All files|*.*", Title = "XMB music (ATRAC3 .at3, 48 kHz)" };
            var self = current;
            if (InDialog(() => d.ShowDialog(this)) == DialogResult.OK && current == self) SetMusic(d.FileName);
        };
        var mnone = new Btn("No music", Btn.Kind.Ghost, small: true);
        mnone.Click += (_, _) => SetMusic(null);
        mrow.Controls.Add(mchoose);
        mrow.Controls.Add(mnone);
        musicNote.Margin = new Padding(Theme.S(6), Theme.S(8), 0, 0);
        musicNote.MaximumSize = new Size(Theme.S(440), 0);
        mrow.Controls.Add(musicNote);
        music.Controls.Add(mrow);
        music.DragEnter += (_, e) => e.Effect = Files(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        music.DragDrop += (_, e) => { var f = Files(e).FirstOrDefault(); if (f != null) SetMusic(f); };
        // (XMB music is parked for now: the .at3 support stays in Core/Music.cs and PackJob, not shown)
        music.Visible = false;
        a.Controls.Add(music);
        art.Controls.Add(a);

        // ---- On the PS3
        var opts = Section(detail, L.T("On the PS3"), W);
        var o = Stack();
        var og = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2 };
        og.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));		// (as wide as the longest label: a fixed width broke long words)
        Option(og, L.T("Picture"), scale, L.T("Fit fills the height in the GBA's shape. Integer is sharpest. Stretch fills the screen."));
        Option(og, L.T("Filter"), filter, "");
        Option(og, L.T("Buttons"), buttons, "");
        og.Controls.Add(new Label { Width = Theme.S(1), BackColor = Theme.Paper });
        blend.Margin = new Padding(0, Theme.S(10), 0, Theme.S(4));
        blend.MaxWidth = Theme.S(W - 44 - 104 - 12);		// (a long translation wraps rather than widening the section)
        og.Controls.Add(blend);
        Option(og, L.T("Where you left off"), resume, L.T("When you quit, where you were is kept. Ask: the next start offers to continue. Always: it continues straight away. Off: it starts from the beginning. The game's own save is kept either way."));
        // a GBA cartridge's save chip and clock, for a game whose own detection gets them wrong
        var (sl, sb) = Option(og, L.T("Save type"), saveType, "");
        var (cl, cb) = Option(og, L.T("Clock (RTC)"), rtc, L.T("Leave these on Automatic unless the game says its save or its clock isn't working (\"The internal battery has run dry\"). Pokémon Ruby, Sapphire and Emerald, and hacks of them, want Flash (128 KB) and the clock on."));
        cartRows = new[] { sl, sb, cl, cb };
        o.Controls.Add(og);
        var acts = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, Theme.S(16), 0, 0) };
        var applyAll = new Btn(L.T("Use these for every game"), small: true);
        applyAll.Click += (_, _) => ApplyOptionsToAll();
        acts.Controls.Add(applyAll);
        o.Controls.Add(acts);
        opts.Controls.Add(o);

        var buildRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, Theme.S(2), 0, 0), BackColor = Theme.Page };
        buildRow.Controls.Add(buildOne);
        buildRow.Controls.Add(sendOne);
        buildRow.Margin = new Padding(0, Theme.S(16), 0, 0);
        opts.Parent!.Controls.Add(buildRow);		// (under the options: the two stay together in the columns)
        // (why Send is greyed out, where it is: no PS3 address yet; a click goes to Settings)
        sendHint.MaximumSize = new Size(Theme.S(W), 0);
        sendHint.Click += (_, _) => ShowPage(settingsPage!);
        opts.Parent!.Controls.Add(sendHint);

        // A: what the app does, while there are no games
        var start = Section(sections, L.T("How it works"), W);
        var steps = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = new Padding(0) };
        steps.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        string[] stepWords =
        {
            L.T("Add a GBA, Game Boy or Game Boy Color ROM you own: drop it on this window, or click Add games."),
            L.T("Check its name on the XMB, its icon and background, and how it plays on the PS3."),
            L.T("Build its PKG, or send it straight to a PS3 running webMAN MOD (HEN or CFW)."),
        };
        for (int i = 0; i < stepWords.Length; i++)
        {
            steps.Controls.Add(new Label { Text = $"{i + 1}", AutoSize = true, Font = Theme.H2, ForeColor = Theme.Blue, Margin = new Padding(0, 0, Theme.S(14), Theme.S(12)) });
            var w = Theme.Text(stepWords[i], Theme.Body, Theme.Ink2);
            w.MaximumSize = new Size(Theme.S(W - 110), 0);
            w.Margin = new Padding(0, Theme.S(5), 0, Theme.S(12));
            steps.Controls.Add(w);
        }
        var sc = Stack();
        sc.Controls.Add(steps);
        var startAdd = new Btn(L.T("Add games…"), Btn.Kind.Primary);
        startAdd.Margin = new Padding(0, Theme.S(6), 0, 0);
        startAdd.Click += (_, _) => addButton.PerformClick();
        sc.Controls.Add(startAdd);
        start.Controls.Add(sc);
        startBlock = start.Parent;
        gameOnly.Add(detail);

        right.Controls.Add(sections);
        return right;
    }

    Surface Section(Control host, string title, int width, string? note = null)
    {
        var block = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Theme.Page, Margin = new Padding(0, 0, 0, Theme.S(26)) };
        var head = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Theme.Page, Margin = new Padding(0, 0, 0, Theme.S(10)) };
        var heading = Theme.Text(title, Theme.H2, Theme.Ink);
        head.Controls.Add(heading);
        if (note != null)
        {
            // wrapped within the section's width (a long translation mustn't widen the page)
            var n = Theme.Text(note, Theme.Small, Theme.Slate);
            n.Margin = new Padding(Theme.S(8), Theme.S(9), 0, 0);
            n.MaximumSize = new Size(Math.Max(Theme.S(120), Theme.S(width) - heading.PreferredWidth - heading.Margin.Horizontal - n.Margin.Horizontal), 0);
            head.Controls.Add(n);
        }
        block.Controls.Add(head);
        var s = new Surface { Width = Theme.S(width), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(Theme.S(width), 0), Margin = new Padding(0), Padding = new Padding(Theme.S(22), Theme.S(18), Theme.S(22), Theme.S(20)) };
        block.Controls.Add(s);
        host.Controls.Add(block);
        return s;
    }

    static FlowLayoutPanel Stack() => new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
    static Label FieldLabel(string t) => new() { Text = t, AutoSize = true, Font = Theme.Bold, ForeColor = Theme.Ink, Margin = new Padding(0, 0, 0, Theme.S(6)) };

    // a row of the options: its label, and the control with its note under it (both returned: a row can be hidden)
    static (Control label, Control body) Option(TableLayoutPanel grid, string label, Control control, string note)
    {
        var name = new Label { Text = label, AutoSize = true, Font = Theme.Bold, ForeColor = Theme.Ink, Margin = new Padding(0, Theme.S(9), Theme.S(8), 0), MaximumSize = new Size(Theme.S(150), 0) };
        grid.Controls.Add(name);
        var col = Stack();
        col.Margin = new Padding(0, Theme.S(2), 0, Theme.S(10));
        col.Controls.Add(control);
        // (wrapped within the section: 720 less the label column and the padding)
        if (note.Length > 0) { var n = Theme.Text(note, Theme.Small, Theme.Faint); n.Margin = new Padding(Theme.S(2), Theme.S(6), 0, 0); n.MaximumSize = new Size(Theme.S(500), 0); col.Controls.Add(n); }
        grid.Controls.Add(col);
        return (name, col);
    }

    Control ArtColumn(string title, PictureBox box, Label note, bool isIcon)
    {
        var col = Stack();
        col.Margin = new Padding(0, 0, isIcon ? Theme.S(20) : 0, 0);		// (the gap between the two; none after the last)
        col.Controls.Add(FieldLabel(title));
        col.Controls.Add(box);
        note.Margin = new Padding(0, Theme.S(6), 0, Theme.S(8));
        note.MaximumSize = new Size(Theme.S(288), 0);
        col.Controls.Add(note);
        // (its two buttons under each other when a translation makes them wider than the picture)
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, MaximumSize = new Size(box.Width + Theme.S(20), 0) };		// (+ the last button's own gap)
        var choose = new Btn(L.T("Choose image…"), small: true);
        choose.Click += (_, _) => ChooseArt(isIcon);
        var auto = new Btn(L.T("Use the built-in one"), Btn.Kind.Ghost, small: true);
        auto.Click += (_, _) => SetArt(isIcon, null);
        var online = new Btn(L.T("Search online…"), small: true);
        online.Click += (_, _) => SearchArt(isIcon);
        row.Controls.Add(choose);
        row.Controls.Add(online);
        row.Controls.Add(auto);
        col.Controls.Add(row);
        box.Click += (_, _) => ChooseArt(isIcon);
        box.DragEnter += (_, e) => e.Effect = Files(e).Any(IsImage) ? DragDropEffects.Copy : DragDropEffects.None;
        box.DragDrop += (_, e) => { var f = Files(e).FirstOrDefault(IsImage); if (f != null) SetArt(isIcon, f); };
        return col;
    }

    static string SizeText(long b) => b >= 1048576 ? L.T("{0:0.#} MB", b / 1048576.0) : L.T("{0} KB", Math.Max(1, b / 1024));

    static string[] Files(DragEventArgs e) => e.Data?.GetData(DataFormats.FileDrop) as string[] ?? Array.Empty<string>();
    static bool IsRom(string f) => Path.GetExtension(f).ToLowerInvariant() is ".gba" or ".gb" or ".gbc" or ".mb";
    static bool IsImage(string f) => new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif" }.Contains(Path.GetExtension(f).ToLowerInvariant());

    // ================================================================ the list
    void DrawRow(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= list.Items.Count) return;
        var it = (GameItem)list.Items[e.Index];
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        bool sel = (e.State & DrawItemState.Selected) != 0;
        var r = e.Bounds;
        using (var bg = new SolidBrush(sel ? Theme.BlueSoft : e.Index == hoverIndex ? Theme.Hover : Theme.Paper)) g.FillRectangle(bg, r);
        int S(float v) => Theme.S(v);
        // laid out from the left, then mirrored in Arabic (the window doesn't mirror what's drawn: the
        // thumbnail at the right, the status at the left, text aligned right)
        Rectangle M(Rectangle x) => Theme.Mirror(r, x);
        TextFormatFlags F(string text, TextFormatFlags f) => Theme.TextFlags(list, text, f);
        if (sel) using (var b = new SolidBrush(Theme.Blue)) g.FillRectangle(b, M(new Rectangle(r.X, r.Y + S(10), S(3), r.Height - S(20))));

        var thumb = M(new Rectangle(r.X + S(16), r.Y + S(12), S(91), S(50)));
        using (var clip = Theme.Rounded(thumb, Theme.F(6)))
        {
            var state = g.Save();
            g.SetClip(clip);
            if (it.Thumb != null) g.DrawImage(it.Thumb, thumb);
            else using (var b = new SolidBrush(Theme.Sunk)) g.FillRectangle(b, thumb);
            g.Restore(state);
        }
        int x = r.X + S(16) + S(91) + S(14), w = r.Right - x - S(14);
        var (word, colour) = it.Status switch
        {
            ItemStatus.Ready => (L.T("Ready"), Theme.Live),
            ItemStatus.Warning => (L.T("Ready"), Theme.Wait),
            ItemStatus.Error => (L.T("Can't build"), Theme.Bad),
            ItemStatus.Building => (L.T("Building {0:0}%", it.Progress * 100), Theme.Blue),
            ItemStatus.Built => (L.T("Built"), Theme.Live),
            ItemStatus.Sending => (L.T("Sending {0:0}%", it.Progress * 100), Theme.Blue),
            ItemStatus.OnPs3 => (L.T("On PS3"), Theme.Live),
            _ => (L.T("Failed"), Theme.Bad),
        };
        // (the list's monitor's sizes: WinForms sizes control fonts per monitor, these are drawn directly)
        Font rowTitle = Theme.ForDpi(Theme.RowTitle, list), bold = Theme.ForDpi(Theme.Bold, list), small = Theme.ForDpi(Theme.Small, list);
        int wordW = TextRenderer.MeasureText(word, bold).Width;
        string title = it.Job.Title.Trim().Length > 0 ? it.Job.Title.Trim() : L.T("(no title)");
        TextRenderer.DrawText(g, title, rowTitle, M(new Rectangle(x, r.Y + S(10), w - wordW - S(12), S(28))), Theme.Ink, F(title, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | Theme.Reading(title)));
        TextRenderer.DrawText(g, word, bold, M(new Rectangle(r.Right - S(14) - wordW, r.Y + S(12), wordW, S(26))), colour, F(word, TextFormatFlags.NoPrefix | Theme.Reading(word)));
        string sub = it.Status is ItemStatus.Error or ItemStatus.Failed or ItemStatus.Warning && it.Message.Length > 0
            ? it.Message
            : $"{it.Job.TitleId}  ·  {(it.Rom.Platform == "GBA" ? "" : it.Rom.Platform + "  ·  ")}{(it.Rom.GameCode.Length > 0 ? it.Rom.GameCode : L.T("no code"))}  ·  {SizeText(it.Rom.Size)}";
        var subColour = it.Status is ItemStatus.Error or ItemStatus.Failed ? Theme.Bad : it.Status == ItemStatus.Warning ? Theme.Wait : Theme.Slate;
        TextRenderer.DrawText(g, sub, small, M(new Rectangle(x, r.Y + S(39), w, S(24))), subColour, F(sub, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | Theme.Reading(sub)));
        if (it.Status is ItemStatus.Building or ItemStatus.Sending)
        {
            using (var b = new SolidBrush(Theme.Rule)) g.FillRectangle(b, r.X, r.Bottom - S(3), r.Width, S(3));
            using (var b = new SolidBrush(Theme.Blue)) g.FillRectangle(b, M(new Rectangle(r.X, r.Bottom - S(3), (int)(r.Width * it.Progress), S(3))));
        }
        else if (e.Index < list.Items.Count - 1)
            using (var p = new Pen(Theme.Rule)) g.DrawLine(p, r.X + S(16), r.Bottom - 1, r.Right - S(16), r.Bottom - 1);
    }

    /// <summary>The most games the list takes. Each is a PKG of up to 32 MB built, then sent; past this the
    /// list, a build or a send gets unwieldy (and the XMB's Game column long). More: build these, Clear, add more.</summary>
    public const int MaxGames = 100;

    async Task AddRoms(string[] paths)
    {
        if (paths.Length == 0) return;
        if (busy) { Toast(L.T("Wait for the build or send to finish first."), false); return; }
        paths = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (items.Count + adding.Count >= MaxGames) { Toast(L.T("The list holds {0} games at most. Build or send these, then Clear the list to add more.", MaxGames), false); return; }
        Activity(L.N(paths.Length, "Reading {0} file…", "Reading {0} files…"));
        addingNow++;
        try { await AddRomsNow(paths); }
        finally { addingNow--; WorkDone(); }
    }

    async Task AddRomsNow(string[] paths)
    {
        var before = current;
        GameItem? last = null;
        int failed = 0, left = 0, done = 0;
        string? oneFailure = null;
        var shown = DateTime.UtcNow;
        var busyFor = System.Diagnostics.Stopwatch.StartNew();
        bool InList(string p) => items.Any(i => string.Equals(i.Rom.Path, p, StringComparison.OrdinalIgnoreCase));
        foreach (var p in paths)
        {
            done++;
            if (items.Count + adding.Count >= MaxGames) { left++; continue; }		// (the cap: the rest are said once, below)
            // (small ROMs read so quickly that each next one was queued before the window could paint: a
            // hundred froze it for a second. A moment every 50 ms lets it paint and take clicks)
            if (busyFor.ElapsedMilliseconds > 50)
            {
                await Task.Delay(1);
                busyFor.Restart();
                if (items.Count + adding.Count >= MaxGames) { left++; continue; }		// (another drop filled it meanwhile)
            }
            // (a big drop: the list fills in as it's read, and says how far it is)
            if (DateTime.UtcNow - shown > TimeSpan.FromMilliseconds(400))
            {
                shown = DateTime.UtcNow;
                Refresh_();
                SetPill(L.T("Reading {0} of {1}…", done, paths.Length), Theme.Wait, (double)done / paths.Length);
            }
            // (one being read for an earlier drop counts too: two quick drops don't add it twice)
            if (InList(p) || !adding.Add(p)) { Activity(L.T("{0} is already in the list.", Path.GetFileName(p))); continue; }
            RomInfo rom;
            GameItem it;
            try
            {
                rom = await Task.Run(() => RomInfo.Load(p));
                if (InList(p)) { Activity(L.T("{0} is already in the list.", Path.GetFileName(p))); continue; }
                it = new GameItem { Rom = rom, Job = new GameJob { RomPath = p, Title = rom.SuggestedTitle(), Options = settings.DefaultOptions() } };
                it.Job.TitleId = SuggestId(rom, it);
            }
            catch (Exception e)
            {
                string m = ErrorLog.Describe("adding " + Path.GetFileName(p), e);
                Activity("✕ " + m);
                failed++;
                oneFailure ??= m;
                continue;
            }
            finally { adding.Remove(p); }
            items.Add(it);
            _ = MakeThumb(it);
            last = it;
            Activity(L.T("Added {0}: \"{1}\" {2}, {3}", Path.GetFileName(p), rom.InternalTitle, rom.GameCode, it.Job.TitleId));
        }
        Refresh_();		// (the pill back to what it says when idle)
        // (the last one added, picked: unless another was picked meanwhile, or a dialog or menu about the
        // picked game is open, where what's chosen in it would go to the wrong game)
        if (last != null && current == before && modal == 0) Pick(last);
        // what didn't go in, said once (not a pop-up for each of a hundred files)
        if (failed > 0) Toast(failed == 1 ? oneFailure! : L.N(failed, "{0} file couldn't be added: Activity says why.", "{0} files couldn't be added: Activity says why."), false);
        if (left > 0)
        {
            string m = L.N(left, "{0} more wasn't added: the list holds {1} games at most.", "{0} more weren't added: the list holds {1} games at most.", MaxGames);
            Activity("▲ " + m);
            Toast(m, false);
        }
    }

    // a game's own actions, on a right-click (Remove was only the Delete key before)
    void RowMenu(Point at)
    {
        int i = list.IndexFromPoint(at);
        if (i < 0 || i >= list.Items.Count) return;
        var it = (GameItem)list.Items[i];
        if (list.SelectedItem != it) Pick(it);
        var menu = NewMenu();
        ToolStripMenuItem Item(string text, bool on, Func<Task> act)
        {
            var mi = new ToolStripMenuItem(text) { ForeColor = on ? Theme.Ink : Theme.Faint, Enabled = on, Padding = new Padding(0, Theme.S(3), 0, Theme.S(3)) };
            mi.Click += async (_, _) => await act();
            menu.Items.Add(mi);
            return mi;
        }
        bool canSend = !busy && launcher != null && ps3.Box.Text.Trim().Length > 0 && it.Status != ItemStatus.Error;
        Item(L.T("Build this game"), !busy && launcher != null && it.Status != ItemStatus.Error, () => Build(new List<GameItem> { it }));
        Item(L.T("Send to PS3"), canSend, () => Send(new List<GameItem> { it }));
        Item(L.T("Show the PKG in its folder"), it.Output != null && File.Exists(it.Output), () =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{it.Output}\"") { UseShellExecute = true }); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Toast(e.Message, false); }
            return Task.CompletedTask;
        });
        menu.Items.Add(new ToolStripSeparator());
        Item(L.T("Remove from the list"), !busy, () => { RemoveItem(it); return Task.CompletedTask; });
        menu.Show(list, at);
    }

    void RemoveSelected() { if (current != null) RemoveItem(current); }

    void RemoveItem(GameItem it)
    {
        if (busy) return;
        int i = items.IndexOf(it);
        if (i < 0) return;
        items.Remove(it);
        Forget(it);
        bool wasPicked = it == current;
        if (wasPicked) current = null;
        Refresh_();
        if (wasPicked) Pick(items.Count > 0 ? items[Math.Min(i, items.Count - 1)] : null);
    }

    /// <summary>A game taken off the list: its thumbnail freed, and one still being made for it thrown away.</summary>
    static void Forget(GameItem it)
    {
        it.ThumbVersion++;
        it.Thumb?.Dispose();
        it.Thumb = null;
    }

    string SuggestId(RomInfo rom, GameItem self)
    {
        bool Taken(string id) => registry.TakenByOther(id, rom.Crc32) || items.Any(o => !ReferenceEquals(o, self) && o.Job.TitleId == id);
        string id = TitleIds.Default(rom.Crc32);
        return Taken(id) ? TitleIds.NextFree(id, Taken) : id;
    }

    /// <summary>The list's thumbnail of a game's icon, made off the window's thread.</summary>
    async Task MakeThumb(GameItem it)
    {
        int version = ++it.ThumbVersion;
        string? path = it.Job.Icon0Path;
        string title = it.Job.Title.Trim().Length > 0 ? it.Job.Title.Trim() : L.T("GBA game");
        Size size = new(Theme.S(91), Theme.S(50));
        // (two at a time: adding a hundred games doesn't start a hundred renders at once)
        await thumbGate.WaitAsync();
        Image? thumb;
        try
        {
            if (version != it.ThumbVersion || IsDisposed) return;
            thumb = await Task.Run(() =>
            {
                try
                {
                    byte[] png = path != null ? Art.FitImage(path, Art.Icon0W, Art.Icon0H, new List<string>()) : Art.DefaultIcon0(title);
                    using var full = Image.FromStream(new MemoryStream(png));
                    // (scaled once to the list's size: not again on every repaint of every row)
                    var small = new Bitmap(size.Width, size.Height);
                    using var g = Graphics.FromImage(small);
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(full, new Rectangle(Point.Empty, size));
                    return (Image)small;
                }
                catch (ArtException) { return null; }		// (the art section says what's wrong with the picture)
                catch (Exception e) { ErrorLog.Write("the list's thumbnail", e); return null; }
            });
        }
        finally { thumbGate.Release(); }
        if (thumb == null) return;
        if (version != it.ThumbVersion || IsDisposed || !items.Contains(it)) { thumb.Dispose(); return; }		// (a newer one is on its way, or the game's gone)
        var old = it.Thumb;
        it.Thumb = thumb;
        old?.Dispose();
        list.Invalidate();
    }

    /// <summary>Re-checks every game (IDs must differ across the list), redraws, and says what's next.</summary>
    void Refresh_()
    {
        foreach (var it in items)
        {
            if (it.Status is ItemStatus.Building or ItemStatus.Sending) continue;
            var problems = PackJob.Check(it.Job, registry, it.Rom.Crc32, items.Select(i => i.Job));
            if (problems.Count > 0) { it.Status = ItemStatus.Error; it.Message = problems[0].Message; }
            else if (it.Status is ItemStatus.Built or ItemStatus.Failed or ItemStatus.OnPs3) { }
            else if (it.Rom.Warnings.Count > 0) { it.Status = ItemStatus.Warning; it.Message = it.Rom.Warnings[0]; }
            else { it.Status = ItemStatus.Ready; it.Message = ""; }
        }
        // the rows: rebuilt only when the games themselves change (no re-pick: that would come back here)
        if (!list.Items.Cast<GameItem>().SequenceEqual(items))
        {
            relisting = true;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var it in items) list.Items.Add(it);
            if (current != null && items.Contains(current)) list.SelectedItem = current;
            list.EndUpdate();
            relisting = false;
        }
        list.Invalidate();
        empty.Visible = items.Count == 0;
        list.Visible = items.Count > 0;

        int ready = items.Count(i => i.Status is not ItemStatus.Error);
        int bad = items.Count - ready;
        int built = items.Count(i => i.Status == ItemStatus.Built);
        countLabel.Text = items.Count == 0 ? "" : L.N(items.Count, "{0} game", "{0} games");
        buildAll.Text = items.Count > 1 ? L.T("Build all {0}", ready) : L.T("Build PKG");
        buildAll.Enabled = !busy && launcher != null && ready > 0;
        cancel.Visible = jobCts != null;
        cancel.Enabled = jobCts != null && !jobCts.IsCancellationRequested;
        buildOne.Enabled = !busy && launcher != null && current != null && current.Status != ItemStatus.Error;
        buildOne.Visible = items.Count > 1;
        bool canSend = !busy && launcher != null && ps3.Box.Text.Trim().Length > 0;
        sendOne.Enabled = canSend && current != null && current.Status != ItemStatus.Error;
        sendAll.Enabled = canSend && ready > 0;
        sendAll.Visible = items.Count > 1;
        sendAll.Text = L.T("Send all {0} to PS3", ready);
        sendHint.Visible = ps3.Box.Text.Trim().Length == 0;
        if (startBlock != null) startBlock.Visible = items.Count == 0;
        pickHint.Visible = items.Count > 0 && current == null;
        headline.Text = items.Count == 0 ? L.T("Add your games") : bad > 0 ? L.N(bad, "{0} game needs a look", "{0} games need a look") : built == items.Count ? L.T("All built") : L.T("Ready to build");
        lead.Text = launcher == null ? L.T("The PS3 launcher is missing, so nothing can be built. Unpack the zip again, keeping the launcher folder next to the exe.")
            : items.Count == 0 ? L.T("Drop GBA, Game Boy or Game Boy Color games (.gba, .gb, .gbc) anywhere on this window. Each one becomes its own PKG, with its own icon on the XMB.")
            : bad > 0 ? L.T("The games marked Can't build say what's wrong underneath. The others can be built now.")
            : built == items.Count ? L.T("Your PKGs are in the {0} folder. Copy them to a USB stick or /dev_hdd0/packages/ and install them with Package Manager.", FolderName())
            : L.N(ready, "{0} game ready. Each becomes its own PKG in the {1} folder.", "{0} games ready. Each becomes its own PKG in the {1} folder.", FolderName());
        if (!busy) SetPill(launcher == null ? L.T("Launcher missing") : L.T("Launcher {0}", launcher.Version), launcher == null ? Theme.Bad : Theme.Live, -1);
        RefreshNotes();
    }

    string FolderName() { string f = Path.GetFileName(output.Box.Text.TrimEnd('\\', '/')); return f.Length > 0 ? f : output.Box.Text; }

    void Edited(bool art)
    {
        if (current == null) return;
        if (current.Status is ItemStatus.Built or ItemStatus.Failed or ItemStatus.OnPs3) current.Status = ItemStatus.Ready;
        Refresh_();
        if (art) { artTimer.Stop(); artTimer.Start(); }
    }

    // ================================================================ the picked game
    void Pick(GameItem? it)
    {
        // (the title typed for the game before, its art not redrawn yet: its list thumbnail made now, with it)
        if (artTimer.Enabled && current != null && current != it) { artTimer.Stop(); _ = MakeThumb(current); }
        current = it;
        if (list.SelectedItem != it) { relisting = true; list.SelectedItem = it; relisting = false; }
        pickHint.Visible = it == null && items.Count > 0;
        if (startBlock != null) startBlock.Visible = items.Count == 0;
        foreach (var c in gameOnly) c.Visible = it != null;
        if (it == null) { Refresh_(); return; }
        loading = true;
        romFile.Text = Path.GetFileName(it.Rom.Path);
        facts["Internal title"].Text = it.Rom.InternalTitle.Length > 0 ? it.Rom.InternalTitle : L.T("(none)");
        facts["Game code"].Text = it.Rom.GameCode.Length > 0 ? it.Rom.FullGameCode : L.T("(none)");
        facts["Size"].Text = SizeText(it.Rom.Size);
        facts["CRC32"].Text = it.Rom.Crc32.ToString("X8");
        facts["Maker"].Text = L.T("{0}  ·  version {1}", it.Rom.MakerCode, it.Rom.Version);
        facts["Header checksum"].Text = it.Rom.ChecksumOk ? L.T("OK") : L.T("Wrong");
        facts["Header checksum"].ForeColor = it.Rom.ChecksumOk ? Theme.Live : Theme.Wait;
        facts["System"].Text = it.Rom.Platform switch { "GB" => "Game Boy", "GBC" => "Game Boy Color", _ => "Game Boy Advance" };
        // homebrew or a licensed cartridge, by its header (RomInfo); why, on hovering
        facts["Kind"].Text = it.Rom.Multiboot ? L.T("Homebrew (multiboot)") : it.Rom.Homebrew ? L.T("Homebrew") : L.T("Licensed game");
        kindTip.SetToolTip(facts["Kind"], it.Rom.Homebrew ? L.T("Homebrew or unlicensed: {0}.", it.Rom.HomebrewWhy)
            : L.T("Its header is a licensed cartridge's (a ROM hack keeps its game's)."));
        romWarn.Text = string.Join("\n", it.Rom.Warnings);
        romWarn.Visible = it.Rom.Warnings.Count > 0;
        titleField.Box.Text = it.Job.Title;
        idField.Box.Text = it.Job.TitleId;
        scale.Selected = it.Job.Options.Scale switch { ScaleMode.Integer => 1, ScaleMode.Stretch => 2, _ => 0 };
        filter.Selected = (int)it.Job.Options.Filter;
        buttons.Selected = (int)it.Job.Options.Layout;
        blend.On = it.Job.Options.FrameBlend;
        resume.Selected = (int)it.Job.Options.Resume;
        rtc.Selected = (int)it.Job.Options.Rtc;
        saveType.Text = SaveTypeName(it.Job.Options.Save) + "   ▾";
        foreach (var c in cartRows) c.Visible = it.Rom.Platform == "GBA";		// (a Game Boy cartridge's type says both)
        loading = false;
        _ = RefreshArt();
        RefreshMusic();
        Refresh_();
    }

    void RefreshNotes()
    {
        if (current == null) return;
        var problems = PackJob.Check(current.Job, registry, current.Rom.Crc32, items.Select(i => i.Job));
        string? tp = problems.FirstOrDefault(p => p.Field == PackJob.Field.Title)?.Message;
        string? ip = problems.FirstOrDefault(p => p.Field == PackJob.Field.TitleId)?.Message;
        int bytes = System.Text.Encoding.UTF8.GetByteCount(current.Job.Title.Trim());
        // (one the PS3 has no letter for isn't wrong, just not shown: said, not refused)
        var unseen = tp == null ? TitleText.NotOnXmb(current.Job.Title.Trim()) : new List<string>();
        titleNote.Text = tp ?? (unseen.Count > 0 ? L.T("The PS3 has no letter for {0}: the XMB shows nothing there.", string.Join(" ", unseen.Take(5)))
            : L.T("{0} of {1} bytes", bytes, Sfo.TitleMaxBytes));
        titleNote.ForeColor = tp != null ? Theme.Bad : unseen.Count > 0 ? Theme.Wait : Theme.Faint;
        titleField.Problem = tp != null;
        titleField.Invalidate();
        bool update = ip == null && registry.Has(current.Job.TitleId);
        idNote.Text = ip ?? (update ? L.T("Same as your last build of this game: it installs as an update") : L.T("Not used by any other game"));
        idNote.ForeColor = ip != null ? Theme.Bad : Theme.Live;
        idField.Problem = ip != null;
        idField.Invalidate();
    }

    void SetMusic(string? path)
    {
        if (current == null) return;
        if (path != null)
        {
            var warnings = new List<string>();
            try { Music.Load(path, warnings); }
            catch (Exception e) { string m = ErrorLog.Describe("choosing music", e); Toast(m, false); Activity("✕ " + m); return; }
            foreach (var w in warnings) { Toast(w, false); Activity("▲ " + w); }
        }
        current.Job.Snd0Path = path;
        Edited(art: false);
        RefreshMusic();
    }

    void RefreshMusic()
    {
        if (current == null) return;
        musicNote.Text = current.Job.Snd0Path == null ? L.T("None: the icon is silent") : Path.GetFileName(current.Job.Snd0Path);
        musicNote.ForeColor = current.Job.Snd0Path == null ? Theme.Faint : Theme.Live;
    }

    void ChooseArt(bool icon)
    {
        var self = current;
        using var d = new OpenFileDialog { Filter = L.T("Images") + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif", Title = icon ? L.T("Icon (ICON0)") : L.T("Background (PIC1)") };
        if (InDialog(() => d.ShowDialog(this)) == DialogResult.OK && current == self) SetArt(icon, d.FileName);
    }

    void SearchArt(bool icon)
    {
        if (current == null) return;
        var self = current;
        using var f = new ArtSearchForm(self.Rom, self.Job.Title, icon, settings.SteamGridDbKey ?? "");
        if (InDialog(() => f.ShowDialog(this)) == DialogResult.OK && f.PickedPath != null && current == self) SetArt(icon, f.PickedPath);
    }

    /// <summary>A dialog about the picked game, shown: adding games meanwhile doesn't pick another under it.</summary>
    T InDialog<T>(Func<T> show) { modal++; try { return show(); } finally { modal--; } }

    // every game without its own icon or background: art found online for it, where it's surely that game's
    // (ArtSearch.Auto); what was chosen stays. Pressed again while it runs, it stops
    async Task ArtForAll()
    {
        if (artCts != null) { artCts.Cancel(); return; }
        if (busy) { Toast(L.T("Wait for the build or send to finish first."), false); return; }
        if (addingNow > 0) { Toast(L.T("Wait for the games to be added first."), false); return; }
        var todo = items.Where(i => i.Status != ItemStatus.Error && (i.Job.Icon0Path == null || i.Job.Pic1Path == null)).ToList();
        if (todo.Count == 0) { Toast(items.Count == 0 ? L.T("Add your games first.") : L.T("Every game already has its own icon and background."), true); return; }
        artCts = new CancellationTokenSource();
        var ct = artCts.Token;
        artAll.Text = L.T("Stop finding art");
        string key = settings.SteamGridDbKey ?? "";
        int found = 0, none = 0;
        Activity(L.N(todo.Count, "Finding art for {0} game…", "Finding art for {0} games…"));
        try
        {
            foreach (var it in todo)
            {
                ct.ThrowIfCancellationRequested();
                string title = it.Job.Title.Trim().Length > 0 ? it.Job.Title.Trim() : it.Rom.InternalTitle;
                bool got = false;
                if (it.Job.Icon0Path == null && await ArtSearch.Auto(it.Rom, title, key, true, ct) is string icon && it.Job.Icon0Path == null)
                { it.Job.Icon0Path = icon; got = true; }
                if (it.Job.Pic1Path == null && await ArtSearch.Auto(it.Rom, title, key, false, ct) is string pic && it.Job.Pic1Path == null)
                { it.Job.Pic1Path = pic; got = true; }
                if (!items.Contains(it)) continue;		// (taken off the list meanwhile)
                if (got)
                {
                    found++;
                    if (it.Status is ItemStatus.Built or ItemStatus.Failed or ItemStatus.OnPs3) it.Status = ItemStatus.Ready;
                    _ = MakeThumb(it);
                    if (it == current) _ = RefreshArt();
                    Refresh_();
                    Activity("✓ " + L.T("Art found for {0}.", title));
                }
                else { none++; Activity(L.T("No art found for {0}: pick it with Search online.", title)); }
            }
            string m = L.N(found, "Art found for {0} game.", "Art found for {0} games.");
            if (none > 0) m += "  " + L.N(none, "{0} had none that's surely theirs.", "{0} had none that's surely theirs.");
            Toast(m, found > 0);
        }
        // (stopped: however the download it was in ended - cancelled, or its connection cut - it's just stopped)
        catch (Exception) when (ct.IsCancellationRequested) { Activity(L.T("Finding art stopped.")); }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            string m = e is ArtSearchException ? e.Message : e is HttpRequestException or TaskCanceledException or IOException
                ? L.T("{0} couldn't be reached ({1}).", "libretro", e.Message.TrimEnd('.')) : ErrorLog.Describe("finding art for every game", e);
            Toast(m, false);
            Activity("✕ " + m);
        }
        finally
        {
            artCts.Dispose();
            artCts = null;
            artAll.Text = L.T("Find art for all games");
            WorkDone();
        }
    }

    void SetArt(bool icon, string? path)
    {
        if (current == null) return;
        if (icon) current.Job.Icon0Path = path; else current.Job.Pic1Path = path;
        Edited(art: false);
        _ = RefreshArt();
    }

    sealed record Preview(Image? Image, Exception? Error, Image? Fallback);

    /// <summary>The art previews, rendered off the window's thread (a 1920x1080 background takes a while); a render
    /// overtaken by a newer one (another game picked, the title typed on) is thrown away.</summary>
    async Task RefreshArt()
    {
        if (current == null) return;
        var it = current;
        int version = ++artVersion;
        _ = MakeThumb(it);
        string title = it.Job.Title.Trim().Length > 0 ? it.Job.Title.Trim() : L.T("GBA game");
        string? iconPath = it.Job.Icon0Path, picPath = it.Job.Pic1Path;
        var warnings = new List<string>();
        Size iconBox = icon0.ClientSize, picBox = pic1.ClientSize;
        Preview icon, pic;
        try
        {
            (icon, pic) = await Task.Run(() => (
                Render(iconPath, p => Art.FitImage(p, Art.Icon0W, Art.Icon0H, warnings), () => Art.DefaultIcon0(title), iconBox),
                Render(picPath, p => Art.FitImage(p, Art.Pic1W, Art.Pic1H, warnings), () => Art.DefaultPic1(title), picBox)));
        }
        catch (Exception e) { ErrorLog.Write("the art preview", e); return; }
        if (version != artVersion || current != it || IsDisposed)
        {
            foreach (var x in new[] { icon, pic }) { x.Image?.Dispose(); x.Fallback?.Dispose(); }
            return;
        }
        foreach (var w in warnings) { Activity("▲ " + w); Toast(w, false); }
        bool cleared = Show(icon0, icon0Note, iconPath, icon, () => it.Job.Icon0Path, v => it.Job.Icon0Path = v);
        cleared |= Show(pic1, pic1Note, picPath, pic, () => it.Job.Pic1Path, v => it.Job.Pic1Path = v);
        if (cleared) { Edited(art: false); _ = MakeThumb(it); }
    }

    // box: the preview's size. The picture's made at it here, once (a 1920x1080 one scaled down by the box
    // on every repaint made scrolling the page stutter)
    static Preview Render(string? path, Func<string, byte[]> fit, Func<byte[]> make, Size box)
    {
        Image Load(byte[] png)
        {
            using var full = Image.FromStream(new MemoryStream(png));
            double k = Math.Min(1, Math.Min((double)box.Width / full.Width, (double)box.Height / full.Height));
            int w = Math.Max(1, (int)Math.Round(full.Width * k)), h = Math.Max(1, (int)Math.Round(full.Height * k));
            var small = new Bitmap(w, h);
            using var g = Graphics.FromImage(small);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(full, new Rectangle(0, 0, w, h));
            return small;
        }
        if (path == null) return new(Load(make()), null, null);
        try { return new(Load(fit(path)), null, null); }
        catch (Exception e)
        {
            Image? fallback = null;
            try { fallback = Load(make()); } catch (Exception e2) { ErrorLog.Write("the built-in art", e2); }
            return new(null, e, fallback);
        }
    }

    /// <summary>A preview in its box. A file that isn't a picture is dropped for the built-in art (true: the game
    /// changed); one that can't be read just now (open elsewhere, a drive asleep) stays chosen, the error shown.</summary>
    bool Show(PictureBox box, Label note, string? path, Preview p, Func<string?> chosen, Action<string?> set)
    {
        var old = box.Image;
        box.Image = p.Image ?? p.Fallback;
        if (box.Image != old) old?.Dispose();
        if (p.Error == null)
        {
            note.Text = path == null ? L.T("Built-in, made from the title") : Path.GetFileName(path);
            note.ForeColor = Theme.Faint;
            return false;
        }
        note.Text = ErrorLog.Describe("the art preview", p.Error);
        note.ForeColor = Theme.Bad;
        if (p.Error is ArtException { NotAnImage: true } && chosen() == path) { set(null); return true; }
        return false;
    }

    void ApplyOptionsToAll()
    {
        if (current == null) return;
        var o = current.Job.Options;
        foreach (var it in items)
        {
            // (each keeps its own save type and clock: those are its cartridge's, not a preference)
            var mine = o.Copy();
            mine.Save = it.Job.Options.Save;
            mine.Rtc = it.Job.Options.Rtc;
            it.Job.Options = mine;
            if (it.Status is ItemStatus.Built or ItemStatus.Failed or ItemStatus.OnPs3) it.Status = ItemStatus.Ready;		// (built with the old ones)
        }
        Refresh_();
        Toast(L.T("These options are now set for all {0} games.", items.Count), true);
    }

    // ================================================================ launcher, building
    void LoadLauncher()
    {
        try { launcher = LauncherBundle.Load(LauncherBundle.DefaultFolder()); }
        catch (LauncherException e) { launcher = null; Activity("✕ " + e.Message); }
    }

    void SetPill(string text, Color dot, double prog)
    {
        pillText.Text = text;
        pillText.ForeColor = busy ? Theme.Blue : Theme.Ink2;
        pillDot = dot;
        pillProgress = prog;
        if (pill.Parent != null) LayoutPill(pill.Parent);
    }

    async Task Build(List<GameItem> todo)
    {
        if (launcher == null || busy) return;
        Refresh_();
        todo = todo.Where(i => i.Status != ItemStatus.Error).ToList();
        if (todo.Count == 0) { Toast(L.T("Nothing to build: fix the games marked Can't build first."), false); return; }
        string outDir = output.Box.Text.Trim();
        if (outDir.Length == 0) { Toast(L.T("Choose where the PKGs go."), false); return; }
        busy = true;
        bool own = jobCts == null;
        jobCts ??= new CancellationTokenSource();
        var ct = jobCts.Token;
        Refresh_();
        var sw = Stopwatch.StartNew();
        int done = 0, failed = 0;
        try
        {
        for (int n = 0; n < todo.Count && !ct.IsCancellationRequested; n++)
        {
            var it = todo[n];
            it.Status = ItemStatus.Building;
            it.Progress = 0;
            list.Invalidate();
            int k = n;
            var report = new Progress<double>(f =>
            {
                it.Progress = f;
                list.Invalidate();
                SetPill(L.T("Building {0} of {1}  ·  {2}", k + 1, todo.Count, it.Job.Title.Trim()), Theme.Blue, (k + f) / todo.Count);
            });
            try
            {
                var job = it.Job.Copy();		// (what's built: edits made meanwhile don't reach it)
                var r = await Task.Run(() => PackJob.Build(job, launcher, outDir, registry, (_, f) => ((IProgress<double>)report).Report(f), ct));
                foreach (var w in r.Warnings) Activity($"▲ {job.Title.Trim()}: {w}");
                Activity("✓ " + L.T("{0}  ({1:0.0} MB)", Path.GetFileName(r.OutputPath), r.Size / 1048576.0));
                it.Output = r.OutputPath;
                it.Built = job;
                // changed while it was building: the PKG is the old version, so it's built again next time
                it.Status = it.Job.SameAs(job) ? ItemStatus.Built : ItemStatus.Ready;
                done++;
            }
            catch (Exception) when (ct.IsCancellationRequested) { it.Status = ItemStatus.Ready; }		// (stopped: however the work ended)
            catch (Exception e)		// (one game failing never stops the others)
            {
                it.Status = ItemStatus.Failed;
                it.Message = ErrorLog.Describe("building " + it.Job.TitleId, e);
                Activity($"✕ {it.Job.Title.Trim()}: {it.Message}");
                failed++;
            }
            list.Invalidate();
        }
        }
        finally
        {
            // whatever happened, the window is usable again and nothing is left marked as in progress
            foreach (var it in todo) if (it.Status == ItemStatus.Building) it.Status = ItemStatus.Ready;
            busy = false;
            if (own) EndJob();
            Refresh_();
            if (pendingScale > 0) BeginInvoke(RescaleIfMoved);		// (moved to another monitor meanwhile)
        }
        if (ct.IsCancellationRequested) { Activity(L.T("Stopped: {0} built.", done)); if (own) Toast(L.T("Stopped."), false); return; }
        if (failed == 0) Toast(L.N(done, "{0} PKG built in {1:0} s.", "{0} PKGs built in {1:0} s.", sw.Elapsed.TotalSeconds), true);
        else Toast(L.T("{0} built, {1} failed. The failed ones say why.", done, failed), false);
        // Settings > Send to the PS3 right after building
        if (closeWhenDone) return;
        if (settings.AutoSend && !sendingAfterBuild && ps3.Box.Text.Trim().Length > 0)
        {
            var built = todo.Where(i => i.Status == ItemStatus.Built).ToList();
            if (built.Count > 0) await Send(built);
        }
    }

    // ================================================================ sending to the PS3
    async Task TestPs3()
    {
        string host = ps3.Box.Text.Trim();
        if (host.Length == 0) { Toast(L.T("Type your PS3's IP address first."), false); return; }
        SetPill(L.T("Connecting to {0}…", host), Theme.Blue, -1);
        try
        {
            bool ok = await Ps3Sender.Test(host);
            Toast(ok ? L.T("Connected to the PS3 at {0}.", host) : L.T("Connected to {0}, but it has no /dev_hdd0/game: is it a PS3 with webMAN MOD?", host), ok);
            Activity(ok ? "✓ " + L.T("PS3 at {0}: FTP works", host) : "▲ " + L.T("{0}: FTP answered but no /dev_hdd0/game", host));
        }
        catch (Exception e) { string m = ErrorLog.Describe("testing the PS3", e); Toast(m, false); Activity("✕ " + m); }
        Refresh_();
    }

    async Task Send(List<GameItem> todo)
    {
        string host = ps3.Box.Text.Trim();
        if (launcher == null || busy) return;
        if (host.Length == 0) { Toast(L.T("Type your PS3's IP address in Settings first."), false); return; }
        if (ps3Working) { Toast(L.T("Wait for the PS3 to finish what it's doing on the PS3 page first."), false); return; }
        // build what isn't built yet (or was changed since)
        var need = todo.Where(i => i.Status != ItemStatus.Error && (i.Status is not (ItemStatus.Built or ItemStatus.OnPs3) || i.Output == null || !File.Exists(i.Output)
            || i.Built == null || !i.Job.SameAs(i.Built))).ToList();
        // (one job from here: Cancel stops the builds and the sending both)
        jobCts = new CancellationTokenSource();
        var ct = jobCts.Token;
        int installed = 0, updated = 0, failed = 0;
        try
        {
        if (need.Count > 0) { sendingAfterBuild = true; try { await Build(need); } finally { sendingAfterBuild = false; } }
        todo = todo.Where(i => i.Status is ItemStatus.Built or ItemStatus.OnPs3 && i.Output != null).ToList();
        if (todo.Count == 0 || ct.IsCancellationRequested) return;
        busy = true;
        Refresh_();
        for (int n = 0; n < todo.Count && !ct.IsCancellationRequested; n++)
        {
            var it = todo[n];
            it.Status = ItemStatus.Sending;
            it.Progress = 0;
            list.Invalidate();
            int k = n;
            var report = new Progress<(string what, double f)>(p =>
            {
                it.Progress = p.f;
                list.Invalidate();
                SetPill(L.T("Sending {0} of {1}  ·  {2}", k + 1, todo.Count, p.what), Theme.Blue, (k + p.f) / todo.Count);
            });
            try
            {
                var job = it.Built ?? it.Job.Copy();		// (the job the PKG was built from)
                string pkg = it.Output!;
                bool remove = settings.RemoveUploadedPkg;
                var outcome = await Task.Run(() => Ps3Sender.Send(host, job, launcher, pkg, (w, f) => ((IProgress<(string, double)>)report).Report((w, f)), ct, remove));
                it.Status = it.Job.SameAs(job) ? ItemStatus.OnPs3 : ItemStatus.Ready;		// (changed meanwhile: the PS3 has the old version)
                if (outcome == Ps3Sender.Outcome.Installed) { installed++; Activity("✓ " + L.T("{0}: installed on the PS3 ({1})", job.Title.Trim(), job.TitleId)); }
                else { updated++; Activity("✓ " + L.T("{0}: updated on the PS3, saves kept ({1})", job.Title.Trim(), job.TitleId)); }
            }
            catch (Exception) when (ct.IsCancellationRequested) { it.Status = ItemStatus.Built; }		// (stopped: a cut connection's error isn't a failure)
            catch (Exception e)		// (one game failing never stops the others)
            {
                it.Status = ItemStatus.Failed;
                it.Message = e is System.Net.Sockets.SocketException ? L.T("The connection to the PS3 dropped: {0}", e.Message) : ErrorLog.Describe("sending " + it.Job.TitleId, e);
                Activity($"✕ {it.Job.Title.Trim()}: {it.Message}");
                failed++;
            }
            list.Invalidate();
        }
        }
        finally
        {
            foreach (var it in todo) if (it.Status == ItemStatus.Sending) it.Status = ItemStatus.Built;
            busy = false;
            EndJob();
            Refresh_();
            if (pendingScale > 0) BeginInvoke(RescaleIfMoved);		// (moved to another monitor meanwhile)
        }
        if (ct.IsCancellationRequested) { Activity(L.T("Stopped: {0} sent.", installed + updated)); Toast(L.T("Stopped."), false); return; }
        string what = string.Join(", ", new[] { installed > 0 ? L.T("{0} installed", installed) : null, updated > 0 ? L.T("{0} updated (saves kept)", updated) : null }.Where(x => x != null));
        if (failed == 0) Toast(L.T("On your PS3: {0}.", what), true);
        else Toast((what.Length > 0 ? what + "; " : "") + L.T("{0} couldn't be sent. Activity says why.", failed), false);
    }

    void CancelJob()
    {
        if (jobCts == null || jobCts.IsCancellationRequested) return;
        jobCts.Cancel();
        cancel.Enabled = false;
        SetPill(L.T("Stopping…"), Theme.Wait, -1);
        Activity(L.T("Stopping…"));
    }

    /// <summary>The job is over: its token goes, and a close asked for meanwhile happens now.</summary>
    void EndJob()
    {
        jobCts?.Dispose();
        jobCts = null;
        if (closeWhenDone && !IsDisposed) BeginInvoke(new Action(Close));
    }

    // ================================================================ messages
    void Activity(string line) => log.AppendText((log.TextLength > 0 ? Environment.NewLine : "") + $"{DateTime.Now:HH:mm:ss}  {line}");

    readonly List<Toast> toasts = new();
    void Toast(string text, bool ok)
    {
        var t = new Toast(text, ok);
        Controls.Add(t);
        t.BringToFront();
        toasts.Add(t);
        PlaceToasts();
        var timer = new System.Windows.Forms.Timer { Interval = ok ? 4500 : 8000 };
        void Close() { timer.Stop(); timer.Dispose(); toasts.Remove(t); Controls.Remove(t); t.Dispose(); PlaceToasts(); }
        timer.Tick += (_, _) => Close();
        t.Click += (_, _) => Close();
        timer.Start();
    }

    void PlaceToasts()
    {
        int y = ClientSize.Height - Theme.S(20);
        for (int i = toasts.Count - 1; i >= 0; i--)
        {
            y -= toasts[i].Height;
            int clear = SystemInformation.VerticalScrollBarWidth + Theme.S(40);	// (right of the toasts: the details' scrollbar)
            toasts[i].Location = new Point(ClientSize.Width - toasts[i].Width - clear, y);
            y -= Theme.S(8);
        }
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceToasts(); }

    // (the off-screen preview tool)
    internal Task PreviewAddRom(string[] paths) => AddRoms(paths);
    internal void PreviewPage(int i) => ShowPage(new[] { gamesPage, guidePage!, settingsPage!, creditsPage!, ps3Page! }[i]);
}
