// RomInfo: what a ROM's header says, and whether it looks like one: a GBA game (.gba), or a Game Boy
// or Game Boy Color one (.gb, .gbc), which the PS3 launcher's mGBA runs too.
// GBA: the Nintendo logo is neither stored nor compared: the checks are the fixed byte at 0xB2 and the
// complement checksum at 0xBD. Game Boy: only the four bytes of the logo mGBA itself looks at to tell a
// Game Boy ROM from others (src/gb/gb.c, GBIsROM), and the header checksum at 0x14D.
using System.Text;

namespace GBAForge.Core;

public sealed class RomInfo
{
    public const int MinSize = 0xC0;
    public const int MaxSize = 32 * 1024 * 1024;

    public string Path { get; private init; } = "";
    public long Size { get; private init; }
    public uint Crc32 { get; private init; }
    public string InternalTitle { get; private init; } = "";   // 0xA0, 12 bytes
    public string GameCode { get; private init; } = "";        // 0xAC, 4 bytes (e.g. AXVE)
    public string MakerCode { get; private init; } = "";       // 0xB0, 2 bytes
    public int Version { get; private init; }                  // 0xBC
    public bool ChecksumOk { get; private init; }
    public string Platform { get; private init; } = "GBA";     // "GBA", "GB" or "GBC"
    /// <summary>Its name in the PKG's USRDIR (gbaforge.ini's [game] rom): rom.gba, rom.gb or rom.gbc.</summary>
    public string RomFileName => Platform switch { "GB" => "rom.gb", "GBC" => "rom.gbc", _ => "rom.gba" };
    /// <summary>The game code as the cartridge label prints it: AGB-AXVE, CGB-BXTJ.</summary>
    public string FullGameCode => GameCode.Length == 0 ? "" : (Platform == "GBA" ? "AGB-" : "CGB-") + GameCode;
    public const int GbMaxSize = 8 * 1024 * 1024;
    public List<string> Warnings { get; } = new();

