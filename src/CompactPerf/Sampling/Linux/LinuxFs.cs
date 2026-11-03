using System.Globalization;

namespace CompactPerf.Sampling.Linux;

/// <summary>
/// Access to the Linux pseudo-filesystems (/proc, /sys, /etc). Root defaults to "/" and can point at a fixture
/// tree (environment variable COMPACTPERF_LINUX_ROOT, or set by the self-test), so the samplers run on any OS
/// against recorded snapshots. A symlink target can be supplied by a fixture as "<path>.target".
/// </summary>
internal static class LinuxFs
{
    public static string Root { get; set; } = Environment.GetEnvironmentVariable("COMPACTPERF_LINUX_ROOT") ?? "/";

    public static string Map(string absolute) =>
        Root == "/" ? absolute : Path.Combine(Root, absolute.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));

    public static bool Exists(string absolute)
    {
        string p = Map(absolute);
        return File.Exists(p) || Directory.Exists(p);
    }

    public static string? ReadText(string absolute)
    {
        try
        {
            string p = Map(absolute);
            return File.Exists(p) ? File.ReadAllText(p) : null;
        }
        catch { return null; }
    }

    public static string[] ReadLines(string absolute) =>
        (ReadText(absolute) ?? "").Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToArray();

    public static long? ReadLong(string absolute) =>
        long.TryParse((ReadText(absolute) ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : null;

    /// <summary>Immediate subdirectory names, in ordinal order.</summary>
    public static string[] Dirs(string absolute)
    {
        try
        {
            string p = Map(absolute);
            return Directory.Exists(p)
                ? Directory.GetDirectories(p).Select(d => Path.GetFileName(d)).OrderBy(n => n, StringComparer.Ordinal).ToArray()
                : Array.Empty<string>();
        }
        catch { return Array.Empty<string>(); }
    }

    public static string? LinkTarget(string absolute)
    {
        try
        {
            string p = Map(absolute);
            if (File.Exists(p + ".target")) return File.ReadAllText(p + ".target").Trim();
            return new FileInfo(p).LinkTarget ?? new DirectoryInfo(p).LinkTarget;
        }
        catch { return null; }
    }

    public static double Invariant(string text) => double.Parse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);
}
