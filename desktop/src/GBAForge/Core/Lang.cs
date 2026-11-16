// The app's words in the user's language (PS3 World's languages and file format).
//
// L.T("English text") gives the current language's version, or the English when there's none;
// L.T("{0} games", n) fills the placeholders after translating. The translations are
// lang/<code>.txt inside the exe: "English<TAB>translation" a line, "\n" a new line, "#" a
// comment. A translation whose {0} {1}... aren't the English's is left out (it would show the
// wrong values). The language is Windows' own unless one is picked in Settings.
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace GBAForge.Core;

public static partial class L
{
    public sealed record Language(string Code, string Native, string English);

    // PS3 World's sixteen, and Traditional Chinese
    public static readonly Language[] All =
    {
        new("en", "English", "English"), new("es", "Español", "Spanish"), new("pt", "Português", "Portuguese"),
        new("fr", "Français", "French"), new("de", "Deutsch", "German"), new("it", "Italiano", "Italian"),
        new("nl", "Nederlands", "Dutch"), new("pl", "Polski", "Polish"), new("tr", "Türkçe", "Turkish"),
        new("da", "Dansk", "Danish"), new("id", "Bahasa Indonesia", "Indonesian"), new("ar", "العربية", "Arabic"),
        new("ru", "Русский", "Russian"), new("zh", "中文 (简体)", "Chinese (Simplified)"),
        new("zh-Hant", "中文 (繁體)", "Chinese (Traditional)"), new("ja", "日本語", "Japanese"),
        new("ko", "한국어", "Korean"),
    };

    static Dictionary<string, string>? table;
    public static string Current { get; private set; } = "en";

    /// <summary>The current language reads right to left (Arabic): the window is laid out mirrored.</summary>
    public static bool Rtl => Current == "ar";

    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex Holes();

    static string Holes(string s) => string.Join(",", Holes().Matches(s).Select(m => m.Groups[1].Value).OrderBy(x => x));

    /// <summary>"auto" (or null): Windows' language if there's a translation, else English.</summary>
    public static void Use(string? code)
    {
        if (string.IsNullOrEmpty(code) || code == "auto") code = SystemLanguage();
        table = code == "en" ? null : Load(code);
        Current = table != null || code == "en" ? code : "en";
    }

    // Windows' display language. (Not CultureInfo: the app runs with invariant globalization, where
    // the culture is always the invariant one, so Automatic would always have been English.)
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern ushort GetUserDefaultUILanguage();

    public static string SystemLanguage()
    {
        int id, primary;
        try { id = GetUserDefaultUILanguage(); primary = id & 0x3FF; }
        catch (Exception) { return "en"; }		// (not Windows, or the call missing: English)
        // Chinese: Taiwan, Hong Kong, Macao (and plain Traditional) write it Traditional; the rest Simplified
        if (primary == 0x04 && id is 0x0404 or 0x0C04 or 0x1404 or 0x7C04) return "zh-Hant";
        string two = primary switch
        {
            0x0A => "es", 0x16 => "pt", 0x0C => "fr", 0x07 => "de", 0x10 => "it", 0x13 => "nl", 0x15 => "pl", 0x1F => "tr",
            0x06 => "da", 0x14 => "da",		// (Norwegian reads Danish best)
            0x21 => "id", 0x01 => "ar", 0x19 => "ru", 0x04 => "zh", 0x11 => "ja", 0x12 => "ko",
            _ => "en",
        };
        return All.Any(l => l.Code == two) ? two : "en";
    }

    static Dictionary<string, string>? Load(string code)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"lang.{code}.txt");
        if (s == null) return null;
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        using var r = new StreamReader(s);
        string? line;
        while ((line = r.ReadLine()) != null)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            int tab = line.IndexOf('\t');
            if (tab <= 0) continue;
            string en = line[..tab].Replace("\\n", "\n"), tx = line[(tab + 1)..].Replace("\\n", "\n");
            if (tx.Length > 0 && Holes(en) == Holes(tx)) d[en] = tx;
        }
        return d;
    }

    public static string T(string english) => table != null && table.TryGetValue(english, out var t) ? t : english;

    public static string T(string english, params object?[] args)
    {
        string f = T(english);
        try { return string.Format(CultureInfo.CurrentCulture, f, args); }
        catch (FormatException) { return string.Format(CultureInfo.CurrentCulture, english, args); }
    }

    /// <summary>The one or the other English by count, translated: L.N(n, "{0} game", "{0} games"); more values are {1}, {2}...</summary>
    public static string N(long n, string one, string many, params object?[] more) => T(n == 1 ? one : many, new object?[] { n }.Concat(more).ToArray());
}
