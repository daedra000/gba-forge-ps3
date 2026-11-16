// PackJob: one game → one PKG. Checks everything first, builds the package in memory, writes
// it under a temporary name and renames it, so a failed build never leaves half a PKG.
using System.Text;

namespace GBAForge.Core;

public sealed class GameJob
{
    public string RomPath = "";
    public string Title = "";
    public string TitleId = "";
    public string? Icon0Path;       // null: default art
    public string? Pic1Path;        // null: default art
    public string? Snd0Path;        // XMB music (.at3), or null for none
    public GameOptions Options = new();

    /// <summary>A copy to build from: edits made while it's building don't reach a half-built PKG.</summary>
    public GameJob Copy() => new()
    {
        RomPath = RomPath, Title = Title, TitleId = TitleId, Icon0Path = Icon0Path, Pic1Path = Pic1Path, Snd0Path = Snd0Path,
        Options = new GameOptions { Scale = Options.Scale, Filter = Options.Filter, FrameBlend = Options.FrameBlend, Layout = Options.Layout },
    };

    /// <summary>Whether a PKG built from other would be this one's.</summary>
    public bool SameAs(GameJob o) => RomPath == o.RomPath && Title == o.Title && TitleId == o.TitleId && Icon0Path == o.Icon0Path && Pic1Path == o.Pic1Path
        && Snd0Path == o.Snd0Path && Options.Scale == o.Options.Scale && Options.Filter == o.Options.Filter && Options.FrameBlend == o.Options.FrameBlend && Options.Layout == o.Options.Layout;
}

public sealed class PackResult
{
    public string OutputPath = "";
    public long Size;
    public string ContentId = "";
    public List<string> Warnings = new();
    public uint Crc32;
}

public static class PackJob
{
    /// <summary>The PKG folder inside the app's own folder (or in Documents if that one is read-only).</summary>
    public static string DefaultOutputFolder() => FolderBesideApp("PKG");

    /// <summary>A folder next to the app if it can be written there (a portable zip), else in Documents.</summary>
    public static string FolderBesideApp(string name)
    {
        string beside = Path.Combine(AppContext.BaseDirectory, name);
        try
        {
            Directory.CreateDirectory(beside);
            string probe = Path.Combine(beside, ".write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return beside;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GBA Forge for PS3", name);
        }
    }

