// The GBA Forge games already on the PS3, read over FTP (webMAN MOD): every /dev_hdd0/game folder
// named like a title ID whose USRDIR/gbaforge.ini says it's one of ours. Anything else there (other
// games, a disc game's update) is never listed, and never removed.
using System.Text.RegularExpressions;

namespace GBAForge.Core;

public sealed record InstalledGame(string TitleId, string Title, string Crc32, bool HasSave);

public static partial class Ps3Games
{
    const string Root = "/dev_hdd0/game";

    [GeneratedRegex("^[A-Z]{4}[0-9]{5}$")]
    private static partial Regex TitleIdName();

    /// <summary>The GBA Forge games on the PS3, by title. progress: 0..1 as the folders are looked at.</summary>
    public static async Task<List<InstalledGame>> List(string host, Action<double>? progress = null, CancellationToken ct = default)
    {
        using var ftp = new Ps3Ftp(host);
        await ftp.Connect(ct);
        var names = await ftp.ListNames(Root, ct)
            ?? throw new Ps3Exception(L.T("Connected to {0}, but it has no /dev_hdd0/game: is it a PS3 with webMAN MOD?", host));
        var ids = names.Where(n => TitleIdName().IsMatch(n)).Distinct().ToList();
        var found = new List<InstalledGame>();
        for (int i = 0; i < ids.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke((double)i / Math.Max(1, ids.Count));
            string game = $"{Root}/{ids[i]}";
            // (a SIZE first: one quick question for each of the PS3's games, the file read only for ours)
            if (await ftp.Size($"{game}/USRDIR/gbaforge.ini") <= 0 && await ftp.Size($"{game}/USRDIR/gbaforge.ini.gbaforge-new") <= 0) continue;
            var (there, crc, title) = await Ps3Sender.Installed(ftp, game, ct);
            if (!there || crc.Length == 0) continue;		// (not ours after all)
            bool save = await ftp.Size($"{game}/USRDIR/saves/rom.sav") > 0;
            found.Add(new InstalledGame(ids[i], title.Length > 0 ? title : ids[i], crc, save));
        }
        progress?.Invoke(1);
        return found.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.TitleId, StringComparer.Ordinal).ToList();
    }

    public sealed record Backup(int Games, int Files, string Folder);

    /// <summary>Where save backups go by default: "Save backups" next to the app (or in Documents).</summary>
    public static string DefaultBackupFolder() => PackJob.FolderBesideApp("Save backups");

    /// <summary>Copies each game's USRDIR/saves (battery save, save states, the menu's choices) from the PS3 into
    /// a new dated folder in root, one folder per game ("Title [ID]"). games: those to back up, or null for every
    /// GBA Forge game on the PS3. A game with no saves yet is skipped; nothing found, no folder is left behind.</summary>
    public static async Task<Backup> BackUpSaves(string host, IReadOnlyList<InstalledGame>? games, string root,
        Action<string, double>? progress = null, CancellationToken ct = default)
    {
        games ??= await List(host, f => progress?.Invoke(L.T("Reading the PS3…"), 0.3 * f), ct);
        string folder = Path.Combine(root, DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture));
        using var ftp = new Ps3Ftp(host);
        await ftp.Connect(ct);
        int done = 0, files = 0;
        var bad = Path.GetInvalidFileNameChars();
        try
        {
            for (int i = 0; i < games.Count; i++)
            {
                var g = games[i];
                progress?.Invoke(g.Title, 0.3 + 0.7 * i / Math.Max(1, games.Count));
                string saves = $"{Root}/{g.TitleId}/USRDIR/saves";
                var names = await ftp.ListNames(saves, ct);
                if (names == null || names.Count == 0) continue;
                string dir = Path.Combine(folder, Path.GetFileNameWithoutExtension(PackJob.OutputName(g.Title, g.TitleId)));
                int here = 0;
                foreach (var name in names)
                {
                    ct.ThrowIfCancellationRequested();
                    if (name.IndexOfAny(bad) >= 0 || await ftp.DirectoryExists($"{saves}/{name}")) continue;		// (files only, safe names)
                    byte[]? data = await ftp.Download($"{saves}/{name}", 64 << 20, ct);
                    if (data == null) continue;
                    Directory.CreateDirectory(dir);
                    await File.WriteAllBytesAsync(Path.Combine(dir, name), data, ct);
                    here++;
                }
                if (here > 0) { done++; files += here; }
            }
        }
        finally
        {
            // (nothing written: no empty dated folder left)
            if (files == 0) try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception) { }
        }
        progress?.Invoke("", 1);
        return new Backup(done, files, folder);
    }

    /// <summary>Deletes a GBA Forge game from the PS3, its saves too. Refuses a folder that isn't one of ours.</summary>
    public static async Task Remove(string host, string titleId, CancellationToken ct = default)
    {
        if (!TitleIdName().IsMatch(titleId)) throw new Ps3Exception(L.T("\"{0}\" isn't a title ID.", titleId));
        using var ftp = new Ps3Ftp(host);
        await ftp.Connect(ct);
        string game = $"{Root}/{titleId}";
        var (there, crc, _) = await Ps3Sender.Installed(ftp, game, ct);
        if (!there) return;		// (already gone)
        if (crc.Length == 0)
            throw new Ps3Exception(L.T("{0} on the PS3 isn't a game made by GBA Forge for PS3, so it's left as it is.", titleId));
        await ftp.DeleteTree(game, ct);
    }
}
