using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Controls;

namespace CompactPerf.Native;

/// <summary>
/// Windows-only window dressing and behaviour: rounded corners and dark chrome from DWM, tool-window style
/// (no Alt-Tab entry), no-activate style (clicks never steal focus), "always on top" re-assertion, layered-window
/// opacity and click-through, the global hotkey, session-change notifications, and the full-screen-app check.
/// Every call is a no-op on other platforms.
/// </summary>
internal static class WindowsChrome
{
    const int GWL_STYLE = -16;
    const int GWL_EXSTYLE = -20;
    const long WS_CAPTION = 0x00C00000;
    const long WS_MAXIMIZE = 0x01000000;
    const long WS_EX_TOPMOST = 0x00000008;
    const long WS_EX_TRANSPARENT = 0x00000020;
    const long WS_EX_TOOLWINDOW = 0x00000080;
    const long WS_EX_LAYERED = 0x00080000;
    const long WS_EX_NOACTIVATE = 0x08000000;
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWCP_ROUND = 2;
    const uint LWA_ALPHA = 0x2;
    const uint MONITOR_DEFAULTTONEAREST = 2;
    static readonly nint HWND_TOPMOST = -1, HWND_NOTOPMOST = -2;
    const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010, SWP_FRAMECHANGED = 0x0020;

    public const uint WM_DISPLAYCHANGE = 0x007E;
    public const uint WM_DEVICECHANGE = 0x0219;
    public const uint WM_POWERBROADCAST = 0x0218;
    public const uint WM_WTSSESSION_CHANGE = 0x02B1;
    public const uint WM_HOTKEY = 0x0312;
    public const uint WM_ENTERSIZEMOVE = 0x0231;
    public const uint WM_EXITSIZEMOVE = 0x0232;
    public const uint WM_APP_FORCE_FULLSCREEN = 0x8000 + 1; // WM_APP + 1, test hook only
    public const uint WM_APP_FORCE_HOME_SCREEN_OFF = 0x8000 + 2; // test hook only: the saved place's screen counts as unplugged
    public const uint WM_APP_FORCE_BATTERY = 0x8000 + 3; // test hook only: wParam > 0 runs "on battery" at wParam - 1 %, 0 clears it
    public const int PBT_APMSUSPEND = 0x0004;
    public const int PBT_APMRESUMESUSPEND = 0x0007;
    public const int PBT_APMRESUMEAUTOMATIC = 0x0012;
    public const int WTS_SESSION_LOCK = 0x7;
    public const int WTS_SESSION_UNLOCK = 0x8;

    const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_SHIFT = 0x0004, MOD_NOREPEAT = 0x4000;
    const int SW_SHOWNOACTIVATE = 4;

