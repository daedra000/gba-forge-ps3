// GBA Forge for PS3: packs a GBA game you own into a PS3 PKG that boots straight into it.
// GPL-3.0-or-later. See LICENSES/ next to the exe.
namespace GBAForge;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        // a language change rebuilds the window in the new one, the games list carried over
        Core.L.Use(Core.Settings.Load().Language);
        var form = new UI.MainForm();
        while (true)
        {
            Application.Run(form);
            if (form.Relaunch == null) break;
            Core.L.Use(Core.Settings.Load().Language);
            form = form.Relaunch();
        }
    }
}
