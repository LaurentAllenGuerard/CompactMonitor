namespace CompactPerf.Sampling.Linux;

/// <summary>
/// CPU % from the first line of /proc/stat (busy = total − idle − iowait, as a delta between ticks).
/// Clock = mean of the cores' scaling_cur_freq, falling back to "cpu MHz" in /proc/cpuinfo; base clock from
/// cpufreq's base_frequency or cpuinfo_max_freq.
/// </summary>
internal sealed class LinuxCpuSampler
{
    long _prevTotal, _prevBusy;
    bool _primed;
    readonly string[] _freqFiles;
    readonly double _baseGHz;
    readonly Dictionary<string, (long Total, long Busy)> _prevCores = new();

    public LinuxCpuSampler()
    {
        _freqFiles = LinuxFs.Dirs("/sys/devices/system/cpu")
            .Where(d => d.StartsWith("cpu") && d.Length > 3 && char.IsDigit(d[3]))
            .Select(d => $"/sys/devices/system/cpu/{d}/cpufreq/scaling_cur_freq")
            .Where(LinuxFs.Exists)
            .ToArray();
        _baseGHz = ReadKHzAsGHz("/sys/devices/system/cpu/cpu0/cpufreq/base_frequency")
                   ?? ReadKHzAsGHz("/sys/devices/system/cpu/cpu0/cpufreq/cpuinfo_max_freq") ?? 0;
        Log.Write($"cpu: {_freqFiles.Length} cpufreq files, base {_baseGHz:0.00} GHz");
    }

    static (long Total, long Busy)? Parse(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5) return null;
        long[] v = parts.Skip(1).Select(p => long.Parse(p, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        long idle = v[3] + (v.Length > 4 ? v[4] : 0);                 // idle + iowait
        long total = v.Take(Math.Min(v.Length, 8)).Sum();             // user … steal; guest time is already inside user/nice
        return (total, total - idle);
    }

    public CpuSample? Read()
    {
        var lines = LinuxFs.ReadLines("/proc/stat");
        string? line = lines.FirstOrDefault(l => l.StartsWith("cpu "));
        if (line is null || Parse(line) is not var (total, busy)) return null;

        double? percent = null;
        if (_primed)
        {
            long dt = total - _prevTotal, db = busy - _prevBusy;
            percent = dt > 0 ? Math.Clamp(100.0 * db / dt, 0, 100) : 0;
        }
        _prevTotal = total; _prevBusy = busy;

        // per core: "cpu0 …", "cpu1 …" in processor order
        var cores = new List<float>();
        foreach (var l in lines)
        {
            if (!l.StartsWith("cpu") || l.Length < 4 || !char.IsDigit(l[3])) continue;
            string name = l[..l.IndexOf(' ')];
            if (Parse(l) is not var (ct, cb)) continue;
            if (_primed && _prevCores.TryGetValue(name, out var prev))
            {
                long dt = ct - prev.Total, db = cb - prev.Busy;
                cores.Add((float)(dt > 0 ? Math.Clamp(100.0 * db / dt, 0, 100) : 0));
            }
            _prevCores[name] = (ct, cb);
        }
        _primed = true;
        if (percent is null) return null;

        double? ghz = null;
        if (_freqFiles.Length > 0)
        {
            double sum = 0; int n = 0;
            foreach (var f in _freqFiles)
                if (ReadKHzAsGHz(f) is { } g) { sum += g; n++; }
            if (n > 0) ghz = sum / n;
        }
        ghz ??= ReadCpuInfoGHz();

        double seconds = 0;
        var up = LinuxFs.ReadText("/proc/uptime");
        if (up is not null && double.TryParse(up.Split(' ')[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s)) seconds = s;
        return new CpuSample(percent.Value, ghz, _baseGHz, Environment.ProcessorCount, TimeSpan.FromSeconds(seconds), cores.Count > 0 ? cores : null);
    }

    static double? ReadKHzAsGHz(string path) =>
        LinuxFs.ReadLong(path) is { } khz && khz > 0 ? khz / 1e6 : null;

    static double? ReadCpuInfoGHz()
    {
        var mhz = new List<double>();
        foreach (var line in LinuxFs.ReadLines("/proc/cpuinfo"))
        {
            if (!line.StartsWith("cpu MHz")) continue;
            int colon = line.IndexOf(':');
            if (colon > 0 && double.TryParse(line[(colon + 1)..].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var m)) mhz.Add(m);
        }
        return mhz.Count > 0 ? mhz.Average() / 1000 : null;
    }
}
