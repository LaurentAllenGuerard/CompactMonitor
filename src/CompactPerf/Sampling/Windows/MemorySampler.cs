using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CompactPerf.Native;

namespace CompactPerf.Sampling.Windows;

/// <summary>
/// Task Manager "In use" = physical total − available, from GlobalMemoryStatusEx. Every 5 s also the five apps with
/// the most private working set (Task Manager's Memory column), from one NtQuerySystemInformation call.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class MemorySampler
{
    const double GB = 1024.0 * 1024 * 1024;
    static readonly TimeSpan AppsPeriod = TimeSpan.FromSeconds(5);

    DateTime _appsRead;
    IReadOnlyList<AppMemory>? _apps;
    bool _implausibleLogged;

    public MemorySample? Read(DateTime now)
    {
        var status = new Kernel32.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Kernel32.MEMORYSTATUSEX>() };
        if (!Kernel32.GlobalMemoryStatusEx(ref status)) return null;
        double total = status.ullTotalPhys / GB;
        double available = status.ullAvailPhys / GB;
        double used = total - available;
        double commitLimit = status.ullTotalPageFile / GB;
        double committed = (status.ullTotalPageFile - status.ullAvailPageFile) / GB;
        if (now - _appsRead >= AppsPeriod || now < _appsRead)
        {
            _appsRead = now;
            _apps = ReadApps(status.ullTotalPhys);
        }
        return new MemorySample(used, total, total > 0 ? used / total * 100 : 0, available, committed, commitLimit, _apps);
    }

    IReadOnlyList<AppMemory>? ReadApps(ulong totalBytes)
    {
        try
        {
            var processes = Ntdll.ProcessPrivateWorkingSets();
            if (processes.Count == 0) return null;
            // the field is undocumented: a value no process can have means the layout moved, and no list beats a wrong one
            if (processes.Any(p => p.Bytes < 0 || p.Bytes > totalBytes))
            {
                if (!_implausibleLogged) Log.Write("memory: implausible private working sets from NtQuerySystemInformation, top apps off");
                _implausibleLogged = true;
                return null;
            }
            return TopApps.From(processes);
        }
        catch (Exception ex)
        {
            Log.Write("memory: top apps failed: " + ex.Message);
            return null;
        }
    }
}
