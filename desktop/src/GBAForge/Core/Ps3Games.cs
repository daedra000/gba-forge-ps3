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
    [GeneratedRegex(@"\[([A-Z]{4}[0-9]{5})\]$")]
    private static partial Regex BackupFolderName();

    /// <summary>Written into each game's backup folder: which game the saves are from (never sent back).</summary>
    public const string BackupInfo = "gbaforge-backup.txt";
    /// <summary>The launcher's "where you left off" state, in a game's saves.</summary>
    const string AutoState = "auto.ss";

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
            var (there, ours, crc, title) = await Ps3Sender.Installed(ftp, game, ct);
            if (!there || !ours) continue;		// (not ours after all)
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
        // (a folder of its own: two backups in the same second don't share one, so the second, finding
        // nothing and tidying up after itself, can't take the first's away)
        string stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture);
        string folder = Path.Combine(root, stamp);
        for (int n = 2; Directory.Exists(folder) || File.Exists(folder); n++) folder = Path.Combine(root, $"{stamp} ({n})");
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
                // (the game as it was listed: still that ROM at that title ID? Another sent there since would
                // have its saves labelled as this one's, and a restore would put them back into the wrong game)
                var (there, ours, crc, _) = await Ps3Sender.Installed(ftp, $"{Root}/{g.TitleId}", ct);
                if (!there || !ours || (g.Crc32.Length > 0 && !crc.Equals(g.Crc32, StringComparison.OrdinalIgnoreCase))) continue;
                string saves = $"{Root}/{g.TitleId}/USRDIR/saves";
                var names = await ftp.ListNames(saves, ct);
                if (names == null || names.Count == 0) continue;
                string dir = Path.Combine(folder, Path.GetFileNameWithoutExtension(PackJob.OutputName(g.Title, g.TitleId)));
                int here = 0;
                try
                {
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
                }
                catch
                {
                    // (cut off part way through this game: its half isn't kept, where a restore could take it for whole)
                    try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception) { }
                    throw;
                }
                if (here > 0)
                {
                    // (which game these are from: a restore checks it's still that ROM at that title ID)
                    await File.WriteAllTextAsync(Path.Combine(dir, BackupInfo), $"title_id={g.TitleId}\ncrc32={g.Crc32}\ntitle={g.Title}\n", ct);
                    done++; files += here;
                }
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

    public sealed record Restore(int Games, int Files, List<string> Skipped);

    /// <summary>A backup folder's games: the folder itself if it's one game's ("Title [ID]"), else each such
    /// folder in it (a dated backup of several). Each with its title ID and the ROM's CRC32 if the backup says.</summary>
    public static List<(string Dir, string TitleId, string Crc32)> BackupGames(string folder)
    {
        var found = new List<(string, string, string)>();
        IEnumerable<string> dirs = BackupFolderName().IsMatch(Path.GetFileName(folder.TrimEnd('\\', '/'))) ? new[] { folder }
            : Directory.Exists(folder) ? Directory.GetDirectories(folder).OrderBy(d => d, StringComparer.OrdinalIgnoreCase) : Enumerable.Empty<string>();
        foreach (var d in dirs)
        {
            var m = BackupFolderName().Match(Path.GetFileName(d.TrimEnd('\\', '/')));
            if (!m.Success) continue;
            string crc = "";
            string info = Path.Combine(d, BackupInfo);
            if (File.Exists(info))
                foreach (var line in File.ReadAllLines(info))
                    if (line.StartsWith("crc32=", StringComparison.Ordinal)) crc = line[6..].Trim().ToUpperInvariant();
            found.Add((d, m.Groups[1].Value, crc));
        }
        return found;
    }

    /// <summary>Puts backed-up saves back on the PS3: each game in the backup (BackupGames) that's installed
    /// (games: what's on the PS3 now) and, where the backup says, still the same ROM. Every file is uploaded
    /// beside the old one first, then swapped in, so a transfer cut off leaves the saves as they were.
    /// Games not on the PS3, or with another ROM now, are skipped (their names returned).</summary>
    public static async Task<Restore> RestoreSaves(string host, string folder, IReadOnlyList<InstalledGame> games,
        Action<string, double>? progress = null, CancellationToken ct = default)
    {
        var backups = BackupGames(folder);
        var skipped = new List<string>();
        var bad = Path.GetInvalidFileNameChars();
        using var ftp = new Ps3Ftp(host);
        await ftp.Connect(ct);
        int done = 0, files = 0;
        for (int i = 0; i < backups.Count; i++)
        {
            var (dir, id, crc) = backups[i];
            string label = Path.GetFileName(dir.TrimEnd('\\', '/'));
            var g = games.FirstOrDefault(x => x.TitleId == id);
            if (g == null || (crc.Length > 0 && !crc.Equals(g.Crc32, StringComparison.OrdinalIgnoreCase))) { skipped.Add(label); continue; }
            progress?.Invoke(g.Title, (double)i / Math.Max(1, backups.Count));
            var names = Directory.GetFiles(dir).Select(Path.GetFileName).OfType<string>()
                .Where(n => n != BackupInfo && n.IndexOfAny(bad) < 0 && !n.EndsWith(".gbaforge-new", StringComparison.OrdinalIgnoreCase)
                    && new FileInfo(Path.Combine(dir, n)).Length <= 64 << 20)
                .ToList();
            if (names.Count == 0) { skipped.Add(label); continue; }
            string saves = $"{Root}/{id}/USRDIR/saves";
            await ftp.MakeDirectory(saves);
            // every file up first (next to the old ones), then each swapped in: the PS3 won't rename over a file
            var up = new List<string>();
            try
            {
                foreach (var n in names)
                {
                    ct.ThrowIfCancellationRequested();
                    up.Add(n);
                    await ftp.Upload($"{saves}/{n}.gbaforge-new", await File.ReadAllBytesAsync(Path.Combine(dir, n), ct), null, ct);
                }
            }
            catch
            {
                // (cut off before anything was swapped: the old saves stand; the new copies go)
                foreach (var n in up) try { await ftp.Delete($"{saves}/{n}.gbaforge-new"); } catch (Exception) { }
                throw;
            }
            // (a file that won't swap stops it, said plainly: restoring again finishes it)
            try
            {
                foreach (var n in names)
                {
                    string path = $"{saves}/{n}";
                    if (!await ftp.Delete(path) && await ftp.Size(path) >= 0)
                        throw new Ps3Exception(L.T("The PS3 wouldn't delete {0}.", path));
                    await ftp.Rename($"{path}.gbaforge-new", path);
                }
                // where the game was left, newer than these saves, would take the game back past them (and its
                // next save over them): gone, if the backup hasn't one of its own
                if (!names.Contains(AutoState, StringComparer.OrdinalIgnoreCase)) await ftp.Delete($"{saves}/{AutoState}");
            }
            catch (Ps3Exception e)
            {
                throw new Ps3Exception(L.T("Putting the saves back stopped half way, at {0} ({1}). Restore the backup again to finish it.", g.Title, e.Message.TrimEnd('.')));
            }
            done++;
            files += names.Count;
        }
        progress?.Invoke("", 1);
        return new Restore(done, files, skipped);
    }

    /// <summary>Deletes a GBA Forge game from the PS3, its saves too. Refuses a folder that isn't one of ours, or
    /// (crc32 given: the game as it was listed) one that isn't that game any more.</summary>
    public static async Task Remove(string host, string titleId, string? crc32 = null, CancellationToken ct = default)
    {
        if (!TitleIdName().IsMatch(titleId)) throw new Ps3Exception(L.T("\"{0}\" isn't a title ID.", titleId));
        using var ftp = new Ps3Ftp(host);
        await ftp.Connect(ct);
        string game = $"{Root}/{titleId}";
        var (there, ours, crc, _) = await Ps3Sender.Installed(ftp, game, ct);
        if (!there) return;		// (already gone)
        if (!ours)
            throw new Ps3Exception(L.T("{0} on the PS3 isn't a game made by GBA Forge for PS3, so it's left as it is.", titleId));
        if (crc32 != null && !crc32.Equals(crc, StringComparison.OrdinalIgnoreCase))
            throw new Ps3Exception(L.T("{0} on this PS3 isn't the game that was listed, so it's left as it is. Read the PS3 again.", titleId));
        await ftp.DeleteTree(game, ct);
    }
}
