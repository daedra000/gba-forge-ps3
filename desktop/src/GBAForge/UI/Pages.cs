// The pages besides the games: an install guide, settings and credits, in the deployer's
// layout (a headline, then sections of surfaces), switched by the top bar's tabs.
using System.Diagnostics;
using GBAForge.Core;

namespace GBAForge.UI;

public sealed partial class MainForm
{
    readonly Panel gamesPage = new() { Dock = DockStyle.Fill, BackColor = Theme.Page };
    Control? guidePage, settingsPage, creditsPage, ps3Page;
    readonly List<(Tab tab, Func<Control> page)> navTabs = new();
    const int PageW = 860;		// (a section's width: two side by side on a 1080p screen)

    void ShowPage(Control page)
    {
        foreach (Control? c in new[] { gamesPage, guidePage, settingsPage, creditsPage, ps3Page })
            if (c != null) c.Visible = c == page;
        page.BringToFront();
        foreach (var (tab, p) in navTabs) tab.Active = p() == page;
        Relayout(page);
    }

    // laid out again from the innermost panels out: one built while hidden (and a paragraph that wrapped to
    // another line count since, Arabic's for one) kept the height it had then, cutting its last line off
    sealed record Floor(int Height, int Old);
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Floor> grown = new();

    static void Relayout(Control c)
    {
        foreach (Control k in c.Controls) Relayout(k);
        if (c.Controls.Count == 0) return;
        c.PerformLayout();
        // a column shorter than what's in it grows to fit: at 100% Windows measures a paragraph of Arabic with
        // Latin words in it (BIOS, mGBA, USRDIR) a line shorter for its panel than it then draws it
        if (c is FlowLayoutPanel { AutoSize: true, FlowDirection: FlowDirection.TopDown } f)
        {
            // (and the floor this gave it before goes, first: a game with fewer rows after one with more doesn't
            // keep the taller one's height, a gap under it. Only a floor set here: never one a panel was made with)
            if (grown.TryGetValue(f, out var was) && f.MinimumSize.Height == was.Height)
            {
                grown.Remove(f);
                f.MinimumSize = new Size(f.MinimumSize.Width, was.Old);
                f.PerformLayout();
            }
            int need = f.Controls.Cast<Control>().Where(k => k.Visible).Select(k => k.Bottom + k.Margin.Bottom).DefaultIfEmpty(0).Max() + f.Padding.Bottom;
            if (need > f.Height)
            {
                grown.AddOrUpdate(f, new Floor(need, f.MinimumSize.Height));
                f.MinimumSize = new Size(f.MinimumSize.Width, need);
            }
        }
    }

