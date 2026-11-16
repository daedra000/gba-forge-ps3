// Send to PS3: a game not on the console yet is uploaded as its PKG to /dev_hdd0/packages and
// installed by webMAN MOD (http://<ps3>/install.ps3/<path>); a game already there is updated in
// place, its files copied over FTP, so its saves stay and nothing is installed over an installed
// copy (that once froze a console: ps3gba's notes). Needs webMAN MOD on the PS3 (HEN or CFW).
//
// Never someone else's folder: a title ID already on the PS3 is only updated when its
// gbaforge.ini says it's this same game (another game's, or a disc game's update folder, is
// refused). An update uploads every file under a temporary name first and only then swaps them
// in, so a connection lost half way leaves the installed game as it was. gbaforge.ini, which says
// whose folder it is, is swapped in last; until it is, its new copy (gbaforge.ini.gbaforge-new)
// counts as the folder's, so a drop half way through the swap never makes the game a stranger.
namespace GBAForge.Core;

public static class Ps3Sender
{
    public enum Outcome { Installed, Updated }

    const string Temp = ".gbaforge-new";
    const string Ini = "USRDIR/gbaforge.ini";

    public static async Task<bool> Test(string host, CancellationToken ct = default)
    {
        using var ftp = new Ps3Ftp(host);
        await ftp.Connect(ct);
        return await ftp.DirectoryExists("/dev_hdd0/game");
    }

    /// <summary>A gbaforge.ini read as the launcher reads it (inih: a BOM, any case in names): whether it's a GBA Forge
    /// game's ([gbaforge] in it), and its rom_crc32 (capitals) and title.</summary>
    public static (bool ours, string crc, string title) ReadIni(byte[] ini)
    {
        string crc = "", title = "";
        bool ours = false;
        foreach (var raw in System.Text.Encoding.UTF8.GetString(ini).TrimStart('\uFEFF').Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                if (line[1..^1].Trim().Equals("gbaforge", StringComparison.OrdinalIgnoreCase)) ours = true;
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string k = line[..eq].Trim(), v = line[(eq + 1)..].Trim();
            if (k.Equals("rom_crc32", StringComparison.OrdinalIgnoreCase)) crc = v.ToUpperInvariant();
            else if (k.Equals("title", StringComparison.OrdinalIgnoreCase)) title = v;
        }
        return (ours, crc, title);
    }

    /// <summary>What's installed at a title ID: there false for nothing; else whether it's a GBA Forge game, its
    /// rom_crc32 ("" if not ours, or if its ini doesn't say: the key is optional) and title.</summary>
    internal static async Task<(bool there, bool ours, string crc, string title)> Installed(Ps3Ftp ftp, string game, CancellationToken ct)
    {
        if (!await ftp.DirectoryExists(game)) return (false, false, "", "");
        // (no gbaforge.ini but its new copy: an update stopped between the two halves of swapping it in)
        byte[]? ini = await ftp.Download($"{game}/{Ini}", 64 * 1024, ct) ?? await ftp.Download($"{game}/{Ini}{Temp}", 64 * 1024, ct);
        if (ini == null) return (true, false, "", "");
        var (ours, crc, title) = ReadIni(ini);
        return (true, ours, ours ? crc : "", title);
    }

    /// <summary>The launcher's own folders in an installed game: what an update finds there that the new
    /// tree hasn't (a font or licence a newer launcher dropped) is deleted. Never USRDIR itself, its saves,
    /// a BIOS the player put there, or the logs.</summary>
    static readonly string[] LauncherFolders = { "USRDIR/LICENSES", "USRDIR/fonts" };
    /// <summary>Files an update deletes when the new tree hasn't them (the game's music taken off).</summary>
    static readonly string[] OptionalFiles = { "SND0.AT3" };

