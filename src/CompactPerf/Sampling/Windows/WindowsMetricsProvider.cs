using System.Diagnostics;
using System.Runtime.Versioning;

namespace CompactPerf.Sampling.Windows;

/// <summary>
/// The Task Manager-exact provider: PDH counters, GlobalMemoryStatusEx, interface octets, WLAN API, D3DKMT.
/// Every sampler is constructed and read on its own: one that fails shows "–" for its device and logs once
/// a minute, the others keep working.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsMetricsProvider : IMetricsProvider
{
    readonly PdhQuery _pdh;
    readonly CpuSampler? _cpu;
    readonly MemorySampler? _memory;
    readonly DiskSampler? _disk;
    readonly NetworkSampler? _network;
    readonly GpuSampler? _gpu;
    readonly BatterySampler? _battery;

    public string Name => "windows";
    public string? Diagnostics { get; private set; }

    public WindowsMetricsProvider()
    {
        _pdh = new PdhQuery(); // if PDH itself is unusable the whole provider is, and Create() falls back
        _cpu = Try(() => new CpuSampler(_pdh), "cpu");
        _memory = Try(() => new MemorySampler(), "memory");
        _disk = Try(() => new DiskSampler(_pdh), "disk");
        _network = Try(() => new NetworkSampler(), "network");
        _gpu = Try(() => new GpuSampler(_pdh), "gpu");
        _battery = Try(() => new BatterySampler(), "battery");
        _pdh.Collect(); // first collection: rate counters need two samples before they report a value
    }

    static T? Try<T>(Func<T> make, string what) where T : class
    {
        try { return make(); }
        catch (Exception ex)
        {
            Log.Write($"{what} sampler unavailable, its values show as –: {ex.Message}");
            return null;
        }
    }

    /// <summary>Test aid: COMPACTPERF_FAULT=gpu (or cpu, memory, disk, network, pdh) makes that sampler throw every tick.</summary>
    static readonly string? InjectedFault = Environment.GetEnvironmentVariable("COMPACTPERF_FAULT");

    T Guard<T>(Func<T> read, string what, T fallback, List<string>? failed = null)
    {
        try
        {
            if (InjectedFault == what) throw new InvalidOperationException("injected fault for testing");
            return read();
        }
        catch (Exception ex)
        {
            Log.Write($"{what} sample failed: {ex.Message}");
            failed?.Add(what);
            return fallback;
        }
    }

    public Snapshot Sample()
    {
        var now = DateTime.Now;
        var sw = Stopwatch.StartNew();
        var failed = new List<string>(2);
        bool collected = Guard(() => _pdh.Collect(), "pdh", false, failed);
        if (!collected) failed.AddRange(new[] { "cpu", "disk", "gpu" }); // nothing counter-based is trustworthy this tick
        double tCollect = Lap(sw);
        var cpu = collected && _cpu is not null ? Guard(() => _cpu.Read(_pdh), "cpu", null, failed) : null;
        double tCpu = Lap(sw);
        var memory = _memory is not null ? Guard(() => _memory.Read(now), "memory", null, failed) : null;
        double tMem = Lap(sw);
        var disks = collected && _disk is not null ? Guard(() => _disk.Read(_pdh), "disk", Array.Empty<DiskSample>(), failed) : Array.Empty<DiskSample>();
        double tDisk = Lap(sw);
        var nets = _network is not null ? Guard(() => _network.Read(now), "network", Array.Empty<NetSample>(), failed) : Array.Empty<NetSample>();
        double tNet = Lap(sw);
        var gpus = collected && _gpu is not null ? Guard(() => _gpu.Read(_pdh, now), "gpu", Array.Empty<GpuSample>(), failed) : Array.Empty<GpuSample>();
        double tGpu = Lap(sw);
        var battery = _battery is not null ? Guard(() => _battery.Read(), "battery", (BatterySample?)null, failed) : null;
        double tBattery = Lap(sw);
        Diagnostics = $"collect {tCollect:0.0} cpu {tCpu:0.0} mem {tMem:0.0} disk {tDisk:0.0} net {tNet:0.0} gpu {tGpu:0.0} battery {tBattery:0.0} ms";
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
        Guard(() => _pdh.Collect(), "pdh", false); // first collection after a pause: the next one yields real rates again
        _network?.Resync();
    }

    public void NotifyDeviceChange()
    {
        Log.Write("device change: disk facts, adapters and GPUs will be re-read");
        _disk?.ScheduleStaticReload();
        _network?.MarkDirty();
        _gpu?.ScheduleReenumeration();
    }

    public void Dispose()
    {
        _network?.Dispose();
        _gpu?.Dispose();
        _pdh.Dispose();
    }
}
