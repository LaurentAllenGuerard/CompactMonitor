using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using CompactPerf.Sampling;

namespace CompactPerf.Native;

/// <summary>Native WLAN API (wlanapi.dll): the current connection's SSID, PHY type and signal quality.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WlanClient : IDisposable
{
    const int WLAN_INTF_OPCODE_CURRENT_CONNECTION = 7;
    const int WLAN_INTERFACE_STATE_CONNECTED = 1;
    const uint ERROR_ACCESS_DENIED = 5;

    // Byte offsets inside WLAN_CONNECTION_ATTRIBUTES (see wlanapi.h):
    //   isState @0, wlanConnectionMode @4, strProfileName[256] @8,
    //   wlanAssociationAttributes @520: dot11Ssid { uSSIDLength @520, ucSSID[32] @524 }, dot11BssType @556,
    //   dot11Bssid[6] @560, dot11PhyType @568, uDot11PhyIndex @572, wlanSignalQuality @576, ulRxRate @580, ulTxRate @584
    const int OffsetState = 0, OffsetSsidLength = 520, OffsetSsid = 524, OffsetPhyType = 568,
              OffsetSignalQuality = 576, OffsetRxRate = 580, OffsetTxRate = 584, MinimumSize = 588;

    [DllImport("wlanapi.dll")] static extern uint WlanOpenHandle(uint clientVersion, nint reserved, out uint negotiatedVersion, out nint handle);
    [DllImport("wlanapi.dll")] static extern uint WlanCloseHandle(nint handle, nint reserved);
    [DllImport("wlanapi.dll")] static extern uint WlanQueryInterface(nint handle, ref Guid interfaceGuid, int opCode, nint reserved, out uint dataSize, out nint data, nint opcodeValueType);
    [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(nint memory);

    nint _handle;

    WlanClient(nint handle) => _handle = handle;

    public static WlanClient? TryOpen()
    {
        uint status = WlanOpenHandle(2, 0, out _, out nint handle);
        if (status != 0)
        {
            Log.Write($"wlan: WlanOpenHandle failed: {status}");
            return null;
        }
        return new WlanClient(handle);
    }

    /// <param name="interfaceId">The adapter GUID as NetworkInterface.Id reports it ("{…}").</param>
    public WifiFacts? QueryConnection(string interfaceId)
    {
        if (_handle == 0 || !Guid.TryParse(interfaceId, out Guid guid)) return null;
        uint status = WlanQueryInterface(_handle, ref guid, WLAN_INTF_OPCODE_CURRENT_CONNECTION, 0, out uint size, out nint data, 0);
        if (status == ERROR_ACCESS_DENIED)
        {
            // Windows 11 (24H2 and later) hides the SSID, PHY type and signal from desktop apps without Location access
            // (netsh wlan show interfaces fails the same way). The connection itself is fine, so show dashes, not nothing.
            Log.Write("wlan: WlanQueryInterface denied (error 5): Windows needs Location access for desktop apps to show the Wi-Fi SSID, type and signal (Settings > Privacy & security > Location > Let desktop apps access your location); they show as –");
            return WifiFacts.Unavailable;
        }
        if (status != 0 || data == 0) return null; // ERROR_INVALID_STATE (5023) while not connected
        try
        {
            if (size < MinimumSize) return null;
            if (Marshal.ReadInt32(data, OffsetState) != WLAN_INTERFACE_STATE_CONNECTED) return null;
            int ssidLength = Math.Clamp(Marshal.ReadInt32(data, OffsetSsidLength), 0, 32);
            var ssidBytes = new byte[ssidLength];
            Marshal.Copy(data + OffsetSsid, ssidBytes, 0, ssidLength);
            string ssid = Encoding.UTF8.GetString(ssidBytes);
            int phy = Marshal.ReadInt32(data, OffsetPhyType);
            int quality = Math.Clamp(Marshal.ReadInt32(data, OffsetSignalQuality), 0, 100);
            int rx = Marshal.ReadInt32(data, OffsetRxRate);
            int tx = Marshal.ReadInt32(data, OffsetTxRate);
            return new WifiFacts(ssid, PhyName(phy), quality, rx, tx);
        }
        finally { WlanFreeMemory(data); }
    }

    /// <summary>DOT11_PHY_TYPE → the "Connection type" text Task Manager shows.</summary>
    static string PhyName(int phy) => phy switch
    {
        1 => "802.11 (FHSS)",
        2 => "802.11 (DSSS)",
        3 => "802.11 (IR)",
        4 => "802.11a",
        5 => "802.11b",
        6 => "802.11g",
        7 => "802.11n",
        8 => "802.11ac",
        9 => "802.11ad",
        10 => "802.11ax",
        11 => "802.11be",
        _ => "802.11",
    };

    public void Dispose()
    {
        if (_handle != 0) { WlanCloseHandle(_handle, 0); _handle = 0; }
    }
}
