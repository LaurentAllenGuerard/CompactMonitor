using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace CompactPerf.Sampling.Linux;

/// <summary>
/// Interfaces from /sys/class/net that are up (loopback skipped; interfaces without a physical device are
/// "virtual" and follow MetricsOptions.IncludeVirtualAdapters), throughput from statistics/rx_bytes and tx_bytes,
/// addresses from .NET's NetworkInterface, the DNS suffix from /etc/resolv.conf, Wi-Fi signal from
/// /proc/net/wireless every 3 s and SSID / PHY / bit rates from `iw dev … link` every 10 s when iw exists.
/// NetworkManager's D-Bus API would give the same without spawning iw; that is the follow-up noted in the plan.
/// </summary>
internal sealed class LinuxNetworkSampler
{
    sealed class Adapter
    {
        public string Name = "";
        public bool Wifi, Virtual;
        public string Description = "";
        public long Rx, Tx;
        public DateTime Last, WifiTime, IwTime;
        public NetFacts Facts = NetFacts.Empty;
        public WifiFacts? WifiFacts;
    }

    static readonly string? IwPath = OperatingSystem.IsLinux()
        ? new[] { "/usr/sbin/iw", "/sbin/iw", "/usr/bin/iw" }.FirstOrDefault(File.Exists)
        : null;

    List<Adapter> _adapters = new();
    DateTime _lastRefresh;
    volatile bool _dirty = true;

    public void MarkDirty() => _dirty = true;

    public void Resync()
    {
        foreach (var a in _adapters) { a.Last = default; a.WifiTime = default; a.IwTime = default; }
        _dirty = true;
    }

    public IReadOnlyList<NetSample> Read(DateTime now)
    {
        if (_dirty || now - _lastRefresh > TimeSpan.FromSeconds(60)) Refresh(now);
        var result = new List<NetSample>(_adapters.Count);
        foreach (var a in _adapters)
        {
            long rx = LinuxFs.ReadLong($"/sys/class/net/{a.Name}/statistics/rx_bytes") ?? a.Rx;
            long tx = LinuxFs.ReadLong($"/sys/class/net/{a.Name}/statistics/tx_bytes") ?? a.Tx;
            double? rxBps = null, txBps = null;
            double dt = (now - a.Last).TotalSeconds;
            if (a.Last != default && dt > 0.2)
            {
                rxBps = Math.Max(0, rx - a.Rx) / dt * 8;
                txBps = Math.Max(0, tx - a.Tx) / dt * 8;
            }
            a.Rx = rx; a.Tx = tx; a.Last = now;

            var facts = a.Facts;
            if (a.Wifi)
            {
                if (a.WifiTime == default || now - a.WifiTime > TimeSpan.FromSeconds(3))
                {
                    bool askIw = a.IwTime == default || now - a.IwTime > TimeSpan.FromSeconds(10);
                    a.WifiFacts = ReadWifi(a.Name, a.WifiFacts, askIw);
                    a.WifiTime = now;
                    if (askIw) a.IwTime = now;
                }
                facts = facts with { Wifi = a.WifiFacts };
            }
            result.Add(new NetSample(a.Name, a.Description, a.Wifi, txBps, rxBps, facts));
        }
        return result;
    }

    void Refresh(DateTime now)
    {
        _dirty = false;
        _lastRefresh = now;
        var old = _adapters.ToDictionary(a => a.Name);
        var found = new List<Adapter>();
        foreach (var name in LinuxFs.Dirs("/sys/class/net"))
        {
            if (name == "lo") continue;
            string dir = $"/sys/class/net/{name}";
            if ((LinuxFs.ReadText($"{dir}/operstate") ?? "").Trim() != "up") continue;
            long type = LinuxFs.ReadLong($"{dir}/type") ?? -1;           // ARPHRD_ETHER = 1; tun/wireguard report 65534
            bool physical = LinuxFs.Exists($"{dir}/device");
            bool virtualNic = !physical;
            if (virtualNic && !MetricsOptions.IncludeVirtualAdapters) continue;
            if (type != 1 && !virtualNic) continue;
            var a = old.TryGetValue(name, out var existing) ? existing : new Adapter { Name = name };
            a.Wifi = LinuxFs.Exists($"{dir}/wireless") || LinuxFs.Exists($"{dir}/phy80211");
            a.Virtual = virtualNic;
            a.Description = Describe(name, dir, physical);
            a.Facts = ReadFacts(name);
            found.Add(a);
        }
        found.Sort((x, y) => string.CompareOrdinal(x.Name, y.Name));
        if (!found.Select(a => a.Name).SequenceEqual(_adapters.Select(a => a.Name)))
            Log.Write("net: adapters: " + string.Join("; ", found.Select(a => $"{a.Name} [{a.Description}] {(a.Wifi ? "wifi" : a.Virtual ? "virtual" : "wired")} {a.Facts.IPv4}")));
        _adapters = found;
    }

