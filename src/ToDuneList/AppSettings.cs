using System;
using System.IO;
using System.Text.Json;

namespace ToDuneList;

/// <summary>Per-computer preferences, saved in %APPDATA%\ToDuneList\settings.json.</summary>
public sealed class AppSettings
{
    public string? ListUrl { get; set; }
    public string Name { get; set; } = Environment.UserName;
    public const string DefaultHotkeyKey = "Oem5"; // the backslash key on US/UK layouts

    public string HotkeyKey { get; set; } = DefaultHotkeyKey;
    public string HotkeyModifiers { get; set; } = "None";
    /// <summary>True once the person picked a hotkey themselves; until then they follow the app's default.</summary>
    public bool HotkeyChosen { get; set; }
    /// <summary>Opens a small box to add one item without opening the list. Empty key = off.</summary>
    public string QuickAddKey { get; set; } = "Oem5";
    public string QuickAddModifiers { get; set; } = "Control";
    /// <summary>While pinned: "all", "hideDone" or "next3".</summary>
    public string PinnedView { get; set; } = "all";
    /// <summary>Show the overlay only while Dune: Awakening is running.</summary>
    public bool OnlyWhileGameRuns { get; set; }
    public double PinnedOpacity { get; set; } = 0.6;
    /// <summary>Size of everything in the window: 1 = 100%.</summary>
    public double UiScale { get; set; } = 1.0;
    public string Tab { get; set; } = "list";
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double Width { get; set; } = 340;
    public double Height { get; set; } = 480;

#if DEBUG
    private const string FolderName = "ToDuneList-Dev"; // never touch an installed copy's settings
#else
    private const string FolderName = "ToDuneList";
#endif
    internal static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), FolderName);
    private static string FilePath => Path.Combine(Folder, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
                if (!s.HotkeyChosen) { s.HotkeyKey = DefaultHotkeyKey; s.HotkeyModifiers = "None"; } // e.g. 0.0.1 saved F8
                return s;
            }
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
