// Send to PS3: a game not on the console yet is uploaded as its PKG to /dev_hdd0/packages and
// installed by webMAN MOD (http://<ps3>/install.ps3/<path>); a game already there is updated in
// place, its files copied over FTP, so its saves stay and nothing is installed over an installed
// copy (that once froze a console: ps3gba's notes). Needs webMAN MOD on the PS3 (HEN or CFW).
namespace GBAForge.Core;

public static class Ps3Sender
{
    public enum Outcome { Installed, Updated }

    public static async Task<bool> Test(string host, CancellationToken ct = default)
    {
        using var ftp = new Ps3Ftp(host);
        await ftp.Connect(ct);
        return await ftp.DirectoryExists("/dev_hdd0/game");
    }

    public static async Task<Outcome> Send(string host, GameJob job, LauncherBundle launcher, string pkgPath,
        Action<string, double>? progress = null, CancellationToken ct = default, bool removePkg = true)
    {
        void P(string what, double f) => progress?.Invoke(what, f);
        using var ftp = new Ps3Ftp(host);
        P(L.T("Connecting"), 0.01);
        await ftp.Connect(ct);
        string game = $"/dev_hdd0/game/{job.TitleId}";

        if (await ftp.DirectoryExists($"{game}/USRDIR"))
        {
            // already installed: its files, as the PKG would put them (saves/ isn't one of them)
            var result = new PackResult();
            var tree = PackJob.MakeTree(job, launcher, null, result);
            tree["USRDIR/EBOOT.BIN"] = PkgBuilder.InstalledEboot(launcher.Eboot, result.ContentId);
            long total = tree.Values.Sum(v => (long)(v?.Length ?? 0)), done = 0;
            foreach (var (name, data) in tree.Where(kv => kv.Value == null)) await ftp.MakeDirectory($"{game}/{name}");
            foreach (var (name, data) in tree.Where(kv => kv.Value != null))
            {
                long before = done;
                await ftp.Upload($"{game}/{name}", data!, f => P(L.T("Updating {0}", name), 0.05 + 0.95 * (before + f * data!.Length) / total), ct);
                done += data!.Length;
            }
            return Outcome.Updated;
        }

        // not there: the PKG, then webMAN installs it
        byte[] pkg = await File.ReadAllBytesAsync(pkgPath, ct);
        await ftp.MakeDirectory("/dev_hdd0/packages");
        string remote = $"/dev_hdd0/packages/{job.TitleId}.pkg";
        await ftp.Upload(remote, pkg, f => P(L.T("Uploading the PKG"), 0.02 + 0.80 * f), ct);
        P(L.T("Installing"), 0.85);
        using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) })
        {
            try { (await http.GetAsync($"http://{host}/install.ps3{remote}", ct)).Dispose(); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                throw new Ps3Exception(L.T("The PKG is on the PS3 ({0}) but webMAN didn't answer to install it ({1}). Install it from Package Manager > Install Package Files > Standard.", remote, e.Message));
            }
        }
        // the install takes a few seconds: wait for the game's EBOOT
        for (int i = 0; i < 90; i++)
        {
            await Task.Delay(1000, ct);
            if (await ftp.Size($"{game}/USRDIR/EBOOT.BIN") > 0)
            {
                await Task.Delay(1500, ct);			// (let the install finish its last files)
                if (removePkg) await ftp.Delete(remote);
                P(L.T("Installed"), 1.0);
                return Outcome.Installed;
            }
            P(L.T("Installing"), 0.85 + 0.14 * i / 90.0);
        }
        throw new Ps3Exception(L.T("webMAN was asked to install the PKG, but {0} didn't appear within 90 s. Check the PS3's screen; the PKG is at {1}.", game, remote));
    }
}
