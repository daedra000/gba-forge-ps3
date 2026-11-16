// PARAM.SFO, written as PSL1GHT's sfo.py writes it (the same keys, order, alignment), with the
// values of launcher/pkg/sfo.xml. One difference: a value's length is its UTF-8 byte count (sfo.py
// counts characters, which is wrong for titles with accents).
using System.Buffers.Binary;
using System.Text;

namespace GBAForge.Core;

public static class Sfo
{
    public const int TitleMaxBytes = 127;   // TITLE is padded to 0x80 with its NUL

    public const string License = "This application was created with the official non-official SDK called psl1ght, for more information visit http://www.psl1ght.com/ . This is in no way associated with Sony Computer Entertainment Inc., please do not contact them for help, they will not be able to provide it.";

    /// <summary>The keys in sfo.xml's order. Strings are string, numbers are int.</summary>
    public static List<(string Key, object Value)> Values(string title, string titleId) => new()
    {
        ("APP_VER", "01.00"),
        ("ATTRIBUTE", 0),
        ("BOOTABLE", 1),
        ("CATEGORY", "HG"),
        ("LICENSE", License),
        ("PARENTAL_LEVEL", 0),
        ("PS3_SYSTEM_VER", "01.8000"),
        ("RESOLUTION", 63),
        ("SOUND_FORMAT", 1),   // stereo PCM only (see docs/INTERFACE.md)
        ("TITLE", title),
        ("TITLE_ID", titleId),
        ("VERSION", "01.00"),
    };

    static int Align(int n, int a) => (n + a - 1) & ~(a - 1);

    static int Alignment(string key) => key switch
    {
        "TITLE" => 0x80,
        "LICENSE" => 0x200,
        "TITLE_ID" => 0x10,
        _ => 4,
    };

    public static byte[] Build(string title, string titleId) => Build(Values(title, titleId));

    public static byte[] Build(List<(string Key, object Value)> kvs)
    {
        const int headerSize = 0x14;
        var entries = new List<(int keyOff, byte type, int len, int padded, int valueOff)>();
        int keyOff = 0, valueOff = 0;
        foreach (var (k, v) in kvs)
        {
            int len, padded;
            byte type;
            if (v is int) { type = 4; len = 4; padded = 4; }
            else
            {
                type = 2;
                len = Encoding.UTF8.GetByteCount((string)v) + 1;
                padded = Align(len, Alignment(k));
            }
            entries.Add((keyOff, type, len, padded, valueOff));
            keyOff += k.Length + 1;
            valueOff += padded;
        }
        int keyTable = headerSize + 0x10 * kvs.Count;
        int valueTable = Align(keyTable + keyOff, 4);
        var buf = new byte[valueTable + valueOff];
        var s = buf.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(s[0..], 0x46535000);   // "\0PSF"
        BinaryPrimitives.WriteUInt32LittleEndian(s[4..], 0x00000101);
        BinaryPrimitives.WriteUInt32LittleEndian(s[8..], (uint)keyTable);
        BinaryPrimitives.WriteUInt32LittleEndian(s[12..], (uint)valueTable);
        BinaryPrimitives.WriteUInt32LittleEndian(s[16..], (uint)kvs.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var es = s[(headerSize + 0x10 * i)..];
            BinaryPrimitives.WriteUInt16LittleEndian(es[0..], (ushort)e.keyOff);
            es[2] = 4;
            es[3] = e.type;
            BinaryPrimitives.WriteUInt32LittleEndian(es[4..], (uint)e.len);
            BinaryPrimitives.WriteUInt32LittleEndian(es[8..], (uint)e.padded);
            BinaryPrimitives.WriteUInt32LittleEndian(es[12..], (uint)e.valueOff);
        }
        int p = keyTable;
        foreach (var (k, _) in kvs) { Encoding.ASCII.GetBytes(k).CopyTo(buf, p); p += k.Length + 1; }
        for (int i = 0; i < kvs.Count; i++)
        {
            var v = kvs[i].Value;
            int at = valueTable + entries[i].valueOff;
            if (v is int n) BinaryPrimitives.WriteUInt32LittleEndian(s[at..], (uint)n);
            else Encoding.UTF8.GetBytes((string)v).CopyTo(buf, at);
        }
        return buf;
    }
}
