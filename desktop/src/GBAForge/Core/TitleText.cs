// A game's title, as the PS3 shows it: on the XMB (PARAM.SFO's TITLE) and in the launcher's pause menu.
//  - Characters that can't be in one: control characters (a tab, a line break: TITLE is one line, and
//    gbaforge.ini's title would end there), invisible formatting ones (zero-width spaces, right-to-left
//    overrides: what shows isn't what's there), and broken UTF-16 (half a surrogate pair).
//  - Characters the PS3 has no letter for: what its system fonts (/dev_flash/data/font, every SCE-PS3-*.TTF
//    of firmware 4.x) have no glyph for, so the XMB shows nothing there. The table below is those fonts'
//    coverage, as code point ranges (hex), made from their cmap tables; none of the fonts is included.
using System.Globalization;
using System.Text;

namespace GBAForge.Core;

public static class TitleText
{
    const string XmbRanges =
        "0-7F,A0-107,10C-113,116-11B,11E-11F,122-123,127-12B,12E-131,136-137,139-13E,141-148,14B-14D,150-15B,15E-165," +
        "168-16B,16E-173,178-17E,18F,192,1C0,1CD-1D4,1D6,1D8,1DA,1DC,1F9,1FD,218-21B,251,254,259-25C,261,275,283,28C," +
        "292,2C6-2C7,2C9-2CB,2D0,2D8-2DD,300-308,30A-30C,327-328,332,336,338,361,37A,384-38A,38C,38E-3A1,3A3-3CE," +
        "3D0-3D1,3D5,3DB,401-40C,40E-44F,451-45C,45E-45F,490-493,496-497,49A-49D,4A2-4A3,4AE-4B3,4B8-4BB,4C0,4D8-4D9," +
        "4E8-4E9,60C,61B,61F,621-63A,640-655,660-6ED,6F0-6FE,F00-F47,F49-F6A,F71-F8B,F90-F97,F99-FBC,FBE-FCC,FCF," +
        "1200-16A8,1800-180E,1810-1819,1820-1877,1880-18A9,1EBC-1EBD,2002-2003,2010-2016,2018-201A,201C-201E,2020-2022," +
        "2025-2026,2030,2032-2033,2035,2039-203C,203E,2044,2049,2070,2074-2079,2080-2089,20AC,20AF,20DD,2100,2103,2105," +
        "2109-210A,210F,2113,2116-2117,2121-2122,2126,212B,2135,2153-215E,2160-216B,2170-217B,217F,2190-2199,21C4-21C6," +
        "21CC,21D0,21D2,21D4,21E6-21E9,2200,2202-2203,2205-2208,220A-220B,220F,2211-2213,2215,2219-221A,221D-2220,2223," +
        "2225,2227-222E,2234-2237,223C-223D,2243,2248,224C,2252,2260-2261,2264-2267,226A-226B,226E-226F,2272-2273," +
        "2282-2283,2286-2287,2295-2299,229D-229E,22A0,22A5,22BF,22C5,22EE-22EF,2300,2307,2312,244A,2460-24EA,2500-254B," +
        "2550-2573,2581-258F,2593-2595,25A0-25A2,25AA-25AB,25B2-25B3,25B6-25B7,25BC-25BD,25C0-25C1,25C6-25C7,25C9-25CC," +
        "25CE-25CF,25E2-25E6,25EF,2600-2603,2605-2606,2609,260E,2612,261C-261F,2640,2642,2660-266F,2702,271A,2756," +
        "2776-277F,27A1,2E81,2E83-2E85,2E87-2E89,2E8B-2E90,2E92-2E99,2E9B,2E9F-2EA4,2EA6-2EAE,2EB1-2EB3,2EB6-2EB7,2EB9," +
        "2EBB-2EC4,2EC6,2ECA,2ECC-2ECD,2ECF,2ED1-2ED2,2ED6-2ED8,2EDD-2EDF,2EE4,2EE8-2EE9,2EEB,2EED,2EEF,2EF2-2EF3," +
        "2F00-2FD5,2FF0-2FFB,3000-3017,301C-3029,3030,3033-3036,303E,3041-3094,309B-309E,30A1-30FE,3105-312C,3131-318E," +
        "3190-319F,3200-321C,3220-3243,3260-327B,327F-32B0,32D0-32FE,3300-332B,332D-3357,3371,337B-337F,3385-3389," +
        "338D-3390,3396-3398,339B-33A6,33B0-33B3,33C2,33C4,33C8,33CA-33CE,33D1-33D2,33D4-33D5,33D7-33D8,33DA,3400-4DB5," +
        "4E00-9FA5,A000-A48C,A490-A4C6,AC00-D7A3,E0C9-E0FF,E180-E1FF,E280-E2FF,E380-E3A6,E400-E577,E78D-E796,E7C7-E7C8," +
        "E7E7-E7F3,E815-E864,F929,F92C,F979,F995,F9DC,F9E7,F9F1,FA0C-FA2D,FB00-FB04,FE30-FE44,FE49-FE52,FE54-FE57," +
        "FE59-FE66,FE68-FE6B,FF01-FF5E,FF61-FF9F,FFE0-FFE6,FFE8";

    static readonly (int From, int To)[] xmb = XmbRanges.Split(',').Select(r =>
    {
        int dash = r.IndexOf('-');
        int a = int.Parse(dash < 0 ? r : r[..dash], NumberStyles.HexNumber);
        return (a, dash < 0 ? a : int.Parse(r[(dash + 1)..], NumberStyles.HexNumber));
    }).ToArray();

    /// <summary>The PS3's fonts have a letter for this code point.</summary>
    public static bool OnXmb(int cp)
    {
        int lo = 0, hi = xmb.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (cp < xmb[mid].From) hi = mid - 1;
            else if (cp > xmb[mid].To) lo = mid + 1;
            else return true;
        }
        return false;
    }

    static string Name(int cp) => cp switch
    {
        0x09 => L.T("a tab"),
        0x0A or 0x0D or 0x85 or 0x2028 or 0x2029 => L.T("a line break"),
        _ => L.T("an invisible character"),
    };

    /// <summary>Why the title can't be used (its first character that can't be in one), or null.</summary>
    public static string? Problem(string title)
    {
        for (int i = 0; i < title.Length; i++)
        {
            char c = title[i];
            if (char.IsHighSurrogate(c) && i + 1 < title.Length && char.IsLowSurrogate(title[i + 1])) { i++; continue; }
            if (char.IsSurrogate(c))
                return L.T("The title has a broken character in it (U+{0:X4}): type that part again.", (int)c);
            var cat = char.GetUnicodeCategory(c);
            if (char.IsControl(c) || cat == UnicodeCategory.Format || cat is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                return L.T("The title has {0} in it (U+{1:X4}), which a PS3 title can't have: take it out.", Name(c), (int)c);
        }
        return null;
    }

    /// <summary>The characters of the title the PS3 has no letter for (each once, in order): shown as nothing.</summary>
    public static List<string> NotOnXmb(string title)
    {
        var missing = new List<string>();
        foreach (var r in title.EnumerateRunes())
        {
            if (Rune.IsControl(r) || OnXmb(r.Value)) continue;
            string s = r.ToString();
            if (!missing.Contains(s)) missing.Add(s);
        }
        return missing;
    }
}
