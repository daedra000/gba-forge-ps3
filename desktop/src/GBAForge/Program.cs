// GBA Forge for PS3: packs a GBA game you own into a PS3 PKG that boots straight into it.
// GPL-3.0-or-later. See LICENSES/ next to the exe.
using GBAForge.Core;

namespace GBAForge;

static class Program
{
    [STAThread]
    static void Main()
    {
        // the last resort: anything the window's own handling missed is logged and explained,
        // and the window keeps going (the games list and its edits aren't lost to one bug)
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Unexpected("the window", e.Exception, fatal: false);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Unexpected("a background thread", e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()), fatal: e.IsTerminating);
        TaskScheduler.UnobservedTaskException += (_, e) => { ErrorLog.Write("a background task", e.Exception); e.SetObserved(); };

        try
        {
            ApplicationConfiguration.Initialize();
            // a language change rebuilds the window in the new one, the games list carried over
            var start = Settings.Load();
            L.Use(start.Language);
            // laid out for the monitor it opens on: where it was last, else where the mouse is
            UI.Theme.SetScale(UI.Theme.ScaleAt(start.WindowW > 0 ? new Point(start.WindowX + start.WindowW / 2, start.WindowY + start.WindowH / 2) : Cursor.Position));
            var form = new UI.MainForm();
            while (true)
            {
                Application.Run(form);
                if (form.Relaunch == null) break;
                L.Use(form.Language);		// (from memory: right even if settings.json couldn't be written)
                form = form.Relaunch();
            }
        }
        catch (Exception e)
        {
            // (the window couldn't even be made: say so rather than vanish)
            Unexpected("starting up", e, fatal: true);
        }
    }

    static int showing;

    static void Unexpected(string where, Exception e, bool fatal)
    {
        string log = ErrorLog.Write(where, e);
        if (Interlocked.Exchange(ref showing, 1) == 1) return;		// (one box at a time: a bug in a paint handler repeats)
        try
        {
            string text = fatal
                ? L.T("GBA Forge for PS3 hit a problem it can't recover from and has to close.\n\n{0}: {1}\n\nThe details are in {2}.", e.GetType().Name, e.Message, log)
                : L.T("Something unexpected went wrong ({0}: {1}). The details are in {2}.", e.GetType().Name, e.Message, log)
                  + "\n\n" + L.T("GBA Forge for PS3 carries on; if something looks wrong, restart it.");
            UI.Theme.Ask(null, text, "GBA Forge for PS3", MessageBoxButtons.OK, fatal ? MessageBoxIcon.Error : MessageBoxIcon.Warning);
        }
        catch (Exception) { }
        finally { Interlocked.Exchange(ref showing, 0); }
    }
}