    /// <summary>Posted by a second launch to the running widget, which answers by showing itself. 0 when unavailable.</summary>
    static readonly uint ShowYourselfMessage = OperatingSystem.IsWindows() ? RegisterWindowMessageW("CompactPerf.ShowYourself") : 0;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public uint cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", ExactSpelling = true)] static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", ExactSpelling = true)] static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll", ExactSpelling = true)] static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] static extern bool SetLayeredWindowAttributes(nint hwnd, uint colorKey, byte alpha, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint virtualKey);
    [DllImport("user32.dll", ExactSpelling = true)] static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll", ExactSpelling = true)] static extern nint GetForegroundWindow();
    [DllImport("user32.dll", ExactSpelling = true)] static extern nint GetShellWindow();
    [DllImport("user32.dll", ExactSpelling = true)] static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("user32.dll", ExactSpelling = true)] static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern int GetClassNameW(nint hwnd, StringBuilder name, int maxCount);
    [DllImport("user32.dll", ExactSpelling = true)] static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll", ExactSpelling = true)] static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    delegate bool EnumWindowsProc(nint hwnd, nint lParam);
    [DllImport("dwmapi.dll", ExactSpelling = true)] static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    [DllImport("wtsapi32.dll", ExactSpelling = true)] static extern bool WTSRegisterSessionNotification(nint hwnd, uint flags);
    [DllImport("wtsapi32.dll", ExactSpelling = true)] static extern bool WTSUnRegisterSessionNotification(nint hwnd);

    static nint Handle(Window window) => OperatingSystem.IsWindows() ? window.TryGetPlatformHandle()?.Handle ?? 0 : 0;

    public static void Apply(Window window)
    {
        nint hwnd = Handle(window);
        if (hwnd == 0) return;

        int round = DWMWCP_ROUND;
        int cornerStatus = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        int dark = 1;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

        long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        long wanted = exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        if (wanted != exStyle) SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)wanted);
        ReassertTopmost(window);

        long after = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        Log.Write($"chrome: hwnd=0x{hwnd:X} exstyle=0x{after:X} toolwindow={(after & WS_EX_TOOLWINDOW) != 0} noactivate={(after & WS_EX_NOACTIVATE) != 0} topmost={(after & WS_EX_TOPMOST) != 0} dwmRound=0x{cornerStatus:X}");
    }

    /// <summary>
    /// Puts a Topmost window back on top (Explorer restarts and other topmost windows can push it down); a window the
    /// user took off the top is left where it is.
    /// </summary>
    public static void ReassertTopmost(Window window)
    {
        if (window.Topmost) BringToFront(window);
    }

    /// <summary>
    /// Raises the window to the top of its band without activating it: above every window while it is Topmost,
    /// above the normal windows otherwise (a no-activate window is never raised by a click on its own). The second
    /// case goes through the topmost band and back: HWND_TOP, called from the widget's click handler, reports
    /// success but leaves the window where it is (seen on Windows 11; the widget's process never activates, so
    /// the foreground rules are the likely cause).
    /// </summary>
    public static void BringToFront(Window window)
    {
        nint hwnd = Handle(window);
        if (hwnd == 0) return;
        const uint flags = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE;
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, flags);
        if (!window.Topmost) SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, flags);
    }

    /// <summary>
    /// Brings a minimized window back without activating it. The widget has no taskbar button and no Alt-Tab entry,
    /// so once something minimizes it (Windows does that to the windows of a monitor that is unplugged, when set to)
    /// nothing but the widget itself can bring it back. True when it was minimized.
    /// </summary>
    public static bool RestoreIfMinimized(Window window)
    {
        nint hwnd = Handle(window);
        if (hwnd == 0 || !IsIconic(hwnd)) return false;
        ShowWindow(hwnd, SW_SHOWNOACTIVATE);
        return true;
    }

    /// <summary>
    /// A second launch: asks the widget that is already running to show itself (it may be hidden, covered or lost).
    /// The message is posted to each top-level window of the other processes of this name in the session: a
    /// broadcast (HWND_BROADCAST) does not reach the widget's window, which is an owned one (no taskbar button).
    /// </summary>
    public static bool AskRunningInstanceToShow()
    {
        if (!OperatingSystem.IsWindows() || ShowYourselfMessage == 0) return false;
        using var self = Process.GetCurrentProcess();
        var others = new HashSet<uint>();
        foreach (var process in Process.GetProcessesByName(self.ProcessName))
        {
            using (process)
                if (process.Id != self.Id && process.SessionId == self.SessionId) others.Add((uint)process.Id);
        }
        int posted = 0;
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out uint processId);
            if (others.Contains(processId) && PostMessageW(hwnd, ShowYourselfMessage, 0, 0)) posted++;
            return true;
        }, 0);
        return posted > 0;
    }

    /// <summary>True for the message a second launch posts.</summary>
    public static bool IsShowYourself(uint msg) => msg != 0 && msg == ShowYourselfMessage;

    /// <summary>
    /// Constant-alpha opacity and click-through through the layered-window flags. The window is layered only while
    /// either is active, so the plain (cheapest) path stays in use at 100 % opacity.
    /// </summary>
    public static void ApplyLayering(Window window, double opacity, bool clickThrough)
    {
        nint hwnd = Handle(window);
        if (hwnd == 0) return;
        opacity = Math.Clamp(opacity, 0.2, 1);
        bool layered = opacity < 0.995 || clickThrough;

        long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        long wanted = exStyle;
        wanted = layered ? wanted | WS_EX_LAYERED : wanted & ~WS_EX_LAYERED;
        wanted = clickThrough ? wanted | WS_EX_TRANSPARENT : wanted & ~WS_EX_TRANSPARENT;
        if (wanted != exStyle)
        {
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)wanted);
            SetWindowPos(hwnd, 0, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }
        if (layered)
            SetLayeredWindowAttributes(hwnd, 0, (byte)Math.Round(opacity * 255), LWA_ALPHA);
        Log.Write($"layering: opacity={opacity:0.00} clickThrough={clickThrough} exstyle=0x{GetWindowLongPtr(hwnd, GWL_EXSTYLE):X}");
    }

    /// <summary>Registers Ctrl+Alt+Shift+&lt;key&gt; as a global hotkey delivered as WM_HOTKEY to the window.</summary>
    public static bool RegisterHotkey(Window window, int id, char key)
    {
        nint hwnd = Handle(window);
        if (hwnd == 0) return false;
        bool ok = RegisterHotKey(hwnd, id, MOD_CONTROL | MOD_ALT | MOD_SHIFT | MOD_NOREPEAT, char.ToUpperInvariant(key));
        Log.Write(ok ? $"hotkey: Ctrl+Alt+Shift+{char.ToUpperInvariant(key)} registered" : $"hotkey: registration failed (error {Marshal.GetLastWin32Error()}); another app may own it");
        return ok;
    }

    public static void UnregisterHotkey(Window window, int id)
    {
        nint hwnd = Handle(window);
        if (hwnd != 0) UnregisterHotKey(hwnd, id);
    }

    /// <summary>Asks for WM_WTSSESSION_CHANGE (lock/unlock) messages.</summary>
    public static void RegisterSessionNotifications(Window window, bool register)
    {
        nint hwnd = Handle(window);
        if (hwnd == 0) return;
        if (register) WTSRegisterSessionNotification(hwnd, 0);
        else WTSUnRegisterSessionNotification(hwnd);
    }

    /// <summary>
    /// True when the foreground window covers the whole monitor the widget is on and is not a maximized
    /// captioned window or the desktop: full-screen games, videos, F11 browsers.
    /// </summary>
    public static bool IsFullScreenAppInFront(Window window)
    {
        nint hwnd = Handle(window);
        if (hwnd == 0) return false;
        nint fg = GetForegroundWindow();
        if (fg == 0 || fg == hwnd || fg == GetShellWindow()) return false;
        var name = new StringBuilder(64);
        GetClassNameW(fg, name, name.Capacity);
        string cls = name.ToString();
        if (cls is "WorkerW" or "Progman" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        nint monitor = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
        if (monitor != MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST)) return false;
        long style = GetWindowLongPtr(fg, GWL_STYLE);
        if ((style & WS_CAPTION) == WS_CAPTION && (style & WS_MAXIMIZE) != 0) return false; // an ordinary maximized window
        if (!GetWindowRect(fg, out var rect)) return false;
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(monitor, ref info)) return false;
        var m = info.rcMonitor;
        return rect.Left <= m.Left && rect.Top <= m.Top && rect.Right >= m.Right && rect.Bottom >= m.Bottom;
    }
}
