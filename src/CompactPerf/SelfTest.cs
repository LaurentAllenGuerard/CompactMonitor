using System.Text;
using System.Text.Json;
using Avalonia;
using CompactPerf.Sampling;
using CompactPerf.Sampling.Linux;
using CompactPerf.Sampling.Windows;
using CompactPerf.Ui;

namespace CompactPerf;

/// <summary>
/// `CompactPerf --selftest`: checks of the pure logic that real hardware cannot exercise on every machine:
/// GPU counter parsing and the busiest-engine aggregation for several adapters, disk instance names, number
/// formats, the network axis maximum, the reflow arithmetic, the sparkline ring, the battery's decoding and its
/// column's bars and colors, and the settings round trip.
/// </summary>
internal static class SelfTest
{
    static int _passed, _failed;

    public static int Run()
    {
        if (OperatingSystem.IsWindows()) Native.Kernel32.AttachConsole(-1);
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }

        Check("rate: 72.0 Kbps", Fmt.Rate(72_000) == "72.0 Kbps");
        Check("rate: three significant digits above 100", Fmt.Rate(114_200) == "114 Kbps");
        Check("rate: Mbps", Fmt.Rate(1_234_000) == "1.2 Mbps");
        Check("rate: Gbps", Fmt.Rate(2_500_000_000) == "2.5 Gbps");
        Check("rate: null is a dash", Fmt.Rate(null) == "–");
        Check("bytes: KB/s", Fmt.Bytes(344 * 1024.0) == "344 KB/s");
        Check("bytes: MB/s", Fmt.Bytes(1.1 * 1024 * 1024) == "1.1 MB/s");
        Check("capacity: TB", Fmt.Capacity(2_000_398_934_016) == "1.82 TB");
        Check("capacity: GB", Fmt.Capacity(512e9) == "477 GB");
        Check("uptime", Fmt.Uptime(new TimeSpan(1, 2, 33, 12)) == "1:02:33:12");
        Check("percent", Fmt.Pct(99.6) == "100%" && Fmt.Pct(null) == "–");
        Check("signal bars", Fmt.Bars(89) == "▮▮▮▮▮" && Fmt.Bars(45) == "▮▮▮▯▯");
        Check("time left", Fmt.TimeLeft(TimeSpan.FromMinutes(135)) == "2 h 15 min" && Fmt.TimeLeft(TimeSpan.FromMinutes(120.2)) == "2 h" && Fmt.TimeLeft(TimeSpan.FromSeconds(2690)) == "45 min");

        Check("battery: SYSTEM_POWER_STATUS on battery with time left and saver, plugged in, a desktop's no battery, an unknown charge",
            BatterySampler.From(0, 2, 37, 1, 5700) == new BatterySample(true, 37, TimeSpan.FromMinutes(95), true)
            && BatterySampler.From(1, 9, 60, 0, uint.MaxValue) == new BatterySample(false, 60)
            && BatterySampler.From(1, 128, 255, 0, uint.MaxValue) is null
            && BatterySampler.From(0, 255, 255, 0, uint.MaxValue) == new BatterySample(true, null));
        Check("battery column: one bar per started 10 %",
            BatteryColumn.LitBars(87) == 9 && BatteryColumn.LitBars(100) == 10 && BatteryColumn.LitBars(5) == 1 && BatteryColumn.LitBars(10) == 1
            && BatteryColumn.LitBars(11) == 2 && BatteryColumn.LitBars(0) == 0 && BatteryColumn.LitBars(null) == 0);
        Check("battery column: green above 25 %, yellow at 25 % and below, red at 15 % and below",
            BatteryColumn.BarBrush(26) == Palette.Battery && BatteryColumn.BarBrush(25) == Palette.Warn && BatteryColumn.BarBrush(16) == Palette.Warn
            && BatteryColumn.BarBrush(15) == Palette.Crit && BatteryColumn.BarBrush(1) == Palette.Crit);
        Check("battery column: the number goes without its % sign",
            BatteryColumn.Number(64) == "64" && BatteryColumn.Number(100) == "100" && BatteryColumn.Number(null) == "–");
        Check("battery column: tooltip",
            BatteryColumn.Describe(new BatterySample(true, 37, TimeSpan.FromMinutes(95), true)) == "On battery: 37%, about 1 h 35 min left. Battery saver is on."
            && BatteryColumn.Describe(new BatterySample(true, 80)) == "On battery: 80%.");

