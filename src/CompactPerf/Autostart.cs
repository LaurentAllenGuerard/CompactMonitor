using System.Diagnostics;
using Microsoft.Win32;

namespace CompactPerf;

/// <summary>
/// "Start at login": the HKCU Run key on Windows (listed on Task Manager's Startup apps page), a LaunchAgent
/// on macOS, an autostart .desktop entry on Linux.
/// </summary>
public static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "CompactPerf";

    static string ExePath => Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? "CompactPerf";

    static string LinuxEntry => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "autostart", "compactperf.desktop");
    static string MacAgent => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", "com.compactperf.widget.plist");

    public static bool IsEnabled()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(Name) is string value && value.Contains(ExePath, StringComparison.OrdinalIgnoreCase);
            }
            if (OperatingSystem.IsMacOS()) return File.Exists(MacAgent);
            if (OperatingSystem.IsLinux()) return File.Exists(LinuxEntry);
        }
        catch (Exception ex) { Log.Write("autostart: query failed: " + ex.Message); }
        return false;
    }

    public static void Set(bool enabled)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (enabled) key.SetValue(Name, $"\"{ExePath}\"");
                else key.DeleteValue(Name, throwOnMissingValue: false);
            }
            else if (OperatingSystem.IsMacOS())
            {
                if (enabled)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(MacAgent)!);
                    File.WriteAllText(MacAgent,
                        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                        "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n" +
                        "<plist version=\"1.0\"><dict>\n" +
                        "  <key>Label</key><string>com.compactperf.widget</string>\n" +
                        $"  <key>ProgramArguments</key><array><string>{ExePath}</string></array>\n" +
                        "  <key>RunAtLoad</key><true/>\n" +
                        "</dict></plist>\n");
                }
                else File.Delete(MacAgent);
            }
            else if (OperatingSystem.IsLinux())
            {
                if (enabled)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LinuxEntry)!);
                    string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.png");
                    File.WriteAllText(LinuxEntry,
                        "[Desktop Entry]\nType=Application\nName=CompactPerf\n" +
                        $"Exec=\"{ExePath}\"\n" + (File.Exists(icon) ? $"Icon={icon}\n" : "") +
                        "X-GNOME-Autostart-enabled=true\nNoDisplay=true\n");
                }
                else File.Delete(LinuxEntry);
            }
            Log.Write($"autostart: {(enabled ? "enabled" : "disabled")}");
        }
        catch (Exception ex) { Log.Write("autostart: change failed: " + ex.Message); }
    }
}
