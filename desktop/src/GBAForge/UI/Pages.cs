// The pages besides the games: an install guide, settings and credits, in the deployer's
// layout (a headline, then sections of surfaces), switched by the top bar's tabs.
using System.Diagnostics;
using GBAForge.Core;

namespace GBAForge.UI;

public sealed partial class MainForm
{
    readonly Panel gamesPage = new() { Dock = DockStyle.Fill, BackColor = Theme.Page };
    Control? guidePage, settingsPage, creditsPage;
    readonly List<(Tab tab, Func<Control> page)> navTabs = new();
    const int PageW = 900;

    void ShowPage(Control page)
    {
        foreach (Control c in new[] { gamesPage, guidePage, settingsPage, creditsPage })
            if (c != null) c.Visible = c == page;
        page.BringToFront();
        foreach (var (tab, p) in navTabs) tab.Active = p() == page;
    }

    // ---- building blocks
    (Panel page, FlowLayoutPanel stack) Page(string title, string lead)
    {
        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Page, Padding = new Padding(Theme.S(40), Theme.S(28), Theme.S(24), Theme.S(40)), Visible = false };
        Theme.DarkScrollbars(page);
        var stack = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = Theme.Page, Location = new Point(Theme.S(40), Theme.S(28)) };
        var h = Theme.Text(title, Theme.H1, Theme.Ink);
        h.Margin = new Padding(0, 0, 0, Theme.S(6));
        stack.Controls.Add(h);
        var l = Theme.Text(lead, Theme.Body, Theme.Slate);
        l.MaximumSize = new Size(Theme.S(PageW), 0);
        l.Margin = new Padding(0, 0, 0, Theme.S(26));
        stack.Controls.Add(l);
        page.Controls.Add(stack);
        return (page, stack);
    }

    static Label Para(string text, Color? colour = null, Font? font = null, int width = PageW - 48) => new()
    {
        Text = text, Font = font ?? Theme.Body, ForeColor = colour ?? Theme.Ink2, AutoSize = true,
        MaximumSize = new Size(Theme.S(width), 0), Margin = new Padding(0, 0, 0, Theme.S(10)), BackColor = Color.Transparent,
    };

    static Control Steps(params string[] steps)
    {
        var t = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, Theme.S(8)) };
        for (int i = 0; i < steps.Length; i++)
        {
            t.Controls.Add(new Label { Text = $"{i + 1}", Font = Theme.Bold, ForeColor = Theme.Blue, AutoSize = true, Margin = new Padding(0, Theme.S(2), Theme.S(12), Theme.S(8)) });
            t.Controls.Add(Para(steps[i], width: PageW - 90));
        }
        return t;
    }

    static Control Rows(params (string key, string value)[] rows)
    {
        var t = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, Theme.S(6)) };
        foreach (var (k, v) in rows)
        {
            t.Controls.Add(new Label { Text = k, Font = Theme.Bold, ForeColor = Theme.Ink, AutoSize = true, Margin = new Padding(0, Theme.S(4), Theme.S(24), Theme.S(4)) });
            t.Controls.Add(new Label { Text = v, Font = Theme.Body, ForeColor = Theme.Ink2, AutoSize = true, MaximumSize = new Size(Theme.S(560), 0), Margin = new Padding(0, Theme.S(4), 0, Theme.S(4)) });
        }
        return t;
    }

    static FlowLayoutPanel Col() => new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Margin = new Padding(0) };

    // ================================================================ install guide
    Control GuidePage()
    {
        var (page, stack) = Page("Install guide", "How to get your PKGs onto the PS3, keep your saves, and play. GBA Forge for PS3's packages install on HEN and on custom firmware.");

        var a = Col();
        a.Controls.Add(Para("The easiest: Send to PS3", Theme.Ink, Theme.Bold));
        a.Controls.Add(Steps(
            "On the PS3, have webMAN MOD running (on HEN, enable HEN first: webMAN starts with it).",
            "In Settings here, type the PS3's IP address. It's on the PS3 under Settings > Network Settings > Settings and Connection Status List. Click Test.",
            "Pick a game (or several) and click Send to PS3. A new game is installed for you; one that's already on the PS3 is updated, keeping its saves."));
        a.Controls.Add(Para("With a USB stick", Theme.Ink, Theme.Bold));
        a.Controls.Add(Steps(
            "Copy the .pkg from the PKG folder to the top of a FAT32 USB stick.",
            "Plug it into the PS3's right-most USB port. On HEN, enable HEN first.",
            "On the XMB: Game > Package Manager > Install Package Files > Standard, then pick the game.",
            "When it's done, the game is in the Game column with its own icon."));
        a.Controls.Add(Para("Over FTP, by hand", Theme.Ink, Theme.Bold));
        a.Controls.Add(Steps(
            "Copy the .pkg to /dev_hdd0/packages/ on the PS3 (any FTP program; webMAN MOD's FTP takes any login).",
            "On the XMB: Game > Package Manager > Install Package Files > Standard, then pick it."));
        Section(stack, "Install a PKG", PageW).Controls.Add(a);

        var u = Col();
        u.Controls.Add(Para("Send to PS3 updates a game that's already installed in place: its title, art, options and the game itself change, and its saves stay."));
        u.Controls.Add(Para("By hand, don't install a new PKG over an installed copy (it once froze a console). Instead:", Theme.Ink2));
        u.Controls.Add(Steps(
            "Copy the game's saves off the PS3 over FTP: /dev_hdd0/game/<title ID>/USRDIR/saves/",
            "On the XMB, highlight the game, press triangle, Delete.",
            "Install the new PKG, then copy the saves folder back."));
        u.Controls.Add(Para("A rebuilt game keeps its title ID (it's made from the ROM), so it lands in the same place.", Theme.Slate, Theme.Small));
        Section(stack, "Update a game", PageW).Controls.Add(u);

        var s = Col();
        s.Controls.Add(Para("Everything a game saves is in /dev_hdd0/game/<title ID>/USRDIR/saves/ on the PS3:"));
        s.Controls.Add(Rows(
            ("rom.sav", "the game's own save (as the cartridge kept it)"),
            ("rom.sav.bak", "the save as it was when you last started the game; offered back if rom.sav is ever lost or damaged"),
            ("slot1.ss … slot9.ss", "save states, from the pause menu or R3 + L1"),
            ("auto.ss", "where you left off: offered as Continue when you start the game")));
        Section(stack, "Your saves", PageW).Controls.Add(s);

        var p = Col();
        p.Controls.Add(Rows(
            ("✕  ○", "A and B (swap them in the game's options)"),
            ("L1  R1", "L and R"),
            ("Start  Select", "Start and Select"),
            ("D-pad, left stick", "the D-pad"),
            ("hold R2", "fast-forward"),
            ("L2, or R3", "the pause menu: save and load states, picture, reset, quit"),
            ("hold R3 + L1 / R1", "quick save / quick load"),
            ("L3", "show the frame rate"),
            ("PS button > Quit Game", "back to the XMB (the game saves first)")));
        Section(stack, "Playing", PageW).Controls.Add(p);

        var b = Col();
        b.Controls.Add(Para("Games run on mGBA's own built-in BIOS: nothing else is needed. If you have a dump of your own GBA's BIOS, copy it as gba_bios.bin (16 KB) into the game's USRDIR over FTP and it's used instead. GBA Forge for PS3 never includes a BIOS."));
        Section(stack, "Your own BIOS (optional)", PageW).Controls.Add(b);

        var t = Col();
        t.Controls.Add(Rows(
            ("Black screen at start", "Hold L1 while the game starts: the picture is drawn without the graphics chip that time. Hold R1 to try the graphics chip again."),
            ("\"This game can't start\"", "The screen says why. gbaforge_log.txt and gbaforge_crash.txt in the game's USRDIR have the details."),
            ("Send to PS3 fails", "Check webMAN MOD is running, the PS3 and this PC are on the same network, and the IP in Settings (Test it). On HEN, HEN must be enabled."),
            ("Flickering water or shadows", "Turn Frame blending on for that game (it's on by default).")));
        Section(stack, "If something's wrong", PageW).Controls.Add(t);
        return page;
    }

    // ================================================================ settings
    readonly Toggle autoSend = new("Send to the PS3 right after building");
    readonly Toggle removePkg = new("Remove the uploaded PKG from the PS3 after it's installed");
    readonly Choice defScale = new("Fit", "Integer", "Stretch");
    readonly Choice defFilter = new("Sharp", "Smooth", "LCD grid");
    readonly Choice defButtons = new("A = ✕   B = ○", "A = ○   B = ✕");
    readonly Toggle defBlend = new("Frame blending");

    Control SettingsPage()
    {
        var (page, stack) = Page("Settings", "Kept between runs, next to the app (settings.json).");

        // where the PKGs go
        var o = Col();
        var orow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        output.Width = Theme.S(520);
        orow.Controls.Add(output);
        var browse = new Btn("Browse…");
        browse.Margin = new Padding(Theme.S(8), Theme.S(1), 0, 0);
        browse.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { SelectedPath = output.Box.Text, Description = "Where the PKGs go" };
            if (d.ShowDialog(this) == DialogResult.OK) output.Box.Text = d.SelectedPath;
        };
        var open = new Btn("Open", Btn.Kind.Ghost);
        open.Margin = new Padding(Theme.S(4), Theme.S(1), 0, 0);
        open.Click += (_, _) => OpenFolder(output.Box.Text);
        var reset = new Btn("Next to the app", Btn.Kind.Ghost);
        reset.Margin = new Padding(Theme.S(4), Theme.S(1), 0, 0);
        reset.Click += (_, _) => output.Box.Text = PackJob.DefaultOutputFolder();
        orow.Controls.AddRange(new Control[] { browse, open, reset });
        o.Controls.Add(orow);
        var on = Para("One .pkg per game, named after its title and title ID.", Theme.Faint, Theme.Small);
        on.Margin = new Padding(0, Theme.S(8), 0, 0);
        o.Controls.Add(on);
        Section(stack, "PKG folder", PageW).Controls.Add(o);

        // the PS3
        var p = Col();
        var prow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        ps3.Width = Theme.S(260);
        ps3.Box.PlaceholderText = "IP address, e.g. 192.168.1.20";
        prow.Controls.Add(ps3);
        var test = new Btn("Test");
        test.Margin = new Padding(Theme.S(8), Theme.S(1), 0, 0);
        test.Click += async (_, _) => await TestPs3();
        prow.Controls.Add(test);
        p.Controls.Add(prow);
        var pn = Para("Send to PS3 needs webMAN MOD on the console (HEN or CFW). The IP is on the PS3 under Settings > Network Settings > Settings and Connection Status List.", Theme.Faint, Theme.Small);
        pn.Margin = new Padding(0, Theme.S(8), 0, Theme.S(12));
        p.Controls.Add(pn);
        autoSend.Margin = new Padding(0, 0, 0, Theme.S(10));
        p.Controls.Add(autoSend);
        p.Controls.Add(removePkg);
        Section(stack, "Your PS3", PageW).Controls.Add(p);

        // new games start with
        var n = Col();
        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(104)));
        Option(grid, "Picture", defScale, "");
        Option(grid, "Filter", defFilter, "");
        Option(grid, "Buttons", defButtons, "");
        grid.Controls.Add(new Label { Width = 1 });
        defBlend.Margin = new Padding(0, Theme.S(8), 0, 0);
        grid.Controls.Add(defBlend);
        n.Controls.Add(grid);
        var nn = Para("Changing a game's options also makes them the starting point for the next game you add.", Theme.Faint, Theme.Small);
        nn.Margin = new Padding(0, Theme.S(10), 0, 0);
        n.Controls.Add(nn);
        Section(stack, "New games start with", PageW).Controls.Add(n);

        // start over
        var r = Col();
        var rb = new Btn("Reset settings", Btn.Kind.Danger);
        rb.Click += (_, _) =>
        {
            var fresh = new Settings();
            output.Box.Text = PackJob.DefaultOutputFolder();
            ps3.Box.Text = "";
            autoSend.On = fresh.AutoSend;
            removePkg.On = fresh.RemoveUploadedPkg;
            ShowDefaults(fresh);
            settings.RememberOptions(fresh.DefaultOptions());
            Toast("Settings are back to how they started (your games and built PKGs are untouched).", true);
        };
        r.Controls.Add(rb);
        var rn = Para("The PKG folder, the PS3's IP and the starting options go back to their first-run values.", Theme.Faint, Theme.Small);
        rn.Margin = new Padding(0, Theme.S(8), 0, 0);
        r.Controls.Add(rn);
        Section(stack, "Start over", PageW).Controls.Add(r);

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
            });
        }
        defScale.Changed += (_, _) => FromDefaults();
        defFilter.Changed += (_, _) => FromDefaults();
        defButtons.Changed += (_, _) => FromDefaults();
        defBlend.Changed += (_, _) => FromDefaults();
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
        loadingDefaults = false;
    }

    // ================================================================ credits
    Control CreditsPage(string ver)
    {
        var (page, stack) = Page("Credits", $"GBA Forge for PS3 {ver}, with the PS3 launcher {launcherVersionText()}. Free software: no games, BIOS files or box art are included.");

        var m = Col();
        m.Controls.Add(Rows(
            ("GBA Forge for PS3", "by daedra000 · ps3.world · GPL-3.0-or-later (the Windows app), GPL-2.0-or-later (the PS3 launcher)")));
        Section(stack, "Made by", PageW).Controls.Add(m);

        var c = Col();
        c.Controls.Add(Rows(
            ("mGBA 0.10.5", "the Game Boy Advance emulator inside every game, by Jeffrey Pfau (endrift) and contributors · MPL-2.0 · mgba.io"),
            ("blip_buf", "sound resampling (in mGBA), by Shay Green · LGPL-2.1"),
            ("inih", "reading gbaforge.ini (in mGBA), by Ben Hoyt · BSD"),
            ("PSL1GHT", "the open PS3 SDK the launcher is built with; its pkg.py and sfo.py are the basis of this app's PKG and PARAM.SFO writers · PSL1GHT Development Team · MIT"),
            ("package_finalize", "from ps3publictools, ported to make the PKGs installable · geohot · GPL-3.0"),
            ("PS3 World apps", "the launcher's graphics, controller, sound and log code (Pad Tester, Lumina, Grid Siege 3D) · daedra000 · GPL-2.0"),
            ("ps3gba", "lessons on running mGBA on the PS3 (no code copied), by Khoxle · MPL-2.0 · github.com/Khoxle21/ps3gba"),
            ("PS3 World Deployer", "this window's night theme and layout"),
            ("App icon", "\"Game boy advance\" by Marcus Christensen, Flaticon (flaticon.com), recoloured"),
            (".NET", "the runtime inside the app · Microsoft · MIT")));
        Section(stack, "Built with", PageW).Controls.Add(c);

        var l = Col();
        l.Controls.Add(Para("Every PKG carries the launcher's licences and a written offer of its source code (USRDIR/LICENSES). The same files are in the LICENSES folder next to this app."));
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, Theme.S(6), 0, 0) };
        var lic = new Btn("Open the licences");
        lic.Click += (_, _) => OpenFolder(Path.Combine(AppContext.BaseDirectory, "LICENSES"));
        var src = new Btn("Source code offer", Btn.Kind.Ghost);
        src.Click += (_, _) =>
        {
            string f = Path.Combine(AppContext.BaseDirectory, "LICENSES", "SOURCE-OFFER.txt");
            if (File.Exists(f)) Process.Start(new ProcessStartInfo(f) { UseShellExecute = true });
            else Toast("SOURCE-OFFER.txt isn't next to the app: unpack the zip again.", false);
        };
        row.Controls.Add(lic);
        row.Controls.Add(src);
        l.Controls.Add(row);
        Section(stack, "Licences and source", PageW).Controls.Add(l);
        return page;
    }

    string launcherVersionText() => launcher != null ? launcher.Version : "(missing)";
}