    // ---- building blocks
    // the page's sections go in the Columns returned: side by side when the window is wide enough
    (Panel page, Columns sections) Page(string title, string lead)
    {
        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Page, Padding = new Padding(Theme.S(40), Theme.S(28), Theme.S(24), Theme.S(40)), Visible = false };
        Theme.DarkScrollbars(page);
        var stack = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Theme.Page, Location = new Point(Theme.S(40), Theme.S(28)),
            Padding = new Padding(0, 0, 0, Theme.S(40)) };		// (the space below the page's end: the scrolling panel's own padding is lost once scrolled)
        var h = Theme.Text(title, Theme.H1, Theme.Ink);
        h.Margin = new Padding(0, 0, 0, Theme.S(6));
        stack.Controls.Add(h);
        var l = Theme.Text(lead, Theme.Body, Theme.Slate);
        l.MaximumSize = new Size(Theme.S(PageW * 2), 0);		// (the lead runs across both columns)
        l.Margin = new Padding(0, 0, 0, Theme.S(26));
        stack.Controls.Add(l);
        var cols = new Columns(Theme.S(26));
        stack.Controls.Add(cols);
        page.Controls.Add(stack);
        // (in Arabic from the right; never past the left edge, where it couldn't be scrolled to)
        void Place() { if (L.Rtl) stack.Left = Math.Max(Theme.S(24), page.ClientSize.Width - Theme.S(40) - stack.Width); }
        void Fit() => cols.Available = page.ClientSize.Width - Theme.S(40) - Theme.S(40);
        page.Resize += (_, _) => { Fit(); Place(); };
        stack.SizeChanged += (_, _) => Place();
        Fit();
        return (page, cols);
    }

    static Label Para(string text, Color? colour = null, Font? font = null, int width = PageW - 48) => new()
    {
        Text = text, Font = font ?? Theme.Body, ForeColor = colour ?? Theme.Ink2, AutoSize = true,
        MaximumSize = new Size(Theme.S(width), 0), Margin = new Padding(0, 0, 0, Theme.S(10)), BackColor = Color.Transparent,
    };

    static Control Steps(params string[] steps)
    {
        var t = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = new Padding(0, 0, 0, Theme.S(8)) };
        for (int i = 0; i < steps.Length; i++)
        {
            t.Controls.Add(new Label { Text = $"{i + 1}", Font = Theme.Bold, ForeColor = Theme.Blue, AutoSize = true, Margin = new Padding(0, Theme.S(2), Theme.S(12), Theme.S(8)) });
            t.Controls.Add(Para(steps[i], width: PageW - 90));
        }
        return t;
    }

    static Control Rows(params (string key, string value)[] rows)
    {
        var t = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = new Padding(0, 0, 0, Theme.S(6)) };
        foreach (var (k, v) in rows)
        {
            t.Controls.Add(new Label { Text = k, Font = Theme.Bold, ForeColor = Theme.Ink, AutoSize = true, Margin = new Padding(0, Theme.S(4), Theme.S(24), Theme.S(4)) });
            t.Controls.Add(new Label { Text = v, Font = Theme.Body, ForeColor = Theme.Ink2, AutoSize = true, MaximumSize = new Size(Theme.S(560), 0), Margin = new Padding(0, Theme.S(4), 0, Theme.S(4)) });
        }
        return t;
    }

    static FlowLayoutPanel Col() => new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };

    // ================================================================ install guide
    Control GuidePage()
    {
        var (page, stack) = Page(L.T("Install guide"), L.T("How to get your PKGs onto the PS3, keep your saves, and play. GBA Forge for PS3's packages install on HEN and on custom firmware."));

        var a = Col();
        a.Controls.Add(Para(L.T("The easiest: Send to PS3"), Theme.Ink, Theme.Bold));
        a.Controls.Add(Steps(
            L.T("On the PS3, have webMAN MOD running (on HEN, enable HEN first: webMAN starts with it)."),
            L.T("In Settings here, type the PS3's IP address. It's on the PS3 under Settings > Network Settings > Settings and Connection Status List. Click Test."),
            L.T("Pick a game (or several) and click Send to PS3. A new game is installed for you; one that's already on the PS3 is updated, keeping its saves.")));
        a.Controls.Add(Para(L.T("With a USB stick"), Theme.Ink, Theme.Bold));
        a.Controls.Add(Steps(
            L.T("Copy the .pkg from the PKG folder to the top of a FAT32 USB stick."),
            L.T("Plug it into the PS3's right-most USB port. On HEN, enable HEN first."),
            L.T("On the XMB: Game > Package Manager > Install Package Files > Standard, then pick the game."),
            L.T("When it's done, the game is in the Game column with its own icon.")));
        a.Controls.Add(Para(L.T("Over FTP, by hand"), Theme.Ink, Theme.Bold));
        a.Controls.Add(Steps(
            L.T("Copy the .pkg to /dev_hdd0/packages/ on the PS3 (any FTP program; webMAN MOD's FTP takes any login)."),
            L.T("On the XMB: Game > Package Manager > Install Package Files > Standard, then pick it.")));
        Section(stack, L.T("Install a PKG"), PageW).Controls.Add(a);

        var u = Col();
        u.Controls.Add(Para(L.T("Send to PS3 updates a game that's already installed in place: its title, art, options and the game itself change, and its saves stay.")));
        u.Controls.Add(Para(L.T("By hand, don't install a new PKG over an installed copy (it once froze a console). Instead:"), Theme.Ink2));
        u.Controls.Add(Steps(
            L.T("Copy the game's saves off the PS3 over FTP: /dev_hdd0/game/<title ID>/USRDIR/saves/"),
            L.T("On the XMB, highlight the game, press triangle, Delete."),
            L.T("Install the new PKG, then copy the saves folder back.")));
        u.Controls.Add(Para(L.T("A rebuilt game keeps its title ID (it's made from the ROM), so it lands in the same place."), Theme.Slate, Theme.Small));
        Section(stack, L.T("Update a game"), PageW).Controls.Add(u);

        var s = Col();
        s.Controls.Add(Para(L.T("Everything a game saves is in /dev_hdd0/game/<title ID>/USRDIR/saves/ on the PS3:")));
        s.Controls.Add(Rows(
            (L.T("rom.sav"), L.T("the game's own save (as the cartridge kept it)")),
            (L.T("rom.sav.bak"), L.T("the save as it was when you last started the game; offered back if rom.sav is ever lost or damaged")),
            (L.T("slot1.ss … slot9.ss"), L.T("save states, from the pause menu or R3 + L1")),
            (L.T("auto.ss"), L.T("where you left off: offered as Continue when you start the game"))));
        Section(stack, L.T("Your saves"), PageW).Controls.Add(s);

        var p = Col();
        p.Controls.Add(Rows(
            ("✕  ○", L.T("A and B (swap them in the game's options)")),
            ("L1  R1", L.T("L and R")),
            (L.T("Start  Select"), L.T("Start and Select")),
            (L.T("D-pad, left stick"), L.T("the D-pad")),
            ("R2", L.T("fast-forward (hold it, or set it to on/off in the pause menu)")),
            (L.T("hold L2"), L.T("rewind (back a little way)")),
            (L.T("tap L2, R3, or Start + Select"), L.T("the pause menu: save and load states, picture, colours, fast-forward, language, reset, quit")),
            (L.T("hold R3 + L1 / R1"), L.T("quick save / quick load")),
            ("L3", L.T("show the frame rate")),
            (L.T("PS button > Quit Game"), L.T("back to the XMB (the game saves first)"))));
        Section(stack, L.T("Playing"), PageW).Controls.Add(p);

        var b = Col();
        b.Controls.Add(Para(L.T("Games run on mGBA's own built-in BIOS: nothing else is needed. If you have a dump of your own GBA's BIOS, copy it as gba_bios.bin (16 KB) into the game's USRDIR over FTP and it's used instead. GBA Forge for PS3 never includes a BIOS.")));
        Section(stack, L.T("Your own BIOS (optional)"), PageW).Controls.Add(b);

        var t = Col();
        t.Controls.Add(Rows(
            (L.T("Black screen at start"), L.T("Hold L1 while the game starts: the picture is drawn without the graphics chip that time. Hold R1 to try the graphics chip again.")),
            (L.T("\"This game can't start\""), L.T("The screen says why. gbaforge_log.txt and gbaforge_crash.txt in the game's USRDIR have the details.")),
            (L.T("Send to PS3 fails"), L.T("Check webMAN MOD is running, the PS3 and this PC are on the same network, and the IP in Settings (Test it). On HEN, HEN must be enabled.")),
            (L.T("Flickering water or shadows"), L.T("Turn Frame blending on for that game (it's on by default)."))));
        Section(stack, L.T("If something's wrong"), PageW).Controls.Add(t);
        return page;
    }

    // ================================================================ settings
    readonly Toggle autoSend = new(L.T("Send to the PS3 right after building"));
    readonly Toggle removePkg = new(L.T("Remove the uploaded PKG from the PS3 after it's installed"));
    readonly Choice defScale = new(L.T("Fit"), L.T("Integer"), L.T("Stretch"));
    readonly Choice defFilter = new(L.T("Sharp"), L.T("Smooth"), L.T("LCD grid"), L.T("CRT"));
    readonly Choice defButtons = new("A = ✕   B = ○", "A = ○   B = ✕");		// (symbols: the same in every language)
    readonly Toggle defBlend = new(L.T("Frame blending"));
    readonly Choice defResume = new(L.T("Ask"), L.T("Always"), L.T("Off"));

    Control SettingsPage()
    {
        var (page, stack) = Page(L.T("Settings"), L.T("Kept between runs, next to the app (settings.json)."));

        // the language
        var lg = Col();
        var lrow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        string Native(string code) => L.All.FirstOrDefault(l => l.Code == code)?.Native ?? L.All[0].Native;		// (an unknown code in settings.json: English, as L.Use does)
        string label = settings.Language == "auto" || string.IsNullOrEmpty(settings.Language)
            ? L.T("Automatic ({0})", Native(L.SystemLanguage())) : Native(settings.Language);
        var pick = new Btn(label + "   ▾");
        pick.Click += (_, _) =>
        {
            var menu = NewMenu(checks: true);
            void Add(string text, string code)
            {
                var item = new ToolStripMenuItem(text) { ForeColor = Theme.Ink, Checked = (settings.Language ?? "auto") == code, Padding = new Padding(0, Theme.S(3), 0, Theme.S(3)) };
                item.Click += (_, _) => { if ((settings.Language ?? "auto") != code) RebuildInLanguage(code); };
                menu.Items.Add(item);
            }
            Add(L.T("Automatic ({0})", Native(L.SystemLanguage())), "auto");
            menu.Items.Add(new ToolStripSeparator());
            foreach (var l in L.All) Add(l.Native == l.English ? l.Native : $"{l.Native}   ·   {l.English}", l.Code);
            menu.Show(pick, new Point(0, pick.Height + Theme.S(2)));
        };
        lrow.Controls.Add(pick);
        lg.Controls.Add(lrow);
        var ln = Para(L.T("The window changes at once. On the PS3, a game follows the console's language until you pick another in its pause menu (L2 > Language): Arabic and Indonesian are picked there."), Theme.Faint, Theme.Small);
        ln.Margin = new Padding(0, Theme.S(8), 0, 0);
        lg.Controls.Add(ln);
        Section(stack, L.T("Language"), PageW).Controls.Add(lg);

        // where the PKGs go
        var o = Col();
        var orow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        output.Width = Theme.S(440);		// (with its three buttons, within a section: two sections fit side by side)
        orow.Controls.Add(output);
        var browse = new Btn(L.T("Browse…"));
        browse.Margin = new Padding(Theme.S(8), Theme.S(1), 0, 0);
        browse.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { SelectedPath = output.Box.Text, Description = L.T("Where the PKGs go") };
            if (d.ShowDialog(this) == DialogResult.OK) output.Box.Text = d.SelectedPath;
        };
        var open = new Btn(L.T("Open"), Btn.Kind.Ghost);
        open.Margin = new Padding(Theme.S(4), Theme.S(1), 0, 0);
        open.Click += (_, _) => OpenFolder(output.Box.Text);
        var reset = new Btn(L.T("Next to the app"), Btn.Kind.Ghost);
        reset.Margin = new Padding(Theme.S(4), Theme.S(1), 0, 0);
        reset.Click += (_, _) => output.Box.Text = PackJob.DefaultOutputFolder();
        orow.Controls.AddRange(new Control[] { browse, open, reset });
        o.Controls.Add(orow);
        var on = Para(L.T("One .pkg per game, named after its title and title ID."), Theme.Faint, Theme.Small);
        on.Margin = new Padding(0, Theme.S(8), 0, 0);
        o.Controls.Add(on);
        Section(stack, L.T("PKG folder"), PageW).Controls.Add(o);

        // the PS3
        var p = Col();
        var prow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        ps3.Width = Theme.S(260);
        ps3.Box.PlaceholderText = L.T("IP address, e.g. 192.168.1.20");
        prow.Controls.Add(ps3);
        ps3Test = new Btn(L.T("Test"));
        ps3Test.Margin = new Padding(Theme.S(8), Theme.S(1), 0, 0);
        ps3Test.Click += async (_, _) => await TestPs3();
        prow.Controls.Add(ps3Test);
        p.Controls.Add(prow);
        var pn = Para(L.T("Send to PS3 needs webMAN MOD on the console (HEN or CFW). The IP is on the PS3 under Settings > Network Settings > Settings and Connection Status List."), Theme.Faint, Theme.Small);
        pn.Margin = new Padding(0, Theme.S(8), 0, Theme.S(12));
        p.Controls.Add(pn);
        autoSend.Margin = new Padding(0, 0, 0, Theme.S(10));
        autoSend.MaxWidth = removePkg.MaxWidth = Theme.S(PageW - 48);		// (long translations wrap within the section)
        p.Controls.Add(autoSend);
        p.Controls.Add(removePkg);
        Section(stack, L.T("Your PS3"), PageW).Controls.Add(p);

        // online art: SteamGridDB's key (optional: libretro's thumbnails need none)
        var oa = Col();
        var keyField = new Field(420);
        keyField.Box.Text = settings.SteamGridDbKey ?? "";
        Theme.LeftToRight(keyField.Box);
        keyField.Box.UseSystemPasswordChar = true;		// (a key: not on screen, in a screenshot or over a shoulder)
        keyField.Box.TextChanged += (_, _) => settings.SteamGridDbKey = keyField.Box.Text.Trim().Length > 0 ? keyField.Box.Text.Trim() : null;
        var keyRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        keyRow.Controls.Add(keyField);
        var getKey = new Btn(L.T("Get a key"), Btn.Kind.Ghost);
        getKey.Margin = new Padding(Theme.S(8), Theme.S(1), 0, 0);
        getKey.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("https://www.steamgriddb.com/profile/preferences/api") { UseShellExecute = true }); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Toast(e.Message, false); }
        };
        keyRow.Controls.Add(getKey);
        oa.Controls.Add(FieldLabel(L.T("SteamGridDB API key (optional)")));
        oa.Controls.Add(keyRow);
        var kn = Para(L.T("Find art online always searches libretro's thumbnails (title screens, box art, screenshots). With a free SteamGridDB key (steamgriddb.com: your profile, Preferences, API), it also finds wide icons and backgrounds made for games."), Theme.Faint, Theme.Small);
        kn.Margin = new Padding(0, Theme.S(8), 0, 0);
        oa.Controls.Add(kn);
        Section(stack, L.T("Online art"), PageW).Controls.Add(oa);

        // new games start with
        var n = Col();
        var grid = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));		// (as wide as the longest label)
        Option(grid, L.T("Picture"), defScale, "");
        Option(grid, L.T("Filter"), defFilter, "");
        Option(grid, L.T("Buttons"), defButtons, "");
        Option(grid, L.T("Where you left off"), defResume, L.T("When a game is quit, where it was is kept: offered at the next start (Ask), continued straight away (Always), or not kept (Off)."));
        grid.Controls.Add(new Label { Width = 1 });
        defBlend.Margin = new Padding(0, Theme.S(8), 0, 0);
        grid.Controls.Add(defBlend);
        n.Controls.Add(grid);
        var nn = Para(L.T("Changing a game's options also makes them the starting point for the next game you add."), Theme.Faint, Theme.Small);
        nn.Margin = new Padding(0, Theme.S(10), 0, 0);
        n.Controls.Add(nn);
        Section(stack, L.T("New games start with"), PageW).Controls.Add(n);

        // start over
        var r = Col();
        var rb = new Btn(L.T("Reset settings"), Btn.Kind.Danger);
        rb.Click += (_, _) =>
        {
            if (Theme.Ask(this, L.T("Put the settings back to how they started? The PKG folder, the PS3's IP and the starting options go back to their first-run values."), "GBA Forge for PS3",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var fresh = new Settings();
            output.Box.Text = PackJob.DefaultOutputFolder();
            ps3.Box.Text = "";
            autoSend.On = fresh.AutoSend;
            removePkg.On = fresh.RemoveUploadedPkg;
            ShowDefaults(fresh);
            settings.RememberOptions(fresh.DefaultOptions());
            Toast(L.T("Settings are back to how they started (your games and built PKGs are untouched)."), true);
        };
        r.Controls.Add(rb);
        var rn = Para(L.T("The PKG folder, the PS3's IP and the starting options go back to their first-run values."), Theme.Faint, Theme.Small);
        rn.Margin = new Padding(0, Theme.S(8), 0, 0);
        r.Controls.Add(rn);
        Section(stack, L.T("Start over"), PageW).Controls.Add(r);

        // bound to settings
        autoSend.On = settings.AutoSend;
        removePkg.On = settings.RemoveUploadedPkg;
        autoSend.Changed += (_, _) => settings.AutoSend = autoSend.On;
        removePkg.Changed += (_, _) => settings.RemoveUploadedPkg = removePkg.On;
        ShowDefaults(settings);
        void FromDefaults()
        {
            if (loadingDefaults) return;
            settings.RememberOptions(new GameOptions
            {
                Scale = new[] { ScaleMode.Fit, ScaleMode.Integer, ScaleMode.Stretch }[defScale.Selected],
                Filter = (FilterMode)defFilter.Selected,
                Layout = (ButtonLayout)defButtons.Selected,
                FrameBlend = defBlend.On,
                Resume = (ResumeMode)defResume.Selected,
            });
        }
        defScale.Changed += (_, _) => FromDefaults();
        defFilter.Changed += (_, _) => FromDefaults();
        defButtons.Changed += (_, _) => FromDefaults();
        defBlend.Changed += (_, _) => FromDefaults();
        defResume.Changed += (_, _) => FromDefaults();
        page.VisibleChanged += (_, _) => { if (page.Visible) ShowDefaults(settings); };
        return page;
    }

    bool loadingDefaults;
    void ShowDefaults(Settings s)
    {
        loadingDefaults = true;
        var o = s.DefaultOptions();
        defScale.Selected = o.Scale switch { ScaleMode.Integer => 1, ScaleMode.Stretch => 2, _ => 0 };
        defFilter.Selected = (int)o.Filter;
        defButtons.Selected = (int)o.Layout;
        defBlend.On = o.FrameBlend;
        defResume.Selected = (int)o.Resume;
        loadingDefaults = false;
    }

    // ================================================================ credits
    // ================================================================ on your PS3
    // the GBA Forge games installed on the PS3 (Core/Ps3Games): each with its ID, its ROM and whether it
    // has a save; Update when the same game is in the list here (it's sent over it, saves kept), Remove
    FlowLayoutPanel? ps3Rows;
    Label? ps3Status;
    Btn? ps3Read;
    bool ps3Working;
    string listedHost = "";		// the PS3 the rows were read from: what they do, they do there

    Control Ps3Page()
    {
        var (page, stack) = Page(L.T("On your PS3"), L.T("The games made by GBA Forge for PS3 that are installed on your PS3, read from it over the network by webMAN MOD (its IP address is in Settings)."));
        var box = Col();
        var bar = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        ps3Read = new Btn(L.T("Read the PS3"), Btn.Kind.Primary);
        ps3Read.Click += async (_, _) => await ReadPs3();
        ps3Status = Theme.Text(L.T("Read the PS3 to see the games on it."), Theme.Small, Theme.Slate);
        ps3Status.Margin = new Padding(Theme.S(12), Theme.S(11), 0, 0);
        ps3Status.MaximumSize = new Size(Theme.S(PageW - 260), 0);
        bar.Controls.Add(ps3Read);
        bar.Controls.Add(ps3Status);
        box.Controls.Add(bar);
        ps3Rows = Col();
        ps3Rows.Margin = new Padding(0, Theme.S(14), 0, 0);
        box.Controls.Add(ps3Rows);
        Section(stack, L.T("Installed games"), PageW).Controls.Add(box);

        // save backups: every game's saves copied off the PS3 into a dated folder on this PC
        var bk = Col();
        var bkNote = Para(L.T("Each game's saves on the PS3 (its battery save, save states and pause-menu choices) are copied into a new dated folder here, one folder per game:"), Theme.Ink2);
        bk.Controls.Add(bkNote);
        var bkPath = Theme.Text(Ps3Games.DefaultBackupFolder(), Theme.Small, Theme.Slate);
        bkPath.MaximumSize = new Size(Theme.S(PageW - 48), 0);
        bkPath.Margin = new Padding(0, 0, 0, Theme.S(12));
        bk.Controls.Add(bkPath);
        var bkRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, MaximumSize = new Size(Theme.S(PageW - 48), 0) };
        var all = new Btn(L.T("Back up all saves"), Btn.Kind.Primary);
        all.Click += async (_, _) => await BackUpSaves(null);
        var openBk = new Btn(L.T("Open the backups folder"), Btn.Kind.Ghost);
        openBk.Click += (_, _) => OpenFolder(Ps3Games.DefaultBackupFolder());
        var restore = new Btn(L.T("Restore saves…"), Btn.Kind.Ghost);
        restore.Click += async (_, _) => await RestoreSaves();
        bkRow.Controls.Add(all);
        bkRow.Controls.Add(restore);
        bkRow.Controls.Add(openBk);
        bk.Controls.Add(bkRow);
        var rsNote = Para(L.T("Restore saves puts a backup back on the PS3: pick a dated folder (every game in it) or one game's folder. The saves on the PS3 then are backed up first."), Theme.Faint, Theme.Small);
        rsNote.Margin = new Padding(0, Theme.S(10), 0, 0);
        bk.Controls.Add(rsNote);
        Section(stack, L.T("Save backups"), PageW).Controls.Add(bk);
        return page;
    }

    // games: null for every GBA Forge game on the PS3. Returns the backup, or null if it failed (said)
    async Task<Ps3Games.Backup?> BackUpSaves(IReadOnlyList<InstalledGame>? games, bool quiet = false)
    {
        string host = ps3.Box.Text.Trim();
        if (ps3Working && !quiet) { Toast(L.T("Wait for the PS3 to finish what it's doing on the PS3 page first."), false); return null; }
        if (busy) { Toast(L.T("Wait for the build or send to finish first."), false); return null; }
        if (host.Length == 0) { Toast(L.T("Type your PS3's IP address in Settings first."), false); return null; }
        bool mine = !ps3Working;
        ps3Working = true;
        if (ps3Read != null) ps3Read.Enabled = false;
        if (ps3Status != null) ps3Status.Text = L.T("Backing up saves…");
        try
        {
            var b = await Task.Run(() => Ps3Games.BackUpSaves(host, games, Ps3Games.DefaultBackupFolder()));
            string m = b.Games == 0 ? L.T("No game on the PS3 has saves yet.") : L.N(b.Games, "{0} game's saves backed up to {1}.", "{0} games' saves backed up to {1}.", b.Folder);
            if (ps3Status != null) ps3Status.Text = m;
            Activity((b.Games > 0 ? "✓ " : "") + m);
            if (!quiet) Toast(m, b.Games > 0);
            return b;
        }
        catch (Exception e)
        {
            string m = ErrorLog.Describe("backing up saves from the PS3", e);
            if (ps3Status != null) ps3Status.Text = m;
            Toast(m, false);
            Activity("✕ " + m);
            return null;
        }
        finally { if (mine) { ps3Working = false; if (ps3Read != null) ps3Read.Enabled = true; WorkDone(); } }
    }

    // a backup (a dated folder, or one game's) back onto the PS3, the saves there now backed up first
    async Task RestoreSaves()
    {
        string host = ps3.Box.Text.Trim();
        if (ps3Working) { Toast(L.T("Wait for the PS3 to finish what it's doing on the PS3 page first."), false); return; }
        if (busy) { Toast(L.T("Wait for the build or send to finish first."), false); return; }
        if (host.Length == 0) { Toast(L.T("Type your PS3's IP address in Settings first."), false); return; }
        string start = Ps3Games.DefaultBackupFolder();
        using var dlg = new FolderBrowserDialog
        {
            Description = L.T("Pick a backup: a dated folder (every game in it) or one game's folder."),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            InitialDirectory = Directory.Exists(start) ? start : "",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string folder = dlg.SelectedPath;
        List<(string Dir, string TitleId, string Crc32)> inBackup;
        try { inBackup = Ps3Games.BackupGames(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // (a drive unplugged, a cloud folder not downloaded)
            string m = ErrorLog.Describe("reading a save backup", e);
            Toast(m, false);
            Activity("✕ " + m);
            return;
        }
        if (inBackup.Count == 0) { Toast(L.T("No game's saves in {0}: pick a folder made by Back up.", folder), false); return; }
        ps3Working = true;
        ps3Read!.Enabled = false;
        ps3Status!.Text = L.T("Reading the PS3…");
        try
        {
            var games = await Task.Run(() => Ps3Games.List(host));
            var these = games.Where(g => inBackup.Any(b => b.TitleId == g.TitleId)).ToList();
            if (these.Count == 0)
            {
                string none = L.T("None of the games in that backup are on the PS3.");
                ps3Status.Text = none;
                Toast(none, false);
                return;
            }
            string list = string.Join("\n", these.Select(g => $"  •  {g.Title} ({g.TitleId})"));
            if (Theme.Ask(this, L.T("Put the saves from this backup back on the PS3?\n\n{0}\n\nTheir saves on the PS3 now are backed up to this PC first. Quit the game on the PS3 before you go on.", list), "GBA Forge for PS3",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                ps3Status.Text = "";
                return;
            }
            // (what's there now first: if it can't be copied off, nothing is replaced)
            if (await BackUpSaves(these, quiet: true) == null) return;
            ps3Status.Text = L.T("Restoring saves…");
            var r = await Task.Run(() => Ps3Games.RestoreSaves(host, folder, games));
            string m = L.N(r.Games, "{0} game's saves are back on the PS3.", "{0} games' saves are back on the PS3.");
            if (r.Skipped.Count > 0) m += "  " + L.T("Left out (not on the PS3, or another ROM there now): {0}.", string.Join(", ", r.Skipped));
            ps3Status.Text = m;
            Activity((r.Games > 0 ? "✓ " : "") + m);
            Toast(m, r.Games > 0);
        }
        catch (Exception e)
        {
            string m = ErrorLog.Describe("restoring saves to the PS3", e);
            ps3Status.Text = m;
            Toast(m, false);
            Activity("✕ " + m);
        }
        finally { ps3Working = false; ps3Read.Enabled = true; WorkDone(); }
        if (ps3Rows!.Controls.Count > 0) await ReadPs3();		// (each game's "has a save" as it is now)
    }

    async Task ReadPs3()
    {
        string host = ps3.Box.Text.Trim();
        if (ps3Working || ps3Rows == null || ps3Status == null || ps3Read == null) return;
        if (busy) { Toast(L.T("Wait for the build or send to finish first."), false); return; }
        if (host.Length == 0) { Toast(L.T("Type your PS3's IP address in Settings first."), false); return; }
        ps3Working = true;
        ps3Read.Enabled = false;
        ps3Status.Text = L.T("Reading the PS3…");
        try
        {
            var games = await Task.Run(() => Ps3Games.List(host));
            listedHost = host;
            ShowPs3Games(games);
            ps3Status.Text = games.Count == 0 ? L.T("No games made by GBA Forge for PS3 on this PS3.") : L.N(games.Count, "{0} game on the PS3.", "{0} games on the PS3.");
        }
        catch (Exception e)
        {
            string m = ErrorLog.Describe("reading the PS3's games", e);
            ps3Status.Text = m;
            Activity("✕ " + m);
        }
        finally { ps3Working = false; ps3Read.Enabled = true; WorkDone(); }
    }

    void ShowPs3Games(List<InstalledGame> games)
    {
        ps3Rows!.SuspendLayout();
        foreach (Control c in ps3Rows.Controls.Cast<Control>().ToList()) { ps3Rows.Controls.Remove(c); c.Dispose(); }
        // the buttons' strip as wide as Update, Back up and Remove are in this language (a fixed 290 cut
        // Update off in German, French...), the same for every row so each row's Remove lines up
        int Wide(string t, Btn.Kind k) { using var b = new Btn(t, k, small: true); return b.Width; }
        int actsW = Math.Max(Theme.S(290), Wide(L.T("Update"), Btn.Kind.Normal) + Wide(L.T("Back up"), Btn.Kind.Ghost) + Wide(L.T("Remove…"), Btn.Kind.Danger) + Theme.S(16));
        int wordsW = Theme.S(PageW - 48) - actsW - Theme.S(10);
        foreach (var g in games)
        {
            var row = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = new Padding(0, 0, 0, Theme.S(12)) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, wordsW));
            var words = Col();
            var name = Theme.OwnDirection(Theme.Text(g.Title, Theme.Bold, Theme.Ink));		// (the game's title: its own direction)
            name.MaximumSize = new Size(wordsW - Theme.S(10), 0);
            words.Controls.Add(name);
            var sub = Theme.Text($"{g.TitleId}  ·  CRC32 {g.Crc32}  ·  {(g.HasSave ? L.T("has a save") : L.T("no save yet"))}", Theme.Small, Theme.Slate);
            sub.Margin = new Padding(0, Theme.S(3), 0, 0);
            sub.MaximumSize = new Size(wordsW - Theme.S(10), 0);
            words.Controls.Add(sub);
            row.Controls.Add(words, 0, 0);
            // the buttons at the row's end, Remove last: so every row's Remove lines up, Update beside it when there is one
            var acts = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Width = actsW, Height = Theme.S(40), Margin = new Padding(0) };
            var remove = new Btn(L.T("Remove…"), Btn.Kind.Danger, small: true);
            remove.Margin = new Padding(0, Theme.S(4), 0, 0);
            remove.Click += async (_, _) => await RemoveFromPs3(g);
            acts.Controls.Add(remove);
            var backup = new Btn(L.T("Back up"), Btn.Kind.Ghost, small: true);
            backup.Margin = new Padding(0, Theme.S(4), Theme.S(4), 0);
            backup.Click += async (_, _) => await BackUpSaves(new[] { g });
            acts.Controls.Add(backup);
            // Update: the same game (same ROM, same title ID) is in the list here
            var mine = items.FirstOrDefault(i => i.Job.TitleId == g.TitleId && i.Rom.Crc32.ToString("X8") == g.Crc32);
            if (mine != null)
            {
                var update = new Btn(L.T("Update"), small: true);
                update.Margin = new Padding(0, Theme.S(4), Theme.S(8), 0);
                update.Click += async (_, _) =>
                {
                    if (busy || ps3Working) return;
                    // (the list as it is now: the game may have been taken off it, or its title ID changed, since the PS3 was read)
                    var now = items.FirstOrDefault(i => i.Job.TitleId == g.TitleId && i.Rom.Crc32.ToString("X8") == g.Crc32);
                    if (now == null) { Toast(L.T("{0} isn't in your games list with that title ID any more: add it again to update it.", g.Title), false); return; }
                    ShowPage(gamesPage);
                    Pick(now);
                    await Send(new List<GameItem> { now });
                };
                acts.Controls.Add(update);
            }
            row.Controls.Add(acts, 1, 0);
            ps3Rows.Controls.Add(row);
        }
        ps3Rows.ResumeLayout();
        Relayout(ps3Rows);		// (rows made after the page was shown: their paragraphs fitted too)
    }

    async Task RemoveFromPs3(InstalledGame g)
    {
        string host = listedHost;
        if (ps3Working || busy || host.Length == 0) return;
        // (the row is the PS3 that was read: with another IP in Settings now, the same title ID there could be anything)
        if (!string.Equals(ps3.Box.Text.Trim(), host, StringComparison.OrdinalIgnoreCase))
        {
            Toast(L.T("The PS3's IP address changed since the PS3 was read. Read the PS3 again first."), false);
            return;
        }
        if (Theme.Ask(this, L.T("Remove \"{0}\" ({1}) from the PS3? Its saves are backed up to this PC first, then deleted from the PS3 with the game.", g.Title, g.TitleId), "GBA Forge for PS3",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        ps3Working = true;
        ps3Read!.Enabled = false;
        // (its saves first: if they can't be copied off, nothing is deleted)
        if (await BackUpSaves(new[] { g }, quiet: true) == null) { ps3Working = false; ps3Read.Enabled = true; WorkDone(); return; }
        ps3Status!.Text = L.T("Removing {0}…", g.Title);
        try
        {
            await Task.Run(() => Ps3Games.Remove(host, g.TitleId, g.Crc32));
            Activity("✓ " + L.T("{0} removed from the PS3 ({1}).", g.Title, g.TitleId));
            Toast(L.T("{0} removed from the PS3 ({1}).", g.Title, g.TitleId), true);
            foreach (var it in items.Where(i => i.Job.TitleId == g.TitleId && i.Status == ItemStatus.OnPs3)) it.Status = ItemStatus.Built;
            Refresh_();
        }
        catch (Exception e)
        {
            string m = ErrorLog.Describe("removing a game from the PS3", e);
            Toast(m, false);
            Activity("✕ " + m);
        }
        finally { ps3Working = false; ps3Read.Enabled = true; WorkDone(); }
        await ReadPs3();
    }

    Control CreditsPage(string ver)
    {
        var (page, stack) = Page(L.T("Credits"), L.T("GBA Forge for PS3 {0}, with the PS3 launcher {1}. Free software: no games, BIOS files or box art are included.", ver, launcherVersionText()));

        var m = Col();
        m.Controls.Add(Rows(
            (L.T("GBA Forge for PS3"), L.T("by daedra000 · ps3.world · GPL-3.0-or-later (the Windows app), GPL-2.0-or-later (the PS3 launcher)"))));
        Section(stack, L.T("Made by"), PageW).Controls.Add(m);

        var c = Col();
        c.Controls.Add(Rows(
            (L.T("mGBA 0.10.5"), L.T("the Game Boy Advance emulator inside every game, by Jeffrey Pfau (endrift) and contributors · MPL-2.0 · mgba.io")),
            (L.T("blip_buf"), L.T("sound resampling (in mGBA), by Shay Green · LGPL-2.1")),
            (L.T("inih"), L.T("reading gbaforge.ini (in mGBA), by Ben Hoyt · BSD")),
            ("stb_truetype", L.T("draws the launcher's text on the PS3, by Sean Barrett · public domain / MIT")),
            ("DejaVu Sans", L.T("the launcher's font (Japanese, Korean and Chinese use the PS3's own) · DejaVu fonts team · Bitstream Vera licence")),
            (L.T("PSL1GHT"), L.T("the open PS3 SDK the launcher is built with; its pkg.py and sfo.py are the basis of this app's PKG and PARAM.SFO writers · PSL1GHT Development Team · MIT")),
            (L.T("package_finalize"), L.T("from ps3publictools, ported to make the PKGs installable · geohot · GPL-3.0")),
            (L.T("ps3gba"), L.T("lessons on running mGBA on the PS3 (no code copied), by Khoxle · MPL-2.0 · github.com/Khoxle21/ps3gba")),
            (L.T("App icon"), L.T("\"Game boy advance\" by Marcus Christensen, Flaticon (flaticon.com), recoloured")),
            (L.T(".NET"), L.T("the runtime inside the app · Microsoft · MIT"))));
        Section(stack, L.T("Built with"), PageW).Controls.Add(c);

        var l = Col();
        l.Controls.Add(Para(L.T("Every PKG carries the launcher's licences and a written offer of its source code (USRDIR/LICENSES). The same files are in the LICENSES folder next to this app.")));
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, Theme.S(6), 0, 0) };
        var lic = new Btn(L.T("Open the licences"));
        lic.Click += (_, _) => OpenFolder(Path.Combine(AppContext.BaseDirectory, "LICENSES"));
        var src = new Btn(L.T("Source code offer"), Btn.Kind.Ghost);
        src.Click += (_, _) =>
        {
            string f = Path.Combine(AppContext.BaseDirectory, "LICENSES", "SOURCE-OFFER.txt");
            if (!File.Exists(f)) { Toast(L.T("SOURCE-OFFER.txt isn't next to the app: unpack the zip again."), false); return; }
            try { Process.Start(new ProcessStartInfo(f) { UseShellExecute = true }); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { Toast(L.T("Couldn't open {0}: {1}", Path.GetFileName(f), e.Message), false); }
        };
        row.Controls.Add(lic);
        row.Controls.Add(src);
        l.Controls.Add(row);
        Section(stack, L.T("Licences and source"), PageW).Controls.Add(l);
        return page;
    }

    string launcherVersionText() => launcher != null ? launcher.Version : L.T("(missing)");
}
