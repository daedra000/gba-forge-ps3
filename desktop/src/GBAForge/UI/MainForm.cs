// The window: one game at a time (Phase 3). Drop a .gba in, check the name and ID, pick art and
// options, Build. Everything that can go wrong is said in plain words before the build starts.
using System.Diagnostics;
using GBAForge.Core;

namespace GBAForge.UI;

public sealed class MainForm : Form
{
    readonly Label launcherLabel = new() { AutoSize = true };
    readonly TextBox outputBox = new() { Width = 420 };
    readonly Label romLabel = new() { AutoSize = true, Text = "Drop a .gba file here, or choose one." };
    readonly Label headerLabel = new() { AutoSize = true, Font = new Font(FontFamily.GenericMonospace, 9f) };
    readonly TextBox titleBox = new() { Width = 320 };
    readonly TextBox idBox = new() { Width = 110, CharacterCasing = CharacterCasing.Upper, MaxLength = 9 };
    readonly Label idStatus = new() { AutoSize = true };
    readonly PictureBox icon0Preview = new() { Width = 320, Height = 176, SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle, AllowDrop = true };
    readonly PictureBox pic1Preview = new() { Width = 320, Height = 180, SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle, AllowDrop = true };
    readonly Label icon0Label = new() { AutoSize = true, Text = "ICON0 320×176: automatic" };
    readonly Label pic1Label = new() { AutoSize = true, Text = "PIC1 1920×1080: automatic" };
    readonly RadioButton scaleFit = new() { Text = "Fit (full height)", AutoSize = true, Checked = true };
    readonly RadioButton scaleInteger = new() { Text = "Integer (sharpest)", AutoSize = true };
    readonly RadioButton scaleStretch = new() { Text = "Stretch (whole screen)", AutoSize = true };
    readonly RadioButton filterNearest = new() { Text = "Sharp", AutoSize = true, Checked = true };
    readonly RadioButton filterSmooth = new() { Text = "Smooth", AutoSize = true };
    readonly RadioButton filterLcd = new() { Text = "LCD grid", AutoSize = true };
    readonly CheckBox frameBlend = new() { Text = "Frame blending (stops flicker in water, shadows…, as on a GBA screen)", AutoSize = true, Checked = true };
    readonly RadioButton layoutPs = new() { Text = "A = ✕  B = ○", AutoSize = true, Checked = true };
    readonly RadioButton layoutNintendo = new() { Text = "A = ○  B = ✕", AutoSize = true };
    readonly Button buildButton = new() { Text = "Build PKG", Width = 140, Height = 34, Enabled = false };
    readonly ProgressBar progress = new() { Width = 420, Height = 18 };
    readonly TextBox log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Width = 740, Height = 110 };

    LauncherBundle? launcher;
    readonly TitleRegistry registry = new(TitleRegistry.DefaultPath());
    RomInfo? rom;
    string? icon0Path, pic1Path;
    bool busy;

    public MainForm()
    {
        Text = $"GBA Forge {Application.ProductVersion.Split('+')[0]}";
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        AllowDrop = true;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(800, 640);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

        var root = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(14) };
        Controls.Add(root);

        // launcher and output folder
        root.Controls.Add(launcherLabel);
        var outRow = Row();
        outRow.Controls.Add(new Label { Text = "Output folder:", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        outRow.Controls.Add(outputBox);
        var outBrowse = new Button { Text = "…", Width = 34 };
        outBrowse.Click += (_, _) => ChooseOutput();
        outRow.Controls.Add(outBrowse);
        root.Controls.Add(outRow);

        // the ROM
        root.Controls.Add(Heading("Game"));
        var romRow = Row();
        var chooseRom = new Button { Text = "Choose .gba…", AutoSize = true };
        chooseRom.Click += (_, _) => ChooseRom();
        romRow.Controls.Add(chooseRom);
        romRow.Controls.Add(romLabel);
        root.Controls.Add(romRow);
        root.Controls.Add(headerLabel);

        var nameRow = Row();
        nameRow.Controls.Add(new Label { Text = "Title", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        nameRow.Controls.Add(titleBox);
        nameRow.Controls.Add(new Label { Text = "Title ID", AutoSize = true, Margin = new Padding(16, 6, 6, 0) });
        nameRow.Controls.Add(idBox);
        var regen = new Button { Text = "Reset", AutoSize = true };
        regen.Click += (_, _) => { if (rom != null) idBox.Text = SuggestId(rom); };
        nameRow.Controls.Add(regen);
        nameRow.Controls.Add(idStatus);
        root.Controls.Add(nameRow);

        // art
        root.Controls.Add(Heading("Art (drop an image on a preview; leave it for automatic art)"));
        var artRow = Row();
        artRow.Controls.Add(ArtColumn(icon0Preview, icon0Label, isIcon: true));
        artRow.Controls.Add(ArtColumn(pic1Preview, pic1Label, isIcon: false));
        root.Controls.Add(artRow);

        // options
        root.Controls.Add(Heading("On the PS3"));
        root.Controls.Add(OptionRow("Picture", scaleFit, scaleInteger, scaleStretch));
        root.Controls.Add(OptionRow("Filter", filterNearest, filterSmooth, filterLcd));
        var blendRow = Row();
        blendRow.Controls.Add(new Label { Text = "", Width = 70 });
        blendRow.Controls.Add(frameBlend);
        root.Controls.Add(blendRow);
        root.Controls.Add(OptionRow("Buttons", layoutPs, layoutNintendo));

        // build
        var buildRow = Row();
        buildButton.Click += async (_, _) => await BuildAsync();
        buildRow.Controls.Add(buildButton);
        buildRow.Controls.Add(progress);
        root.Controls.Add(buildRow);
        root.Controls.Add(log);

        titleBox.TextChanged += (_, _) => { RefreshState(); if (icon0Path == null || pic1Path == null) RefreshArt(); };
        idBox.TextChanged += (_, _) => RefreshState();
        DragEnter += (_, e) => e.Effect = Files(e).Any(IsRom) ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) => { var f = Files(e).FirstOrDefault(IsRom); if (f != null) LoadRom(f); };

        outputBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "GBA Forge PKGs");
        LoadLauncher();
        RefreshArt();
        RefreshState();
    }

    // ---- layout helpers
    static FlowLayoutPanel Row() => new() { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 4, 0, 4) };
    static Label Heading(string t) => new() { Text = t, AutoSize = true, Font = new Font("Segoe UI Semibold", 10.5f), Margin = new Padding(0, 12, 0, 2) };

    static FlowLayoutPanel OptionRow(string label, params RadioButton[] options)
    {
        var r = Row();
        r.Controls.Add(new Label { Text = label, Width = 70, Margin = new Padding(0, 5, 0, 0) });
        var group = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        foreach (var o in options) group.Controls.Add(o);
        r.Controls.Add(group);
        return r;
    }

    FlowLayoutPanel ArtColumn(PictureBox box, Label label, bool isIcon)
    {
        var col = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, 20, 0) };
        col.Controls.Add(label);
        col.Controls.Add(box);
        var buttons = Row();
        var browse = new Button { Text = "Choose…", AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var d = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif" };
            if (d.ShowDialog(this) == DialogResult.OK) SetArt(isIcon, d.FileName);
        };
        var auto = new Button { Text = "Automatic", AutoSize = true };
        auto.Click += (_, _) => SetArt(isIcon, null);
        buttons.Controls.Add(browse);
        buttons.Controls.Add(auto);
        col.Controls.Add(buttons);
        box.DragEnter += (_, e) => e.Effect = Files(e).Any(IsImage) ? DragDropEffects.Copy : DragDropEffects.None;
        box.DragDrop += (_, e) => { var f = Files(e).FirstOrDefault(IsImage); if (f != null) SetArt(isIcon, f); };
        return col;
    }

    static string[] Files(DragEventArgs e) => e.Data?.GetData(DataFormats.FileDrop) as string[] ?? Array.Empty<string>();
    static bool IsRom(string f) => f.EndsWith(".gba", StringComparison.OrdinalIgnoreCase);
    static bool IsImage(string f) => new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif" }.Contains(Path.GetExtension(f).ToLowerInvariant());

    // ---- state
    void LoadLauncher()
    {
        try
        {
            launcher = LauncherBundle.Load(LauncherBundle.DefaultFolder());
            launcherLabel.Text = $"PS3 launcher {launcher.Version} ✓  (interface format {LauncherBundle.InterfaceFormat})";
            launcherLabel.ForeColor = Color.DarkGreen;
        }
        catch (LauncherException e)
        {
            launcher = null;
            launcherLabel.Text = "PS3 launcher missing: " + e.Message;
            launcherLabel.ForeColor = Color.DarkRed;
            launcherLabel.MaximumSize = new Size(760, 0);
        }
    }

    void ChooseRom()
    {
        using var d = new OpenFileDialog { Filter = "GBA ROMs (*.gba)|*.gba" };
        if (d.ShowDialog(this) == DialogResult.OK) LoadRom(d.FileName);
    }

    void ChooseOutput()
    {
        using var d = new FolderBrowserDialog { SelectedPath = outputBox.Text };
        if (d.ShowDialog(this) == DialogResult.OK) outputBox.Text = d.SelectedPath;
    }

    string SuggestId(RomInfo r)
    {
        string id = TitleIds.Default(r.Crc32);
        return registry.TakenByOther(id, r.Crc32) ? TitleIds.NextFree(id, i => registry.TakenByOther(i, r.Crc32)) : id;
    }

    void LoadRom(string path)
    {
        try
        {
            rom = RomInfo.Load(path);
        }
        catch (Exception e) when (e is RomException or IOException or UnauthorizedAccessException)
        {
            rom = null;
            romLabel.Text = "Not used: " + e.Message;
            romLabel.ForeColor = Color.DarkRed;
            headerLabel.Text = "";
            RefreshState();
            return;
        }
        romLabel.Text = Path.GetFileName(path);
        romLabel.ForeColor = SystemColors.ControlText;
        headerLabel.Text =
            $"Internal title: {rom.InternalTitle,-12}  Game code: {rom.GameCode,-4}  Maker: {rom.MakerCode}  v{rom.Version}\n" +
            $"Size: {rom.Size / 1048576.0:0.##} MB   CRC32: {rom.Crc32:X8}   Header checksum: {(rom.ChecksumOk ? "OK" : "BAD")}" +
            (rom.Warnings.Count > 0 ? "\n⚠ " + string.Join("\n⚠ ", rom.Warnings) : "");
        headerLabel.ForeColor = rom.Warnings.Count > 0 ? Color.DarkOrange : SystemColors.ControlText;
        titleBox.Text = rom.SuggestedTitle();
        idBox.Text = SuggestId(rom);
        RefreshState();
    }

    void SetArt(bool icon, string? path)
    {
        if (icon) icon0Path = path; else pic1Path = path;
        RefreshArt();
    }

    void RefreshArt()
    {
        string title = titleBox.Text.Trim().Length > 0 ? titleBox.Text.Trim() : "GBA game";
        var warnings = new List<string>();
        Show(icon0Preview, icon0Label, "ICON0 320×176", icon0Path, () => icon0Path != null ? Art.FitImage(icon0Path, Art.Icon0W, Art.Icon0H, warnings) : Art.DefaultIcon0(title));
        Show(pic1Preview, pic1Label, "PIC1 1920×1080", pic1Path, () => pic1Path != null ? Art.FitImage(pic1Path, Art.Pic1W, Art.Pic1H, warnings) : Art.DefaultPic1(title));
        foreach (var w in warnings) Log("⚠ " + w);

        void Show(PictureBox box, Label label, string name, string? path, Func<byte[]> make)
        {
            try
            {
                var old = box.Image;
                box.Image = Image.FromStream(new MemoryStream(make()));
                old?.Dispose();
                label.Text = path == null ? $"{name}: automatic" : $"{name}: {Path.GetFileName(path)}";
                label.ForeColor = SystemColors.ControlText;
            }
            catch (ArtException e)
            {
                label.Text = $"{name}: {e.Message}";
                label.ForeColor = Color.DarkRed;
                if (path != null) { if (ReferenceEquals(box, icon0Preview)) icon0Path = null; else pic1Path = null; }
            }
        }
    }

    GameJob CurrentJob() => new()
    {
        RomPath = rom?.Path ?? "",
        Title = titleBox.Text.Trim(),
        TitleId = idBox.Text.Trim(),
        Icon0Path = icon0Path,
        Pic1Path = pic1Path,
        Options = new GameOptions
        {
            Scale = scaleInteger.Checked ? ScaleMode.Integer : scaleStretch.Checked ? ScaleMode.Stretch : ScaleMode.Fit,
            Filter = filterSmooth.Checked ? FilterMode.Smooth : filterLcd.Checked ? FilterMode.Lcd : FilterMode.Nearest,
            Layout = layoutNintendo.Checked ? ButtonLayout.Nintendo : ButtonLayout.PlayStation,
            FrameBlend = frameBlend.Checked,
        },
    };

    void RefreshState()
    {
        var problems = rom == null ? new List<string>() : PackJob.Check(CurrentJob(), registry, rom.Crc32);
        bool idOk = TitleIds.IsValid(idBox.Text) && !problems.Any(p => p.StartsWith("Title ID"));
        idStatus.Text = idBox.Text.Length == 0 ? "" : idOk ? (rom != null && registry.Entries.ContainsKey(idBox.Text) ? "✓ (updates the earlier build)" : "✓ unique") : "✗ " + (problems.FirstOrDefault(p => p.StartsWith("Title ID")) ?? "4 letters + 5 digits");
        idStatus.ForeColor = idOk ? Color.DarkGreen : Color.DarkRed;
        buildButton.Enabled = !busy && launcher != null && rom != null && problems.Count == 0;
    }

    void Log(string line)
    {
        log.AppendText((log.TextLength > 0 ? Environment.NewLine : "") + line);
    }

    async Task BuildAsync()
    {
        if (launcher == null || rom == null) return;
        var job = CurrentJob();
        string outDir = outputBox.Text.Trim();
        busy = true;
        RefreshState();
        progress.Value = 0;
        Log($"Building \"{job.Title}\" [{job.TitleId}]…");
        var report = new Progress<(string what, double f)>(p =>
        {
            progress.Value = Math.Clamp((int)(p.f * 100), 0, 100);
        });
        try
        {
            var sw = Stopwatch.StartNew();
            var r = await Task.Run(() => PackJob.Build(job, launcher, outDir, registry, (w, f) => ((IProgress<(string, double)>)report).Report((w, f))));
            foreach (var w in r.Warnings) Log("⚠ " + w);
            Log($"✓ {r.OutputPath}  ({r.Size / 1048576.0:0.0} MB, {sw.Elapsed.TotalSeconds:0.0} s, {r.ContentId})");
            progress.Value = 100;
        }
        catch (Exception e) when (e is PackException or RomException or ArtException or IOException or UnauthorizedAccessException)
        {
            Log("✗ " + e.Message);
            progress.Value = 0;
        }
        finally
        {
            busy = false;
            RefreshState();
        }
    }
}
