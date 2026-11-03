using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CompactPerf.Native;

namespace CompactPerf.Sampling.Windows;

/// <summary>
/// Adapters, names and LUIDs from D3DKMT (no COM), utilization from the "GPU Engine" counters grouped by LUID
/// (sum per engine type, then the busiest engine, which is Task Manager's headline number),
/// temperature from D3DKMT_ADAPTER_PERFDATA (the same source Task Manager reads; needs a WDDM 2.4+ driver).
/// Adapters are re-enumerated when a counter names a LUID this sampler does not know (an eGPU was plugged in),
/// on a device-change notification, and every two minutes; if enumeration fails, the LUIDs seen in the counters
/// still get a tile each so utilization is never lost.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class GpuSampler : IDisposable
{
    sealed class Adapter
    {
        public uint Handle;
        public long Luid;
        public string Name = "";
        public int Index;
        public string? Kind;            // "Integrated" / "Discrete" when the driver says so
        public double? DedicatedTotalGB; // the dedicated video memory segment, for the VRAM curve
        public bool PerfDataSupported = true;
    }

    const int PerfDataSize = 64;
    const uint ADAPTERTYPE_HYBRID_DISCRETE = 0x10;
    const uint ADAPTERTYPE_HYBRID_INTEGRATED = 0x20;
    const uint ADAPTERTYPE_COMPUTE_ONLY = 0x800;
    static readonly TimeSpan ReenumerateEvery = TimeSpan.FromMinutes(2);
    static readonly TimeSpan ReenumerateMinGap = TimeSpan.FromSeconds(10);

    readonly List<Adapter> _adapters = new();
    readonly HashSet<long> _ignoredLuids = new();   // software, compute-only and non-render adapters: their counters are not tiles
    readonly nint? _engine;
    readonly nint? _memory;
    readonly nint _perfBuffer = Marshal.AllocHGlobal(PerfDataSize);
    DateTime _lastEnumeration;
    volatile bool _reenumerate;

    public GpuSampler(PdhQuery query)
    {
        _engine = query.Add(@"\GPU Engine(*)\Utilization Percentage");
        _memory = query.Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
        Enumerate(DateTime.Now);
    }

    public void ScheduleReenumeration() => _reenumerate = true;

    void Enumerate(DateTime now)
    {
        _lastEnumeration = now;
        _reenumerate = false;
        var found = new List<Adapter>();
        var ignored = new HashSet<long>();
        var enumerate = new D3DKMT.ENUMADAPTERS2();
        int status = D3DKMT.D3DKMTEnumAdapters2(ref enumerate);
        if (status != 0 || enumerate.NumAdapters == 0)
        {
            Log.Write($"gpu: D3DKMTEnumAdapters2 returned 0x{status:X8} with {enumerate.NumAdapters} adapters; tiles come from the counters alone");
        }
        else
        {
            int itemSize = Marshal.SizeOf<D3DKMT.ADAPTERINFO>();
            nint buffer = Marshal.AllocHGlobal(itemSize * (int)enumerate.NumAdapters);
            try
            {
                enumerate.pAdapters = buffer;
                if (D3DKMT.D3DKMTEnumAdapters2(ref enumerate) == 0)
                {
                    for (int i = 0; i < enumerate.NumAdapters; i++)
                    {
                        var info = Marshal.PtrToStructure<D3DKMT.ADAPTERINFO>(buffer + i * itemSize);
                        uint type = QueryUInt(info.hAdapter, D3DKMT.KMTQAITYPE_ADAPTERTYPE) ?? 0;
                        bool software = (type & D3DKMT.ADAPTERTYPE_SOFTWARE) != 0;
                        bool render = (type & D3DKMT.ADAPTERTYPE_RENDER) != 0;
                        bool computeOnly = (type & ADAPTERTYPE_COMPUTE_ONLY) != 0;
                        string name = QueryName(info.hAdapter) ?? "GPU";
                        long luid = ((long)info.AdapterLuid.HighPart << 32) | info.AdapterLuid.LowPart;
                        if (software || !render || computeOnly)
                        {
                            ignored.Add(luid);
                            var close = new D3DKMT.CLOSEADAPTER { hAdapter = info.hAdapter };
                            D3DKMT.D3DKMTCloseAdapter(ref close);
                            continue;
                        }
                        string? kind = (type & ADAPTERTYPE_HYBRID_INTEGRATED) != 0 ? "Integrated"
                                     : (type & ADAPTERTYPE_HYBRID_DISCRETE) != 0 ? "Discrete" : null;
                        found.Add(new Adapter { Handle = info.hAdapter, Luid = luid, Name = name, Kind = kind, DedicatedTotalGB = QuerySegmentSize(info.hAdapter) });
                    }
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        // keep the perf-data verdict of adapters we already knew, release handles of the ones we replace
        foreach (var old in _adapters)
        {
            var same = found.FirstOrDefault(a => a.Luid == old.Luid);
            if (same is not null) same.PerfDataSupported = old.PerfDataSupported;
            if (old.Handle != 0) { var close = new D3DKMT.CLOSEADAPTER { hAdapter = old.Handle }; D3DKMT.D3DKMTCloseAdapter(ref close); }
        }
        _adapters.Clear();
        _adapters.AddRange(found);
        for (int i = 0; i < _adapters.Count; i++) _adapters[i].Index = i;
        _ignoredLuids.Clear();
        _ignoredLuids.UnionWith(ignored);
        Log.Write("gpu: " + (_adapters.Count == 0 ? "no adapters from D3DKMT" : string.Join("; ", _adapters.Select(a => $"{a.Index}={a.Name}{(a.Kind is null ? "" : " (" + a.Kind + ")")} luid=0x{a.Luid:X} vram={(a.DedicatedTotalGB is { } v ? v.ToString("0.0") + " GB" : "?")}"))));
    }

    static uint? QueryUInt(uint adapter, uint type)
    {
        nint buffer = Marshal.AllocHGlobal(4);
        try
        {
            Marshal.WriteInt32(buffer, 0);
            var q = new D3DKMT.QUERYADAPTERINFO { hAdapter = adapter, Type = type, pPrivateDriverData = buffer, PrivateDriverDataSize = 4 };
            return D3DKMT.D3DKMTQueryAdapterInfo(ref q) == 0 ? (uint)Marshal.ReadInt32(buffer) : null;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>The dedicated video memory size in GB (first ULONGLONG of D3DKMT_SEGMENTSIZEINFO), null when unknown or zero.</summary>
    static double? QuerySegmentSize(uint adapter)
    {
        const int size = 24;
        nint buffer = Marshal.AllocHGlobal(size);
        try
        {
            for (int i = 0; i < size; i += 8) Marshal.WriteInt64(buffer, i, 0);
            var q = new D3DKMT.QUERYADAPTERINFO { hAdapter = adapter, Type = D3DKMT.KMTQAITYPE_GETSEGMENTSIZE, pPrivateDriverData = buffer, PrivateDriverDataSize = size };
            if (D3DKMT.D3DKMTQueryAdapterInfo(ref q) != 0) return null;
            long bytes = Marshal.ReadInt64(buffer);
            return bytes > 0 ? bytes / (1024.0 * 1024 * 1024) : null;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    static string? QueryName(uint adapter)
    {
        const int size = 4 * 260 * 2; // D3DKMT_ADAPTERREGISTRYINFO: four WCHAR[MAX_PATH] strings; AdapterString is the first
        nint buffer = Marshal.AllocHGlobal(size);
        try
        {
            for (int i = 0; i < size; i += 8) Marshal.WriteInt64(buffer, i, 0);
            var q = new D3DKMT.QUERYADAPTERINFO { hAdapter = adapter, Type = D3DKMT.KMTQAITYPE_ADAPTERREGISTRYINFO, pPrivateDriverData = buffer, PrivateDriverDataSize = size };
            if (D3DKMT.D3DKMTQueryAdapterInfo(ref q) != 0) return null;
            string? name = Marshal.PtrToStringUni(buffer);
            return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    double? ReadTemperature(Adapter adapter)
    {
        if (!adapter.PerfDataSupported || adapter.Handle == 0) return null;
        for (int i = 0; i < PerfDataSize; i += 8) Marshal.WriteInt64(_perfBuffer, i, 0);
        var q = new D3DKMT.QUERYADAPTERINFO { hAdapter = adapter.Handle, Type = D3DKMT.KMTQAITYPE_ADAPTERPERFDATA, pPrivateDriverData = _perfBuffer, PrivateDriverDataSize = PerfDataSize };
        int status = D3DKMT.D3DKMTQueryAdapterInfo(ref q);
        if (status != 0)
        {
            adapter.PerfDataSupported = false;
            Log.Write($"gpu: {adapter.Name}: no performance data (0x{status:X8}); temperature shows as –");
            return null;
        }
        uint deciCelsius = (uint)Marshal.ReadInt32(_perfBuffer, 56);
        return deciCelsius == 0 ? null : deciCelsius / 10.0;
    }

    public IReadOnlyList<GpuSample> Read(PdhQuery query, DateTime now)
    {
        var perEngine = Aggregate(query.Array(_engine));
        var memory = new Dictionary<long, double>();
        foreach (var (name, value) in query.Array(_memory))
        {
            if (!TryParseInstance(name, out long luid, out _)) continue;
            memory[luid] = memory.GetValueOrDefault(luid) + value;
        }

        bool IsUnknown(long luid) => !_ignoredLuids.Contains(luid) && _adapters.All(a => a.Luid != luid);
        bool unknownLuid = perEngine.Keys.Any(IsUnknown);
        if ((_reenumerate || unknownLuid || now - _lastEnumeration > ReenumerateEvery) && now - _lastEnumeration > ReenumerateMinGap)
        {
            Enumerate(now);
            // counters for a LUID the driver stack does not list at all: still worth a tile, without name or temperature
            foreach (var luid in perEngine.Keys.Where(IsUnknown).ToList())
            {
                _adapters.Add(new Adapter { Luid = luid, Name = "GPU", Index = _adapters.Count, PerfDataSupported = false });
                Log.Write($"gpu: counters for unlisted adapter luid=0x{luid:X}; shown without name or temperature");
            }
        }

        var list = new List<GpuSample>(_adapters.Count);
        foreach (var a in _adapters)
        {
            double? percent = perEngine.TryGetValue(a.Luid, out var p) ? Math.Clamp(p, 0, 100) : (_engine is null ? null : 0);
            list.Add(new GpuSample(a.Index, a.Name, percent, ReadTemperature(a),
                memory.TryGetValue(a.Luid, out var bytes) ? bytes / (1024.0 * 1024 * 1024) : null, a.Kind, a.DedicatedTotalGB));
        }
        return list;
    }

    /// <summary>Task Manager's headline per adapter: utilization summed over processes per engine type, then the busiest engine type.</summary>
    internal static Dictionary<long, double> Aggregate(IEnumerable<(string Name, double Value)> engineInstances)
    {
        var perType = new Dictionary<(long Luid, string Engine), double>();
        foreach (var (name, value) in engineInstances)
        {
            if (!TryParseInstance(name, out long luid, out string engine)) continue;
            perType[(luid, engine)] = perType.GetValueOrDefault((luid, engine)) + value;
        }
        var busiest = new Dictionary<long, double>();
        foreach (var kv in perType)
            busiest[kv.Key.Luid] = Math.Max(busiest.GetValueOrDefault(kv.Key.Luid), kv.Value);
        return busiest;
    }

    /// <summary>Parses "pid_1234_luid_0x00000000_0x0000F5B8_phys_0_eng_0_engtype_3D" (or the memory counter's "luid_…_phys_0").</summary>
    internal static bool TryParseInstance(string name, out long luid, out string engine)
    {
        luid = 0; engine = "";
        int i = name.IndexOf("luid_0x", StringComparison.Ordinal);
        if (i < 0) return false;
        int high = i + 7;
        int j = name.IndexOf("_0x", high, StringComparison.Ordinal);
        if (j < 0) return false;
        int low = j + 3;
        if (!uint.TryParse(name.AsSpan(high, j - high), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hi)) return false;
        int lowEnd = name.IndexOf('_', low);
        if (lowEnd < 0) lowEnd = name.Length;
        if (!uint.TryParse(name.AsSpan(low, lowEnd - low), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint lo)) return false;
        luid = ((long)(int)hi << 32) | lo;
        int k = name.IndexOf("engtype_", StringComparison.Ordinal);
        engine = k < 0 ? "" : name[(k + 8)..];
        return true;
    }

    public void Dispose()
    {
        foreach (var a in _adapters)
        {
            if (a.Handle == 0) continue;
            var close = new D3DKMT.CLOSEADAPTER { hAdapter = a.Handle };
            D3DKMT.D3DKMTCloseAdapter(ref close);
        }
        _adapters.Clear();
        Marshal.FreeHGlobal(_perfBuffer);
    }
}
