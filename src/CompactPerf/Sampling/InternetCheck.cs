using System.Net;
using System.Net.Sockets;

namespace CompactPerf.Sampling;

/// <summary>
/// Is the internet reachable? Every 5 s a round opens a TCP connection, and closes it at once without sending
/// anything, to Cloudflare's public resolver on port 443; only when that fails are Google's and Cloudflare's IPv6
/// one tried together. One connection within 2 s is an answer. Addresses rather than names, so a dead DNS server
/// does not read as a dead link; and not the OS's own "No internet" status (NCSI on Windows), which can take
/// minutes to notice an outage while the Wi-Fi link stays up. <see cref="Failures"/> counts the rounds that failed
/// in a row. Platform-neutral; the sampler loop drives it, so it pauses with the sampling.
/// </summary>
public sealed class InternetCheck
{
    static readonly IPEndPoint[] Targets =
    {
        new(IPAddress.Parse("1.1.1.1"), 443),
        new(IPAddress.Parse("8.8.8.8"), 443),
        new(IPAddress.Parse("2606:4700:4700::1111"), 443),
    };
    static readonly TimeSpan Period = TimeSpan.FromSeconds(5), Timeout = TimeSpan.FromSeconds(2);
    /// <summary>Test aid: COMPACTPERF_FAULT=internet makes every round fail.</summary>
    static readonly bool InjectedFault = Environment.GetEnvironmentVariable("COMPACTPERF_FAULT") == "internet";

    readonly Func<IPEndPoint, CancellationToken, Task> _connect;
    int _generation;           // Reset() bumps it, so a round started before writes nothing
    long _nextRound;           // Environment.TickCount64 from which the next round may start
    volatile bool _running;
    volatile int _failures = -1;

    /// <param name="connect">Opens one connection or throws; the self-test passes a fake.</param>
    public InternetCheck(Func<IPEndPoint, CancellationToken, Task>? connect = null) => _connect = connect ?? Connect;

    /// <summary>Rounds failed in a row: 0 the internet answers, 1 failing, 2 or more down; null before the first round ends.</summary>
    public int? Failures => _failures < 0 ? null : _failures;

    /// <summary>Called at every sample: starts a round when the last one is over and 5 s old.</summary>
    public void Tick()
    {
        long now = Environment.TickCount64;
        if (_running || now < _nextRound) return;
        _running = true;
        _nextRound = now + (long)Period.TotalMilliseconds;
        _ = RunRoundAsync();
    }

    /// <summary>Forgets the state, after a pause or while the check is off: the next Tick starts a round at once.</summary>
    public void Reset()
    {
        Interlocked.Increment(ref _generation);
        _failures = -1;
        _nextRound = 0;
    }

    internal async Task RunRoundAsync()
    {
        int generation = Volatile.Read(ref _generation);
        try
        {
            bool up = await TryAsync(Targets[0]).ConfigureAwait(false)
                      || (await Task.WhenAll(Targets.Skip(1).Select(TryAsync)).ConfigureAwait(false)).Contains(true);
            if (generation == Volatile.Read(ref _generation)) _failures = up ? 0 : Math.Max(0, _failures) + 1;
        }
        finally { _running = false; }
    }

    async Task<bool> TryAsync(IPEndPoint target)
    {
        if (InjectedFault) return false;
        using var cts = new CancellationTokenSource(Timeout);
        try
        {
            await _connect(target, cts.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception) { return false; } // timed out, unreachable, refused: no answer
    }

    static async Task Connect(IPEndPoint target, CancellationToken token)
    {
        using var socket = new Socket(target.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(target, token).ConfigureAwait(false);
    }
}
