using System.Runtime.InteropServices;

namespace CompactPerf.Native;

/// <summary>
/// NtQuerySystemInformation(SystemProcessInformation): every process with its image name and private working set in
/// one call, the source of Task Manager's Memory column. The private working set is WorkingSetPrivateSize at offset
/// 8 of each 64-bit SYSTEM_PROCESS_INFORMATION (winternl.h leaves it in Reserved1; stable since Vista), the image
/// name the UNICODE_STRING at 0x38. One call, about 3 ms on the development machine (measured with --probe), where
/// PDH's Process object would collect every process counter. Called from the sampler thread only.
/// </summary>
internal static class Ntdll
{
    const int SystemProcessInformation = 5;
    const uint STATUS_INFO_LENGTH_MISMATCH = 0xC0000004;

    [DllImport("ntdll.dll", ExactSpelling = true)]
    static extern uint NtQuerySystemInformation(int infoClass, nint buffer, int length, out int returnLength);

    static nint _buffer;
    static int _size;

    /// <summary>(image name, private working set in bytes) per process; empty when the call fails or the process is 32-bit.</summary>
    public static List<(string Name, double Bytes)> ProcessPrivateWorkingSets()
    {
        var list = new List<(string, double)>(512);
        if (!Environment.Is64BitProcess) return list;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (_size == 0) Grow(1 << 20);
            uint status = NtQuerySystemInformation(SystemProcessInformation, _buffer, _size, out int needed);
            if (status == STATUS_INFO_LENGTH_MISMATCH) { Grow(Math.Max(needed, _size) + (256 << 10)); continue; } // processes come and go between calls
            if (status != 0) return list;
            for (nint entry = _buffer; ; )
            {
                int next = Marshal.ReadInt32(entry);
                long privateWorkingSet = Marshal.ReadInt64(entry, 8);
                int nameBytes = (ushort)Marshal.ReadInt16(entry, 0x38);
                nint name = Marshal.ReadIntPtr(entry, 0x40);
                if (nameBytes > 0 && name != 0) list.Add((Marshal.PtrToStringUni(name, nameBytes / 2), privateWorkingSet));
                if (next == 0) break;
                entry += next;
            }
            return list;
        }
        return list;
    }

    static void Grow(int size)
    {
        if (_buffer != 0) Marshal.FreeHGlobal(_buffer);
        _buffer = Marshal.AllocHGlobal(size);
        _size = size;
    }
}