    public static async Task<Outcome> Send(string host, GameJob job, LauncherBundle launcher, string pkgPath,
        Action<string, double>? progress = null, CancellationToken ct = default, bool removePkg = true)
    {
        void P(string what, double f) => progress?.Invoke(what, f);
        if (TitleIds.IsReserved(job.TitleId)) throw new Ps3Exception(TitleIds.ReservedMessage(job.TitleId));
        using var ftp = new Ps3Ftp(host);
        P(L.T("Connecting"), 0.01);
        await ftp.Connect(ct);
        string game = $"/dev_hdd0/game/{job.TitleId}";

        var (there, ours, crc, title) = await Installed(ftp, game, ct);
        if (there)
        {
            // already installed: this same game only (its saves are this ROM's)
            if (!ours)
                throw new Ps3Exception(L.T("{0} on the PS3 is another game, not one made by GBA Forge for PS3. Give this game a different title ID, so that one isn't overwritten.", job.TitleId));
            if (crc.Length == 0)
                throw new Ps3Exception(L.T("{0} on the PS3 is a GBA Forge game whose gbaforge.ini doesn't say which ROM it holds, so it isn't updated (its saves could be another game's). Give this game a different title ID, or remove that one on the PS3 page first.", job.TitleId));
            var result = new PackResult();
            var tree = PackJob.MakeTree(job, launcher, null, result);
            string mine = result.Crc32.ToString("X8");
            if (crc != mine)
                throw new Ps3Exception(L.T("{0} on the PS3 is a different GBA game (\"{1}\"). Give this one a different title ID, so that game and its saves aren't overwritten.", job.TitleId, title));
            tree["USRDIR/EBOOT.BIN"] = PkgBuilder.InstalledEboot(launcher.Eboot, result.ContentId);
            // gbaforge.ini last (OrderBy keeps the rest in order)
            var files = tree.Where(kv => kv.Value != null).OrderBy(kv => kv.Key == Ini ? 1 : 0).ToList();
            long total = files.Sum(kv => (long)kv.Value!.Length), done = 0;
            foreach (var (name, _) in tree.Where(kv => kv.Value == null)) await ftp.MakeDirectory($"{game}/{name}");
            // an earlier update stopped mid-swap (no gbaforge.ini, only its new copy): that copy is put in
            // place first, so uploading over it can never leave the folder with only half an ini
            if (await ftp.Size($"{game}/{Ini}") < 0 && await ftp.Size($"{game}/{Ini}{Temp}") >= 0) await ftp.Rename($"{game}/{Ini}{Temp}", $"{game}/{Ini}");
            try
            {
                // 1. every file beside its old self, under a temporary name (the game untouched so far)
                foreach (var (name, data) in files)
                {
                    ct.ThrowIfCancellationRequested();
                    long before = done;
                    await ftp.Upload($"{game}/{name}{Temp}", data!, f => P(L.T("Updating {0}", name), 0.05 + 0.90 * (before + f * data!.Length) / total), ct);
                    done += data!.Length;
                }
            }
            catch (Exception)
            {
                // (the connection is opened again if the failure closed it)
                try { foreach (var (name, _) in files) await ftp.Delete($"{game}/{name}{Temp}"); }
                catch (Exception) { }
                throw;
            }
            // 2. swapped in, one by one (the PS3 won't rename over a file: the old one goes first). Not
            // cancelled half way; a file that won't go stops it, said plainly (sending again finishes it)
            try
            {
                foreach (var (name, _) in files)
                {
                    string path = $"{game}/{name}";
                    if (!await ftp.Delete(path) && await ftp.Size(path) >= 0)
                        throw new Ps3Exception(L.T("The PS3 wouldn't delete {0}.", path));
                    await ftp.Rename(path + Temp, path);
                }
            }
            catch (Ps3Exception e)
            {
                throw new Ps3Exception(L.T("The update stopped half way ({0}). Send the game again to finish it: its new files are already on the PS3.", e.Message.TrimEnd('.')));
            }
            // 3. what the old version had and this one hasn't: gone (the music taken off would play on;
            // a font a newer launcher dropped would stay). Tidying only: a file that won't go is left; and not
            // cancelled (the update is done by now: a Cancel pressed here mustn't call it stopped)
            try
            {
                foreach (var name in OptionalFiles.Where(n => !tree.ContainsKey(n)))
                    await ftp.Delete($"{game}/{name}");
                foreach (var folder in LauncherFolders)
                {
                    var there2 = await ftp.ListNames($"{game}/{folder}");
                    if (there2 == null) continue;
                    foreach (var n in there2.Where(n => n.Length > 0 && n.IndexOfAny(new[] { '/', '\\' }) < 0 && !tree.ContainsKey($"{folder}/{n}")))
                        if (!await ftp.DirectoryExists($"{game}/{folder}/{n}")) await ftp.Delete($"{game}/{folder}/{n}");
                }
            }
            catch (Ps3Exception) { }
            P(L.T("Updated"), 1.0);
            return Outcome.Updated;
        }

        // not there: the PKG, then webMAN installs it
        byte[] pkg = await File.ReadAllBytesAsync(pkgPath, ct);
        // the install is done once the PKG's last file is all there (its own list, in the order the PS3
        // installs it: the ROM isn't last, the launcher's licences and fonts come after it)
        var last = PkgBuilder.Items(pkg).Last(i => !i.IsDirectory);
        await ftp.MakeDirectory("/dev_hdd0/packages");
        string remote = $"/dev_hdd0/packages/{job.TitleId}.pkg";
        try { await ftp.Upload(remote, pkg, f => P(L.T("Uploading the PKG"), 0.02 + 0.80 * f), ct); }
        catch (Exception) { try { await ftp.Delete(remote); } catch (Exception) { } throw; }		// (no half a PKG left for Package Manager to offer)
        P(L.T("Installing"), 0.85);
        int status;
        using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) })
        {
            try
            {
                using var answer = await http.GetAsync($"http://{host}/install.ps3{remote}", ct);
                status = (int)answer.StatusCode;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or UriFormatException or InvalidOperationException && !ct.IsCancellationRequested)
            {
                throw new Ps3Exception(L.T("The PKG is on the PS3 ({0}) but webMAN didn't answer to install it ({1}). Install it from Package Manager > Install Package Files > Standard.", remote, e.Message));
            }
        }
        if (status is < 200 or > 299)
            throw new Ps3Exception(L.T("webMAN wouldn't install the PKG (HTTP {0}). It's on the PS3 at {1}: install it from Package Manager > Install Package Files > Standard.", status, remote));
        string lastPath = $"{game}/{last.Name}";
        for (int i = 0; i < 90; i++)
        {
            await Task.Delay(1000, ct);
            // (the PS3 busy installing can be slow to answer: one missed reply isn't a failed install)
            long size;
            try { size = await ftp.Size(lastPath); }
            catch (Ps3Exception) { continue; }
            // (an EBOOT's size in the list is padded: there, being there is enough)
            if (last.IsSelf ? size >= 0 : size == (long)last.Size)
            {
                await Task.Delay(1000, ct);
                if (removePkg) await ftp.Delete(remote);
                P(L.T("Installed"), 1.0);
                return Outcome.Installed;
            }
            P(L.T("Installing"), 0.85 + 0.14 * i / 90.0);
        }
        throw new Ps3Exception(L.T("webMAN was asked to install the PKG, but {0} didn't appear within 90 s. Check the PS3's screen; the PKG is at {1}.", game, remote));
    }
}
