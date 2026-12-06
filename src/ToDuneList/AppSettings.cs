using System;
using System.IO;
using System.Text.Json;

namespace ToDuneList;

/// <summary>Per-computer preferences, saved in %APPDATA%\ToDuneList\settings.json.</summary>
public sealed class AppSettings
{
    public string? ListUrl { get; set; }
    public string Name { get; set; } = Environment.UserName;
    public string HotkeyKey { get; set; } = "F8";
    public string HotkeyModifiers { get; set; } = "None";
    public double PinnedOpacity { get; set; } = 0.6;
    public string Tab { get; set; } = "list";
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double Width { get; set; } = 340;
    public double Height { get; set; } = 480;

    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ToDuneList");
    private static string FilePath => Path.Combine(Folder, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { /* corrupt file: start fresh */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, true);
        }
        catch { /* not fatal */ }
    }
}
