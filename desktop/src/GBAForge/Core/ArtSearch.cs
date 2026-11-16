// Finding art for a game online, for its icon (ICON0) and background (PIC1):
//  - libretro's thumbnails (thumbnails.libretro.com, the ones RetroArch shows): box art, title screens and
//    screenshots, named after the No-Intro catalogue (libretro-database's .dat for GBA, Game Boy, Game Boy
//    Color). The ROM is found in it by its CRC32 (exactly), by its game code (a ROM hack keeps the game's),
//    then by the words searched for. No account needed.
//  - SteamGridDB (steamgriddb.com), with the user's own free API key (Settings): logos (transparent: the
//    XMB draws the icon over its background) and wide grids for the icon, 1920-wide heroes for the background.
// What's picked is downloaded into "Art cache" next to the app and used like a chosen file. Only the words
// searched for (the game's title) and the ROM's CRC32 / game code are sent: nothing about the user.
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GBAForge.Core;

public sealed record ArtResult(string Source, string Kind, string Game, string ThumbUrl, string Url, string? AltUrl = null);

public sealed record DatGame(string Name, uint Crc32, string Serial);

public static partial class ArtSearch
{
    public static string DatBase = "https://raw.githubusercontent.com/libretro/libretro-database/master/metadat/no-intro/";
    public static string ThumbBase = "https://thumbnails.libretro.com/";
    public static string GridBase = "https://www.steamgriddb.com/api/v2/";

