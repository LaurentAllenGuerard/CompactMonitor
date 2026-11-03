using System.Management;
using System.Runtime.Versioning;

namespace CompactPerf.Sampling.Windows;

/// <summary>
/// Active time = 100 − "% Idle Time" per PhysicalDisk instance (Task Manager's definition).
/// The instance name "0 C: D:" already carries the index and drive letters Task Manager prints.
/// Media and bus type come from MSFT_PhysicalDisk once, on a background task.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class DiskSampler
{
    readonly nint? _idle;
    readonly nint? _read;
    readonly nint? _write;
    readonly object _gate = new();
    Dictionary<int, (string Type, string Model, double Size)> _static = new();
    DateTime _lastStaticLoad;
    int _loading;
    volatile bool _reloadRequested;

    public DiskSampler(PdhQuery query)
    {
        _idle = query.Add(@"\PhysicalDisk(*)\% Idle Time");
        _read = query.Add(@"\PhysicalDisk(*)\Disk Read Bytes/sec");
        _write = query.Add(@"\PhysicalDisk(*)\Disk Write Bytes/sec");
        StartStaticLoad();
    }

    /// <summary>A disk came or went: read media and bus types again at the next tick.</summary>
    public void ScheduleStaticReload() => _reloadRequested = true;

    void StartStaticLoad()
    {
        if (Interlocked.Exchange(ref _loading, 1) == 1) return; // one WMI query at a time
        _reloadRequested = false;
        _lastStaticLoad = DateTime.Now;
        Task.Run(() => { try { LoadStaticFacts(); } finally { Interlocked.Exchange(ref _loading, 0); } });
    }

    /// <summary>"0 C: D:" → (0, "C: D:"); "1" → (1, ""); "_Total" → null.</summary>
    public static (int Index, string Letters)? ParseInstanceName(string name)
    {
        if (name == "_Total") return null;
        int space = name.IndexOf(' ');
        string indexText = space < 0 ? name : name[..space];
        if (!int.TryParse(indexText, out int index)) return null;
        return (index, space < 0 ? "" : name[(space + 1)..].Trim());
    }

    void LoadStaticFacts()
    {
        try
        {
            var result = new Dictionary<int, (string, string, double)>();
            using var searcher = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage",
                "SELECT DeviceId, MediaType, BusType, FriendlyName, Size FROM MSFT_PhysicalDisk");
            foreach (ManagementBaseObject disk in searcher.Get())
            {
                if (!int.TryParse(disk["DeviceId"]?.ToString(), out int id)) continue;
                int media = Convert.ToInt32(disk["MediaType"] ?? 0);
                int bus = Convert.ToInt32(disk["BusType"] ?? 0);
                double size = Convert.ToDouble(disk["Size"] ?? 0);
                result[id] = (TypeName(media, bus), disk["FriendlyName"]?.ToString() ?? "", size);
            }
            lock (_gate) _static = result;
            Log.Write("disk: " + string.Join("; ", result.Select(kv => $"{kv.Key}={kv.Value.Item1} [{kv.Value.Item2}] {kv.Value.Item3 / (1024.0 * 1024 * 1024):0.0} GB")));
        }
        catch (Exception ex)
        {
            Log.Write("disk: MSFT_PhysicalDisk query failed: " + ex.Message);
        }
    }

    /// <summary>Task Manager prints the media type and, in parentheses, the bus type: "SSD (NVMe)", "SSD (RAID)", "HDD (SATA)".</summary>
    static string TypeName(int media, int bus)
    {
        string m = media switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => "Disk" };
        string? b = bus switch
        {
            1 => "SCSI", 2 => "ATAPI", 3 => "ATA", 7 => "USB", 8 => "RAID", 9 => "iSCSI", 10 => "SAS",
            11 => "SATA", 12 => "SD", 13 => "MMC", 14 => "Virtual", 16 => "Storage Spaces", 17 => "NVMe", _ => null
        };
        return b is null ? m : $"{m} ({b})";
    }

    public IReadOnlyList<DiskSample> Read(PdhQuery query)
    {
        var reads = new Dictionary<string, double>();
        foreach (var (name, value) in query.Array(_read)) reads[name] = value;
        var writes = new Dictionary<string, double>();
        foreach (var (name, value) in query.Array(_write)) writes[name] = value;

        Dictionary<int, (string Type, string Model, double Size)> facts;
        lock (_gate) facts = _static;

        var list = new List<DiskSample>();
        bool unknownDisk = false;
        foreach (var (name, idle) in query.Array(_idle))
        {
            if (ParseInstanceName(name) is not var (index, letters)) continue;
            bool known = facts.TryGetValue(index, out var f);
            if (!known && facts.Count > 0) unknownDisk = true;
            list.Add(new DiskSample(index, letters, f.Type, f.Model, Math.Clamp(100 - idle, 0, 100),
                reads.TryGetValue(name, out var r) ? r : null,
                writes.TryGetValue(name, out var w) ? w : null,
                known && f.Size > 0 ? f.Size : null));
        }
        list.Sort((a, b) => a.Index.CompareTo(b.Index));
        // an explicit device-change reloads after a short settle time; an unknown disk index (no notification seen) at most every 30 s
        var sinceLoad = DateTime.Now - _lastStaticLoad;
        if ((_reloadRequested && sinceLoad > TimeSpan.FromSeconds(3)) || (unknownDisk && sinceLoad > TimeSpan.FromSeconds(30)))
            StartStaticLoad();
        return list;
    }
}
