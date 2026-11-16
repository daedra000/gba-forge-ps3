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
    /// <summary>Its header isn't a licensed cartridge's: made by a hobbyist (or an unlicensed publisher). Why, in HomebrewWhy.</summary>
    public bool Homebrew { get; private init; }
    public string HomebrewWhy { get; private init; } = "";
    /// <summary>A GBA multiboot program (.mb): run from the GBA's 256 KB of RAM, as a link cable sent them. mGBA runs it as such.</summary>
    public bool Multiboot { get; private init; }
    public string Platform { get; private init; } = "GBA";     // "GBA", "GB" or "GBC"
    /// <summary>Its name in the PKG's USRDIR (gbaforge.ini's [game] rom): rom.gba, rom.gb or rom.gbc.</summary>
    public string RomFileName => Platform switch { "GB" => "rom.gb", "GBC" => "rom.gbc", _ => "rom.gba" };
    /// <summary>The game code as the cartridge label prints it: AGB-AXVE, CGB-BXTJ.</summary>
    public string FullGameCode => GameCode.Length == 0 ? "" : (Platform == "GBA" ? "AGB-" : "CGB-") + GameCode;
    public const int GbMaxSize = 8 * 1024 * 1024;
    public List<string> Warnings { get; } = new();

    /// <summary>Reads and checks a ROM. Throws RomException with a readable reason when it isn't usable.</summary>
    public static RomInfo Load(string path) => Load(path, out _);

    /// <summary>Load, and the bytes it checked: what's packed is what was checked, even if the file changes after.</summary>
    public static RomInfo Load(string path, out byte[] data)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new RomException(L.T("{0}: the file isn't there.", fi.Name));
        if (fi.Length < MinSize) throw new RomException(L.T("{0}: {1} bytes is too small for a GBA ROM (bad header).", fi.Name, fi.Length));
        if (fi.Length > MaxSize) throw new RomException(L.T("{0}: {1:0.#} MB is bigger than a GBA cartridge (32 MB).", fi.Name, fi.Length / 1048576.0));
        data = File.ReadAllBytes(path);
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
        // mGBA's test, exactly (GBAIsROM): what it won't run is refused here, not on the PS3. The entry point is
        // an ARM branch (0xEA in its top byte); 0xB2 is 0x96, or the header is blank (a homebrew ROM never fixed)
        bool blank = Enumerable.Range(4, 0x9C).All(i => data[i] == 0);
        if (data[3] != 0xEA || (data[0xB2] != 0x96 && !blank))
            throw new RomException(L.T("{0}: bad ROM header (no ARM entry branch, byte 0xB2 isn't 0x96). Not a GBA ROM?", name));
        // (a GBA BIOS starts with seven short branches, its exception vectors: mGBA won't take it as a game)
        if (Enumerable.Range(0, 7).All(v => data[4 * v + 3] == 0xEA && data[4 * v + 2] == 0))
            throw new RomException(L.T("{0} is a GBA BIOS, not a game. To use your own BIOS, see Your own BIOS in the install guide.", name));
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
            Multiboot = IsMultiboot(data),
            Homebrew = GbaHomebrew(data, blank, ext, out string why),
            HomebrewWhy = why,
        };
        if (ext == ".mb" && !info.Multiboot) info.Warnings.Add(L.T("It's named as a multiboot program, but the emulator will run it as a cartridge ROM."));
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
            Homebrew = GbHomebrew(data, out string why),
            HomebrewWhy = why,
        };
        if (!info.ChecksumOk) info.Warnings.Add(L.T("Header checksum is {0:X2}, expected {1:X2} (a bad dump or a homebrew ROM).", data[0x14D], chk));
        if (data.Length < 0x8000 || (data.Length & (data.Length - 1)) != 0) info.Warnings.Add(L.T("The size isn't a usual cartridge size (trimmed or padded dump?)."));
        return info;
    }

    static bool Code(byte[] d, int off, int len, bool firstLetter = false) =>
        Enumerable.Range(off, len).All(i => d[i] is (>= (byte)'A' and <= (byte)'Z') or (>= (byte)'0' and <= (byte)'9'))
        && (!firstLetter || d[off] is >= (byte)'A' and <= (byte)'Z');

    // a multiboot image, by mGBA's own test (GBAIsMB), which is what the PS3 runs it by: the name doesn't
    // count, only what's in it. No bigger than the GBA's 256 KB of RAM, and either a forward branch at
    // 0xC0 (the multiboot entry) that isn't one of the two a cartridge's start-up code has there, or, after
    // a branch of 24 or another instruction, the code that follows referring to RAM rather than the cartridge
    internal static bool IsMultiboot(byte[] d)
    {
        const uint Wram = 0x02000000, Cart = 0x08000000;
        if (d.Length > 0x40000 || d.Length < 0xC4) return false;
        uint Word(long at) => BitConverter.ToUInt32(d, (int)at);
        uint op = Word(0xC0);
        if ((op & 0x0F000000) == 0x0A000000)		// B (any condition; BL is another kind of branch)
        {
            int imm = (int)(op << 8) >> 6;
            if (imm <= 0 || imm == 28) return false;
            if (imm != 24) return true;
        }
        // (as mGBA reads it: after an LDR it goes back to that LDR's own address, so from then on its pc is
        // a word ahead of what it reads)
        long pos = 0xC4, pc = 0xC0;
        int wramAddrs = 0, wramLoads = 0, romAddrs = 0, romLoads = 0;
        for (int i = 0; i < 128; i++)
        {
            if (pos + 4 > d.Length) break;
            op = Word(pos);
            pos += 4;
            pc += 4;
            if ((op & ~0x1FFFFu) == Wram) wramAddrs++;
            if ((op & ~0x1FFFFu) == Cart) romAddrs++;
            if (!LdrFromPc(op, out uint offset, out bool subtract)) continue;
            long at = ((subtract ? (uint)(pc + 8) - offset : (uint)(pc + 8) + offset)) & 0xFFFFFFFFL;
            if (at + 4 > d.Length) break;
            uint value = Word(at);
            pos = pc;
            if ((value & ~0x1FFFFu) == Wram) wramLoads++;
            if ((value & ~0x1FFFFu) == Cart) romLoads++;
        }
        if (romLoads + romAddrs >= 2) return false;
        return wramLoads + wramAddrs > 0;
    }

    // an ARM load (LDR, LDRB, LDRT, LDRBT, LDRH, LDRSB, LDRSH) from the pc plus or minus a constant
    static bool LdrFromPc(uint op, out uint offset, out bool subtract)
    {
        offset = 0;
        subtract = (op & (1u << 23)) == 0;
        bool load = (op & (1u << 20)) != 0, fromPc = ((op >> 16) & 0xF) == 15;
        if (!load || !fromPc) return false;
        if ((op & 0x0C000000) == 0x04000000)		// LDR / LDRB / LDRT / LDRBT
        {
            if ((op & (1u << 25)) != 0) return false;		// (a register offset)
            offset = op & 0xFFF;
            return true;
        }
        if ((op & 0x0E000090) == 0x00000090 && (op & 0x60) != 0)		// LDRH / LDRSB / LDRSH
        {
            if ((op & (1u << 22)) == 0) return false;		// (a register offset)
            offset = (op & 0xF) | ((op & 0xF00) >> 4);
            return true;
        }
        return false;
    }

    // a licensed GBA cartridge's header has a 4-character game code (a letter first, then letters or digits,
    // e.g. BPEE) and a 2-character maker code (01 Nintendo, 08 Capcom...), never 00. Hobbyists' tools leave
    // them blank or zeros ("0000", "00"), or the header's empty; a multiboot program is homebrew too
    static bool GbaHomebrew(byte[] d, bool blank, string ext, out string why)
    {
        why = "";
        if (blank) why = L.T("its header has no Nintendo logo (mGBA runs it, though a real GBA wouldn't)");
        else if (IsMultiboot(d)) why = L.T("it's a multiboot program");
        else if (!Code(d, 0xAC, 4, firstLetter: true)) why = L.T("it has no game code");
        else if (!Code(d, 0xB0, 2) || (d[0xB0] == '0' && d[0xB1] == '0')) why = L.T("it has no maker code");
        return why.Length > 0;
    }

    // a licensed Game Boy cartridge names its publisher: the old licensee byte (0x01 Nintendo...), or 0x33 and
    // two characters at 0x144 (01, 08...). Homebrew leaves it 0x00 (or 0x33 and "00"); Sachen's logo is unlicensed
    static bool GbHomebrew(byte[] d, out string why)
    {
        why = "";
        if (d[0x104] == 0x7C) why = L.T("it has Sachen's logo, not Nintendo's (unlicensed)");
        else if (d[0x14B] == 0x00) why = L.T("it has no maker code");
        else if (d[0x14B] == 0x33 && (!Code(d, 0x144, 2) || (d[0x144] == '0' && d[0x145] == '0'))) why = L.T("it has no maker code");
        return why.Length > 0;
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
