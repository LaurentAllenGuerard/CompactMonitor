namespace CompactPerf.Sampling.Linux;

/// <summary>
/// /proc/meminfo: used = MemTotal − MemAvailable (the definition Task Manager and `free` share), committed from
/// Committed_AS / CommitLimit. Every 5 s also the five apps with the most private resident memory, from each
/// /proc/[pid]/status (RssAnon, VmRSS on kernels before 4.5), processes of the same name added up.
/// </summary>
internal sealed class LinuxMemorySampler
{
    const double KBPerGB = 1024.0 * 1024;
    static readonly TimeSpan AppsPeriod = TimeSpan.FromSeconds(5);

    DateTime _appsRead;
    IReadOnlyList<AppMemory>? _apps;

    public MemorySample? Read(DateTime now)
    {
        var values = new Dictionary<string, long>();
        foreach (var line in LinuxFs.ReadLines("/proc/meminfo"))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            if (Kb(line, colon) is { } kb) values[line[..colon]] = kb;
        }
        if (!values.TryGetValue("MemTotal", out long total) || total <= 0) return null;
        long available = values.TryGetValue("MemAvailable", out long a) ? a : values.GetValueOrDefault("MemFree");
        long used = total - available;
        if (now - _appsRead >= AppsPeriod || now < _appsRead)
        {
            _appsRead = now;
            _apps = ReadApps();
        }
        return new MemorySample(used / KBPerGB, total / KBPerGB, 100.0 * used / total, available / KBPerGB,
            values.GetValueOrDefault("Committed_AS") / KBPerGB, values.GetValueOrDefault("CommitLimit") / KBPerGB, _apps);
    }

    static IReadOnlyList<AppMemory> ReadApps()
    {
        var processes = new List<(string, double)>();
        foreach (var pid in LinuxFs.Dirs("/proc"))
        {
            if (pid.AsSpan().IndexOfAnyExceptInRange('0', '9') >= 0) continue;
            string? name = null;
            long? anon = null, rss = null;
            foreach (var line in LinuxFs.ReadLines($"/proc/{pid}/status"))
            {
                if (line.StartsWith("Name:", StringComparison.Ordinal)) name = line[5..].Trim();
                else if (line.StartsWith("RssAnon:", StringComparison.Ordinal)) anon = Kb(line, 7);
                else if (line.StartsWith("VmRSS:", StringComparison.Ordinal)) rss = Kb(line, 5);
            }
            if (name is not null && (anon ?? rss) is long kb && kb > 0) processes.Add((name, kb * 1024.0));
        }
        return TopApps.From(processes);
    }

    /// <summary>The number after the colon of a "Key:   1234 kB" line.</summary>
    static long? Kb(string line, int colon) =>
        long.TryParse(line[(colon + 1)..].Trim().Split(' ')[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long kb) ? kb : null;
}
