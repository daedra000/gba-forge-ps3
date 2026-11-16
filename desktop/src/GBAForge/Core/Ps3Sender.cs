// Send to PS3: a game not on the console yet is uploaded as its PKG to /dev_hdd0/packages and
// installed by webMAN MOD (http://<ps3>/install.ps3/<path>); a game already there is updated in
// place, its files copied over FTP, so its saves stay and nothing is installed over an installed
// copy (that once froze a console: ps3gba's notes). Needs webMAN MOD on the PS3 (HEN or CFW).
//
// Never someone else's folder: a title ID already on the PS3 is only updated when its
// gbaforge.ini says it's this same game (another game's, or a disc game's update folder, is
// refused). An update uploads every file under a temporary name first and only then swaps them
// in, so a connection lost half way leaves the installed game as it was.
namespace GBAForge.Core;

public static class Ps3Sender
{
    public enum Outcome { Installed, Updated }

    const string Temp = ".gbaforge-new";

    public static async Task<bool> Test(string host, CancellationToken ct = default)
    {
        using var ftp = new Ps3Ftp(host);
        await ftp.Connect(ct);
        return await ftp.DirectoryExists("/dev_hdd0/game");
    }

    /// <summary>What's installed at a title ID: (false, "") for nothing; (true, rom_crc32 or "") for a folder.</summary>
    static async Task<(bool there, string crc, string title)> Installed(Ps3Ftp ftp, string game, CancellationToken ct)
    {
        if (!await ftp.DirectoryExists(game)) return (false, "", "");
        byte[]? ini = await ftp.Download($"{game}/USRDIR/gbaforge.ini", 64 * 1024, ct);
        if (ini == null) return (true, "", "");
        string crc = "", title = "";
        bool ours = false;
        foreach (var raw in System.Text.Encoding.UTF8.GetString(ini).Split('\n'))
        {
            string line = raw.Trim();
            if (line == "[gbaforge]") ours = true;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string k = line[..eq].Trim(), v = line[(eq + 1)..].Trim();
            if (k == "rom_crc32") crc = v.ToUpperInvariant();
            else if (k == "title") title = v;
        }
        return (true, ours ? crc : "", title);
    }

    public static async Task<Outcome> Send(string host, GameJob job, LauncherBundle launcher, string pkgPath,
        Action<string, double>? progress = null, CancellationToken ct = default, bool removePkg = true)
    {
        void P(string what, double f) => progress?.Invoke(what, f);
        using var ftp = new Ps3Ftp(host);
        P(L.T("Connecting"), 0.01);
        await ftp.Connect(ct);
        string game = $"/dev_hdd0/game/{job.TitleId}";

        var (there, crc, title) = await Installed(ftp, game, ct);
        if (there)
        {
            // already installed: this same game only (its saves are this ROM's)
            var result = new PackResult();
            var tree = PackJob.MakeTree(job, launcher, null, result);
            string mine = result.Crc32.ToString("X8");
            if (crc.Length == 0)
                throw new Ps3Exception(L.T("{0} on the PS3 is another game, not one made by GBA Forge for PS3. Give this game a different title ID, so that one isn't overwritten.", job.TitleId));
            if (crc != mine)
                throw new Ps3Exception(L.T("{0} on the PS3 is a different GBA game (\"{1}\"). Give this one a different title ID, so that game and its saves aren't overwritten.", job.TitleId, title));
            tree["USRDIR/EBOOT.BIN"] = PkgBuilder.InstalledEboot(launcher.Eboot, result.ContentId);
            var files = tree.Where(kv => kv.Value != null).ToList();
            long total = files.Sum(kv => (long)kv.Value!.Length), done = 0;
            foreach (var (name, _) in tree.Where(kv => kv.Value == null)) await ftp.MakeDirectory($"{game}/{name}");
            try
            {
                // 1. every file beside its old self, under a temporary name (the game untouched so far)
                foreach (var (name, data) in files)
                {
                    long before = done;
                    await ftp.Upload($"{game}/{name}{Temp}", data!, f => P(L.T("Updating {0}", name), 0.05 + 0.90 * (before + f * data!.Length) / total), ct);
                    done += data!.Length;
                }
            }
            catch (Exception)
            {
                foreach (var (name, _) in files) { try { await ftp.Delete($"{game}/{name}{Temp}"); } catch (Exception) { break; } }
                throw;
            }
            // 2. swapped in, one by one (the PS3 won't rename over a file: the old one goes first)
            foreach (var (name, _) in files)
            {
                await ftp.Delete($"{game}/{name}");
                await ftp.Rename($"{game}/{name}{Temp}", $"{game}/{name}");
            }
            P(L.T("Updated"), 1.0);
            return Outcome.Updated;
        }

        // not there: the PKG, then webMAN installs it
        long romLength = new FileInfo(job.RomPath).Length;
        byte[] pkg = await File.ReadAllBytesAsync(pkgPath, ct);
        await ftp.MakeDirectory("/dev_hdd0/packages");
        string remote = $"/dev_hdd0/packages/{job.TitleId}.pkg";
        await ftp.Upload(remote, pkg, f => P(L.T("Uploading the PKG"), 0.02 + 0.80 * f), ct);
        P(L.T("Installing"), 0.85);
        using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) })
        {
            try { (await http.GetAsync($"http://{host}/install.ps3{remote}", ct)).Dispose(); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or UriFormatException or InvalidOperationException)
            {
                throw new Ps3Exception(L.T("The PKG is on the PS3 ({0}) but webMAN didn't answer to install it ({1}). Install it from Package Manager > Install Package Files > Standard.", remote, e.Message));
            }
        }
        // the install takes a few seconds; rom.gba is the PKG's last file, so the game is whole
        // once it's all there (only then is the PKG deleted)
        for (int i = 0; i < 90; i++)
        {
            await Task.Delay(1000, ct);
            if (await ftp.Size($"{game}/USRDIR/rom.gba") == romLength)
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