    static readonly Lazy<HttpClient> http = new(() =>
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GBAForgeForPS3", typeof(ArtSearch).Assembly.GetName().Version?.ToString(3) ?? "1"));
        return h;
    });
    public static HttpClient Http => http.Value;

    public static string CacheFolder() => PackJob.FolderBesideApp("Art cache");

    /// <summary>libretro's name for a ROM's system (the .dat's and the thumbnails' folder).</summary>
    public static string SystemName(string platform) => platform switch
    {
        "GB" => "Nintendo - Game Boy",
        "GBC" => "Nintendo - Game Boy Color",
        _ => "Nintendo - Game Boy Advance",
    };

    // ---------------------------------------------------------------- the No-Intro catalogue

    [GeneratedRegex("""^\s*name\s+"((?:[^"\\]|\\.)*)"\s*$""")]
    private static partial Regex GameName();
    [GeneratedRegex("""\bcrc\s+([0-9A-Fa-f]{8})\b""")]
    private static partial Regex RomCrc();
    [GeneratedRegex("""\bserial\s+"([^"]*)"\s""")]
    private static partial Regex RomSerial();

    /// <summary>A clrmamepro .dat's games: name, the ROM's CRC32 and serial (the game code).</summary>
    public static List<DatGame> ParseDat(string text)
    {
        var games = new List<DatGame>();
        string? name = null;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            var n = GameName().Match(line);
            if (n.Success) { name = n.Groups[1].Value.Replace("\\\"", "\""); continue; }
            if (name == null || !line.TrimStart().StartsWith("rom (")) continue;
            var c = RomCrc().Match(line);
            if (!c.Success) continue;
            var s = RomSerial().Match(line);
            games.Add(new DatGame(name, Convert.ToUInt32(c.Groups[1].Value, 16), s.Success ? s.Groups[1].Value : ""));
            name = null;
        }
        return games;
    }

    /// <summary>The catalogue for a system: from the cache if it's under 30 days old, else downloaded.</summary>
    public static async Task<List<DatGame>> Dat(string platform, CancellationToken ct = default)
    {
        string system = SystemName(platform);
        string file = Path.Combine(CacheFolder(), system + ".dat");
        if (!File.Exists(file) || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(30))
        {
            try
            {
                string text = await Http.GetStringAsync(DatBase + Uri.EscapeDataString(system) + ".dat", ct);
                Directory.CreateDirectory(CacheFolder());
                // (written beside it, then moved over it: one cut off half way never passes for a whole catalogue)
                string part = file + ".part";
                await File.WriteAllTextAsync(part, text, ct);
                File.Move(part, file, true);
            }
            // (offline, or too slow: last month's will do)
            catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException && File.Exists(file)) { }
        }
        return ParseDat(await File.ReadAllTextAsync(file, ct));
    }

    // accented Latin letters and their plain ones (the app runs with invariant globalization, where
    // string.Normalize doesn't take accents apart: "Pokémon" has to match "Pokemon" all the same)
    const string Accented = "ÀÁÂÃÄÅàáâãäåĀāĂăĄąÇçĆćČčĎďĐđÈÉÊËèéêëĒēĖėĘęĚěÌÍÎÏìíîïĪīĮįİıŁłÑñŃńŇňÒÓÔÕÖØòóôõöøŌōŐőŘřŚśŠšŞşŤťÙÚÛÜùúûüŪūŮůŰűÝýÿŸŹźŻżŽž";
    const string Plain    = "AAAAAAaaaaaaAaAaAaCcCcCcDdDdEEEEeeeeEeEeEeEeIIIIiiiiIiIiIiLlNnNnNnOOOOOOooooooOoOoRrSsSsSsTtUUUUuuuuUuUuUuYyyYZzZzZz";

    static string Fold(string s)
    {
        var sb = new StringBuilder();
        foreach (char raw in s)
        {
            int a = Accented.IndexOf(raw);
            char ch = a >= 0 ? Plain[a] : raw;
            if (ch is 'ß') sb.Append("ss");
            else if (ch is 'æ' or 'Æ') sb.Append("ae");
            else if (ch is 'œ' or 'Œ') sb.Append("oe");
            else if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            else if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
        }
        return sb.ToString().Trim();
    }

    /// <summary>The catalogue's names for a ROM, best first: its CRC32 (exactly this ROM), its game code (the same
    /// game: a hack or another revision), then the games whose names have every word searched for. At most max.</summary>
    public static List<string> Match(List<DatGame> dat, uint crc, string gameCode, string query, int max = 8)
    {
        var names = new List<string>();
        void Add(string n) { if (!names.Contains(n)) names.Add(n); }
        foreach (var g in dat.Where(g => g.Crc32 == crc)) Add(g.Name);
        if (gameCode.Length == 4) foreach (var g in dat.Where(g => g.Serial.Equals(gameCode, StringComparison.OrdinalIgnoreCase))) Add(g.Name);
        var words = Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 1 || char.IsDigit(w[0])).ToArray();
        if (words.Length > 0)
            foreach (var g in dat.Where(g => { string f = " " + Fold(g.Name) + " "; return words.All(w => f.Contains(" " + w)); })
                                 .OrderBy(g => g.Name.Length))
                Add(g.Name);
        return names.Take(max).ToList();
    }

    /// <summary>A name as libretro's thumbnail files have it: &amp;*/:`&lt;&gt;?\| are _.</summary>
    public static string ThumbFileName(string name)
    {
        var sb = new StringBuilder(name);
        foreach (char ch in "&*/:`<>?\\|") sb.Replace(ch, '_');
        return sb.ToString();
    }

    [GeneratedRegex(@"\s*\((?:Rev [^)]*|v\d[^)]*|Beta[^)]*|Proto[^)]*)\)")]
    private static partial Regex Revision();

    /// <summary>libretro's box art, title screen and screenshot for each name (and, should a revision have none,
    /// the same game's without "(Rev 1)"), in the order that suits an icon or a background.</summary>
    public static List<ArtResult> Libretro(string platform, IEnumerable<string> names, bool forIcon)
    {
        string system = Uri.EscapeDataString(SystemName(platform));
        var kinds = forIcon
            ? new[] { ("Named_Titles", "Title screen"), ("Named_Boxarts", "Box art"), ("Named_Snaps", "Screenshot") }
            : new[] { ("Named_Titles", "Title screen"), ("Named_Snaps", "Screenshot"), ("Named_Boxarts", "Box art") };
        var results = new List<ArtResult>();
        foreach (var (folder, kind) in kinds)
            foreach (var name in names)
            {
                string Url(string n) => $"{ThumbBase}{system}/{folder}/{Uri.EscapeDataString(ThumbFileName(n))}.png";
                string plain = Revision().Replace(name, "").Trim();
                string url = Url(name);
                results.Add(new ArtResult("libretro", kind, name, url, url, plain != name ? Url(plain) : null));
            }
        return results;
    }

    // ---------------------------------------------------------------- SteamGridDB

    /// <summary>SteamGridDB's art for the games matching query: logos then wide grids for an icon, heroes for a background.</summary>
    public static async Task<List<ArtResult>> SteamGrid(string key, string query, bool forIcon, CancellationToken ct = default)
    {
        var results = new List<ArtResult>();
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(query)) return results;
        Task<JsonElement> Get(string path) => GridGet(key, path, ct);
        var found = await Get("search/autocomplete/" + Uri.EscapeDataString(query.Trim()));
        foreach (var game in Items(found).Take(3))
        {
            int id = game.GetProperty("id").GetInt32();
            string name = game.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "";
            if (forIcon)
            {
                results.AddRange(ParseGridItems(await Get($"logos/game/{id}"), name, "Logo").Take(8));
                results.AddRange(ParseGridItems(await Get($"grids/game/{id}?dimensions=460x215,920x430"), name, "Grid").Take(8));
            }
            else results.AddRange(ParseGridItems(await Get($"heroes/game/{id}"), name, "Hero").Take(8));
        }
        return results;
    }

    static async Task<JsonElement> GridGet(string key, string path, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, GridBase + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
        using var resp = await Http.SendAsync(req, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            throw new ArtSearchException(L.T("SteamGridDB didn't accept the API key in Settings."));
        resp.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct)).RootElement.Clone();
    }

    /// <summary>Two names for the same game: the same words, give or take one ("Pokémon Emerald" and
    /// "Pokemon Emerald Version"), case, accents and punctuation aside.</summary>
    public static bool SameGame(string a, string b)
    {
        var x = Fold(a).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var y = Fold(b).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (x.Count == 0 || y.Count == 0) return false;
        return (x.IsSubsetOf(y) && y.Count - x.Count <= 1) || (y.IsSubsetOf(x) && x.Count - y.Count <= 1);
    }

    /// <summary>Art for a game with nobody to pick: only what's surely this game's. SteamGridDB's (with a key)
    /// when one of its games has this title's name (SameGame): logos for an icon, heroes for a background; then
    /// libretro's for this ROM (by its CRC32 or game code: never a guess by words). Downloaded into the art
    /// cache; null when nothing was found. A key SteamGridDB refuses is said (ArtSearchException).</summary>
    public static async Task<string?> Auto(RomInfo rom, string title, string key, bool forIcon, CancellationToken ct = default)
    {
        var tries = new List<ArtResult>();
        if (!string.IsNullOrWhiteSpace(key) && title.Trim().Length > 0)
        {
            try
            {
                var found = await GridGet(key, "search/autocomplete/" + Uri.EscapeDataString(title.Trim()), ct);
                foreach (var game in Items(found).Take(5))
                {
                    string name = game.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "";
                    if (!SameGame(title, name) || !game.TryGetProperty("id", out var idp)) continue;
                    int id = idp.GetInt32();
                    tries.AddRange(ParseGridItems(await GridGet(key, forIcon ? $"logos/game/{id}" : $"heroes/game/{id}", ct), name, forIcon ? "Logo" : "Hero").Take(3));
                    break;
                }
            }
            // (SteamGridDB unreachable, slow past the timeout, or answering something that isn't its JSON:
            // libretro's may still be there)
            catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or FormatException) { }
        }
        var dat = await Dat(rom.Platform, ct);
        tries.AddRange(Libretro(rom.Platform, Match(dat, rom.Crc32, rom.GameCode, "", 3), forIcon));
        foreach (var r in tries.Take(10))
        {
            try { return await Download(r, ct); }
            catch (Exception e) when (!ct.IsCancellationRequested && e is ArtSearchException or HttpRequestException or TaskCanceledException or IOException) { }		// (not there, or too slow: the next)
        }
        return null;
    }

    static IEnumerable<JsonElement> Items(JsonElement root) =>
        root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array ? d.EnumerateArray() : Enumerable.Empty<JsonElement>();

    /// <summary>A grids/heroes answer's images (not the ones marked nsfw, humor or epilepsy).</summary>
    public static IEnumerable<ArtResult> ParseGridItems(JsonElement root, string game, string kind)
    {
        foreach (var it in Items(root))
        {
            bool Flag(string p) => it.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.True;
            if (Flag("nsfw") || Flag("humor") || Flag("epilepsy")) continue;
            string? url = it.TryGetProperty("url", out var u) ? u.GetString() : null;
            string? thumb = it.TryGetProperty("thumb", out var t) ? t.GetString() : null;
            if (string.IsNullOrEmpty(url)) continue;
            yield return new ArtResult("SteamGridDB", kind, game, string.IsNullOrEmpty(thumb) ? url : thumb, url);
        }
    }

    // ---------------------------------------------------------------- the picked one

    /// <summary>An image's bytes, checked to be one (null when the address has none: a 404).</summary>
    public static async Task<byte[]?> Fetch(string url, CancellationToken ct = default)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        resp.EnsureSuccessStatusCode();
        // (no bigger than a chosen file may be, read no further than that; its size from its header before
        // its pixels are decoded, as Art takes a file)
        if (resp.Content.Headers.ContentLength > Art.MaxFileBytes) throw new ArtSearchException(L.T("That picture is too big to use."));
        using var body = await resp.Content.ReadAsStreamAsync(ct);
        using var buf = new MemoryStream();
        var chunk = new byte[81920];
        for (int n; (n = await body.ReadAsync(chunk, ct)) > 0;)
        {
            if (buf.Length + n > Art.MaxFileBytes) throw new ArtSearchException(L.T("That picture is too big to use."));
            buf.Write(chunk, 0, n);
        }
        byte[] data = buf.ToArray();
        try
        {
            using var ms = new MemoryStream(data);
            using var img = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: false);
            if ((long)img.Width * img.Height > Art.MaxPixels) throw new ArtSearchException(L.T("That picture is too big to use."));
        }
        // (not an image after all: GDI+ says so in any of these)
        catch (Exception e) when (e is ArgumentException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException) { return null; }
        return data;
    }

    /// <summary>Downloads a result into the art cache; its path, to use like a chosen file.</summary>
    public static async Task<string> Download(ArtResult r, CancellationToken ct = default)
    {
        byte[]? data = await Fetch(r.Url, ct);
        if (data == null && r.AltUrl != null) data = await Fetch(r.AltUrl, ct);
        if (data == null) throw new ArtSearchException(L.T("That picture isn't there any more."));
        string ext = data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8 ? ".jpg" : data.Length > 3 && data[0] == 0x47 && data[1] == 0x49 ? ".gif" : ".png";
        string name = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(r.Url)))[..16].ToLowerInvariant() + ext;
        Directory.CreateDirectory(CacheFolder());
        string path = Path.Combine(CacheFolder(), name);
        await File.WriteAllBytesAsync(path, data, ct);
        return path;
    }
}

public sealed class ArtSearchException : Exception
{
    public ArtSearchException(string message) : base(message) { }
}
