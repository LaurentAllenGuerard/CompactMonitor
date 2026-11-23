using System.Diagnostics;
using System.Text;
using CompactPerf.Native;
using CompactPerf.Sampling;

namespace CompactPerf;

/// <summary>
/// `CompactPerf --probe [seconds]`: no window, one line of every sampled value per second, so the numbers can be
/// compared with Task Manager side by side. Each line is also appended to the log file.
/// </summary>
internal static class Probe
{
    public static int Run(string[] args)
    {
        if (OperatingSystem.IsWindows()) Kernel32.AttachConsole(-1);
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }

        int seconds = args.Length > 1 && int.TryParse(args[1], out var s) ? Math.Max(1, s) : 10;
        using var provider = MetricsProvider.Create();
        var internet = new InternetCheck();
        Say($"CompactPerf probe: {seconds} samples at 1 s, provider={provider.Name}");

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        for (int i = 0; i < seconds; i++)
        {
            timer.WaitForNextTickAsync().AsTask().GetAwaiter().GetResult();
            var sw = Stopwatch.StartNew();
            Snapshot snap;
            try { snap = provider.Sample(); }
            catch (Exception ex) { Say("sample failed: " + ex); continue; }
            internet.Tick();
            snap = snap with { InternetFailures = internet.Failures };
            Say(Format(snap) + $"  [{sw.Elapsed.TotalMilliseconds:0.0} ms{(provider.Diagnostics is { } diag ? ": " + diag : "")}]");
        }
        var proc = Process.GetCurrentProcess();
        Say($"process CPU time {proc.TotalProcessorTime.TotalMilliseconds:0} ms over {seconds} s of sampling, working set {proc.WorkingSet64 / 1048576} MB");
        return 0;
    }

    static void Say(string line)
    {
        Console.WriteLine(line);
        Log.Write("probe " + line);
    }

    public static string Format(Snapshot s)
    {
        var sb = new StringBuilder();
        sb.Append(s.Time.ToString("HH:mm:ss"));
        sb.Append(s.Cpu is { } c ? $" | CPU {c.Percent:0.0}% {(c.GHz is { } ghz ? ghz.ToString("0.00") + " GHz" : "– GHz")}" : " | CPU –");
        sb.Append(s.Memory is { } m ? $" | MEM {m.UsedGB:0.0}/{m.TotalGB:0.0} GB {m.Percent:0}%" : " | MEM –");
        if (s.Memory?.TopApps is { Count: > 0 } top) sb.Append(" top " + string.Join(", ", top.Select(a => $"{a.Name} {a.GB:0.00}")));
        foreach (var d in s.Disks)
            sb.Append($" | Disk {d.Index}{(d.Letters.Length > 0 ? " (" + d.Letters + ")" : "")} {d.Type ?? "–"} {d.ActivePercent:0.0}% R {Fmt.Bytes(d.ReadBps)} W {Fmt.Bytes(d.WriteBps)}");
        foreach (var n in s.Nets)
        {
            sb.Append($" | {n.Name} ↓{Fmt.Rate(n.ReceiveBps)} ↑{Fmt.Rate(n.SendBps)}");
            if (n.Facts.Wifi is { } w) sb.Append(w.IsUnavailable ? " [SSID/type/signal withheld: no Location access]" : $" [{w.Ssid} {w.PhyType} {w.SignalQuality}% {Fmt.Bars(w.SignalQuality)}]");
            sb.Append($" {n.Facts.IPv4 ?? "–"} / {n.Facts.IPv6 ?? "–"} dns={n.Facts.DnsSuffix ?? "–"}");
        }
        foreach (var g in s.Gpus)
            sb.Append($" | GPU {g.Index} {g.Name} {(g.Percent is { } p ? p.ToString("0.0") + "%" : "–")} {(g.TemperatureC is { } t ? t.ToString("0") + " °C" : "– °C")}{(g.DedicatedUsedGB is { } v ? " " + v.ToString("0.0") + (g.DedicatedTotalGB is { } tot ? "/" + tot.ToString("0.0") : "") + " GB" : "")}");
        sb.Append(s.Battery is { } b
            ? $" | Battery {Fmt.Pct(b.Percent)} {(b.OnBattery ? "on battery" : "plugged in")}{(b.TimeLeft is { } left ? ", " + Fmt.TimeLeft(left) + " left" : "")}{(b.Saver ? ", saver on" : "")}"
            : " | no battery");
        sb.Append(" | Internet " + Fmt.Internet(s.InternetFailures));
        return sb.ToString();
    }
}
