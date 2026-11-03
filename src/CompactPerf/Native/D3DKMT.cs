using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CompactPerf.Native;

/// <summary>Kernel-mode thunks exported by gdi32.dll (d3dkmthk.h). Used for adapter enumeration, names and temperature.</summary>
[SupportedOSPlatform("windows")]
internal static class D3DKMT
{
    public const uint KMTQAITYPE_GETSEGMENTSIZE = 3;        // D3DKMT_SEGMENTSIZEINFO: DedicatedVideoMemorySize, DedicatedSystemMemorySize, SharedSystemMemorySize (ULONGLONG each)
    public const uint KMTQAITYPE_ADAPTERREGISTRYINFO = 8;   // D3DKMT_ADAPTERREGISTRYINFO: AdapterString, BiosString, DacType, ChipType (WCHAR[MAX_PATH] each)
    public const uint KMTQAITYPE_ADAPTERTYPE = 15;          // D3DKMT_ADAPTERTYPE flags (UINT)
    public const uint KMTQAITYPE_ADAPTERPERFDATA = 62;      // D3DKMT_ADAPTER_PERFDATA (64 bytes; Temperature in deci-Celsius at offset 56)

    public const uint ADAPTERTYPE_RENDER = 0x1;
    public const uint ADAPTERTYPE_DISPLAY = 0x2;
    public const uint ADAPTERTYPE_SOFTWARE = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    public struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ADAPTERINFO
    {
        public uint hAdapter;
        public LUID AdapterLuid;
        public uint NumOfSources;
        public int bPrecisePresentRegionsPreferred;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ENUMADAPTERS2
    {
        public uint NumAdapters;
        public nint pAdapters;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct QUERYADAPTERINFO
    {
        public uint hAdapter;
        public uint Type;
        public nint pPrivateDriverData;
        public uint PrivateDriverDataSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CLOSEADAPTER
    {
        public uint hAdapter;
    }

    [DllImport("gdi32.dll", ExactSpelling = true)]
    public static extern int D3DKMTEnumAdapters2(ref ENUMADAPTERS2 enumerate);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    public static extern int D3DKMTQueryAdapterInfo(ref QUERYADAPTERINFO query);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    public static extern int D3DKMTCloseAdapter(ref CLOSEADAPTER close);
}
