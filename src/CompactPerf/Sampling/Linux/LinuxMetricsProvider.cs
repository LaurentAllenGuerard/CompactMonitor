using System.Diagnostics;

namespace CompactPerf.Sampling.Linux;

/// <summary>The Linux provider: /proc, /sys, NVML and iw (PLAN.md §3.7). Same isolation rules as the Windows one.</summary>
internal sealed class LinuxMetricsProvider : IMetricsProvider
{
    readonly LinuxCpuSampler? _cpu;
    readonly LinuxMemorySampler? _memory;
    readonly LinuxDiskSampler? _disk;
    readonly LinuxNetworkSampler? _network;
    readonly LinuxGpuSampler? _gpu;
    readonly LinuxBatterySampler? _battery;

    public string Name => "linux";
    public string? Diagnostics { get; private set; }

    public LinuxMetricsProvider()
    {
        if (!LinuxFs.Exists("/proc/stat")) throw new InvalidOperationException("/proc/stat is missing; this is not a Linux system");
        _cpu = Try(() => new LinuxCpuSampler(), "cpu");
        _memory = Try(() => new LinuxMemorySampler(), "memory");
        _disk = Try(() => new LinuxDiskSampler(), "disk");
        _network = Try(() => new LinuxNetworkSampler(), "network");
        _gpu = Try(() => new LinuxGpuSampler(), "gpu");
        _battery = Try(() => new LinuxBatterySampler(), "battery");
        _cpu?.Read(); // prime the /proc/stat delta so the first tick has a value
    }

    static T? Try<T>(Func<T> make, string what) where T : class
    {
        try { return make(); }
        catch (Exception ex) { Log.Write($"{what} sampler unavailable, its values show as –: {ex.Message}"); return null; }
    }

    static readonly string? InjectedFault = Environment.GetEnvironmentVariable("COMPACTPERF_FAULT");

    static T Guard<T>(Func<T> read, string what, T fallback, List<string> failed)
    {
        try
        {
            if (InjectedFault == what) throw new InvalidOperationException("injected fault for testing");
            return read();
        }
        catch (Exception ex)
        {
            Log.Write($"{what} sample failed: {ex.Message}");
            failed.Add(what);
            return fallback;
        }
    }

    public Snapshot Sample()
    {
        var now = DateTime.Now;
        var sw = Stopwatch.StartNew();
        var failed = new List<string>(2);
        var cpu = _cpu is not null ? Guard(() => _cpu.Read(), "cpu", null, failed) : null;
        double tCpu = Lap(sw);
        var memory = _memory is not null ? Guard(() => _memory.Read(now), "memory", null, failed) : null;
        double tMem = Lap(sw);
        var disks = _disk is not null ? Guard(() => _disk.Read(now), "disk", Array.Empty<DiskSample>(), failed) : Array.Empty<DiskSample>();
        double tDisk = Lap(sw);
        var nets = _network is not null ? Guard(() => _network.Read(now), "network", Array.Empty<NetSample>(), failed) : Array.Empty<NetSample>();
        double tNet = Lap(sw);
        var gpus = _gpu is not null ? Guard(() => _gpu.Read(now), "gpu", Array.Empty<GpuSample>(), failed) : Array.Empty<GpuSample>();
        double tGpu = Lap(sw);
        var battery = _battery is not null ? Guard(() => _battery.Read(), "battery", (BatterySample?)null, failed) : null;
        double tBattery = Lap(sw);
        Diagnostics = $"cpu {tCpu:0.0} mem {tMem:0.0} disk {tDisk:0.0} net {tNet:0.0} gpu {tGpu:0.0} battery {tBattery:0.0} ms";
        return new Snapshot(now, cpu, memory, disks, nets, gpus, failed.Count == 0 ? null : failed, Battery: battery);
    }

    static double Lap(Stopwatch sw)
    {
        double ms = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        return ms;
    }

    public void Resync()
    {
        _cpu?.Read();
        _disk?.Resync();
        _network?.Resync();
    }

    public void NotifyDeviceChange()
    {
        Log.Write("device change: disks, adapters and GPUs will be re-read");
        _disk?.ScheduleRescan();
        _network?.MarkDirty();
        _gpu?.ScheduleReenumeration();
    }

    public void Dispose() => _gpu?.Dispose();
}