    public static string OutputName(string title, string titleId)
    {
        var bad = Path.GetInvalidFileNameChars();
        string t = new string(title.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (t.Length == 0) t = "GBA game";
        if (t.Length > 80) t = t[..80].Trim();
        return $"{t} [{titleId}].pkg";
    }

    public enum Field { Title, TitleId }
    public sealed record Problem(Field Field, string Message);

    /// <summary>The reasons this job can't be built (empty: it can), each with the field it's about.</summary>
    public static List<Problem> Check(GameJob job, TitleRegistry? registry, uint crc, IEnumerable<GameJob>? others = null)
    {
        var e = new List<Problem>();
        string title = job.Title.Trim();
        if (title.Length == 0) e.Add(new(Field.Title, L.T("The title is empty.")));
        else if (TitleText.Problem(title) is string bad) e.Add(new(Field.Title, bad));
        else if (Encoding.UTF8.GetByteCount(title) > Sfo.TitleMaxBytes) e.Add(new(Field.Title, L.T("The title is longer than {0} bytes.", Sfo.TitleMaxBytes)));
        if (!TitleIds.IsValid(job.TitleId)) e.Add(new(Field.TitleId, L.T("Title ID \"{0}\" must be 4 capital letters and 5 digits (e.g. GBAF01234).", job.TitleId)));
        else if (TitleIds.IsReserved(job.TitleId)) e.Add(new(Field.TitleId, TitleIds.ReservedMessage(job.TitleId)));
        else
        {
            if (registry != null && registry.TakenByOther(job.TitleId, crc))
                e.Add(new(Field.TitleId, L.T("Title ID {0} was already used for \"{1}\": the two would install over each other.", job.TitleId, registry.TitleOf(job.TitleId))));
            if (others != null && others.Any(o => !ReferenceEquals(o, job) && o.TitleId == job.TitleId))
                e.Add(new(Field.TitleId, L.T("Title ID {0} is used by another game in this list.", job.TitleId)));
        }
        return e;
    }

    /// <summary>The installed game's files (as the PKG lays them out), checked. Also used to update an installed copy over FTP.</summary>
    public static SortedDictionary<string, byte[]?> MakeTree(GameJob job, LauncherBundle launcher, TitleRegistry? registry, PackResult result,
        Action<string, double>? progress = null)
    {
        void P(string what, double f) => progress?.Invoke(what, f);
        P(L.T("Reading the ROM"), 0.02);
        var rom = RomInfo.Load(job.RomPath);
        result.Warnings.AddRange(rom.Warnings);
        var problems = Check(job, registry, rom.Crc32);
        if (problems.Count > 0) throw new PackException(string.Join(" ", problems.Select(p => p.Message)));
        string title = job.Title.Trim();
        byte[] romData = File.ReadAllBytes(job.RomPath);

        P(L.T("Making the art"), 0.10);
        byte[] icon0 = job.Icon0Path != null ? Art.FitImage(job.Icon0Path, Art.Icon0W, Art.Icon0H, result.Warnings) : Art.DefaultIcon0(title);
        byte[] pic1 = job.Pic1Path != null ? Art.FitImage(job.Pic1Path, Art.Pic1W, Art.Pic1H, result.Warnings) : Art.DefaultPic1(title);

        P(L.T("Writing PARAM.SFO and gbaforge.ini"), 0.20);
        var tree = new SortedDictionary<string, byte[]?>(StringComparer.Ordinal)
        {
            ["ICON0.PNG"] = icon0,
            ["PIC1.PNG"] = pic1,
            ["PARAM.SFO"] = Sfo.Build(title, job.TitleId),
            ["USRDIR"] = null,
            ["USRDIR/EBOOT.BIN"] = launcher.Eboot,
            ["USRDIR/" + rom.RomFileName] = romData,		// (rom.gba, or rom.gb / rom.gbc: the launcher runs either)
            ["USRDIR/gbaforge.ini"] = Encoding.UTF8.GetBytes(GameConfig.Write(title, job.TitleId, rom.Crc32, rom.GameCode, job.Options, rom.RomFileName)),
            ["USRDIR/LICENSES"] = null,
        };
        foreach (var (name, data) in launcher.Licenses) tree["USRDIR/LICENSES/" + name] = data;
        tree["USRDIR/fonts"] = null;
        foreach (var (name, data) in launcher.Fonts) tree["USRDIR/fonts/" + name] = data;
        if (job.Snd0Path != null) tree["SND0.AT3"] = Music.Load(job.Snd0Path, result.Warnings);
        result.ContentId = TitleIds.ContentId(job.TitleId, rom.GameCode);
        result.Crc32 = rom.Crc32;
        return tree;
    }

    /// <param name="ct">stops the build (OperationCanceledException) at its next step or progress report</param>
    public static PackResult Build(GameJob job, LauncherBundle launcher, string outputFolder, TitleRegistry? registry,
        Action<string, double>? progress = null, CancellationToken ct = default)
    {
        void P(string what, double f) { ct.ThrowIfCancellationRequested(); progress?.Invoke(what, f); }
        var result = new PackResult();
        var tree = MakeTree(job, launcher, registry, result, P);
        string title = job.Title.Trim();

        P(L.T("Building the PKG"), 0.25);
        byte[] pkg = PkgBuilder.Build(PkgBuilder.FromTree(tree), result.ContentId, true, f => P(L.T("Encrypting the PKG"), 0.25 + 0.65 * f));

        P(L.T("Saving"), 0.92);
        Directory.CreateDirectory(outputFolder);
        string outPath = Path.Combine(outputFolder, OutputName(title, job.TitleId));
        string tmp = outPath + ".part";
        try
        {
            ct.ThrowIfCancellationRequested();
            File.WriteAllBytes(tmp, pkg);
            File.Move(tmp, outPath, true);
        }
        finally
        {
            // (disk full, the old PKG open in another program, cancelled...): no half-written .part left behind
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
        }
        registry?.Record(job.TitleId, title, result.Crc32);
        result.OutputPath = outPath;
        result.Size = pkg.Length;
        P(L.T("Done"), 1.0);
        return result;
    }
}

public sealed class PackException : Exception
{
    public PackException(string message) : base(message) { }
}
