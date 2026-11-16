// Title and content IDs (docs/INTERFACE.md), and the record of IDs already built so two games
// never share one (two PKGs with one title ID install over each other).
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GBAForge.Core;

public static partial class TitleIds
{
    public const string Prefix = "GBAF";

    [GeneratedRegex("^[A-Z]{4}[0-9]{5}$")]
    private static partial Regex IdRegex();

    public static bool IsValid(string id) => IdRegex().IsMatch(id);

    // Sony's own prefixes: BLUS30443, BCES00001 (discs, and their updates' folders), NPEB00001, NPUA80001 (the
    // PlayStation Store), SLUS, ULUS... (PS1/PS2/PSP). A game installed under one would share a real game's folder.
    [GeneratedRegex("^(B[CL]|N[PL]|S[CL]|U[CL])[A-Z]{2}")]
    private static partial Regex SonyRegex();

    /// <summary>An ID of the kind real PS3 games use (disc or PlayStation Store): never used for a GBA game.</summary>
    public static bool IsReserved(string id) => SonyRegex().IsMatch(id);

    public static string ReservedMessage(string id) =>
        L.T("Title ID {0} is the kind real PS3 games use (disc or PlayStation Store): pick another, such as one starting with GBAF.", id);

    /// <summary>GBAF + CRC32 mod 100000: the same ROM gets the same ID, so a rebuild updates in place.</summary>
    public static string Default(uint crc32) => $"{Prefix}{crc32 % 100000:D5}";

    /// <summary>UP0001-GBAF12345_00-GBAFORGEAXVE0000 (the 16-char label: GBAFORGE + game code + 0000).</summary>
    public static string ContentId(string titleId, string gameCode)
    {
        string code = new string((gameCode ?? "").ToUpperInvariant().Where(c => (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')).ToArray());
        if (code.Length != 4) code = "XXXX";
        return $"UP0001-{titleId}_00-GBAFORGE{code}0000";
    }

    /// <summary>A random GBAF ID that isn't taken.</summary>
    public static string Random(Func<string, bool> taken, System.Random? rng = null)
    {
        rng ??= System.Random.Shared;
        for (int i = 0; i < 1000; i++)
        {
            string c = $"{Prefix}{rng.Next(100000):D5}";
            if (!taken(c)) return c;
        }
        return NextFree($"{Prefix}{rng.Next(100000):D5}", taken);
    }

    /// <summary>The next ID after this one that isn't taken (wraps within the prefix).</summary>
    public static string NextFree(string id, Func<string, bool> taken)
    {
        string prefix = id[..4];
        int n = int.Parse(id[4..]);
        for (int i = 1; i <= 100000; i++)
        {
            string c = $"{prefix}{(n + i) % 100000:D5}";
            if (!taken(c)) return c;
        }
        throw new InvalidOperationException("No free title ID left.");
    }
}

/// <summary>gbaforge-titles.json: title ID → the game it was built for (next to the exe, or in %LOCALAPPDATA%\GBAForge).</summary>
public sealed class TitleRegistry
{
    public sealed class Entry
    {
        public string Title { get; set; } = "";
        public string Crc32 { get; set; } = "";
        public string Built { get; set; } = "";
    }

    readonly string path;
    readonly object gate = new();		// (a build records on its worker thread while the window reads)
    static readonly object fileGate = new();
    Dictionary<string, Entry> entries = new();

    public TitleRegistry(string path)
    {
        this.path = path;
        try
        {
            entries = Read(path);
        }
        catch (Exception e)
        {
            entries = new();   // (a damaged file only loses the duplicate check, not any game)
            ErrorLog.Write("reading " + Path.GetFileName(path), e);
        }
    }

    static Dictionary<string, Entry> Read(string path)
    {
        if (!File.Exists(path)) return new();
        var d = JsonSerializer.Deserialize<Dictionary<string, Entry?>>(File.ReadAllText(path)) ?? new();
        // (hand-edited: entries that are null or missing their CRC are left out)
        // (a missing property reads as "", not null: an entry with no CRC would otherwise block its ID for every game)
        return d.Where(kv => kv.Value != null && !string.IsNullOrEmpty(kv.Value.Crc32) && kv.Value.Title != null).ToDictionary(kv => kv.Key, kv => kv.Value!);
    }

    public bool Has(string titleId) { lock (gate) return entries.ContainsKey(titleId); }

    public string TitleOf(string titleId) { lock (gate) return entries.TryGetValue(titleId, out var e) ? e.Title : ""; }

    public static string DefaultPath()
    {
        string exeDir = AppContext.BaseDirectory;
        string beside = Path.Combine(exeDir, "gbaforge-titles.json");
        if (CanWrite(exeDir)) return beside;
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GBAForge");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "gbaforge-titles.json");
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> writable = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether files can be made in dir, found out once (a folder that changed its mind half way
    /// would move settings.json and the registry to another place). The probe's name is its own: two threads
    /// asking at once, or a virus scanner holding a probe, never make a writable folder look read-only.</summary>
    internal static bool CanWrite(string dir) => writable.GetOrAdd(dir, d =>
    {
        string probe = Path.Combine(d, $".gbaforge-write-test-{Guid.NewGuid():N}");
        try { using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { } return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { return false; }
        finally { try { File.Delete(probe); } catch (Exception) { } }
    });

    /// <summary>Taken by a different game (the same ROM may reuse its own ID: that's an update).</summary>
    public bool TakenByOther(string titleId, uint crc32)
    {
        lock (gate) return entries.TryGetValue(titleId, out var e) && !string.Equals(e.Crc32, crc32.ToString("X8"), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Remembers a build. Not being able to write the file doesn't fail the build (the PKG is made): it's logged.
    /// The file is read again first, under a lock all the app's windows share, so a build recorded by another copy
    /// of the app since this one started isn't lost.</summary>
    public void Record(string titleId, string title, uint crc32)
    {
        var entry = new Entry { Title = title, Crc32 = crc32.ToString("X8"), Built = DateTime.Now.ToString("yyyy-MM-dd HH:mm") };
        lock (gate) entries[titleId] = entry;
        try
        {
            lock (fileGate)
            {
                // (one mutex per file: its name from the path, which a mutex name can't hold as it is)
                string name = "GBAForgeTitles-" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())));
                using var mutex = new Mutex(false, name);
                bool held;
                try { held = mutex.WaitOne(TimeSpan.FromSeconds(10)); }
                catch (AbandonedMutexException) { held = true; }		// (the other copy closed without letting go: ours now)
                // (another copy of the app still writing after 10 s: not written over it; this build stays known
                // to this window, and the next build's write takes it along)
                if (!held) { ErrorLog.Write("titles: the registry was busy, not written", new TimeoutException(path)); return; }
                try
                {
                    Dictionary<string, Entry> disk;
                    try { disk = Read(path); }
                    catch (JsonException) { disk = new(); }		// (damaged: the constructor logged it; written anew)
                    string json;
                    lock (gate)
                    {
                        foreach (var (k, v) in disk) if (k != titleId) entries[k] = v;
                        json = JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true });
                    }
                    string tmp = path + ".tmp";
                    File.WriteAllText(tmp, json);
                    File.Move(tmp, path, true);
                }
                finally { if (held) mutex.ReleaseMutex(); }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ErrorLog.Write("saving " + Path.GetFileName(path), e); }
    }
}
