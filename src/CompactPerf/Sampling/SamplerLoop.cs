using System.Diagnostics;
using Avalonia.Threading;

namespace CompactPerf.Sampling;

/// <summary>
/// Samples the provider on a background thread at a fixed interval and hands each snapshot to the UI thread.
/// Nothing but the dispatcher callback ever touches the UI thread. Pause() stops the work while the screen is
/// locked, the machine sleeps or the widget is hidden; Resume() re-syncs the provider and drops the first,
/// stale, sample.
/// </summary>
public sealed class SamplerLoop : IDisposable
{
    readonly IMetricsProvider _provider;
    readonly InternetCheck _internet = new();
    readonly PeriodicTimer _timer;
    readonly CancellationTokenSource _cts = new();
    Task? _task;
    volatile bool _paused;
    volatile bool _resync;

    public event Action<Snapshot>? SnapshotReady;

    /// <summary>Milliseconds spent inside the last Sample() call (budget: &lt; 3 ms).</summary>
    public double LastSampleMs { get; private set; }

    public bool IsPaused => _paused;

    public TimeSpan Interval
    {
        get => _timer.Period;
        set => _timer.Period = value;
    }

    public SamplerLoop(IMetricsProvider provider, TimeSpan interval)
    {
        _provider = provider;
        _timer = new PeriodicTimer(interval);
    }

    public void Start() => _task ??= Task.Run(RunAsync);

    public void Pause()
    {
        if (_paused) return;
        _paused = true;
        Log.Write("sampling paused");
    }

    public void Resume()
    {
        if (!_paused) return;
        _resync = true;   // the sampler thread re-primes the provider and skips one tick
        _paused = false;
        Log.Write("sampling resumed");
    }

    async Task RunAsync()
    {
        try
        {
            while (await _timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false))
            {
                if (_paused) continue;
                if (_resync)
                {
                    _resync = false;
                    _internet.Reset(); // whatever it said before the pause is stale
                    try { _provider.Resync(); } catch (Exception ex) { Log.Write("resync failed: " + ex); }
                    continue;
                }
                Snapshot snapshot;
                var sw = Stopwatch.StartNew();
                try { snapshot = _provider.Sample(); }
                catch (Exception ex) { Log.Write("sample failed: " + ex); continue; }
                LastSampleMs = sw.Elapsed.TotalMilliseconds;
                snapshot = snapshot with
                {
                    Nets = NetFilter.Apply(snapshot.Nets, MetricsOptions.HideWiredWhenWifi),
                    InternetFailures = CheckInternet(),
                };
                Dispatcher.UIThread.Post(() => SnapshotReady?.Invoke(snapshot), DispatcherPriority.Render);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Write("sampler loop stopped: " + ex); }
    }

    /// <summary>Starts an internet round when one is due; the rounds failed in a row so far, null while the check is off.</summary>
    int? CheckInternet()
    {
        if (!MetricsOptions.CheckInternet) { _internet.Reset(); return null; }
        _internet.Tick();
        return _internet.Failures;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _timer.Dispose();
    }
}
