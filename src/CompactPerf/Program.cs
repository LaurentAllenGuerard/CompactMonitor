using Avalonia;
using Avalonia.Rendering;

namespace CompactPerf;

static class Program
{
    static Mutex? _singleInstance;

    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("unhandled exception: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => Log.Write("unobserved task exception: " + e.Exception);

        if (args.Length > 0 && args[0] == "--probe")
            return Probe.Run(args);
        if (args.Length > 0 && args[0] == "--selftest")
            return SelfTest.Run();
        if (args.Length > 0 && args[0] == "--autostart")
        {
            if (OperatingSystem.IsWindows()) Native.Kernel32.AttachConsole(-1);
            if (args.Length > 1 && args[1] is "on" or "off") Autostart.Set(args[1] == "on");
            Console.WriteLine("autostart: " + (Autostart.IsEnabled() ? "enabled" : "disabled"));
            return 0;
        }

        _singleInstance = new Mutex(true, "CompactPerf-" + Environment.UserName, out bool createdNew);
        if (!createdNew)
        {
            // started again by hand: most likely the widget is nowhere to be seen, so the running one shows itself
            // (runs with arguments are test runs and leave it alone)
            bool asked = args.Length == 0 && Native.WindowsChrome.AskRunningInstanceToShow();
            Log.Write(asked ? "another instance is already running: asked it to show itself; exiting" : "another instance is already running; exiting");
            return 0;
        }

        Log.Write($"starting CompactPerf {typeof(Program).Assembly.GetName().Version} on {Environment.OSVersion} args=[{string.Join(" ", args)}]");
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            // A 900 x 40 window that changes once per second does not need a GPU swap chain: software rendering
            // through a plain redirection surface keeps the widget out of its own GPU graph and off the D3D driver threads.
            .With(new Win32PlatformOptions
            {
                RenderingMode = new[] { Win32RenderingMode.Software },
                CompositionMode = new[] { Win32CompositionMode.RedirectionSurface },
            })
            // The content changes once per second; Avalonia's default 60 Hz render timer would wake the renderer sixty
            // times per second for nothing. Registered after the platform services so it replaces the platform's timer.
            .AfterPlatformServicesSetup(UseLowFrequencyRenderTimer)
            .LogToTrace();

    /// <summary>
    /// Avalonia's reference assembly hides the render timer constructors (they are public in the implementation),
    /// so the 10 Hz SleepLoopRenderTimer is created by reflection. On any failure the default 60 Hz timer stays.
    /// </summary>
    static void UseLowFrequencyRenderTimer(AppBuilder builder)
    {
        try
        {
            var type = Type.GetType("Avalonia.Rendering.SleepLoopRenderTimer, Avalonia.Base", throwOnError: true)!;
            if (Activator.CreateInstance(type, 10) is IRenderTimer timer)
                builder.With(timer);
        }
        catch (Exception ex)
        {
            Log.Write("render timer: keeping Avalonia's default timer: " + ex.Message);
        }
    }
}