        Check("tile: rate number", Tile.RateNumber(35.14) == "35.1" && Tile.RateNumber(114.2) == "114");
        Check("tile: axis max 100 Kbps", Tile.NiceMaxBps(72_000) == 100_000f);
        Check("tile: axis max 200 Kbps", Tile.NiceMaxBps(150_000) == 200_000f);
        Check("tile: axis max 1 Mbps", Tile.NiceMaxBps(600_000) == 1_000_000f);

        if (OperatingSystem.IsWindows())
        {
            Check("gpu: engine instance", GpuSampler.TryParseInstance("pid_1234_luid_0x00000000_0x0000F5B8_phys_0_eng_3_engtype_3D", out var l1, out var e1) && l1 == 0xF5B8 && e1 == "3D");
            Check("gpu: memory instance", GpuSampler.TryParseInstance("luid_0x00000000_0x0000F5B8_phys_0", out var l2, out var e2) && l2 == 0xF5B8 && e2 == "");
            Check("gpu: high luid half", GpuSampler.TryParseInstance("pid_1_luid_0x00000001_0x00000002_phys_0_eng_0_engtype_Copy", out var l3, out _) && l3 == ((1L << 32) | 2));
            Check("gpu: garbage rejected", !GpuSampler.TryParseInstance("pid_1_eng_0", out _, out _));
            var busiest = GpuSampler.Aggregate(new[]
            {
                ("pid_1_luid_0x00000000_0x0000000A_phys_0_eng_0_engtype_3D", 30.0),
                ("pid_2_luid_0x00000000_0x0000000A_phys_0_eng_0_engtype_3D", 25.0),
                ("pid_1_luid_0x00000000_0x0000000A_phys_1_eng_1_engtype_Copy", 40.0),
                ("pid_1_luid_0x00000000_0x0000000B_phys_0_eng_0_engtype_3D", 5.0),
            });
            Check("gpu: two adapters, busiest engine each (3D 30+25 beats Copy 40; second adapter 5)",
                busiest.Count == 2 && Math.Abs(busiest[0xA] - 55) < 1e-9 && Math.Abs(busiest[0xB] - 5) < 1e-9);
            Check("disk: instance with letters", DiskSampler.ParseInstanceName("0 C: D:") == (0, "C: D:"));
            Check("disk: instance without letters", DiskSampler.ParseInstanceName("1") == (1, ""));
            Check("disk: _Total skipped", DiskSampler.ParseInstanceName("_Total") is null);
        }

        var sizes = Enumerable.Repeat(new Size(150, 42), 5).ToList();
        var fit5 = ReflowPanel.Fit(sizes, 800, 8);
        var fit3 = ReflowPanel.Fit(sizes, 500, 8);
        var fit1 = ReflowPanel.Fit(sizes, 100, 8);
        Check("reflow: 5 columns at 800", fit5.Cols == 5 && fit5.Height == 42 && fit5.Width == 750);
        Check("reflow: 3 columns at 500", fit3.Cols == 3 && fit3.Height == 84 && fit3.Width == 450);
        Check("reflow: 1 column when nothing fits", fit1.Cols == 1 && fit1.Height == 210);
        Check("reflow: lone last tile spans two columns", ReflowPanel.Natural(sizes, 2).LastSpans);

        Check("metrics: scale doubles the sizes", TileMetrics.At(2, true).ValueSize == 32 && TileMetrics.At(2, true).GraphH == 128 && TileMetrics.At(1, false).GraphH == 0);
        Check("tile: core grid", Tile.CoreGrid(32) == (8, 4) && Tile.CoreGrid(16) == (8, 2) && Tile.CoreGrid(12) == (6, 2) && Tile.CoreGrid(6) == (6, 1) && Tile.CoreGrid(64) == (8, 8));

