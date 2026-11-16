// What went wrong, kept for later: gbaforge-errors.log beside settings.json (next to the exe, or
// %LOCALAPPDATA%\GBAForge when that folder can't be written). The messages on screen say what to
// do; this keeps the details (the exception, where it came from) for a bug report.
//
// Expected failures (a ROM that isn't one, a PS3 that doesn't answer...) are the app's own
// exception types with messages written for the user: Describe() shows those as they are. Anything
// else is a bug: it's logged and described as unexpected, with where the details went.
using System.Text;

namespace GBAForge.Core;

public static class ErrorLog
{
    const long MaxBytes = 512 * 1024;		// then it starts again, the old one kept as .old.log
    static readonly object gate = new();

    public static string Path_()
    {
        try { return Path.Combine(Path.GetDirectoryName(TitleRegistry.DefaultPath())!, "gbaforge-errors.log"); }
        catch (Exception) { return Path.Combine(Path.GetTempPath(), "gbaforge-errors.log"); }
    }

    /// <summary>The exceptions whose messages are written for the user (shown as they are, not logged).</summary>
    public static bool Expected(Exception e) => e is RomException or ArtException or MusicException or PackException or LauncherException or Ps3Exception or ArtSearchException
        or IOException or UnauthorizedAccessException;

    /// <summary>Appends the exception and where it happened. Never throws; returns the log's path.</summary>
    public static string Write(string where, Exception e)
    {
        string path = Path_();
        try
        {
            lock (gate)
            {
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > MaxBytes) File.Move(path, Path.ChangeExtension(path, ".old.log"), true);
                var sb = new StringBuilder();
                sb.Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)).Append("] ");
                sb.Append("GBA Forge for PS3 ").Append(typeof(ErrorLog).Assembly.GetName().Version?.ToString(3)).Append(", ").Append(where).AppendLine();
                sb.Append(Environment.OSVersion).Append(", .NET ").Append(Environment.Version).AppendLine();
                sb.AppendLine(e.ToString()).AppendLine();
                File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
            }
        }
        catch (Exception) { }		// (nowhere to write: the message on screen still says what happened)
        return path;
    }

    /// <summary>The words for the user: an expected failure's own message; anything else logged and called unexpected.</summary>
    public static string Describe(string where, Exception e)
    {
        if (e is AggregateException { InnerExceptions.Count: 1 } a) e = a.InnerException!;
        if (Expected(e)) return e.Message;
        string log = Write(where, e);
        return L.T("Something unexpected went wrong ({0}: {1}). The details are in {2}.", e.GetType().Name, e.Message, log);
    }
}
