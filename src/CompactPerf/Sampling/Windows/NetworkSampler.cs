using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Versioning;
using CompactPerf.Native;

namespace CompactPerf.Sampling.Windows;

/// <summary>
/// One entry per connected physical adapter (Ethernet, Wi-Fi), like Task Manager.
/// Throughput from the interface octet counters (MIB_IF_ROW2 via .NET), facts from the IP properties and the WLAN API.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class NetworkSampler : IDisposable
{
    sealed class Adapter
    {
        public required NetworkInterface Nic;
        public required string Id;
        public required bool IsWifi;
        public required NetFacts Facts;
        public long LastRx, LastTx;
        public DateTime LastTime;
        public WifiFacts? Wifi;
        public DateTime WifiTime;
    }

    /// <summary>The WLAN query is a service round trip (about 7 ms); signal quality does not need it every second.</summary>
    static readonly TimeSpan WifiRefresh = TimeSpan.FromSeconds(3);
    static readonly TimeSpan AdapterRefresh = TimeSpan.FromSeconds(60);

    /// <summary>Never a tile: loopback, tunnels and the filter-driver pseudo interfaces Windows lists next to each adapter.</summary>
    static readonly string[] NeverMarkers =
    {
        "Loopback", "Npcap", "Pseudo", "Miniport", "Tunnel", "Teredo", "ISATAP", "6to4",
        "Filter", "Scheduler", "LightWeight",
    };

    /// <summary>Virtual adapters Task Manager does list; hidden only when MetricsOptions.IncludeVirtualAdapters is false.</summary>
    static readonly string[] VirtualMarkers =
    {
        "Virtual", "VMware", "VirtualBox", "Hyper-V", "vEthernet", "TAP-", "WireGuard", "Tailscale", "ZeroTier", "WSL", "Bluetooth",
    };

    readonly object _gate = new();
    readonly WlanClient? _wlan;
    List<Adapter> _adapters = new();
    DateTime _lastRefresh;
    volatile bool _dirty = true;

    public NetworkSampler()
    {
        NetworkChange.NetworkAddressChanged += OnChanged;
        NetworkChange.NetworkAvailabilityChanged += OnChanged;
        _wlan = WlanClient.TryOpen();
    }

    void OnChanged(object? sender, EventArgs e) => _dirty = true;

    /// <summary>After sleep or a pause: forget the last byte counts so no rate spans the gap, and re-enumerate adapters.</summary>
    public void Resync()
    {
        foreach (var a in _adapters) { a.LastTime = default; a.WifiTime = default; }
        _dirty = true;
    }

    public IReadOnlyList<NetSample> Read(DateTime now)
    {
        if (_dirty || now - _lastRefresh > AdapterRefresh)
            Refresh(now);

        var result = new List<NetSample>();
        foreach (var a in _adapters)
        {
            IPInterfaceStatistics stats;
            try { stats = a.Nic.GetIPStatistics(); }
            catch (Exception ex) { Log.Write($"net: statistics failed for {a.Nic.Name}: {ex.Message}"); _dirty = true; continue; }

            double? rxBps = null, txBps = null;
            double dt = (now - a.LastTime).TotalSeconds;
            if (a.LastTime != default && dt > 0.2)
            {
                rxBps = Math.Max(0, stats.BytesReceived - a.LastRx) / dt * 8;
                txBps = Math.Max(0, stats.BytesSent - a.LastTx) / dt * 8;
            }
            a.LastRx = stats.BytesReceived;
            a.LastTx = stats.BytesSent;
            a.LastTime = now;

            var facts = a.Facts;
            if (a.IsWifi && _wlan is not null)
            {
                if (a.WifiTime == default || now - a.WifiTime > WifiRefresh)
                {
                    a.Wifi = _wlan.QueryConnection(a.Id);
                    a.WifiTime = now;
                }
                facts = facts with { Wifi = a.Wifi };
            }

            result.Add(new NetSample(a.Nic.Name, a.Nic.Description, a.IsWifi, txBps, rxBps, facts));
        }
        return result;
    }

    void Refresh(DateTime now)
    {
        _dirty = false;
        _lastRefresh = now;
        var previous = _adapters.ToDictionary(a => a.Id);
        var list = new List<Adapter>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (!IsPhysicalCandidate(nic)) continue;
                var facts = ReadFacts(nic);
                bool wifi = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                if (previous.TryGetValue(nic.Id, out var old))
                    list.Add(new Adapter { Nic = nic, Id = nic.Id, IsWifi = wifi, Facts = facts, LastRx = old.LastRx, LastTx = old.LastTx, LastTime = old.LastTime, Wifi = old.Wifi, WifiTime = old.WifiTime });
                else
                    list.Add(new Adapter { Nic = nic, Id = nic.Id, IsWifi = wifi, Facts = facts });
            }
        }
        catch (Exception ex) { Log.Write("net: enumeration failed: " + ex.Message); }

        list.Sort((a, b) => string.Compare(a.Nic.Name, b.Nic.Name, StringComparison.OrdinalIgnoreCase)); // stable tile order, like Task Manager's list
        if (list.Count != _adapters.Count || list.Select(a => a.Id).Except(_adapters.Select(a => a.Id)).Any())
            Log.Write("net: adapters: " + string.Join("; ", list.Select(a => $"{a.Nic.Name} [{a.Nic.Description}] {(a.IsWifi ? "wifi" : "wired")} {a.Facts.IPv4}")));
        _adapters = list;
    }

    static bool IsPhysicalCandidate(NetworkInterface nic)
    {
        if (nic.OperationalStatus != OperationalStatus.Up) return false;
        bool wired = nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
                     or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx;
        bool wireless = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
        // IF_TYPE_PROP_VIRTUAL (53) is what TAP/Wintun VPN adapters report; Task Manager lists them while they are up
        bool virtualNic = (int)nic.NetworkInterfaceType == 53 && MetricsOptions.IncludeVirtualAdapters;
        if (!wired && !wireless && !virtualNic) return false;
        if (Matches(nic, NeverMarkers)) return false;
        if (!MetricsOptions.IncludeVirtualAdapters && Matches(nic, VirtualMarkers)) return false;
        return true;
    }

    static bool Matches(NetworkInterface nic, string[] markers)
    {
        foreach (var marker in markers)
            if (nic.Description.Contains(marker, StringComparison.OrdinalIgnoreCase) || nic.Name.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public void MarkDirty() => _dirty = true;

    static NetFacts ReadFacts(NetworkInterface nic)
    {
        try
        {
            var props = nic.GetIPProperties();
            string? v4 = null, v6 = null;
            foreach (var u in props.UnicastAddresses)
            {
                if (u.Address.AddressFamily == AddressFamily.InterNetwork) v4 ??= u.Address.ToString();
                else if (u.Address.AddressFamily == AddressFamily.InterNetworkV6 && !u.Address.IsIPv6LinkLocal) v6 ??= u.Address.ToString();
            }
            string? dns = null;
            try { dns = string.IsNullOrWhiteSpace(props.DnsSuffix) ? null : props.DnsSuffix; } catch { }
            return new NetFacts(v4, v6, dns, null);
        }
        catch (Exception ex)
        {
            Log.Write($"net: facts failed for {nic.Name}: {ex.Message}");
            return NetFacts.Empty;
        }
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnChanged;
        _wlan?.Dispose();
    }
}
