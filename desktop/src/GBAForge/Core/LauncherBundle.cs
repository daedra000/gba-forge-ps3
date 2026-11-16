// The prebuilt PS3 launcher next to the exe: launcher/EBOOT.BIN, launcher/launcher.json and
// launcher/LICENSES/ (copied into every PKG's USRDIR). Checked before anything is built.
using System.Security.Cryptography;
using System.Text.Json;

namespace GBAForge.Core;

public sealed class LauncherBundle
{
    public const int InterfaceFormat = 1;

    public string Folder { get; private init; } = "";
    public string Version { get; private init; } = "";
    public byte[] Eboot { get; private init; } = Array.Empty<byte>();
    public SortedDictionary<string, byte[]> Licenses { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, byte[]> Fonts { get; } = new(StringComparer.Ordinal);		// USRDIR/fonts: the launcher's text in every language

    sealed class Manifest
    {
        public string? launcher_version { get; set; }
        public int interface_format { get; set; }
        public string? eboot_sha1 { get; set; }
    }

    public static string DefaultFolder() => Path.Combine(AppContext.BaseDirectory, "launcher");

    /// <summary>Loads and checks the launcher. Throws LauncherException with what's wrong and how to fix it.</summary>
    public static LauncherBundle Load(string folder)
    {
        string eboot = Path.Combine(folder, "EBOOT.BIN"), json = Path.Combine(folder, "launcher.json");
        if (!Directory.Exists(folder) || !File.Exists(eboot))
            throw new LauncherException(L.T("The PS3 launcher is missing: {0} isn't there. Keep the launcher folder from the GBA Forge for PS3 zip next to GBAForgeForPS3.exe.", eboot));
        if (!File.Exists(json))
            throw new LauncherException(L.T("The PS3 launcher's launcher.json is missing from {0}. Unpack the GBA Forge for PS3 zip again.", folder));
        Manifest m;
        try { m = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(json)) ?? new Manifest(); }
        catch (Exception e) { throw new LauncherException(L.T("launcher.json can't be read ({0}).", e.Message)); }
        if (m.interface_format != InterfaceFormat)
            throw new LauncherException(L.T("The PS3 launcher is interface format {0}; this GBA Forge for PS3 writes format {1}. Use the launcher folder that came with this GBA Forge for PS3.", m.interface_format, InterfaceFormat));
        byte[] data = File.ReadAllBytes(eboot);
        string sha = Convert.ToHexString(SHA1.HashData(data));
        if (!string.Equals(sha, m.eboot_sha1, StringComparison.OrdinalIgnoreCase))
            throw new LauncherException(L.T("The PS3 launcher's EBOOT.BIN doesn't match launcher.json (damaged or swapped). Unpack the GBA Forge for PS3 zip again."));
        var b = new LauncherBundle { Folder = folder, Version = m.launcher_version ?? "?", Eboot = data };
        string lic = Path.Combine(folder, "LICENSES");
        if (!Directory.Exists(lic) || !File.Exists(Path.Combine(lic, "mGBA-MPL-2.0.txt")) || !File.Exists(Path.Combine(lic, "SOURCE-OFFER.txt")))
            throw new LauncherException(L.T("The launcher's LICENSES folder is incomplete ({0}): every PKG must carry mGBA's licence and the source offer.", lic));
        foreach (var f in Directory.GetFiles(lic).OrderBy(f => f, StringComparer.Ordinal))
            b.Licenses[Path.GetFileName(f)] = File.ReadAllBytes(f);
        string fonts = Path.Combine(folder, "fonts");
        if (!File.Exists(Path.Combine(fonts, "DejaVuSans.ttf")))
            throw new LauncherException(L.T("The launcher's fonts folder is missing ({0}): the PS3 menus need it. Unpack the GBA Forge for PS3 zip again.", fonts));
        foreach (var f in Directory.GetFiles(fonts).OrderBy(f => f, StringComparer.Ordinal))
            b.Fonts[Path.GetFileName(f)] = File.ReadAllBytes(f);
        return b;
    }
}

public sealed class LauncherException : Exception
{
    public LauncherException(string message) : base(message) { }
}
