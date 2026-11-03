using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CompactPerf.Native;

namespace CompactPerf.Sampling.Windows;

/// <summary>One PDH query holding every counter; one PdhCollectQueryData per tick serves them all.</summary>
[SupportedOSPlatform("windows")]
internal sealed class PdhQuery : IDisposable
{
    nint _query;
    nint _buffer;
    uint _bufferSize;

    public PdhQuery()
    {
        uint status = Pdh.PdhOpenQueryW(null, 0, out _query);
        if (status != 0) throw new InvalidOperationException($"PdhOpenQuery failed: 0x{status:X8}");
    }

    /// <summary>Adds an English counter path; returns null (and logs) when the counter does not exist on this machine.</summary>
    public nint? Add(string path)
    {
        uint status = Pdh.PdhAddEnglishCounterW(_query, path, 0, out nint counter);
        if (status != 0)
        {
            Log.Write($"PDH: cannot add {path}: 0x{status:X8}");
            return null;
        }
        return counter;
    }

    public bool Collect()
    {
        uint status = Pdh.PdhCollectQueryData(_query);
        if (status != 0) Log.Write($"PDH: collect failed: 0x{status:X8}");
        return status == 0;
    }

    /// <summary>Formatted double of a single-instance counter, or null when PDH has no valid value yet.</summary>
    public double? Value(nint? counter)
    {
        if (counter is null) return null;
        uint status = Pdh.PdhGetFormattedCounterValue(counter.Value, Pdh.PDH_FMT_DOUBLE, 0, out var value);
        if (status != 0) return null;
        if (value.CStatus != Pdh.PDH_CSTATUS_VALID_DATA && value.CStatus != Pdh.PDH_CSTATUS_NEW_DATA) return null;
        return value.doubleValue;
    }

    /// <summary>All instances of a wildcard counter as (instance name, value).</summary>
    public List<(string Name, double Value)> Array(nint? counter)
    {
        var list = new List<(string, double)>();
        if (counter is null) return list;

        uint size = _bufferSize;
        uint status = Pdh.PdhGetFormattedCounterArrayW(counter.Value, Pdh.PDH_FMT_DOUBLE, ref size, out uint count, _buffer);
        if (status == Pdh.PDH_MORE_DATA)
        {
            Grow(size + 4096);
            size = _bufferSize;
            status = Pdh.PdhGetFormattedCounterArrayW(counter.Value, Pdh.PDH_FMT_DOUBLE, ref size, out count, _buffer);
        }
        if (status != 0) return list;

        const int itemSize = 24; // PDH_FMT_COUNTERVALUE_ITEM_W: LPWSTR szName (8) + PDH_FMT_COUNTERVALUE (16)
        for (int i = 0; i < count; i++)
        {
            nint item = _buffer + i * itemSize;
            uint cstatus = (uint)Marshal.ReadInt32(item, 8);
            if (cstatus != Pdh.PDH_CSTATUS_VALID_DATA && cstatus != Pdh.PDH_CSTATUS_NEW_DATA) continue;
            double value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
            string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? "";
            list.Add((name, value));
        }
        return list;
    }

    void Grow(uint size)
    {
        if (_buffer != 0) Marshal.FreeHGlobal(_buffer);
        _buffer = Marshal.AllocHGlobal((int)size);
        _bufferSize = size;
    }

    public void Dispose()
    {
        if (_query != 0) { Pdh.PdhCloseQuery(_query); _query = 0; }
        if (_buffer != 0) { Marshal.FreeHGlobal(_buffer); _buffer = 0; _bufferSize = 0; }
    }
}
