// gbaforge.ini as the launcher reads it (docs/INTERFACE.md, format 1). No inline comments are
// written: everything after '=' is the value, so a title may contain # and ;.
using System.Text;

namespace GBAForge.Core;

public enum ScaleMode { Integer, Fit, Stretch }
public enum FilterMode { Nearest, Smooth, Lcd }
public enum ButtonLayout { PlayStation, Nintendo }

public sealed class GameOptions
{
    public ScaleMode Scale = ScaleMode.Fit;          // full height, 3:2 (the default players asked for)
    public FilterMode Filter = FilterMode.Nearest;
    public bool FrameBlend = true;                   // stops the flicker of games' alternate-frame transparency
    public ButtonLayout Layout = ButtonLayout.PlayStation;
    // the launcher's language: "auto" (the console's own) or a code. Arabic and Indonesian aren't
    // PS3 system languages: this is how a game plays in them
    public string Language = "auto";

    public GameOptions Copy() => new() { Scale = Scale, Filter = Filter, FrameBlend = FrameBlend, Layout = Layout, Language = Language };
    public bool SameAs(GameOptions o) => Scale == o.Scale && Filter == o.Filter && FrameBlend == o.FrameBlend && Layout == o.Layout && Language == o.Language;
}

public static class GameConfig
{
    public const int Format = 1;

    public static string Write(string title, string titleId, uint romCrc32, string gameCode, GameOptions o)
    {
        // one line each: a newline in the title would end the value
        title = title.Replace("\r", " ").Replace("\n", " ").Trim();
        var sb = new StringBuilder();
        sb.Append("[gbaforge]\n");
        sb.Append($"format = {Format}\n\n");
        sb.Append("[game]\n");
        sb.Append($"title = {title}\n");
        sb.Append($"title_id = {titleId}\n");
        sb.Append("rom = rom.gba\n");
        sb.Append($"rom_crc32 = {romCrc32:X8}\n");
        if (!string.IsNullOrEmpty(gameCode)) sb.Append($"game_code = {gameCode}\n");
        sb.Append("\n[video]\n");
        sb.Append($"scale = {o.Scale switch { ScaleMode.Integer => "integer", ScaleMode.Stretch => "stretch", _ => "fit" }}\n");
        sb.Append($"filter = {o.Filter switch { FilterMode.Smooth => "smooth", FilterMode.Lcd => "lcd", _ => "nearest" }}\n");
        sb.Append($"frame_blend = {(o.FrameBlend ? "on" : "off")}\n");
        sb.Append("\n[input]\n");
        sb.Append($"layout = {(o.Layout == ButtonLayout.Nintendo ? "nintendo" : "ps")}\n");
        sb.Append("\n[emu]\n");
        sb.Append("bios = auto\n");
        // (only when it's not the console's: a file for an older launcher stays as it was; it ignores the key)
        if (!string.IsNullOrEmpty(o.Language) && o.Language != "auto") sb.Append($"\n[launcher]\nlanguage = {o.Language}\n");
        return sb.ToString();
    }
}
