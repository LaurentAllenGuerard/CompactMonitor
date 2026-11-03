using System.Runtime.Versioning;
using Microsoft.Win32;

namespace CompactPerf.Sampling.Windows;

/// <summary>
/// CPU % = "% Processor Utility" (Task Manager's definition since Windows 10 1709).
/// Speed = "% Processor Performance" × the base frequency from the registry, exactly as Task Manager computes it.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class CpuSampler
{
    readonly nint? _utility;
    readonly nint? _performance;
    readonly nint? _cores;
    readonly double _baseMHz;

    public CpuSampler(PdhQuery query)
    {
        _utility = query.Add(@"\Processor Information(_Total)\% Processor Utility")
                   ?? query.Add(@"\Processor(_Total)\% Processor Time");
        _performance = query.Add(@"\Processor Information(_Total)\% Processor Performance");
        _cores = query.Add(@"\Processor Information(*)\% Processor Utility")
                 ?? query.Add(@"\Processor(*)\% Processor Time");
        _baseMHz = ReadBaseMHz();
        Log.Write($"cpu: base {_baseMHz} MHz");
    }

    /// <summary>Instances are "group,index" (plus "_Total" entries): one value per logical processor, in processor order.</summary>
    IReadOnlyList<float>? ReadCores(PdhQuery query)
    {
        var items = query.Array(_cores);
        if (items.Count == 0) return null;
        var cores = new List<(long Order, float Value)>(items.Count);
        foreach (var (name, value) in items)
        {
            if (name.Contains("_Total", StringComparison.Ordinal)) continue;
            int comma = name.IndexOf(',');
            long group = 0, index;
            if (comma >= 0)
            {
                if (!long.TryParse(name.AsSpan(0, comma), out group) || !long.TryParse(name.AsSpan(comma + 1), out index)) continue;
            }
            else if (!long.TryParse(name, out index)) continue;
            cores.Add((group * 4096 + index, (float)Math.Clamp(value, 0, 100)));
        }
        if (cores.Count == 0) return null;
        cores.Sort((a, b) => a.Order.CompareTo(b.Order));
        return cores.Select(c => c.Value).ToArray();
    }

    static double ReadBaseMHz()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return Convert.ToDouble(key?.GetValue("~MHz") ?? 0);
        }
        catch (Exception ex)
        {
            Log.Write("cpu: base MHz unavailable: " + ex.Message);
            return 0;
        }
    }

    public CpuSample? Read(PdhQuery query)
    {
        double? utility = query.Value(_utility);
        if (utility is null) return null;
        double? performance = query.Value(_performance);
        double? ghz = performance is { } p && _baseMHz > 0 ? _baseMHz * p / 100.0 / 1000.0 : null;
        return new CpuSample(Math.Clamp(utility.Value, 0, 100), ghz, _baseMHz / 1000.0, Environment.ProcessorCount,
            TimeSpan.FromMilliseconds(Environment.TickCount64), ReadCores(query));
    }
}
