// settings.json: what the app remembers between runs (next to the exe, or in
// %LOCALAPPDATA%\GBAForge if that folder is read-only).
using System.Text.Json;

namespace GBAForge.Core;

public sealed class Settings
{
    public string? OutputFolder { get; set; }
    public string? Ps3Address { get; set; }
    public string Scale { get; set; } = "fit";
    public string Filter { get; set; } = "nearest";
    public bool FrameBlend { get; set; } = true;
    public string Layout { get; set; } = "ps";
    public string Language { get; set; } = "auto";		// "auto": Windows' own
    public bool AutoSend { get; set; }
    public bool RemoveUploadedPkg { get; set; } = true;
    public int WindowX { get; set; } = int.MinValue;
    public int WindowY { get; set; } = int.MinValue;
    public int WindowW { get; set; }
    public int WindowH { get; set; }
    public bool Maximized { get; set; }

    static string? path;

    public static string Path_() => path ??= System.IO.Path.Combine(System.IO.Path.GetDirectoryName(TitleRegistry.DefaultPath())!, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(Path_())) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path_())) ?? new Settings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            string tmp = Path_() + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, Path_(), true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The options a newly added game starts with.</summary>
    public GameOptions DefaultOptions() => new()
    {
        Scale = Scale switch { "integer" => ScaleMode.Integer, "stretch" => ScaleMode.Stretch, _ => ScaleMode.Fit },
        Filter = Filter switch { "smooth" => FilterMode.Smooth, "lcd" => FilterMode.Lcd, _ => FilterMode.Nearest },
        FrameBlend = FrameBlend,
        Layout = Layout == "nintendo" ? ButtonLayout.Nintendo : ButtonLayout.PlayStation,
    };

    public void RememberOptions(GameOptions o)
    {
        Scale = o.Scale switch { ScaleMode.Integer => "integer", ScaleMode.Stretch => "stretch", _ => "fit" };
        Filter = o.Filter switch { FilterMode.Smooth => "smooth", FilterMode.Lcd => "lcd", _ => "nearest" };
        FrameBlend = o.FrameBlend;
        Layout = o.Layout == ButtonLayout.Nintendo ? "nintendo" : "ps";
    }
}
