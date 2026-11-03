namespace CompactPerf;

/// <summary>
/// Append-only log: %LocalAppData%\CompactPerf\log.txt, rotated to log.1.txt at 1 MB. A message that repeats
/// within a minute is counted instead of written, so a failing counter cannot fill the disk once per tick.
/// Never throws.
/// </summary>
public static class Log
{
    const long MaxBytes = 1_000_000;
    static readonly TimeSpan RepeatWindow = TimeSpan.FromSeconds(60);
    static readonly object Gate = new();
    static readonly Dictionary<string, (DateTime First, int Repeats)> Recent = new();
    static DateTime _lastSweep = DateTime.Now;

    public static string Dir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CompactPerf");

    public static string FilePath => Path.Combine(Dir, "log.txt");
    public static string PreviousFilePath => Path.Combine(Dir, "log.1.txt");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var now = DateTime.Now;
                if (Recent.TryGetValue(message, out var seen))
                {
                    if (now - seen.First < RepeatWindow)
                    {
                        Recent[message] = (seen.First, seen.Repeats + 1);
                        return;
                    }
                    Recent[message] = (now, 0);
                    Append(now, seen.Repeats > 0 ? $"{message}  (repeated {seen.Repeats} more times since {seen.First:HH:mm:ss})" : message);
                }
                else
                {
                    Recent[message] = (now, 0);
                    Append(now, message);
                }
                if (now - _lastSweep > TimeSpan.FromMinutes(5))
                {
                    foreach (var key in Recent.Where(kv => now - kv.Value.First > RepeatWindow).Select(kv => kv.Key).ToList())
                        Recent.Remove(key);
                    _lastSweep = now;
                }
            }
        }
        catch
        {
            // logging must never break the app
        }
    }

    static void Append(DateTime now, string line)
    {
        Directory.CreateDirectory(Dir);
        var file = new FileInfo(FilePath);
        if (file.Exists && file.Length > MaxBytes)
            File.Move(FilePath, PreviousFilePath, overwrite: true);
        File.AppendAllText(FilePath, $"{now:yyyy-MM-dd HH:mm:ss.fff} {line}{Environment.NewLine}");
    }
}
