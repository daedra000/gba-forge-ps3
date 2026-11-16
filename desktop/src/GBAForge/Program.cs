// GBA Forge for PS3: packs a GBA game you own into a PS3 PKG that boots straight into it.
// GPL-3.0-or-later. See LICENSES/ next to the exe.
namespace GBAForge;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new UI.MainForm());
    }
}
