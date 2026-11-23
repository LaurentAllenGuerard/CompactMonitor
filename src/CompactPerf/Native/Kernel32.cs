using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CompactPerf.Native;

[SupportedOSPlatform("windows")]
internal static class Kernel32
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;        // 0 offline (on battery), 1 online, 255 unknown
        public byte BatteryFlag;         // 1 high, 2 low, 4 critical, 8 charging, 128 no system battery, 255 unknown
        public byte BatteryLifePercent;  // 0–100, 255 unknown
        public byte SystemStatusFlag;    // 1 while battery saver is on
        public uint BatteryLifeTime;     // seconds left on battery, uint.MaxValue when unknown or on AC
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool AttachConsole(int processId);
}
