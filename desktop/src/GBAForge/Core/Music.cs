// XMB music: SND0.AT3 in the game's folder plays while its icon is highlighted. The PS3 takes
// ATRAC3 or ATRAC3plus in a RIFF/WAVE file (48 kHz). This checks a file really is one.
using System.Buffers.Binary;
using System.Text;

namespace GBAForge.Core;

public static class Music
{
    // ATRAC3plus's WAVE_FORMAT_EXTENSIBLE sub-format {E923AABF-CB58-4471-A119-FFFA01E4CE62}, as stored
    static readonly byte[] Atrac3PlusGuid = { 0xBF, 0xAA, 0x23, 0xE9, 0x58, 0xCB, 0x71, 0x44, 0xA1, 0x19, 0xFF, 0xFA, 0x01, 0xE4, 0xCE, 0x62 };

    public const long WarnBytes = 2 * 1024 * 1024;

    /// <summary>The file's bytes if it's ATRAC3/ATRAC3plus .at3; MusicException with what it is otherwise.</summary>
    public static byte[] Load(string path, List<string> warnings)
    {
        string name = Path.GetFileName(path);
        byte[] d;
        try { d = File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new MusicException(L.T("{0} can't be read ({1}).", name, e.Message)); }
        string kind = Describe(d, out int rate);
        if (kind != "ATRAC3" && kind != "ATRAC3plus")
            throw new MusicException(L.T("{0} is {1}, not ATRAC3: the PS3 only plays .at3 (ATRAC3 / ATRAC3plus) as XMB music.", name, kind));
        if (rate != 48000) warnings.Add(L.T("{0} is {1} Hz: the PS3 plays SND0 at 48000 Hz, so it will sound too fast or slow.", name, rate));
        if (d.Length > WarnBytes) warnings.Add(L.T("{0} is {1:0.0} MB: XMB music is usually a short loop under 1 MB.", name, d.Length / 1048576.0));
        return d;
    }

    /// <summary>What a RIFF/WAVE file holds ("ATRAC3", "ATRAC3plus", "PCM WAV": format names, as they are; anything else in words, translated), and its sample rate.</summary>
    public static string Describe(byte[] d, out int sampleRate)
    {
        sampleRate = 0;
        if (d.Length >= 3 && d[0] == 'I' && d[1] == 'D' && d[2] == '3' || d.Length >= 2 && d[0] == 0xFF && (d[1] & 0xE0) == 0xE0) return L.T("an MP3");
        if (d.Length < 12 || Encoding.ASCII.GetString(d, 0, 4) != "RIFF" || Encoding.ASCII.GetString(d, 8, 4) != "WAVE") return L.T("not a RIFF/WAVE file");
        int p = 12;
        while (p + 8 <= d.Length)
        {
            string id = Encoding.ASCII.GetString(d, p, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(p + 4));
            if (size < 0 || p + 8L + size > d.Length) break;		// (in 64 bits: a size near 2 GB doesn't wrap past the check)
            if (id == "fmt " && size >= 16)
            {
                var f = d.AsSpan(p + 8, size);
                ushort tag = BinaryPrimitives.ReadUInt16LittleEndian(f);
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(f[4..]);
                if (tag == 0x0270) return "ATRAC3";
                if (tag == 0xFFFE && size >= 40 && f.Slice(24, 16).SequenceEqual(Atrac3PlusGuid)) return "ATRAC3plus";
                if (tag == 1) return "PCM WAV";
                return L.T("a WAV of format 0x{0:X4}", tag);
            }
            p += 8 + size + (size & 1);
        }
        return L.T("a WAV without a format");
    }
}

public sealed class MusicException : Exception
{
    public MusicException(string message) : base(message) { }
}
