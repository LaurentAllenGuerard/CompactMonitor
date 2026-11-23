namespace CompactPerf.Sampling;

// One immutable snapshot per tick. Every field that a platform cannot provide is null and shows as "–".

/// <param name="GHz">Current speed, null when the platform has no live clock.</param>
/// <param name="BaseGHz">Nominal base clock (0 when unknown).</param>
/// <param name="Cores">Per logical processor utilization 0–100 in processor order, for the per-core grid; null when unavailable.</param>
public readonly record struct CpuSample(double Percent, double? GHz, double BaseGHz, int LogicalProcessors, TimeSpan UpTime, IReadOnlyList<float>? Cores = null);

/// <param name="CommittedGB">Committed charge; <paramref name="CommitLimitGB"/> is the commit limit (Task Manager "Committed a/b").</param>
/// <param name="TopApps">The apps with the most private memory, biggest first (TopApps); null when the platform cannot list them.</param>
public readonly record struct MemorySample(double UsedGB, double TotalGB, double Percent, double AvailableGB, double CommittedGB, double CommitLimitGB,
    IReadOnlyList<AppMemory>? TopApps = null);

/// <param name="Name">Process name without ".exe"; every process of that name is added up.</param>
public sealed record AppMemory(string Name, double GB);

/// <summary>
/// The five apps with the most private memory: processes of the same name added up (PDH names a second "chrome"
/// "chrome#1"), without PDH's "_Total" and "Idle" instances.
/// </summary>
public static class TopApps
{
    public const int Count = 5;
    const double GB = 1024.0 * 1024 * 1024;

    public static IReadOnlyList<AppMemory> From(IEnumerable<(string Name, double Bytes)> processes)
    {
        var sums = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (raw, bytes) in processes)
        {
            string name = AppName(raw);
            if (name.Length == 0 || name is "_Total" or "Idle") continue;
            sums[name] = sums.GetValueOrDefault(name) + bytes;
        }
        return sums.OrderByDescending(kv => kv.Value).Take(Count).Select(kv => new AppMemory(kv.Key, kv.Value / GB)).ToList();
    }

    static string AppName(string raw)
    {
        int hash = raw.LastIndexOf('#');
        if (hash > 0 && hash < raw.Length - 1 && raw.AsSpan(hash + 1).IndexOfAnyExceptInRange('0', '9') < 0) raw = raw[..hash];
        return raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? raw[..^4] : raw;
    }
}

/// <param name="Letters">Drive letters as Task Manager prints them in the tile name, e.g. "C: D:" (may be empty).</param>
/// <param name="Type">"SSD (NVMe)", "HDD (SATA)", "SSD (RAID)" … or null while unknown.</param>
public sealed record DiskSample(int Index, string Letters, string? Type, string? Model, double ActivePercent, double? ReadBps, double? WriteBps, double? CapacityBytes);

public sealed record WifiFacts(string Ssid, string PhyType, int SignalQuality, int RxRateKbps, int TxRateKbps)
{
    /// <summary>Connected, but the OS withholds the details (Windows 11 without Location access): the fields show "–".</summary>
    public static readonly WifiFacts Unavailable = new("", "–", 0, 0, 0);
    public bool IsUnavailable => Equals(Unavailable);
}

public sealed record NetFacts(string? IPv4, string? IPv6, string? DnsSuffix, WifiFacts? Wifi)
{
    public static readonly NetFacts Empty = new(null, null, null, null);
}

/// <param name="SendBps">Bits per second (Task Manager shows Kbps).</param>
public sealed record NetSample(string Name, string Description, bool IsWifi, double? SendBps, double? ReceiveBps, NetFacts Facts);

/// <param name="Kind">"Integrated" or "Discrete" on hybrid laptops, null when the driver does not say.</param>
public sealed record GpuSample(int Index, string Name, double? Percent, double? TemperatureC, double? DedicatedUsedGB, string? Kind, double? DedicatedTotalGB = null);

/// <param name="OnBattery">The computer runs on its battery (no AC power); false while plugged in.</param>
/// <param name="Percent">Charge 0–100, null when the system does not know it.</param>
/// <param name="TimeLeft">The system's estimate of the time left on battery; null while plugged in or before it has one.</param>
/// <param name="Saver">Battery saver is on.</param>
public readonly record struct BatterySample(bool OnBattery, int? Percent, TimeSpan? TimeLeft = null, bool Saver = false);

/// <summary>The user's rule "do not show the wired adapters while Wi-Fi is connected" (MetricsOptions.HideWiredWhenWifi).</summary>
public static class NetFilter
{
    public static IReadOnlyList<NetSample> Apply(IReadOnlyList<NetSample> nets, bool hideWiredWhenWifi)
    {
        if (!hideWiredWhenWifi || !nets.Any(n => n.IsWifi && IsConnected(n))) return nets;
        return nets.Where(n => n.IsWifi).ToList();
    }

    /// <summary>Up with a routable address: a link-local 169.254.x.x address (no DHCP answer) means no network.</summary>
    public static bool IsConnected(NetSample n) =>
        (n.Facts.IPv4 is { } v4 && !v4.StartsWith("169.254.", StringComparison.Ordinal)) || n.Facts.IPv6 is not null;
}

/// <param name="Failed">Samplers that threw this tick ("cpu", "memory", "disk", "network", "gpu"): their devices keep
/// their tiles and show "–" instead of disappearing.</param>
/// <param name="InternetFailures">InternetCheck rounds failed in a row (0 answers, 1 failing, 2 or more down); null
/// while the check is off or before its first round ends.</param>
/// <param name="Battery">The power source and the charge; null without a system battery (a desktop).</param>
public sealed record Snapshot(
    DateTime Time,
    CpuSample? Cpu,
    MemorySample? Memory,
    IReadOnlyList<DiskSample> Disks,
    IReadOnlyList<NetSample> Nets,
    IReadOnlyList<GpuSample> Gpus,
    IReadOnlyList<string>? Failed = null,
    int? InternetFailures = null,
    BatterySample? Battery = null)
{
    public bool HasFailed(string sampler) => Failed is not null && Failed.Contains(sampler);

    public static Snapshot Empty(DateTime time) =>
        new(time, null, null, Array.Empty<DiskSample>(), Array.Empty<NetSample>(), Array.Empty<GpuSample>());
}