    /// <summary>Reads and checks a ROM. Throws RomException with a readable reason when it isn't usable.</summary>
    public static RomInfo Load(string path)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new RomException(L.T("{0}: the file isn't there.", fi.Name));
        if (fi.Length < MinSize) throw new RomException(L.T("{0}: {1} bytes is too small for a GBA ROM (bad header).", fi.Name, fi.Length));
        if (fi.Length > MaxSize) throw new RomException(L.T("{0}: {1:0.#} MB is bigger than a GBA cartridge (32 MB).", fi.Name, fi.Length / 1048576.0));
        byte[] data = File.ReadAllBytes(path);
        return Parse(data, path);
    }

    // mGBA's test for a Game Boy ROM: these at 0x104 (Nintendo's logo, or Sachen's)
    static bool IsGameBoy(byte[] d) => d.Length >= 0x150
        && ((d[0x104] == 0xCE && d[0x105] == 0xED && d[0x106] == 0x66 && d[0x107] == 0x66)
         || (d[0x104] == 0x7C && d[0x105] == 0xE7 && d[0x106] == 0xC0 && d[0x107] == 0x00));

    public static RomInfo Parse(byte[] data, string path)
    {
        string name = System.IO.Path.GetFileName(path);
        string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (IsGameBoy(data)) return ParseGameBoy(data, path, name);
        if (ext is ".gb" or ".gbc")
            throw new RomException(L.T("{0}: not a Game Boy ROM the emulator recognises (its header isn't one).", name));
        if (data.Length < MinSize) throw new RomException(L.T("{0}: too small for a GBA ROM (bad header).", name));
        // the entry point is an ARM branch (0xEA in its top byte); 0xB2 is always 0x96
        if (data[3] != 0xEA && data[0xB2] != 0x96)
            throw new RomException(L.T("{0}: bad ROM header (no ARM entry branch, byte 0xB2 isn't 0x96). Not a GBA ROM?", name));
        int chk = 0;
        for (int i = 0xA0; i <= 0xBC; i++) chk -= data[i];
        chk = (chk - 0x19) & 0xFF;
        var info = new RomInfo
        {
            Path = path,
            Size = data.Length,
            Crc32 = Core.Crc32.Compute(data),
            InternalTitle = Ascii(data, 0xA0, 12),
            GameCode = Ascii(data, 0xAC, 4),
            MakerCode = Ascii(data, 0xB0, 2),
            Version = data[0xBC],
            ChecksumOk = chk == data[0xBD],
        };
        if (data[0xB2] != 0x96) info.Warnings.Add(L.T("Byte 0xB2 isn't 0x96 (an unusual header; mGBA may still run it)."));
        if (!info.ChecksumOk) info.Warnings.Add(L.T("Header checksum is {0:X2}, expected {1:X2} (a bad dump or a homebrew ROM).", data[0xBD], chk));
        if (data.Length % 0x10000 != 0 && data.Length > 0x100000) info.Warnings.Add(L.T("The size isn't a usual cartridge size (trimmed or padded dump?)."));
        return info;
    }

    static RomInfo ParseGameBoy(byte[] data, string path, string name)
    {
        if (data.Length > GbMaxSize) throw new RomException(L.T("{0}: {1:0.#} MB is bigger than a Game Boy cartridge (8 MB).", name, data.Length / 1048576.0));
        bool color = (data[0x143] & 0x80) != 0;
        // a Game Boy Color game's title is 11 letters, then its 4-letter code (where it has one)
        bool coded = color && Enumerable.Range(0x13F, 4).All(i => data[i] is (>= (byte)'A' and <= (byte)'Z') or (>= (byte)'0' and <= (byte)'9'));
        int chk = 0;
        for (int i = 0x134; i <= 0x14C; i++) chk = chk - data[i] - 1;
        chk &= 0xFF;
        var info = new RomInfo
        {
            Path = path,
            Size = data.Length,
            Crc32 = Core.Crc32.Compute(data),
            Platform = color ? "GBC" : "GB",
            InternalTitle = Ascii(data, 0x134, coded ? 11 : color ? 15 : 16),
            GameCode = coded ? Ascii(data, 0x13F, 4) : "",
            MakerCode = data[0x14B] == 0x33 ? Ascii(data, 0x144, 2) : data[0x14B].ToString("X2"),
            Version = data[0x14C],
            ChecksumOk = chk == data[0x14D],
        };
        if (!info.ChecksumOk) info.Warnings.Add(L.T("Header checksum is {0:X2}, expected {1:X2} (a bad dump or a homebrew ROM).", data[0x14D], chk));
        if (data.Length < 0x8000 || (data.Length & (data.Length - 1)) != 0) info.Warnings.Add(L.T("The size isn't a usual cartridge size (trimmed or padded dump?)."));
        return info;
    }

    static string Ascii(byte[] d, int off, int len)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < len; i++)
        {
            byte b = d[off + i];
            if (b == 0) break;
            sb.Append(b >= 0x20 && b < 0x7F ? (char)b : '?');
        }
        return sb.ToString().Trim();
    }

    /// <summary>A display title from the internal one ("POKEMON EMER" → "Pokemon Emer").</summary>
    public string SuggestedTitle()
    {
        string t = InternalTitle.Length > 0 ? InternalTitle : System.IO.Path.GetFileNameWithoutExtension(Path);
        if (InternalTitle.Length == 0) return t;
        var words = t.ToLowerInvariant().Split(new[] { ' ', '_' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        // many headers end in the platform's code ("THE URBZ AGB"): not part of the name
        while (words.Count > 1 && words[^1] is "agb" or "gba" or "dmg" or "cgb") words.RemoveAt(words.Count - 1);
        return string.Join(' ', words.Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
    }
}

public sealed class RomException : Exception
{
    public RomException(string message) : base(message) { }
}