        var tap = new NetSample("Local Area Connection", "TAP-Windows Adapter V9", false, 0, 0, new NetFacts("169.254.123.46", null, null, null));
        var eth = new NetSample("Ethernet", "Realtek", false, 0, 0, new NetFacts("10.0.0.5", null, "lan", null));
        var wifiUp = new NetSample("Wi-Fi", "Killer", true, 0, 0, new NetFacts("192.168.0.83", null, "lan", null));
        var wifiDown = new NetSample("Wi-Fi", "Killer", true, null, null, NetFacts.Empty);
        var wifiApipa = wifiUp with { Facts = new NetFacts("169.254.9.9", null, null, null) };
        Check("net filter: wired hidden while Wi-Fi is connected", NetFilter.Apply(new[] { tap, eth, wifiUp }, true).Select(n => n.Name).SequenceEqual(new[] { "Wi-Fi" }));
        Check("net filter: everything shown while Wi-Fi is down", NetFilter.Apply(new[] { tap, wifiDown }, true).Count == 2);
        Check("net filter: link-local Wi-Fi is not connected", NetFilter.Apply(new[] { eth, wifiApipa }, true).Count == 2);
        Check("net filter: off keeps everything", NetFilter.Apply(new[] { tap, eth, wifiUp }, false).Count == 3);
        Check("metrics: scale is clamped and quantized", TileMetrics.At(9, false).Scale == TileMetrics.MaxScale && TileMetrics.At(0.1, false).Scale == TileMetrics.MinScale && TileMetrics.At(1.2345, false).Scale == 1.23);
        var unit = Enumerable.Repeat(new Size(160, 100), 5).ToList();
        var wide = ReflowPanel.BestFit(unit, 900, 120, 8);
        var square = ReflowPanel.BestFit(unit, 400, 400, 8);
        var tall = ReflowPanel.BestFit(unit, 200, 900, 8);
        Check("fit: wide box is one row", wide.Cols == 5 && Math.Abs(wide.Scale - 1.125) < 1e-9);
        Check("fit: square box is two columns", square.Cols == 2 && Math.Abs(square.Scale - 1.25) < 1e-9);
        Check("fit: tall box is one column", tall.Cols == 1 && Math.Abs(tall.Scale - 1.25) < 1e-9);
        var withBattery = ReflowPanel.BestFit(unit, 900, 120, 8, extraWidth: 100);
        Check("fit: a column beside the grid (the battery) takes its width at every column count", withBattery.Cols == 5 && Math.Abs(withBattery.Scale - 1) < 1e-9);

        var spark = new Sparkline();
        for (int i = 1; i <= 70; i++) spark.Push(i);
        Check("sparkline: keeps 60 samples, peak is the newest", spark.Count == 60 && spark.Peak() == 70);

        var settings = new Settings { Width = 549, Height = 92, Opacity = 0.8, ClickThrough = true, PinnedTile = "net:Wi-Fi", ShowVirtualAdapters = false, SnapToCorner = false, AlwaysOnTop = false, CheckInternet = false, ShowBattery = false };
        var back = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;
        Check("settings: json round trip", back.Width == 549 && back.Opacity == 0.8 && back.ClickThrough && back.PinnedTile == "net:Wi-Fi" && !back.ShowVirtualAdapters && !back.SnapToCorner && !back.AlwaysOnTop && !back.CheckInternet && !back.ShowBattery);
        var old = JsonSerializer.Deserialize<Settings>("{\"Corner\":3}")!;
        Check("settings: a file from before the toggles snaps, stays on top, checks the internet and shows the battery", old.SnapToCorner && old.AlwaysOnTop && old.CheckInternet && old.ShowBattery);

