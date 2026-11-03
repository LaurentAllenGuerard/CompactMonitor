using System.Globalization;

namespace CompactPerf.Sampling.Linux;

/// <summary>
/// Whole disks from /sys/block (loop, ram, zram, dm, md and optical devices skipped), active time from the
/// io_ticks delta in /proc/diskstats, read/write bytes from the sector counters, media type from
/// queue/rotational, bus from the device path (nvme, usb, ata…), model and size from sysfs, and the mount
/// points of the disk's partitions in place of Windows drive letters.
/// </summary>
internal sealed class LinuxDiskSampler
{
    sealed class Disk
    {
        public string Name = "";
        public int Index;
        public string Mounts = "";
        public string? Type;
        public string? Model;
        public double? Capacity;
        public long RdSectors, WrSectors, IoTicks;
        public DateTime Last;
    }

    readonly List<Disk> _disks = new();
    DateTime _lastScan;
    volatile bool _rescan = true;

    public void ScheduleRescan() => _rescan = true;

    public void Resync() { foreach (var d in _disks) d.Last = default; }

    static bool IsWholeDisk(string n) =>
        !(n.StartsWith("loop") || n.StartsWith("ram") || n.StartsWith("zram") || n.StartsWith("dm-") ||
          n.StartsWith("sr") || n.StartsWith("md") || n.StartsWith("fd") || n.StartsWith("nbd"));

    internal static string? BusFromPath(string path, string name)
    {
        if (path.Contains("/nvme/") || name.StartsWith("nvme")) return "NVMe";
        if (path.Contains("/usb")) return "USB";
        if (path.Contains("/ata")) return "SATA";
        if (path.Contains("virtio") || path.Contains("/vbd") || path.Contains("xen")) return "Virtual";
        if (path.Contains("mmc") || name.StartsWith("mmcblk")) return "SD";
        if (path.Contains("/scsi") || path.Contains("/host")) return "SCSI";
        return null;
    }

    void Scan(DateTime now)
    {
        _rescan = false;
        _lastScan = now;
        var mountsByPartition = new Dictionary<string, List<string>>();
        foreach (var line in LinuxFs.ReadLines("/proc/mounts"))
        {
            var p = line.Split(' ');
            if (p.Length < 2 || !p[0].StartsWith("/dev/")) continue;
            string partition = p[0][5..];
            if (!mountsByPartition.TryGetValue(partition, out var list)) mountsByPartition[partition] = list = new List<string>();
            list.Add(p[1].Replace("\\040", " "));
        }

        var old = _disks.ToDictionary(d => d.Name);
        var found = new List<Disk>();
        foreach (var name in LinuxFs.Dirs("/sys/block").Where(IsWholeDisk))
        {
            var disk = old.TryGetValue(name, out var existing) ? existing : new Disk { Name = name };
            var mounts = new List<string>();
            if (mountsByPartition.TryGetValue(name, out var own)) mounts.AddRange(own);
            foreach (var part in LinuxFs.Dirs($"/sys/block/{name}").Where(s => s.StartsWith(name)))
                if (mountsByPartition.TryGetValue(part, out var m)) mounts.AddRange(m);
            disk.Mounts = string.Join(" ", mounts.Distinct().OrderBy(m => m.Length).ThenBy(m => m, StringComparer.Ordinal).Take(3));

            bool? rotational = LinuxFs.ReadLong($"/sys/block/{name}/queue/rotational") is { } r ? r == 1 : null;
            string media = rotational is null ? "Disk" : rotational.Value ? "HDD" : "SSD";
            string? bus = BusFromPath(LinuxFs.LinkTarget($"/sys/block/{name}") ?? "", name);
            disk.Type = bus is null ? media : $"{media} ({bus})";
            string model = (LinuxFs.ReadText($"/sys/block/{name}/device/model") ?? "").Trim();
            disk.Model = model.Length > 0 ? model : null;
            disk.Capacity = LinuxFs.ReadLong($"/sys/block/{name}/size") is { } sectors && sectors > 0 ? sectors * 512.0 : null;
            found.Add(disk);
        }
        for (int i = 0; i < found.Count; i++) found[i].Index = i;
        if (!found.Select(d => d.Name).SequenceEqual(_disks.Select(d => d.Name)))
            Log.Write("disk: " + string.Join("; ", found.Select(d => $"{d.Index}={d.Name} [{d.Mounts}] {d.Type} {d.Model}")));
        _disks.Clear();
        _disks.AddRange(found);
    }

    public IReadOnlyList<DiskSample> Read(DateTime now)
    {
        if (_rescan || now - _lastScan > TimeSpan.FromSeconds(60)) Scan(now);

        // /proc/diskstats: major minor name rd_ios rd_merges rd_sectors rd_ticks wr_ios wr_merges wr_sectors wr_ticks in_flight io_ticks time_in_queue …
        var stats = new Dictionary<string, (long Rd, long Wr, long Ticks)>();
        foreach (var line in LinuxFs.ReadLines("/proc/diskstats"))
        {
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 14) continue;
            stats[p[2]] = (long.Parse(p[5], CultureInfo.InvariantCulture), long.Parse(p[9], CultureInfo.InvariantCulture), long.Parse(p[12], CultureInfo.InvariantCulture));
        }

        var list = new List<DiskSample>(_disks.Count);
        foreach (var d in _disks)
        {
            double active = 0; double? readBps = null, writeBps = null;
            if (stats.TryGetValue(d.Name, out var s))
            {
                double dt = (now - d.Last).TotalSeconds;
                if (d.Last != default && dt > 0.2)
                {
                    active = Math.Clamp((s.Ticks - d.IoTicks) / (dt * 1000) * 100, 0, 100);
                    readBps = Math.Max(0, s.Rd - d.RdSectors) * 512 / dt;
                    writeBps = Math.Max(0, s.Wr - d.WrSectors) * 512 / dt;
                }
                d.RdSectors = s.Rd; d.WrSectors = s.Wr; d.IoTicks = s.Ticks; d.Last = now;
            }
            list.Add(new DiskSample(d.Index, d.Mounts, d.Type, d.Model, active, readBps, writeBps, d.Capacity));
        }
        return list;
    }
}
