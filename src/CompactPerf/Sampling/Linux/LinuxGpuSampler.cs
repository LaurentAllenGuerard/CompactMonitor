using System.Text;
using System.Text.RegularExpressions;
using CompactPerf.Native;

namespace CompactPerf.Sampling.Linux;

/// <summary>
/// NVIDIA through NVML (name, utilization, temperature, memory), AMD through sysfs (gpu_busy_percent, hwmon
/// temperature, VRAM counters), Intel through sysfs with utilization unavailable ("–"): the closest honest
/// numbers; Task Manager's "busiest engine" definition has no equivalent here.
/// </summary>
internal sealed class LinuxGpuSampler : IDisposable
{
    sealed class Card
    {
        public int Index;
        public string Name = "";
        public string Vendor = "";
        public nint NvmlHandle;
        public string? SysDir;
    }

    const double GB = 1024.0 * 1024 * 1024;
    static readonly Regex CardName = new("^card[0-9]+$", RegexOptions.Compiled);

    readonly List<Card> _cards = new();
    bool _nvml;
    volatile bool _reenumerate;
    DateTime _lastEnumeration;

    public LinuxGpuSampler() => Enumerate(DateTime.Now);

    public void ScheduleReenumeration() => _reenumerate = true;

    void Enumerate(DateTime now)
    {
        _reenumerate = false;
        _lastEnumeration = now;
        _cards.Clear();

        if (OperatingSystem.IsLinux() && LinuxFs.Root == "/")
        {
            try
            {
                if (!_nvml && Nvml.nvmlInit_v2() == 0) _nvml = true;
                if (_nvml && Nvml.nvmlDeviceGetCount_v2(out uint count) == 0)
                {
                    for (uint i = 0; i < count; i++)
                    {
                        if (Nvml.nvmlDeviceGetHandleByIndex_v2(i, out nint handle) != 0) continue;
                        var buffer = new byte[96];
                        string name = Nvml.nvmlDeviceGetName(handle, buffer, (uint)buffer.Length) == 0
                            ? Encoding.UTF8.GetString(buffer).TrimEnd('\0') : "NVIDIA GPU";
                        _cards.Add(new Card { Name = name, Vendor = "0x10de", NvmlHandle = handle });
                    }
                }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (Exception ex) { Log.Write("gpu: NVML unavailable: " + ex.Message); }
        }

        foreach (var card in LinuxFs.Dirs("/sys/class/drm").Where(c => CardName.IsMatch(c)))
        {
            string dir = $"/sys/class/drm/{card}/device";
            string vendor = (LinuxFs.ReadText($"{dir}/vendor") ?? "").Trim().ToLowerInvariant();
            if (vendor.Length == 0) continue;
            if (vendor == "0x10de" && _nvml) continue;   // already listed through NVML
            string device = (LinuxFs.ReadText($"{dir}/device") ?? "").Trim();
            string name = vendor switch
            {
                "0x1002" => $"AMD Radeon ({device})",
                "0x8086" => $"Intel graphics ({device})",
                "0x10de" => $"NVIDIA GPU ({device})",
                _ => $"GPU {vendor} {device}",
            };
            _cards.Add(new Card { Name = name, Vendor = vendor, SysDir = dir });
        }
        for (int i = 0; i < _cards.Count; i++) _cards[i].Index = i;
        Log.Write("gpu: " + (_cards.Count == 0 ? "no adapters" : string.Join("; ", _cards.Select(c => $"{c.Index}={c.Name}{(c.NvmlHandle != 0 ? " (NVML)" : "")}"))));
    }

    public IReadOnlyList<GpuSample> Read(DateTime now)
    {
        if (_reenumerate || now - _lastEnumeration > TimeSpan.FromMinutes(2)) Enumerate(now);
        var list = new List<GpuSample>(_cards.Count);
        foreach (var c in _cards)
        {
            double? percent = null, temperature = null, memory = null, total = null;
            if (c.NvmlHandle != 0)
            {
                try
                {
                    if (Nvml.nvmlDeviceGetUtilizationRates(c.NvmlHandle, out var u) == 0) percent = u.Gpu;
                    if (Nvml.nvmlDeviceGetTemperature(c.NvmlHandle, Nvml.NVML_TEMPERATURE_GPU, out uint t) == 0) temperature = t;
                    if (Nvml.nvmlDeviceGetMemoryInfo(c.NvmlHandle, out var m) == 0) { memory = m.Used / GB; total = m.Total / GB; }
                }
                catch (Exception ex) { Log.Write("gpu: NVML read failed: " + ex.Message); }
            }
            else if (c.SysDir is not null)
            {
                percent = LinuxFs.ReadLong($"{c.SysDir}/gpu_busy_percent");
                foreach (var hwmon in LinuxFs.Dirs($"{c.SysDir}/hwmon"))
                    if (LinuxFs.ReadLong($"{c.SysDir}/hwmon/{hwmon}/temp1_input") is { } milli) { temperature = milli / 1000.0; break; }
                if (LinuxFs.ReadLong($"{c.SysDir}/mem_info_vram_used") is { } used) memory = used / GB;
                if (LinuxFs.ReadLong($"{c.SysDir}/mem_info_vram_total") is { } vram) total = vram / GB;
            }
            list.Add(new GpuSample(c.Index, c.Name, percent is { } p ? Math.Clamp(p, 0, 100) : null, temperature, memory, null, total));
        }
        return list;
    }

    public void Dispose()
    {
        if (_nvml) { try { Nvml.nvmlShutdown(); } catch { } _nvml = false; }
    }
}
