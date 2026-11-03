namespace CompactPerf.Sampling;

/// <summary>One implementation per OS. Sample() runs on the sampler thread, never on the UI thread.</summary>
public interface IMetricsProvider : IDisposable
{
    string Name { get; }
    Snapshot Sample();
    /// <summary>Optional per-phase timing of the last Sample(), for the probe and the log.</summary>
    string? Diagnostics => null;
    /// <summary>Re-primes rate counters after sleep or a long pause; the next Sample() must not report a bogus rate.</summary>
    void Resync() { }
    /// <summary>A device was added or removed (disk, adapter, GPU): re-read static facts at the next chance.</summary>
    void NotifyDeviceChange() { }
}

public static class MetricsProvider
{
    public static IMetricsProvider Create()
    {
        if (OperatingSystem.IsWindows())
        {
            try { return new Windows.WindowsMetricsProvider(); }
            catch (Exception ex) { Log.Write("windows provider unavailable, every value shows as –: " + ex); }
        }
        if (OperatingSystem.IsLinux())
        {
            try { return new Linux.LinuxMetricsProvider(); }
            catch (Exception ex) { Log.Write("linux provider unavailable, every value shows as –: " + ex); }
        }
        // The macOS provider is a later phase (PLAN.md §3.7, P6); until then every field shows "–" there.
        return new EmptyMetricsProvider();
    }
}

internal sealed class EmptyMetricsProvider : IMetricsProvider
{
    public string Name => "none";
    public Snapshot Sample() => Snapshot.Empty(DateTime.Now);
    public void Dispose() { }
}