        int calls = 0;
        bool answers = false;
        var internet = new InternetCheck((_, _) => { Interlocked.Increment(ref calls); return answers ? Task.CompletedTask : Task.FromException(new IOException("no route")); });
        internet.RunRoundAsync().GetAwaiter().GetResult();
        internet.RunRoundAsync().GetAwaiter().GetResult();
        int? down = internet.Failures;
        answers = true;
        internet.RunRoundAsync().GetAwaiter().GetResult();
        Check("internet: two failed rounds are down, one answer is up again; the fallbacks only after the first fails", down == 2 && internet.Failures == 0 && calls == 7);
        var fallback = new InternetCheck((target, _) => target.Address.ToString() == "1.1.1.1" ? Task.FromException(new IOException("blocked")) : Task.CompletedTask);
        fallback.RunRoundAsync().GetAwaiter().GetResult();
        Check("internet: another target answering keeps it up", fallback.Failures == 0);

        const double GiB = 1024.0 * 1024 * 1024;
        var apps = TopApps.From(new (string, double)[]
        {
            ("chrome", 1 * GiB), ("chrome#1", 2 * GiB), ("Code.exe", 1.5 * GiB), ("_Total", 50 * GiB), ("Idle", 0),
            ("a", 0.1 * GiB), ("b", 0.2 * GiB), ("c", 0.3 * GiB), ("d", 0.4 * GiB),
        });
        Check("top apps: same-name processes added up, _Total and Idle left out, the five biggest first",
            apps.Select(a => a.Name).SequenceEqual(new[] { "chrome", "Code", "d", "c", "b" }) && Math.Abs(apps[0].GB - 3) < 1e-9);

        var layers = new MemoryLayers { TotalGB = 100 };
        var twoApps = new[] { new AppMemory("A", 10), new AppMemory("B", 5) };
        layers.Push(30, twoApps);
        layers.Push(30, twoApps);
        var graph = new Rect(0, 0, 59, 103); // inner height 100 inside the 1.5 inset, the newest sample at x = 59
        Point At(double percent) => new(59, 101.5 - percent / 50 * 100);
        string? Bold(double percent) => layers.Rows(graph, 50, At(percent))?.FirstOrDefault(r => r.Hovered).Text;
        var rows = layers.Rows(graph, 50, At(12));
        Check("memory layers: every layer listed top to bottom, the one under the point in bold, none above the curve",
            rows is { Count: 3 } && rows.Select(r => r.Text).SequenceEqual(new[] { "Everything else · 15.0 GB", "B · 5.0 GB", "A · 10.0 GB" })
            && Bold(5) == "A · 10.0 GB" && Bold(12) == "B · 5.0 GB" && Bold(20) == "Everything else · 15.0 GB" && Bold(40) is null);
        Check("memory layers: the scale tops out at the next 10 % with headroom", MemoryLayers.NiceMax(30.4f) == 40 && MemoryLayers.NiceMax(38.5f) == 50 && MemoryLayers.NiceMax(99) == 100);

        try { ReadoutChecks(); }
        catch (Exception ex) { Check("hover readout: " + ex.Message, false); }

        try { LinuxFixtureChecks(); }
        catch (Exception ex) { Check("linux fixtures: " + ex.Message, false); }