    static string Describe(string name, string dir, bool physical)
    {
        var driver = LinuxFs.LinkTarget($"{dir}/device/driver");
        if (!string.IsNullOrEmpty(driver))
            return Path.GetFileName(driver.TrimEnd('/')) + (physical ? "" : " (virtual)");
        return physical ? name : "virtual interface";
    }

    static NetFacts ReadFacts(string name)
    {
        string? v4 = null, v6 = null;
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name == name);
            if (nic is not null)
                foreach (var u in nic.GetIPProperties().UnicastAddresses)
                {
                    if (u.Address.AddressFamily == AddressFamily.InterNetwork) v4 ??= u.Address.ToString();
                    else if (u.Address.AddressFamily == AddressFamily.InterNetworkV6 && !u.Address.IsIPv6LinkLocal) v6 ??= u.Address.ToString();
                }
        }
        catch (Exception ex) { Log.Write($"net: addresses of {name} unavailable: {ex.Message}"); }

        string? dns = null;
        foreach (var line in LinuxFs.ReadLines("/etc/resolv.conf"))
        {
            var p = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length >= 2 && (p[0] == "search" || p[0] == "domain")) { dns = p[1]; break; }
        }
        return new NetFacts(v4, v6, dns, null);
    }

    /// <summary>Signal quality from /proc/net/wireless (link quality out of 70), SSID/PHY/rates from iw when available.</summary>
    static WifiFacts ReadWifi(string name, WifiFacts? previous, bool askIw)
    {
        int quality = previous?.SignalQuality ?? 0;
        foreach (var line in LinuxFs.ReadLines("/proc/net/wireless"))
        {
            var t = line.Trim();
            if (!t.StartsWith(name + ":")) continue;
            var p = t[(name.Length + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length >= 2 && double.TryParse(p[1].TrimEnd('.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var q))
                quality = (int)Math.Clamp(q / 70.0 * 100, 0, 100);
        }

        string ssid = previous?.Ssid ?? "", phy = previous?.PhyType ?? "802.11";
        int rx = previous?.RxRateKbps ?? 0, tx = previous?.TxRateKbps ?? 0;
        if (askIw && IwPath is not null)
        {
            try
            {
                var psi = new ProcessStartInfo(IwPath, $"dev {name} link") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                using var proc = Process.Start(psi);
                if (proc is not null)
                {
                    string text = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(2000);
                    foreach (var raw in text.Split('\n'))
                    {
                        var t = raw.Trim();
                        if (t.StartsWith("SSID:")) ssid = t[5..].Trim();
                        else if (t.StartsWith("rx bitrate:")) { rx = ParseMbit(t); phy = PhyFrom(t); }
                        else if (t.StartsWith("tx bitrate:")) tx = ParseMbit(t);
                    }
                }
            }
            catch (Exception ex) { Log.Write($"net: iw failed for {name}: {ex.Message}"); }
        }
        return new WifiFacts(ssid, phy, quality, rx, tx);
    }

    static int ParseMbit(string line)
    {
        int colon = line.IndexOf(':');
        var p = line[(colon + 1)..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return p.Length > 0 && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var mbit) ? (int)(mbit * 1000) : 0;
    }

    internal static string PhyFrom(string bitrateLine) =>
        bitrateLine.Contains("EHT") ? "802.11be" :
        bitrateLine.Contains("HE-") ? "802.11ax" :
        bitrateLine.Contains("VHT") ? "802.11ac" :
        bitrateLine.Contains("MCS") ? "802.11n" : "802.11";
}
