// Find art online (Core/ArtSearch): a search box (the game's title to start with), the pictures found as
// thumbnails, filled in as they arrive (one that isn't there is dropped); a click downloads it and it's
// the game's icon or background, as a chosen file would be.
using GBAForge.Core;

namespace GBAForge.UI;

sealed class ArtSearchForm : Form
{
    readonly RomInfo rom;
    readonly bool forIcon;
    readonly string gridKey;
    readonly Field query = new(460);
    readonly Btn go = new(L.T("Search"), Btn.Kind.Primary);
    readonly Label status = Theme.Text("", Theme.Small, Theme.Slate);
    readonly FlowLayoutPanel results = new() { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = true, BackColor = Theme.Page };
    readonly SemaphoreSlim loading = new(4);
    readonly HashSet<string> seen = new();		// the pictures shown (a revision and the game often share one)
    readonly ToolTip tips = new();		// (one for every tile: one each would be a window each, kept till the app closed)
    CancellationTokenSource? cts;
    bool picking;		// a picture being downloaded: one at a time (a double-click is one pick)

    /// <summary>The downloaded picture's path, once one is picked.</summary>
    public string? PickedPath { get; private set; }

    public ArtSearchForm(RomInfo rom, string title, bool forIcon, string gridKey)
    {
        this.rom = rom;
        this.forIcon = forIcon;
        this.gridKey = gridKey.Trim();
        Text = (forIcon ? L.T("Icon (ICON0)") : L.T("Background (PIC1)")) + "  ·  " + L.T("Find art online");
        Font = Theme.Body;
        ForeColor = Theme.Ink2;
        BackColor = Theme.Page;
        AutoScaleMode = AutoScaleMode.None;
        if (L.Rtl) { RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; }
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(Theme.S(1000), Theme.S(740));
        MinimumSize = new Size(Theme.S(620), Theme.S(480));
        // (no ShowInTaskbar = false: it makes WinForms create the window again, at the main display's scale, which
        // leaves its text the wrong size on another monitor; a dialog owned by the main window has no taskbar button anyway)
        MinimizeBox = false;
        KeyPreview = true;
        HandleCreated += (_, _) => Theme.DarkTitleBar(this);
        Theme.DarkScrollbars(results);

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            BackColor = Theme.Page, Padding = new Padding(Theme.S(20), Theme.S(18), Theme.S(20), Theme.S(8)) };
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Theme.Page };
        query.Box.Text = title.Trim().Length > 0 ? title.Trim() : rom.InternalTitle;
        Theme.AutoDirection(query.Box);		// (a title: its own direction, as the main window's title box)
        go.Margin = new Padding(Theme.S(10), 0, 0, 0);
        go.Click += async (_, _) => await Search();
        row.Controls.Add(query);
        row.Controls.Add(go);
        top.Controls.Add(row);
        var note = Theme.Text(L.T("From libretro's thumbnails (title screens, box art, screenshots) and, with a key in Settings, SteamGridDB. What you pick is downloaded for this game."), Theme.Small, Theme.Faint);
        note.MaximumSize = new Size(Theme.S(900), 0);
        note.Margin = new Padding(0, Theme.S(10), 0, 0);
        top.Controls.Add(note);
        status.Margin = new Padding(0, Theme.S(8), 0, 0);
        status.MaximumSize = new Size(Theme.S(900), 0);
        top.Controls.Add(status);
        results.Padding = new Padding(Theme.S(14), Theme.S(4), Theme.S(14), Theme.S(14));
        Controls.Add(results);
        Controls.Add(top);

        KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && query.Box.Focused) { e.SuppressKeyPress = true; await Search(); }
            else if (e.KeyCode == Keys.Escape) Close();
        };
        Shown += async (_, _) => await Search();
        FormClosed += (_, _) => { cts?.Cancel(); foreach (Control c in results.Controls.Cast<Control>().ToList()) DisposeTile(c); tips.Dispose(); };
    }

    // (work cancelled - a new search, the window closed - ends however the network stops it: an
    // OperationCanceledException, or an aborted socket's error; either way it's nothing to report)
    async Task Search()
    {
        if (picking) return;
        cts?.Cancel();
        cts = new CancellationTokenSource();
        var ct = cts.Token;
        foreach (Control c in results.Controls.Cast<Control>().ToList()) { results.Controls.Remove(c); DisposeTile(c); }
        seen.Clear();
        string q = query.Box.Text.Trim();
        status.ForeColor = Theme.Slate;
        status.Text = L.T("Searching…");
        go.Enabled = false;
        var found = new List<ArtResult>();
        var problems = new List<string>();
        try
        {
            // SteamGridDB first where there's a key (its art is made in these shapes), then libretro's
            if (gridKey.Length > 0)
                try { found.AddRange(await ArtSearch.SteamGrid(gridKey, q, forIcon, ct)); }
                catch (Exception e) when (!ct.IsCancellationRequested) { problems.Add(Problem("SteamGridDB", e)); }
            try
            {
                var dat = await ArtSearch.Dat(rom.Platform, ct);
                found.AddRange(ArtSearch.Libretro(rom.Platform, ArtSearch.Match(dat, rom.Crc32, rom.GameCode, q), forIcon));
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { problems.Add(Problem("libretro", e)); }
        }
        catch (Exception) when (ct.IsCancellationRequested) { return; }
        finally { if (!ct.IsCancellationRequested) go.Enabled = true; }
        if (ct.IsCancellationRequested) return;
        foreach (var r in found) results.Controls.Add(Tile(r, ct));
        Say(found.Count == 0 ? L.T("Nothing found for \"{0}\". Try other words.", q) : L.T("Pick a picture to use it for this game."), problems);
    }

    void Say(string text, List<string> problems)
    {
        status.Text = problems.Count == 0 ? text : text + "  " + string.Join("  ", problems);
        status.ForeColor = problems.Count == 0 ? Theme.Slate : Theme.Wait;
    }

    static string Problem(string source, Exception e)
    {
        if (e is ArtSearchException) return e.Message;
        if (e is HttpRequestException or TaskCanceledException or IOException)
            return L.T("{0} couldn't be reached ({1}).", source, e.Message.TrimEnd('.'));
        return ErrorLog.Describe("searching for art on " + source, e);
    }

    static string KindName(string kind) => kind switch
    {
        "Title screen" => L.T("Title screen"),
        "Box art" => L.T("Box art"),
        "Screenshot" => L.T("Screenshot"),
        "Grid" => L.T("Wide icon"),
        "Logo" => L.T("Logo"),
        "Hero" => L.T("Background"),
        _ => kind,
    };

    Control Tile(ArtResult r, CancellationToken ct)
    {
        // sized by what's in it (the words' height is the font's, which WinForms fits to the monitor)
        var tile = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(Theme.S(6)), Padding = new Padding(Theme.S(8)), BackColor = Theme.Paper, Cursor = Cursors.Hand };
        var pic = new PictureBox { Width = Theme.S(208), Height = Theme.S(136), Margin = new Padding(0, 0, 0, Theme.S(6)), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Sunk, Cursor = Cursors.Hand };
        var kind = new Label { AutoSize = true, MaximumSize = new Size(Theme.S(208), 0), Margin = new Padding(0), Font = Theme.Small, ForeColor = Theme.Ink2, BackColor = Theme.Paper,
            Text = KindName(r.Kind) + "  ·  " + r.Source, Cursor = Cursors.Hand };
        var game = new Label { AutoSize = true, MaximumSize = new Size(Theme.S(208), 0), Margin = new Padding(0, Theme.S(2), 0, 0), Font = Theme.Small, ForeColor = Theme.Faint, BackColor = Theme.Paper,
            Text = r.Game, Cursor = Cursors.Hand };
        tile.Controls.Add(pic);
        tile.Controls.Add(kind);
        Theme.OwnDirection(game);		// (libretro's names are English: left to right in Arabic too)
        tile.Controls.Add(game);
        foreach (Control c in new Control[] { tile, pic, kind, game }) c.Click += async (_, _) => await Pick(r);
        tips.SetToolTip(pic, r.Game);
        _ = LoadThumb(r, tile, pic, ct);
        return tile;
    }

    async Task LoadThumb(ArtResult r, Control tile, PictureBox pic, CancellationToken ct)
    {
        byte[]? data = null;
        try
        {
            await loading.WaitAsync(ct);
            try
            {
                data = await ArtSearch.Fetch(r.ThumbUrl, ct);
                if (data == null && r.AltUrl != null) data = await ArtSearch.Fetch(r.AltUrl, ct);
            }
            finally { loading.Release(); }
        }
        catch (Exception) when (!ct.IsCancellationRequested) { }		// (a picture that won't come: dropped like a missing one)
        catch (Exception) when (ct.IsCancellationRequested) { return; }
        if (ct.IsCancellationRequested || tile.IsDisposed) return;
        // (missing, or the same picture as one already shown: dropped)
        if (data == null || !seen.Add(Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(data)))) { results.Controls.Remove(tile); DisposeTile(tile); return; }
        try { using var ms = new MemoryStream(data); using var img = Image.FromStream(ms); pic.Image = new Bitmap(img); }
        catch (Exception e) when (e is ArgumentException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException) { results.Controls.Remove(tile); DisposeTile(tile); }
        // (every one found turned out missing: say so, rather than an empty window that asks to pick)
        if (results.Controls.Count == 0 && go.Enabled)
            Say(L.T("Nothing found for \"{0}\". Try other words.", query.Box.Text.Trim()), new List<string>());
    }

    async Task Pick(ArtResult r)
    {
        if (picking) return;
        picking = true;
        go.Enabled = false;
        var ct = cts?.Token ?? CancellationToken.None;
        status.ForeColor = Theme.Slate;
        status.Text = L.T("Downloading…");
        try
        {
            PickedPath = await ArtSearch.Download(r, ct);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { Say("", new List<string> { Problem(r.Source, e) }); picking = false; go.Enabled = true; }
        catch (Exception) when (ct.IsCancellationRequested) { }		// (the window closed meanwhile)
    }

    static void DisposeTile(Control tile)
    {
        foreach (var p in tile.Controls.OfType<PictureBox>()) { p.Image?.Dispose(); p.Image = null; }
        tile.Dispose();
    }
}