        Console.WriteLine($"{_passed} passed, {_failed} failed");
        Log.Write($"selftest: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    /// <summary>The hover readout over the graphs: which sample the pointer is on, when it was taken, and each card's lines.</summary>
    static void ReadoutChecks()
    {
        var graph = new Rect(0, 0, 59, 103); // one DIP per slot: the newest sample at x = 59, inner height 100 inside the 1.5 inset
        var partial = new Sparkline();
        partial.Push(10); partial.Push(20); partial.Push(30);
        Check("sparkline: the slot under x, a partial window right-aligned",
            Sparkline.SlotAt(graph, 58.6) == 59 && Sparkline.SlotAt(graph, -5) == 0 && partial.IndexInSlot(59) == 2
            && partial.IndexInSlot(57) == 0 && partial.IndexInSlot(56) is null && partial[partial.IndexInSlot(58)!.Value] == 20);
        Check("readout: ages", Tile.Ago(TimeSpan.FromSeconds(0.5)) == "0.5 s ago" && Tile.Ago(TimeSpan.FromSeconds(11.97)) == "12 s ago"
            && Tile.Ago(TimeSpan.FromSeconds(125)) == "2 min 5 s ago" && Tile.Ago(TimeSpan.FromSeconds(120)) == "2 min ago" && Tile.Ago(TimeSpan.FromMinutes(63)) == "1 h 3 min ago");

        static string Text((int Slot, string Header, List<GraphTip.Row> Rows)? r) =>
            r is { } x ? x.Header + " | " + string.Join(" | ", x.Rows.Select(row => row.Bold ? "*" + row.Text + "*" : row.Text)) : "null";

        var net = new Tile(TileKind.Net, "net:Wi-Fi", "Wi-Fi");
        net.SetNet(new NetSample("Wi-Fi", "Killer", true, 200_000, 1_000_000, NetFacts.Empty), 0);
        net.SetNet(new NetSample("Wi-Fi", "Killer", true, 312_000, 1_240_000, NetFacts.Empty), 0);
        var older = net.Readout(graph, new Point(58.2, 50));
        Check("readout: network, the newest sample now, the one before, nothing left of the oldest or under the graph",
            Text(net.Readout(graph, new Point(59, 50))) == "Now | Receive · 1.2 Mbps | Send · 312 Kbps"
            && older is { } o && o.Slot == 58 && o.Header.EndsWith(" s ago") && Text(older).EndsWith(" | Receive · 1.0 Mbps | Send · 200 Kbps")
            && net.Readout(graph, new Point(57, 50)) is null && net.Readout(graph, new Point(59, 104)) is null);

        var mem = new Tile(TileKind.Memory, "mem", "Memory");
        var apps = new[] { new AppMemory("A", 10), new AppMemory("B", 5) };
        mem.SetMemory(new MemorySample(30, 100, 30, 70, 40, 120, apps));
        mem.SetMemory(new MemorySample(30, 100, 30, 70, 40, 120, apps));
        // the scale tops out at 40 %: 5 % is 12.5 DIP above the bottom, inside app A's layer
        Check("readout: memory, the used memory over every layer, the one under the pointer in bold",
            Text(mem.Readout(graph, new Point(59, 101.5 - 12.5))) == "Now | In use · 30.0 GB (30%) | Everything else · 15.0 GB | B · 5.0 GB | *A · 10.0 GB*");

        var disk = new Tile(TileKind.Disk, "disk:0", "Disk 0");
        disk.SetDisk(new DiskSample(0, "C:", "SSD (NVMe)", "Samsung", 34, 0, 0, 1e12));
        var gpu = new Tile(TileKind.Gpu, "gpu:0", "GPU 0");
        gpu.SetGpu(new GpuSample(0, "NVIDIA", 34, 60, 3.2, "Discrete", 8));
        var cpu = new Tile(TileKind.Cpu, "cpu", "CPU");
        cpu.SetCpu(new CpuSample(50, 4, 3, 2, TimeSpan.Zero));
        Check("readout: disk active time; GPU utilization and dedicated memory; none on the CPU's cores",
            Text(disk.Readout(graph, new Point(59, 50))) == "Now | Active time · 34%"
            && Text(gpu.Readout(graph, new Point(59, 50))) == "Now | Utilization · 34% | Dedicated memory · 3.2/8.0 GB"
            && cpu.Readout(graph, new Point(59, 50)) is null);
    }

    /// <summary>
    /// Runs the Linux samplers against a recorded /proc and /sys tree with two snapshots, so the delta math,
    /// device enumeration and parsing are exercised on any OS.
    /// </summary>
    static void LinuxFixtureChecks()
    {
        string root = Path.Combine(Path.GetTempPath(), "compactperf-linux-fixture-" + Guid.NewGuid().ToString("N"));
        string previousRoot = LinuxFs.Root;
        bool previousVirtual = MetricsOptions.IncludeVirtualAdapters;
        void W(string path, string content)
        {
            string p = Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, content);
        }
        void D(string path) => Directory.CreateDirectory(Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
        try
        {
            W("/proc/stat", "cpu  100 0 100 800 0 0 0 0 0 0\ncpu0 50 0 50 400 0 0 0 0 0 0\n");
            W("/proc/uptime", "93192.55 1000.0\n");
            W("/sys/devices/system/cpu/cpu0/cpufreq/scaling_cur_freq", "3500000\n");
            W("/sys/devices/system/cpu/cpu1/cpufreq/scaling_cur_freq", "4500000\n");
            W("/sys/devices/system/cpu/cpu0/cpufreq/base_frequency", "2400000\n");
            W("/proc/meminfo", "MemTotal:       65536000 kB\nMemFree:        10000000 kB\nMemAvailable:   40960000 kB\nCommitted_AS:   30000000 kB\nCommitLimit:    80000000 kB\n");
            W("/proc/100/status", "Name:\tfirefox\nVmRSS:\t 2500000 kB\nRssAnon:\t 2097152 kB\n");
            W("/proc/101/status", "Name:\tfirefox\nRssAnon:\t 1048576 kB\n");
            W("/proc/102/status", "Name:\tcode\nVmRSS:\t  524288 kB\n"); // a kernel before 4.5: no RssAnon
            D("/sys/block/sda/sda1");
            W("/sys/block/sda/queue/rotational", "1\n");
            W("/sys/block/sda/size", "3907029168\n");
            W("/sys/block/sda/device/model", "WDC WD20EZRZ\n");
            W("/sys/block/sda.target", "../devices/pci0000:00/0000:00:17.0/ata1/host0/target0:0:0/0:0:0:0/block/sda");
            D("/sys/block/nvme0n1/nvme0n1p2");
            W("/sys/block/nvme0n1/queue/rotational", "0\n");
            W("/sys/block/nvme0n1/size", "1953525168\n");
            W("/sys/block/nvme0n1/device/model", "Samsung SSD 980 PRO 1TB\n");
            W("/sys/block/nvme0n1.target", "../devices/pci0000:00/0000:00:1d.0/0000:03:00.0/nvme/nvme0/nvme0n1");
            D("/sys/block/loop0");
            W("/sys/block/loop0/size", "0\n");
            W("/proc/mounts", "/dev/nvme0n1p2 / ext4 rw,relatime 0 0\n/dev/sda1 /data ext4 rw 0 0\ntmpfs /run tmpfs rw 0 0\n");
            W("/proc/diskstats", "   8       0 sda 100 0 2048 50 10 0 1024 20 0 500 70 0 0 0 0\n 259       0 nvme0n1 1000 0 20480 100 500 0 10240 80 0 300 200 0 0 0 0\n   7       0 loop0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0\n");
            foreach (var n in new[] { "lo", "eth0", "wlan0", "docker0" })
            {
                W($"/sys/class/net/{n}/operstate", n == "lo" ? "unknown\n" : "up\n");
                W($"/sys/class/net/{n}/type", n == "lo" ? "772\n" : "1\n");
                W($"/sys/class/net/{n}/statistics/rx_bytes", "1000000\n");
                W($"/sys/class/net/{n}/statistics/tx_bytes", "500000\n");
            }
            D("/sys/class/net/eth0/device");
            W("/sys/class/net/eth0/device/driver.target", "../../../../bus/pci/drivers/r8169");
            D("/sys/class/net/wlan0/device");
            D("/sys/class/net/wlan0/wireless");
            W("/sys/class/net/wlan0/device/driver.target", "../../../../bus/pci/drivers/iwlwifi");
            W("/proc/net/wireless", "Inter-| sta-|   Quality        |   Discarded packets               | Missed | WE\n face | tus | link level noise |  nwid  crypt   frag  retry   misc | beacon | 22\n wlan0: 0000   63.  -47.  -256        0      0      0      0      0        0\n");
            W("/etc/resolv.conf", "nameserver 192.168.0.1\nsearch home.lan\n");
            W("/sys/class/drm/card0/device/vendor", "0x1002\n");
            W("/sys/class/drm/card0/device/device", "0x73bf\n");
            W("/sys/class/drm/card0/device/gpu_busy_percent", "37\n");
            W("/sys/class/drm/card0/device/hwmon/hwmon3/temp1_input", "61000\n");
            W("/sys/class/drm/card0/device/mem_info_vram_used", "1073741824\n");
            W("/sys/class/drm/card1/device/vendor", "0x8086\n");
            W("/sys/class/drm/card1/device/device", "0x9a60\n");
            D("/sys/class/drm/card0-DP-1");

            LinuxFs.Root = root;
            var t0 = new DateTime(2026, 10, 25, 12, 0, 0);

            var cpu = new LinuxCpuSampler();
            cpu.Read(); // primes the delta
            W("/proc/stat", "cpu  200 0 200 1600 0 0 0 0 0 0\n");
            var c = cpu.Read();
            Check("linux cpu: 20 % busy from /proc/stat deltas", c is { } c1 && Math.Abs(c1.Percent - 20) < 0.01);
            Check("linux cpu: clock 4.00 GHz (mean of the cores), base 2.40 GHz", c is { } c2 && c2.GHz is { } g && Math.Abs(g - 4.0) < 1e-6 && Math.Abs(c2.BaseGHz - 2.4) < 1e-6);
            Check("linux cpu: up time 1:01:53:12", c is { } c3 && Fmt.Uptime(c3.UpTime) == "1:01:53:12");

            var mem = new LinuxMemorySampler().Read(t0);
            Check("linux memory: 23.4 of 62.5 GB used (37.5 %), commit limit 76.3 GB", mem is { } m && Math.Abs(m.TotalGB - 62.5) < 0.01 && Math.Abs(m.UsedGB - 23.4375) < 0.01 && Math.Abs(m.Percent - 37.5) < 0.01 && Math.Abs(m.CommitLimitGB - 76.29) < 0.01);
            Check("linux memory: top apps from /proc/[pid]/status, firefox's two processes added up, VmRSS without RssAnon",
                mem is { TopApps: { } top } && top.Count == 2 && top[0].Name == "firefox" && Math.Abs(top[0].GB - 3) < 1e-9 && top[1].Name == "code" && Math.Abs(top[1].GB - 0.5) < 1e-9);

            var disk = new LinuxDiskSampler();
            var d1 = disk.Read(t0);
            Check("linux disk: two whole disks, loop skipped, nvme first, mount points as the name", d1.Count == 2 && d1[0].Letters == "/" && d1[1].Letters == "/data");
            Check("linux disk: types, model and capacity", d1[0].Type == "SSD (NVMe)" && d1[1].Type == "HDD (SATA)" && d1[0].Model == "Samsung SSD 980 PRO 1TB" && Fmt.Capacity(d1[1].CapacityBytes) == "1.82 TB");
            W("/proc/diskstats", "   8       0 sda 150 0 4096 80 20 0 3072 40 0 800 120 0 0 0 0\n 259       0 nvme0n1 1100 0 24576 120 600 0 12288 90 0 420 260 0 0 0 0\n   7       0 loop0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 0\n");
            var d2 = disk.Read(t0.AddSeconds(1));
            Check("linux disk: sda 30 % active, 1 MB/s read and write over one second", d2[1].ActivePercent is > 29.9 and < 30.1 && Fmt.Bytes(d2[1].ReadBps) == "1.0 MB/s" && Fmt.Bytes(d2[1].WriteBps) == "1.0 MB/s");
            Check("linux disk: nvme 12 % active", Math.Abs(d2[0].ActivePercent - 12) < 0.01);
            Check("linux disk: bus from the device path", LinuxDiskSampler.BusFromPath("../devices/pci0000:00/0000:00:14.0/usb2/2-3/2-3:1.0/host6/target6:0:0/6:0:0:0/block/sdb", "sdb") == "USB");

            MetricsOptions.IncludeVirtualAdapters = true;
            var net = new LinuxNetworkSampler();
            var n1 = net.Read(t0);
            Check("linux net: docker0 (virtual), eth0 and wlan0 up, loopback skipped, sorted", n1.Select(n => n.Name).SequenceEqual(new[] { "docker0", "eth0", "wlan0" }));
            Check("linux net: driver names and the wifi flag", n1[1].Description == "r8169" && n1[2].Description == "iwlwifi" && n1[2].IsWifi && !n1[1].IsWifi);
            Check("linux net: wifi signal 90 % from /proc/net/wireless, dns suffix from resolv.conf", n1[2].Facts.Wifi is { } w && w.SignalQuality == 90 && n1[2].Facts.DnsSuffix == "home.lan");
            foreach (var n in new[] { "eth0", "wlan0", "docker0" }) W($"/sys/class/net/{n}/statistics/rx_bytes", "1125000\n");
            var n2 = net.Read(t0.AddSeconds(1));
            Check("linux net: 1.0 Mbps receive and 0.0 Kbps send over one second", Fmt.Rate(n2[1].ReceiveBps) == "1.0 Mbps" && Fmt.Rate(n2[1].SendBps) == "0.0 Kbps");
            MetricsOptions.IncludeVirtualAdapters = false;
            net.MarkDirty();
            var n3 = net.Read(t0.AddSeconds(2));
            Check("linux net: virtual adapters hidden on request", n3.Select(n => n.Name).SequenceEqual(new[] { "eth0", "wlan0" }));
            Check("linux net: PHY from an iw bitrate line", LinuxNetworkSampler.PhyFrom("rx bitrate: 866.7 MBit/s VHT-MCS 9 80MHz short GI VHT-NSS 2") == "802.11ac" && LinuxNetworkSampler.PhyFrom("tx bitrate: 1201.0 MBit/s 80MHz HE-MCS 11 HE-NSS 2 HE-GI 0 HE-DCM 0") == "802.11ax");

            using var gpu = new LinuxGpuSampler();
            var g1 = gpu.Read(t0);
            Check("linux gpu: AMD card 37 %, 61 °C, 1.0 GB; Intel card without utilization; connector dirs skipped",
                g1.Count == 2 && g1[0].Name == "AMD Radeon (0x73bf)" && g1[0].Percent == 37 && g1[0].TemperatureC == 61
                && g1[0].DedicatedUsedGB is { } v && Math.Abs(v - 1.0) < 1e-9 && g1[1].Percent is null && g1[1].Name.StartsWith("Intel"));

            W("/sys/class/power_supply/AC/type", "Mains\n");
            W("/sys/class/power_supply/AC/online", "0\n");
            W("/sys/class/power_supply/BAT0/type", "Battery\n");
            W("/sys/class/power_supply/BAT0/present", "1\n");
            W("/sys/class/power_supply/BAT0/status", "Discharging\n");
            W("/sys/class/power_supply/BAT0/capacity", "64\n");
            W("/sys/class/power_supply/BAT0/energy_now", "32000000\n");
            W("/sys/class/power_supply/BAT0/energy_full", "50000000\n");
            W("/sys/class/power_supply/BAT0/power_now", "16000000\n");
            W("/sys/class/power_supply/hidpp_battery_0/type", "Battery\n"); // a wireless mouse
            W("/sys/class/power_supply/hidpp_battery_0/scope", "Device\n");
            W("/sys/class/power_supply/hidpp_battery_0/capacity", "10\n");
            W("/sys/class/power_supply/ucsi-source-psy-USBC000-001/type", "USB\n");
            W("/sys/class/power_supply/ucsi-source-psy-USBC000-001/online", "0\n");
            var battery = new LinuxBatterySampler();
            var b1 = battery.Read();
            W("/sys/class/power_supply/AC/online", "1\n");
            W("/sys/class/power_supply/BAT0/status", "Charging\n");
            var b2 = battery.Read();
            Check("linux battery: on battery at 64 % with 2 h left from energy and power, the mouse's battery left out; plugged in once the AC supply is online",
                b1 == new BatterySample(true, 64, TimeSpan.FromHours(2)) && b2 == new BatterySample(false, 64));
        }
        finally
        {
            LinuxFs.Root = previousRoot;
            MetricsOptions.IncludeVirtualAdapters = previousVirtual;
            try { Directory.Delete(root, true); } catch { }
        }
    }

    static void Check(string name, bool ok)
    {
        if (ok) _passed++; else _failed++;
        Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}");
    }
}
