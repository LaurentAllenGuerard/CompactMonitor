namespace CompactPerf;

/// <summary>Number formatting shared by the window and the probe. Invariant culture, Task Manager units.</summary>
public static class Fmt
{
    /// <summary>Bits per second → "72.0 Kbps", "114 Kbps", "1.2 Mbps" (1000-based like Task Manager, three significant digits).</summary>
    public static string Rate(double? bitsPerSecond)
    {
        if (bitsPerSecond is null) return "–";
        double v = bitsPerSecond.Value / 1000.0;
        string unit = "Kbps";
        if (v >= 1000) { v /= 1000; unit = "Mbps"; }
        if (v >= 1000) { v /= 1000; unit = "Gbps"; }
        return (v >= 100 ? v.ToString("0") : v.ToString("0.0")) + " " + unit;
    }

    /// <summary>Bytes per second → "0.3 MB/s" (1024-based like Task Manager's disk pane).</summary>
    public static string Bytes(double? bytesPerSecond)
    {
        if (bytesPerSecond is null) return "–";
        double v = bytesPerSecond.Value / 1024.0;
        string unit = "KB/s";
        if (v >= 1024) { v /= 1024; unit = "MB/s"; }
        if (v >= 1024) { v /= 1024; unit = "GB/s"; }
        return (v >= 100 ? v.ToString("0") : v.ToString("0.0")) + " " + unit;
    }

    public static string Pct(double? value) => value is null ? "–" : value.Value.ToString("0") + "%";

    /// <summary>Bytes → "1.86 TB" / "512 GB" (1024-based like Task Manager's capacity line).</summary>
    public static string Capacity(double? bytes)
    {
        if (bytes is null) return "–";
        double v = bytes.Value / (1024.0 * 1024 * 1024);
        string unit = "GB";
        if (v >= 1024) { v /= 1024; unit = "TB"; }
        return (v >= 100 ? v.ToString("0") : v.ToString("0.00")) + " " + unit;
    }

    public static string Gb(double value) => value.ToString("0.0") + " GB";

    /// <summary>InternetCheck rounds failed in a row → "Yes", "Failing" (one), "No" (two or more), "–" (not checked).</summary>
    public static string Internet(int? failures) => failures switch { null => "–", 0 => "Yes", 1 => "Failing", _ => "No" };

    /// <summary>Time left on battery, to the minute → "2 h 15 min", "2 h", "45 min".</summary>
    public static string TimeLeft(TimeSpan t)
    {
        long minutes = (long)Math.Round(Math.Max(0, t.TotalMinutes), MidpointRounding.AwayFromZero);
        long h = minutes / 60, m = minutes % 60;
        return h == 0 ? $"{m} min" : m == 0 ? $"{h} h" : $"{h} h {m} min";
    }

    /// <summary>Task Manager's up-time format: d:hh:mm:ss.</summary>
    public static string Uptime(TimeSpan t) => $"{(int)t.TotalDays}:{t.Hours:00}:{t.Minutes:00}:{t.Seconds:00}";

    /// <summary>Wi-Fi signal quality (0–100) → five-step bar text, same thresholds as the Windows tray icon.</summary>
    public static string Bars(int quality)
    {
        int bars = quality >= 80 ? 5 : quality >= 60 ? 4 : quality >= 40 ? 3 : quality >= 20 ? 2 : quality > 0 ? 1 : 0;
        return new string('▮', bars) + new string('▯', 5 - bars);
    }
}
