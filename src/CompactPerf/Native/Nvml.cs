using System.Runtime.InteropServices;

namespace CompactPerf.Native;

/// <summary>NVIDIA Management Library, shipped with the driver (libnvidia-ml.so.1). Any failure to load means "no NVIDIA GPU here".</summary>
internal static class Nvml
{
    const string Lib = "libnvidia-ml.so.1";

    public const int NVML_TEMPERATURE_GPU = 0;

    [StructLayout(LayoutKind.Sequential)]
    public struct Utilization { public uint Gpu; public uint Memory; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryInfo { public ulong Total; public ulong Free; public ulong Used; }

    [DllImport(Lib)] public static extern int nvmlInit_v2();
    [DllImport(Lib)] public static extern int nvmlShutdown();
    [DllImport(Lib)] public static extern int nvmlDeviceGetCount_v2(out uint count);
    [DllImport(Lib)] public static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);
    [DllImport(Lib)] public static extern int nvmlDeviceGetName(nint device, [Out] byte[] name, uint length);
    [DllImport(Lib)] public static extern int nvmlDeviceGetUtilizationRates(nint device, out Utilization utilization);
    [DllImport(Lib)] public static extern int nvmlDeviceGetTemperature(nint device, int sensorType, out uint temperature);
    [DllImport(Lib)] public static extern int nvmlDeviceGetMemoryInfo(nint device, out MemoryInfo memory);
}
