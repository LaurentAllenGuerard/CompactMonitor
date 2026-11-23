using System.Text.Json;

namespace CompactPerf;

/// <summary>Persisted user settings: %LocalAppData%\CompactPerf\settings.json (the per-OS app-data folder elsewhere).</summary>
public sealed class Settings
{
    /// <summary>
    /// The tiles' own size: the window adds the toggle column to the width and the details row to the height (so a
    /// file from before the toggle column keeps the tiles' scale). 0 = not set yet: the window opens at the natural
    /// one-row size.
    /// </summary>
    public double Width { get; set; }
    public double Height { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    /// <summary>0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right.</summary>
    public int Corner { get; set; } = 1;
    /// <summary>A dropped window moves to the nearest corner; false leaves it where it is dropped, inside the screen's work area.</summary>
    public bool SnapToCorner { get; set; } = true;
    /// <summary>Stay above other windows; false lets them cover the widget, and a click on it brings it forward.</summary>
    public bool AlwaysOnTop { get; set; } = true;
    public double UpdateSeconds { get; set; } = 1;
    public double Opacity { get; set; } = 1;
    public string? PinnedTile { get; set; }
    /// <summary>Mouse clicks pass through to the window beneath; toggled with Ctrl+Alt+Shift+P.</summary>
    public bool ClickThrough { get; set; }
    /// <summary>Hide while a full-screen app is in front on the same monitor.</summary>
    public bool HideOnFullScreen { get; set; } = true;
    /// <summary>List virtual adapters (Hyper-V, WSL, VPN) like Task Manager does; false keeps only physical ones.</summary>
    public bool ShowVirtualAdapters { get; set; } = true;
    /// <summary>Hide the wired adapters (Ethernet, VPN, TAP) while a Wi-Fi adapter is connected.</summary>
    public bool HideWiredWhenWifi { get; set; } = true;
    /// <summary>The detail-graph row under the tiles (per-core grid, 60-second graphs).</summary>
    public bool ShowGraphs { get; set; } = true;
    /// <summary>Check every 5 s that the internet answers (Sampling/InternetCheck); the network cards turn dark red while it does not.</summary>
    public bool CheckInternet { get; set; } = true;
    /// <summary>The battery column right of the cards while the computer runs on its battery (Ui/BatteryColumn).</summary>
    public bool ShowBattery { get; set; } = true;

    static string FilePath => Path.Combine(Log.Dir, "settings.json");
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Options) ?? new Settings();
        }
        catch (Exception ex) { Log.Write("settings load failed: " + ex.Message); }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
        }
        catch (Exception ex) { Log.Write("settings save failed: " + ex.Message); }
    }
}
