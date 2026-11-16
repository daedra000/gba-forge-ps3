// gbaforge.ini as the launcher reads it (docs/INTERFACE.md, format 1). No inline comments are
// written: everything after '=' is the value, so a title may contain # and ;.
using System.Text;

namespace GBAForge.Core;

public enum ScaleMode { Integer, Fit, Stretch }
public enum FilterMode { Nearest, Smooth, Lcd, Crt }
public enum ButtonLayout { PlayStation, Nintendo }
/// <summary>A GBA cartridge's save chip, where mGBA's detection gets it wrong (a ROM hack it doesn't know).</summary>
public enum SaveType { Auto, Sram, Eeprom, Eeprom512, Flash512, Flash1M }
/// <summary>A GBA cartridge's clock: Pokémon Ruby, Sapphire, Emerald and Boktai have one ("the internal battery has run dry" without it).</summary>
public enum RtcMode { Auto, On, Off }
/// <summary>Where the game was left, kept on quitting: offered at the next start, loaded straight away, or not kept.</summary>
public enum ResumeMode { Ask, Always, Off }

public sealed class GameOptions
{
    public ScaleMode Scale = ScaleMode.Fit;          // full height, 3:2 (the default players asked for)
    public FilterMode Filter = FilterMode.Nearest;
    public bool FrameBlend = true;                   // stops the flicker of games' alternate-frame transparency
    public ButtonLayout Layout = ButtonLayout.PlayStation;
    public ResumeMode Resume = ResumeMode.Ask;
    // the game's own (never a new game's starting point, nor set for every game)
    public SaveType Save = SaveType.Auto;
    public RtcMode Rtc = RtcMode.Auto;

    public GameOptions Copy() => new() { Scale = Scale, Filter = Filter, FrameBlend = FrameBlend, Layout = Layout, Resume = Resume, Save = Save, Rtc = Rtc };
    public bool SameAs(GameOptions o) => Scale == o.Scale && Filter == o.Filter && FrameBlend == o.FrameBlend && Layout == o.Layout && Resume == o.Resume && Save == o.Save && Rtc == o.Rtc;
}

public static class GameConfig
{
    public const int Format = 1;

    /// <param name="rom">the ROM's name in USRDIR: rom.gba, rom.gb or rom.gbc (RomInfo.RomFileName)</param>
    public static string Write(string title, string titleId, uint romCrc32, string gameCode, GameOptions o, string rom = "rom.gba")
    {
        // one line each: a newline in the title would end the value
        title = title.Replace("\r", " ").Replace("\n", " ").Trim();
        var sb = new StringBuilder();
        sb.Append("[gbaforge]\n");
        sb.Append($"format = {Format}\n\n");
        sb.Append("[game]\n");
        sb.Append($"title = {title}\n");
        sb.Append($"title_id = {titleId}\n");
        sb.Append($"rom = {rom}\n");
        sb.Append($"rom_crc32 = {romCrc32:X8}\n");
        if (!string.IsNullOrEmpty(gameCode)) sb.Append($"game_code = {gameCode}\n");
        sb.Append("\n[video]\n");
        sb.Append($"scale = {o.Scale switch { ScaleMode.Integer => "integer", ScaleMode.Stretch => "stretch", _ => "fit" }}\n");
        sb.Append($"filter = {o.Filter switch { FilterMode.Smooth => "smooth", FilterMode.Lcd => "lcd", FilterMode.Crt => "crt", _ => "nearest" }}\n");
        sb.Append($"frame_blend = {(o.FrameBlend ? "on" : "off")}\n");
        sb.Append("\n[input]\n");
        sb.Append($"layout = {(o.Layout == ButtonLayout.Nintendo ? "nintendo" : "ps")}\n");
        sb.Append("\n[emu]\n");
        sb.Append("bios = auto\n");
        sb.Append($"save_type = {o.Save switch { SaveType.Sram => "sram", SaveType.Eeprom => "eeprom", SaveType.Eeprom512 => "eeprom512", SaveType.Flash512 => "flash512", SaveType.Flash1M => "flash1m", _ => "auto" }}\n");
        sb.Append($"rtc = {o.Rtc switch { RtcMode.On => "on", RtcMode.Off => "off", _ => "auto" }}\n");
        sb.Append($"resume = {o.Resume switch { ResumeMode.Always => "always", ResumeMode.Off => "off", _ => "ask" }}\n");
        return sb.ToString();
    }
}
