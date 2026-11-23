using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Win32;
using CompactPerf.Native;
using CompactPerf.Sampling;
using CompactPerf.Ui;

namespace CompactPerf;

public partial class MainWindow : Window
{
    const double RootPadding = 8;      // Root border padding, both sides
    const double TogglesWidth = ToggleColumn.FoldedWidth; // right of the tiles; it unfolds over them, never wider in the layout
    const int MaxColumns = 8;
    const int HotkeyId = 1;
    const char HotkeyKey = 'P';        // Ctrl+Alt+Shift+P toggles click-through

    readonly string[] _args;
    readonly Settings _settings;
    readonly IMetricsProvider _provider;
    readonly SamplerLoop _loop;
    readonly DispatcherTimer _geometryTimer;   // debounce after a move, a resize or a display change: place the window, save
    readonly DispatcherTimer _keepTimer;       // every 2 s: stay topmost, stay at its place, hide behind full-screen apps
    readonly List<Tile> _tiles = new();
    readonly bool _ephemeral;                  // --screenshot / --size runs never save settings
    bool _naturalStart;                        // opened at the natural size (nothing saved or given): may widen for the devices found
    bool _reconciled;                          // the first real device list has been applied
    bool _contentFitted;                       // the first snapshot has been laid out
    double _naturalWidth;                      // the tiles' natural width at 1.00x as last fitted (content, not scale)
    bool _applyingPosition;
    string? _pinnedKey;
    TileMetrics _metrics = TileMetrics.Default;
    PointerPressedEventArgs? _press;
    Point _pressPoint;
    Tile? _pressTile;
    readonly IconToggle _snapToggle = new() { Icon = ToggleIcon.Snap };
    readonly IconToggle _onTopToggle = new() { Icon = ToggleIcon.OnTop };
    IconToggle? _pressToggle;
    bool _dragging;                            // inside Windows' modal move/size loop: placement waits for the drop
    bool _resizing;                            // the drag that was started is a resize from an edge, not a move
    bool _dropped;                             // the user moved the window: where it is now becomes its saved place
    bool _away;                                // the saved place's screen is off or unplugged: the window waits on another one
    bool _forcedHomeScreenOff;                 // test hook: the saved place's screen counts as unplugged
    bool _clickThrough;
    bool _hiddenForFullScreen;
    bool _hiddenByUser;                        // hidden from the tray icon: stays hidden until shown from there again
    bool _pausedForSession;
    bool _hooked;
    BatterySample? _battery;                   // the last power state, for the menu item
    int? _forcedBattery;                       // test hook or COMPACTPERF_BATTERY: runs "on battery" at this charge
    bool _placeAfterResize;                    // the battery column came or went: placed at once after the resize, not after the debounce
    int? _keepRight;                           // ... and the window is in the right half of its screen: this right edge (pixels) stays

    public MainWindow() : this(Array.Empty<string>()) { }

    public MainWindow(string[] args)
    {
        _args = args;
        _settings = Settings.Load();
        _ephemeral = args.Contains("--screenshot") || args.Contains("--size");
        _pinnedKey = ArgValue("--pin") ?? _settings.PinnedTile;
        _clickThrough = _settings.ClickThrough;
        if (_settings.Opacity <= 0) _settings.Opacity = 1;
        MetricsOptions.IncludeVirtualAdapters = _settings.ShowVirtualAdapters;
        MetricsOptions.HideWiredWhenWifi = _settings.HideWiredWhenWifi;
        MetricsOptions.CheckInternet = _settings.CheckInternet;
        if (int.TryParse(Environment.GetEnvironmentVariable("COMPACTPERF_BATTERY"), out int fakeCharge)) _forcedBattery = Math.Clamp(fakeCharge, 0, 100);
        _metrics = TileMetrics.At(1, _settings.ShowGraphs);
        InitializeComponent();

        if (!OperatingSystem.IsWindows()) Opacity = Math.Clamp(_settings.Opacity, 0.2, 1); // Windows uses the layered-window alpha instead
        Tiles.MaxColumns = MaxColumns;
        BuildPlaceholderTiles();
        Battery.Metrics = _metrics;
        Body.ColumnDefinitions[2].Width = new GridLength(TogglesWidth);
        Toggles.Add(_snapToggle);
        Toggles.Add(_onTopToggle);
        UpdateSnapToggle();
        Topmost = _settings.AlwaysOnTop; // the saved choice over the XAML default
        UpdateOnTopToggle();

        if (TryParseSize(ArgValue("--size"), out double w, out double h)) { Width = w; Height = h; }
        else if (_settings.Width > 0 && _settings.Height > 0) { Width = _settings.Width + TogglesWidth; Height = _settings.Height; }
        else { ApplyPreset(1); _naturalStart = true; }

        _provider = MetricsProvider.Create();
        _loop = new SamplerLoop(_provider, TimeSpan.FromSeconds(Math.Clamp(_settings.UpdateSeconds <= 0 ? 1 : _settings.UpdateSeconds, 0.25, 10)));
        _loop.SnapshotReady += OnSnapshot;

        _geometryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _geometryTimer.Tick += (_, _) => { _geometryTimer.Stop(); if (!_dragging) Settle(); };
        _keepTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _keepTimer.Tick += (_, _) => OnKeepTick();

        Opened += OnOpened;
        PositionChanged += (_, _) =>
        {
            if (_applyingPosition || !IsLoaded || !IsVisible) return;
            // Windows reports the user's drags (WM_EXITSIZEMOVE), so any other move there is the system's, e.g. off a
            // monitor that was unplugged; without those messages every move counts as the user's
            if (!_hooked) _dropped = true;
            RestartGeometryTimer();
        };
        SizeChanged += (_, _) =>
        {
            if (!IsLoaded) return;
            UpdateScale();
            if (_placeAfterResize)
            {
                // the battery column came or went: the window keeps its right edge or its corner now, not 0.4 s later
                _placeAfterResize = false;
                if (!_dragging)
                {
                    if (_keepRight is { } right && Screens.ScreenFromWindow(this) is { } screen)
                        SetPosition(new PixelPoint(right - PixelSizeOn(screen).Width, Position.Y));
                    Place();
                }
                _keepRight = null;
            }
            RestartGeometryTimer();
        };
        ScalingChanged += (_, _) => RestartGeometryTimer();
        Closed += OnClosed;

        Root.PointerPressed += OnPointerPressed;
        Root.PointerMoved += OnPointerMoved;
        Root.PointerReleased += OnPointerReleased;
        Root.PointerExited += (_, _) => Root.Cursor = Cursor.Default;
    }

    bool _openedOnce;

    /// <summary>Raised when the tray menu's state (visible, click-through) may have changed.</summary>
    public event Action<MainWindow>? TrayStateChanged;
    void NotifyTray() => TrayStateChanged?.Invoke(this);

    public bool IsEphemeral => _ephemeral;
    public bool IsClickThrough => _clickThrough;

    /// <summary>Tray icon: hide the widget (sampling pauses) or bring it back to its place.</summary>
    public void ToggleVisibility()
    {
        if (IsVisible)
        {
            _hiddenByUser = true;
            Hide();
            _loop.Pause();
            Log.Write("hidden from the tray");
        }
        else
        {
            _hiddenByUser = false;
            _hiddenForFullScreen = false;
            Place(); // the screens may have changed while it was hidden
            Show();
            if (OperatingSystem.IsWindows()) WindowsChrome.BringToFront(this); // asked for: in front even when not on top
            if (!_pausedForSession) _loop.Resume();
            Log.Write("shown from the tray");
        }
        NotifyTray();
    }

    void OnOpened(object? sender, EventArgs e)
    {
        if (_openedOnce)
        {
            // Show() after Hide() raises Opened again on the same HWND: just make sure the chrome is still applied.
            WindowsChrome.Apply(this);
            ApplyLayering();
            return;
        }
        _openedOnce = true;
        WindowsChrome.Apply(this);
        ApplyLayering();
        if (OperatingSystem.IsWindows() && !_ephemeral)
        {
            WindowsChrome.RegisterHotkey(this, HotkeyId, HotkeyKey);
            WindowsChrome.RegisterSessionNotifications(this, true);
            Win32Properties.AddWndProcHookCallback(this, WndProcHook);
            _hooked = true;
        }
        UpdateScale();
        ApplyInitialPosition();
        _keepTimer.Start();
        if (!_args.Contains("--no-sampling")) _loop.Start(); // --no-sampling: measure the UI's own idle cost
        Log.Write($"opened: position={Position} size={Width}x{Height} client={ClientSize} scaling={RenderScaling} provider={_provider.Name} scale={_metrics.Name} clickThrough={_clickThrough} opacity={_settings.Opacity:0.00} hideOnFullScreen={_settings.HideOnFullScreen} snapToCorner={_settings.SnapToCorner} alwaysOnTop={_settings.AlwaysOnTop} showBattery={_settings.ShowBattery}{(_forcedBattery is { } charge ? $" forcedBattery={charge}%" : "")}");
        LogNaturalSizes();

        if (ArgValue("--screenshot") is { } path)
            ScheduleScreenshot(path, ArgValue("--delay") is { } d && double.TryParse(d, CultureInfo.InvariantCulture, out var secs) ? secs : 6);
        NotifyTray();
    }

    void OnClosed(object? sender, EventArgs e)
    {
        _keepTimer.Stop();
        if (OperatingSystem.IsWindows() && _hooked)
        {
            WindowsChrome.UnregisterHotkey(this, HotkeyId);
            WindowsChrome.RegisterSessionNotifications(this, false);
            Win32Properties.RemoveWndProcHookCallback(this, WndProcHook);
        }
        _loop.Dispose();
        _provider.Dispose();
        Log.Write("window closed");
    }

    // ---- Windows messages: hotkey, session lock, sleep, display change, drags ------------------

    nint WndProcHook(nint hWnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        try { HandleMessage(msg, wParam, ref handled); }
        catch (Exception ex) { Log.Write($"message 0x{msg:X} handler failed: {ex}"); }
        return 0;
    }

    void HandleMessage(uint msg, nint wParam, ref bool handled)
    {
        if (WindowsChrome.IsShowYourself(msg))
        {
            Reveal();
            handled = true;
            return;
        }
        switch (msg)
        {
            case WindowsChrome.WM_HOTKEY when (int)wParam == HotkeyId:
                ToggleClickThrough();
                handled = true;
                break;
            case WindowsChrome.WM_DEVICECHANGE:
                _provider.NotifyDeviceChange(); // a disk, adapter or GPU came or went: static facts are re-read
                break;
            case WindowsChrome.WM_WTSSESSION_CHANGE:
                if ((int)wParam == WindowsChrome.WTS_SESSION_LOCK) OnSessionLocked();
                else if ((int)wParam == WindowsChrome.WTS_SESSION_UNLOCK) OnSessionUnlocked();
                break;
            case WindowsChrome.WM_POWERBROADCAST:
                if ((int)wParam == WindowsChrome.PBT_APMSUSPEND) OnSuspend();
                else if ((int)wParam is WindowsChrome.PBT_APMRESUMEAUTOMATIC or WindowsChrome.PBT_APMRESUMESUSPEND) OnResume();
                break;
            case WindowsChrome.WM_DISPLAYCHANGE: // a monitor came, went or changed: the window may have been moved off its own
                Dispatcher.UIThread.Post(() => Log.Write($"display changed: {DescribeScreens()}")); // once Avalonia has re-read them
                RestartGeometryTimer();
                break;
            case WindowsChrome.WM_ENTERSIZEMOVE: // a drag started: the timers keep firing inside Windows' modal loop
                _dragging = true;
                break;
            case WindowsChrome.WM_EXITSIZEMOVE:
                _dragging = false;
                _dropped = !_resizing; // a move: where it was dropped becomes its place; a resize leaves its place alone
                _resizing = false;
                RestartGeometryTimer(); // snap or keep on screen once, at the drop
                break;
            case WindowsChrome.WM_APP_FORCE_FULLSCREEN: // test hook: wParam 1 pretends a full-screen app is in front, 0 clears it
                _forcedFullScreen = (int)wParam != 0;
                Log.Write($"test hook: forced full-screen = {_forcedFullScreen}");
                CheckFullScreen();
                handled = true;
                break;
            case WindowsChrome.WM_APP_FORCE_HOME_SCREEN_OFF: // test hook: wParam 1 pretends the saved place's screen is unplugged, 0 clears it
                _forcedHomeScreenOff = (int)wParam != 0;
                Log.Write($"test hook: forced home screen off = {_forcedHomeScreenOff}");
                handled = true;
                break;
            case WindowsChrome.WM_APP_FORCE_BATTERY: // test hook: wParam > 0 runs "on battery" at wParam - 1 % from the next sample, 0 clears it
                _forcedBattery = (int)wParam > 0 ? Math.Min(100, (int)wParam - 1) : null;
                Log.Write($"test hook: forced battery = {(_forcedBattery is { } charge ? charge + "%" : "off")}");
                handled = true;
                break;
        }
    }

    /// <summary>A second launch found this one running: the user is looking for the widget, so it goes to its place, in front.</summary>
    void Reveal()
    {
        Log.Write($"a second launch asked for the widget: visible={IsVisible} hiddenFromTray={_hiddenByUser} hiddenForFullScreen={_hiddenForFullScreen} position={Position}");
        if (_hiddenByUser) { ToggleVisibility(); return; } // shows it at its place, in front
        if (!_dragging && !_geometryTimer.IsEnabled) Place();
        WindowsChrome.BringToFront(this);
    }

    string DescribeScreens() =>
        string.Join("; ", Screens.All.Select(s => $"{s.Bounds.X},{s.Bounds.Y} {s.Bounds.Width}x{s.Bounds.Height}{(s.IsPrimary ? " primary" : "")}"));

    bool _forcedFullScreen;

    void OnSessionLocked()
    {
        _pausedForSession = true;
        _loop.Pause();
        Log.Write("session locked");
    }

    void OnSessionUnlocked()
    {
        _pausedForSession = false;
        Log.Write("session unlocked");
        if (!_hiddenForFullScreen && !_hiddenByUser) _loop.Resume();
        WindowsChrome.ReassertTopmost(this);
        RestartGeometryTimer();
    }

    void OnSuspend()
    {
        _loop.Pause();
        Log.Write("suspending");
    }

    void OnResume()
    {
        Log.Write("resumed");
        DispatcherTimer.RunOnce(() =>
        {
            if (!_pausedForSession && !_hiddenForFullScreen && !_hiddenByUser) _loop.Resume();
            WindowsChrome.ReassertTopmost(this);
            RestartGeometryTimer();
        }, TimeSpan.FromSeconds(2));
    }

    void OnKeepTick()
    {
        try
        {
            if (_hiddenByUser) return;
            // before the full-screen check, and also while hidden behind a full-screen app: a widget that waits on
            // another screen goes back as soon as its own is connected again, and shows there. Not while a drop is
            // about to be placed: that placement must see the window where the user left it.
            if (!_dragging && !_geometryTimer.IsEnabled) Place();
            CheckFullScreen();
            if (_hiddenForFullScreen) return;
            WindowsChrome.ReassertTopmost(this);
        }
        catch (Exception ex) { Log.Write("keep-alive tick failed: " + ex); }
    }

    /// <summary>Hides the widget (and pauses sampling) while a full-screen app is in front on its monitor.</summary>
    void CheckFullScreen()
    {
        bool shouldHide = !_ephemeral && _settings.HideOnFullScreen && OperatingSystem.IsWindows()
                          && (_forcedFullScreen || WindowsChrome.IsFullScreenAppInFront(this));
        if (shouldHide && !_hiddenForFullScreen)
        {
            _hiddenForFullScreen = true;
            Hide();
            _loop.Pause();
            Log.Write("hidden: full-screen app in front");
            NotifyTray();
        }
        else if (!shouldHide && _hiddenForFullScreen)
        {
            _hiddenForFullScreen = false;
            Show();
            WindowsChrome.ReassertTopmost(this);
            if (!_pausedForSession) _loop.Resume();
            Log.Write("shown again: full-screen app gone");
            NotifyTray();
        }
    }

    void ApplyLayering()
    {
        if (OperatingSystem.IsWindows()) WindowsChrome.ApplyLayering(this, _settings.Opacity, _clickThrough);
        else Opacity = Math.Clamp(_settings.Opacity, 0.2, 1);
    }

    public void ToggleClickThrough()
    {
        _clickThrough = !_clickThrough;
        _settings.ClickThrough = _clickThrough;
        ApplyLayering();
        if (!_ephemeral) _settings.Save();
        Log.Write($"click-through {(_clickThrough ? "on" : "off")}");
        NotifyTray();
    }

    /// <summary>The toggle and the menu item: off, other windows can cover the widget, and a click on it brings it forward.</summary>
    void ToggleOnTop()
    {
        _settings.AlwaysOnTop = !_settings.AlwaysOnTop;
        Topmost = _settings.AlwaysOnTop;
        UpdateOnTopToggle();
        if (!_ephemeral) _settings.Save();
        Log.Write($"always on top {(_settings.AlwaysOnTop ? "on" : "off")}");
    }

    void UpdateOnTopToggle()
    {
        _onTopToggle.IsOn = _settings.AlwaysOnTop;
        ToolTip.SetTip(_onTopToggle, _settings.AlwaysOnTop
            ? "Always on top: on. The widget stays above other windows."
            : "Always on top: off. Other windows can cover the widget; click it to bring it forward.");
    }

    // ---- tiles -------------------------------------------------------------------------------

    void BuildPlaceholderTiles()
    {
        _tiles.Add(new Tile(TileKind.Cpu, "cpu", "CPU"));
        _tiles.Add(new Tile(TileKind.Memory, "mem", "Memory"));
        _tiles.Add(new Tile(TileKind.Disk, "disk:0", "Disk 0"));
        _tiles.Add(new Tile(TileKind.Net, "net:?", "Network"));
        _tiles.Add(new Tile(TileKind.Gpu, "gpu:0", "GPU 0"));
        foreach (var t in _tiles) { t.Metrics = _metrics; Tiles.Children.Add(t); }
        ApplyPinState();
    }

    /// <summary>One tile per device Task Manager would list; existing tiles keep their history.</summary>
    void ReconcileTiles(Snapshot s)
    {
        bool wasSingleRow = CurrentColumns >= _tiles.Count;  // everything on one row before the change: keep it that way
        bool first = !_reconciled;
        var wanted = new List<(string Key, TileKind Kind, string Label)> { ("cpu", TileKind.Cpu, "CPU"), ("mem", TileKind.Memory, "Memory") };
        // a sampler that failed this tick keeps the tiles it had (they show "–"); only a successful read can remove a device
        if (s.HasFailed("disk")) wanted.AddRange(_tiles.Where(t => t.Kind == TileKind.Disk).Select(t => (t.Key, t.Kind, t.DisplayName)));
        else foreach (var d in s.Disks) wanted.Add(($"disk:{d.Index}", TileKind.Disk, $"Disk {d.Index}"));
        // no adapter up at all keeps the network cards too (they show "–"): a lost link then reads as a dark red card
        // from the internet check, not as a card that vanished
        if (s.HasFailed("network") || s.Nets.Count == 0) wanted.AddRange(_tiles.Where(t => t.Kind == TileKind.Net).Select(t => (t.Key, t.Kind, t.DisplayName)));
        else foreach (var n in s.Nets) wanted.Add(($"net:{n.Name}", TileKind.Net, n.Name));
        if (s.HasFailed("gpu")) wanted.AddRange(_tiles.Where(t => t.Kind == TileKind.Gpu).Select(t => (t.Key, t.Kind, t.DisplayName)));
        else foreach (var g in s.Gpus) wanted.Add(($"gpu:{g.Index}", TileKind.Gpu, $"GPU {g.Index}"));
        if (s.Disks.Count == 0 && s.Nets.Count == 0 && s.Gpus.Count == 0 && s.Failed is null) return; // keep placeholders until the provider reports devices

        _reconciled = true;
        if (wanted.Select(w => w.Key).SequenceEqual(_tiles.Select(t => t.Key))) return;

        var byKey = _tiles.ToDictionary(t => t.Key);
        _tiles.Clear();
        Tiles.Children.Clear();
        foreach (var (key, kind, label) in wanted)
        {
            var tile = byKey.TryGetValue(key, out var existing) ? existing : new Tile(kind, key, label);
            tile.Metrics = _metrics;
            _tiles.Add(tile);
            Tiles.Children.Add(tile);
        }
        if (_pinnedKey is not null && _pinnedKey.StartsWith("net", StringComparison.Ordinal) && !_tiles.Any(t => t.Key == _pinnedKey))
            _pinnedKey = _tiles.FirstOrDefault(t => t.Kind == TileKind.Net)?.Key;
        ApplyPinState();
        Log.Write("tiles: " + string.Join(", ", _tiles.Select(t => t.Key)));
        LogNaturalSizes();
        if (IsLoaded)
        {
            // a tile came or went (adapter plugged, disk removed): a single row stays single and the window widens
            // for it (the resize re-fits the scale); any other layout re-fits inside the window as it is, and so
            // does the first device list of a run that opened at a saved or given size
            if (wasSingleRow && (!first || _naturalStart)) { Tiles.FixedColumns = _tiles.Count; GrowToContent(); }
            else UpdateScale();
        }
    }

    /// <summary>
    /// A tile's natural size can change after a sample (the CPU card grows for its core grid, a label or a widest
    /// value changes): a single row widens for it like for a new tile, any other layout re-fits in place. Compared
    /// at 1.00x so that the user's own resizes never count as a content change.
    /// </summary>
    void RefitToContent()
    {
        if (!IsLoaded || _tiles.Count == 0) return;
        var unit = TileMetrics.At(1, _settings.ShowGraphs);
        double natural = ReflowPanel.Natural(_tiles.Select(t => t.SizeFor(unit)).ToList(), CurrentColumns).Width;
        bool first = !_contentFitted;
        _contentFitted = true;
        if (Math.Abs(natural - _naturalWidth) < 1) return;
        _naturalWidth = natural;
        if (CurrentColumns >= _tiles.Count && (!first || _naturalStart)) { Tiles.FixedColumns = _tiles.Count; GrowToContent(); }
        else UpdateScale();
        LogNaturalSizes();
    }

    /// <summary>The column count the panel is laying out: FixedColumns is set before the panel has re-measured.</summary>
    int CurrentColumns => Tiles.FixedColumns > 0 ? Math.Min(Tiles.FixedColumns, Math.Max(1, _tiles.Count)) : Math.Max(1, Tiles.Columns);

    /// <summary>Grows the window so every tile fits on one row at the current scale; never shrinks it.</summary>
    void GrowToContent()
    {
        if (_tiles.Count == 0) return;
        var natural = ReflowPanel.Natural(_tiles.Select(t => t.SizeFor(_metrics)).ToList(), _tiles.Count);
        double width = Math.Ceiling(natural.Width + RootPadding + TogglesWidth + BatteryWidth);
        double height = Math.Ceiling(natural.Height + RootPadding + DetailsHeight);
        // grow only: smaller content keeps the window as the user left it
        if (width > Width + 0.5) Width = width;
        if (height > Height + 0.5) Height = height;
    }

    void OnSnapshot(Snapshot s)
    {
        if (_args.Contains("--no-ui-update")) return; // measure sampling without any UI work
        try
        {
            ReconcileTiles(s);
            foreach (var tile in _tiles)
            {
                switch (tile.Kind)
                {
                    case TileKind.Cpu: tile.SetCpu(s.Cpu); break;
                    case TileKind.Memory: tile.SetMemory(s.Memory); break;
                    case TileKind.Disk: tile.SetDisk(s.Disks.FirstOrDefault(d => $"disk:{d.Index}" == tile.Key)); break;
                    case TileKind.Net: tile.SetNet(s.Nets.FirstOrDefault(n => $"net:{n.Name}" == tile.Key), s.InternetFailures); break;
                    case TileKind.Gpu: tile.SetGpu(s.Gpus.FirstOrDefault(g => $"gpu:{g.Index}" == tile.Key)); break;
                }
            }
            // a failed battery read leaves the column as it is; the test hook's charge stands in for the real one
            if (_forcedBattery is { } charge) RefreshBattery(new BatterySample(true, charge));
            else if (!s.HasFailed("battery")) RefreshBattery(s.Battery);
            RefitToContent();
            RefreshDetails();
        }
        catch (Exception ex) { Log.Write("snapshot UI update failed: " + ex); }
    }

    // ---- pinning and details ----------------------------------------------------------------

    void SetPinned(string? key)
    {
        _pinnedKey = key;
        _settings.PinnedTile = key;
        ApplyPinState();
        RefreshDetails();
        if (!_ephemeral) _settings.Save();
    }

    /// <summary>Height the details row takes under the tiles (0 while hidden), margin included.</summary>
    double DetailsHeight => Details.IsVisible ? Details.DesiredSize.Height : 0;

    void ApplyPinState()
    {
        foreach (var t in _tiles) t.Pinned = t.Key == _pinnedKey;
    }

    /// <summary>
    /// Shows or hides the pinned tile's details and moves the window's bottom edge by exactly the row's change in
    /// height, so the tiles keep their scale: the window is the tiles plus the row, never the other way round.
    /// </summary>
    void RefreshDetails()
    {
        double before = DetailsHeight;
        var pinned = _tiles.FirstOrDefault(t => t.Key == _pinnedKey);
        if (pinned is null || (pinned.Details.Count == 0 && pinned.DetailsLeading is null))
        {
            if (!Details.IsVisible) return;
            Details.Hide();
        }
        else if (!Details.Show(pinned.DetailsLeading, pinned.Details, _metrics)) return; // unchanged text, same height
        if (!IsLoaded) return;
        if (Details.IsVisible)
        {
            // Measure() returns the cached size when the constraint is unchanged, even after the row's children
            // changed, so invalidate first to get the row's real height now rather than after the next layout pass.
            Details.InvalidateMeasure();
            Details.Measure(new Size(Math.Max(0, ClientSize.Width - RootPadding), double.PositiveInfinity));
        }
        double delta = DetailsHeight - before;
        if (Math.Abs(delta) >= 1) Height = Math.Ceiling(Height + delta);
    }

    // ---- battery --------------------------------------------------------------------------------

    /// <summary>Width the battery column takes right of the tiles at the current scale (0 while hidden).</summary>
    double BatteryWidth => BatteryWidthAt(_metrics);

    double BatteryWidthAt(TileMetrics metrics) => Battery.IsVisible ? Battery.SizeFor(metrics).Width : 0;

    /// <summary>
    /// Shows the battery column while the computer runs on its battery (and the menu item is on) and hides it on AC
    /// power. Like the details row with the height, it moves the window's edge by exactly the column's width, so the
    /// tiles keep their scale. A window in the right half of its screen (one snapped to a right corner, too) keeps its
    /// right edge, so it grows and shrinks on its left and is back where it was once the column goes.
    /// </summary>
    void RefreshBattery(BatterySample? battery)
    {
        _battery = battery;
        if (battery is { } b) Battery.Set(b);
        bool show = _settings.ShowBattery && battery is { OnBattery: true };
        if (show == Battery.IsVisible) return;
        double before = BatteryWidth;
        Battery.IsVisible = show;
        Log.Write(show ? $"on battery at {Fmt.Pct(battery!.Value.Percent)}: battery column shown"
            : battery is { OnBattery: true } ? "battery column turned off" : "on AC power: battery column hidden");
        if (!IsLoaded) return;
        double delta = BatteryWidth - before;
        if (Math.Abs(delta) < 1) return;
        _keepRight = null;
        if (Screens.ScreenFromWindow(this) is { } screen)
        {
            int w = PixelSizeOn(screen).Width;
            var area = screen.WorkingArea;
            if (Position.X + w / 2 >= area.X + area.Width / 2) _keepRight = Position.X + w;
        }
        Width = Math.Ceiling(Width + delta);
        _placeAfterResize = true;
    }

    /// <summary>Sets the window height to the tiles plus the details row at the current width and density.</summary>
    void FitHeightToContent()
    {
        if (_tiles.Count == 0) return;
        double width = ClientSize.Width > 0 ? ClientSize.Width : Width;
        var sizes = _tiles.Select(t => t.SizeFor(_metrics)).ToList();
        int cols = Tiles.FixedColumns > 0 ? Tiles.FixedColumns : ReflowPanel.Fit(sizes, width - RootPadding - TogglesWidth - BatteryWidth, MaxColumns).Cols;
        var fit = ReflowPanel.Natural(sizes, cols);
        double detailsH = 0;
        if (Details.IsVisible)
        {
            // Measure() returns the cached size when the constraint is unchanged, even after the row's children
            // changed, so invalidate first to get the row's real height now rather than after the next layout pass.
            Details.InvalidateMeasure();
            Details.Measure(new Size(width - RootPadding, double.PositiveInfinity));
            detailsH = Details.DesiredSize.Height;
        }
        double height = Math.Ceiling(fit.Height + RootPadding + detailsH);
        if (Math.Abs(height - Height) >= 1) Height = height;
    }

    // ---- scale and presets ------------------------------------------------------------------

    /// <summary>
    /// Fits the content to the window: the column count and scale at which the tiles are biggest inside the
    /// client area (a wide window is one big row, a square one two or three rows, a narrow one a column);
    /// the tiles are then drawn at that scale and any spare height goes to their graph rows.
    /// </summary>
    void UpdateScale()
    {
        if (_tiles.Count == 0) return;
        double availW = ClientSize.Width - RootPadding - TogglesWidth;
        double availH = ClientSize.Height - RootPadding - (Details.IsVisible ? Details.DesiredSize.Height : 0);
        if (availW <= 0 || availH <= 0) return;
        var unit = TileMetrics.At(1, _settings.ShowGraphs);
        // the battery column, while it shows, spans every row: its width counts once at any column count
        var (cols, scale) = ReflowPanel.BestFit(_tiles.Select(t => t.SizeFor(unit)).ToList(), availW, availH, MaxColumns, BatteryWidthAt(unit));
        var target = TileMetrics.At(scale, _settings.ShowGraphs);
        // glyph widths are not perfectly linear in the font size: step down until the real size fits
        for (int i = 0; i < 10 && target.Scale > TileMetrics.MinScale; i++)
        {
            var nat = ReflowPanel.Natural(_tiles.Select(t => t.SizeFor(target)).ToList(), cols);
            if (nat.Width + BatteryWidthAt(target) <= availW + 0.5 && nat.Height <= availH + 0.5) break;
            target = TileMetrics.At(target.Scale - 0.01, _settings.ShowGraphs);
        }
        Tiles.FixedColumns = cols;
        ApplyMetrics(target);
    }

    void ApplyMetrics(TileMetrics target)
    {
        if (target.Equals(_metrics)) return;
        _metrics = target;
        foreach (var t in _tiles) t.Metrics = target;
        Battery.Metrics = target;
        Toggles.Margin = new Thickness(0, target.CardMargin, 0, target.CardMargin); // the column spans the cards' height
        // only a row already showing is redrawn at the new size: showing it is RefreshDetails' job, which also grows
        // the window for it (shown from here at start-up, the row covered the cards and every save shrank the height)
        var pinned = _tiles.FirstOrDefault(t => t.Key == _pinnedKey);
        if (pinned is not null && Details.IsVisible) Details.Show(pinned.DetailsLeading, pinned.Details, _metrics);
    }

    /// <summary>Resizes the window to the natural size of the tiles in the given number of rows, at the current scale unless one is given.</summary>
    void ApplyPreset(int rows, double? scale = null)
    {
        int n = _tiles.Count;
        if (n == 0) return;
        int cols = Math.Clamp((n + rows - 1) / rows, 1, MaxColumns);
        var m = scale is { } s ? TileMetrics.At(s, _settings.ShowGraphs) : _metrics;
        var natural = ReflowPanel.Natural(_tiles.Select(t => t.SizeFor(m)).ToList(), cols);
        double batteryW = BatteryWidthAt(m);
        Tiles.FixedColumns = cols;
        ApplyMetrics(m);
        double detailsH = 0;
        if (Details.IsVisible)
        {
            Details.InvalidateMeasure();
            Details.Measure(new Size(natural.Width + batteryW + TogglesWidth, double.PositiveInfinity)); // the row spans the battery and the toggles too
            detailsH = Details.DesiredSize.Height;
        }
        Width = Math.Ceiling(natural.Width + RootPadding + TogglesWidth + batteryW);
        Height = Math.Ceiling(natural.Height + RootPadding + detailsH);
    }

    void LogNaturalSizes()
    {
        int n = _tiles.Count;
        if (n == 0) return;
        var unitMetrics = TileMetrics.At(1, _settings.ShowGraphs);
        var unit = _tiles.Select(t => t.SizeFor(unitMetrics)).ToList();
        double batteryW = BatteryWidthAt(unitMetrics);
        var parts = new List<string>();
        for (int cols = Math.Min(n, MaxColumns); cols >= 1; cols--)
        {
            var a = ReflowPanel.Natural(unit, cols);
            parts.Add($"{cols} cols: {a.Width + RootPadding + TogglesWidth + batteryW:0}x{a.Height + RootPadding:0}");
        }
        Log.Write($"natural window sizes at 1.00x{(batteryW > 0 ? $" with the battery column ({batteryW:0} DIP)" : "")}: {string.Join("; ", parts)}; now {_metrics.Name} in {Tiles.Columns} cols");
    }

    // ---- geometry ----------------------------------------------------------------------------

    void ApplyInitialPosition()
    {
        if (SavedPlace is { } saved && HomeScreen() is not null)
        {
            SetPosition(saved);
            Place(adopt: true); // when snapping, the saved position decides the corner
        }
        else
        {
            // First start, or the saved place's screen is off: the saved corner (top-right at first) of the largest
            // screen (the 4K monitor when there is one). In the second case the saved place is kept for its return.
            var largest = Screens.All.OrderByDescending(s => (long)s.Bounds.Width * s.Bounds.Height).FirstOrDefault() ?? Screens.Primary;
            PlaceAtCorner(Math.Clamp(_settings.Corner, 0, 3), largest);
            Place();
        }
    }

    /// <summary>The toggle and the menu item: on, the window goes to the nearest corner now; off, it stays where it is.</summary>
    void ToggleSnap()
    {
        _settings.SnapToCorner = !_settings.SnapToCorner;
        if (_settings.SnapToCorner) Place(adopt: true);
        UpdateSnapToggle();
        SaveGeometry();
        Log.Write($"snap to corner {(_settings.SnapToCorner ? "on" : "off")}: position={Position}");
    }

    void UpdateSnapToggle()
    {
        _snapToggle.IsOn = _settings.SnapToCorner;
        _snapToggle.Corner = _settings.Corner;
        ToolTip.SetTip(_snapToggle, _settings.SnapToCorner
            ? "Snap to corner: on. A dropped widget moves to the nearest corner of its screen."
            : "Snap to corner: off. The widget stays where you drop it.");
    }

    /// <summary>The saved position: the window's place, which only the user changes (a drop, the snap toggle).</summary>
    PixelPoint? SavedPlace => !_ephemeral && _settings.X is { } x && _settings.Y is { } y ? new PixelPoint(x, y) : null;

    /// <summary>The screen the saved place is on; null while that screen is off or unplugged, or nothing is saved yet.</summary>
    Screen? HomeScreen() => SavedPlace is { } saved && !_forcedHomeScreenOff ? Screens.ScreenFromPoint(saved) : null;

    /// <summary>The geometry settled (a drop, a resize, a display change, an unlock): place the window, then save.</summary>
    void Settle()
    {
        bool dropped = _dropped;
        _dropped = false;
        Place(adopt: dropped);
        SaveGeometry();
    }

    /// <summary>
    /// Puts the window where it belongs. Adopting (the user dropped it, or turned snapping on): where it is now, at
    /// the nearest corner when snapping, and that becomes its saved place. Otherwise its saved place — and while that
    /// place's screen is off or unplugged, the same corner of the screen Windows moved the window to (snapping off:
    /// just inside that screen), with the saved place left alone, so the window goes back when its screen does.
    /// </summary>
    void Place(bool adopt = false)
    {
        if (IsVisible && WindowsChrome.RestoreIfMinimized(this)) Log.Write("was minimized: restored");
        var current = Screens.ScreenFromWindow(this);
        var home = adopt ? null : HomeScreen();
        var screen = home ?? current ?? Screens.Primary;
        if (screen is null) return;
        if (_settings.SnapToCorner)
        {
            if (adopt)
            {
                var area = screen.WorkingArea;
                var (w, h) = PixelSizeOn(screen);
                int cx = Position.X + w / 2, cy = Position.Y + h / 2;
                bool right = cx >= area.X + area.Width / 2, bottom = cy >= area.Y + area.Height / 2;
                _settings.Corner = (right ? 1 : 0) + (bottom ? 2 : 0);
                _snapToggle.Corner = _settings.Corner;
            }
            PlaceAtCorner(_settings.Corner, screen);
        }
        else
        {
            if (home is not null && home.Bounds != current?.Bounds && SavedPlace is { } saved) SetPosition(saved); // back from another screen
            KeepOnScreen(screen);
        }

        bool away = !adopt && home is null && SavedPlace is not null;
        if (away == _away) return;
        _away = away;
        Log.Write(away ? $"the saved place {SavedPlace} is on no connected screen: waiting at {Position} until its screen is back"
            : adopt ? $"new saved place: {Position}"
            : $"the saved place's screen is back: returned to {Position}");
        WindowsChrome.BringToFront(this); // it changed screens: not left under the windows that are there
    }

    /// <summary>Moves the window only as far as it takes to lie inside the screen's work area; a window already inside stays where it is.</summary>
    void KeepOnScreen(Screen screen)
    {
        var area = screen.WorkingArea;
        var (w, h) = PixelSizeOn(screen);
        var target = new PixelPoint(Math.Clamp(Position.X, area.X, Math.Max(area.X, area.Right - w)),
                                    Math.Clamp(Position.Y, area.Y, Math.Max(area.Y, area.Bottom - h)));
        if (target != Position) SetPosition(target);
    }

    /// <summary>Puts the window 8 DIP inside the given corner (0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right) of the work area.</summary>
    void PlaceAtCorner(int corner, Screen? screen)
    {
        screen ??= Screens.Primary;
        if (screen is null) return;
        var area = screen.WorkingArea;
        var (w, h) = PixelSizeOn(screen);
        int inset = (int)Math.Round(8 * screen.Scaling);
        bool right = (corner & 1) != 0, bottom = (corner & 2) != 0;
        var target = new PixelPoint(right ? area.Right - w - inset : area.X + inset,
                                    bottom ? area.Bottom - h - inset : area.Y + inset);
        if (target != Position) SetPosition(target);
    }

    (int Width, int Height) PixelSizeOn(Screen screen)
    {
        double w = ClientSize.Width > 0 ? ClientSize.Width : Width;
        double h = ClientSize.Height > 0 ? ClientSize.Height : Height;
        return ((int)Math.Round(w * screen.Scaling), (int)Math.Round(h * screen.Scaling));
    }

    void SetPosition(PixelPoint position)
    {
        _applyingPosition = true;
        Position = position;
        _applyingPosition = false;
    }

    void RestartGeometryTimer() { _geometryTimer.Stop(); _geometryTimer.Start(); }

    void SaveGeometry()
    {
        if (_ephemeral || _hiddenForFullScreen || _hiddenByUser) return;
        _settings.Width = Width - TogglesWidth - BatteryWidth; // the tiles' own width: the toggle and battery columns add themselves back
        _settings.Height = Height - DetailsHeight; // the tiles' own height: the row adds itself back when it shows
        if (!_away)
        {
            // waiting on another screen, the saved place stays: the window goes back to it when its screen returns
            _settings.X = Position.X;
            _settings.Y = Position.Y;
        }
        _settings.Save();
    }

    // ---- pointer: click pins a tile or flips a toggle, a drag moves the window, the edges and corners resize it --

    static readonly Cursor SizeWE = new(StandardCursorType.SizeWestEast), SizeNS = new(StandardCursorType.SizeNorthSouth),
        SizeNWSE = new(StandardCursorType.TopLeftCorner), SizeNESW = new(StandardCursorType.TopRightCorner);

    /// <summary>Which window edge the point is on: 5-DIP bands along the sides, 10-DIP squares at the corners (all inside the padding).</summary>
    WindowEdge? EdgeAt(Point p)
    {
        const double band = 5, corner = 10;
        double w = Bounds.Width, h = Bounds.Height;
        bool cl = p.X < corner, cr = p.X > w - corner, ct = p.Y < corner, cb = p.Y > h - corner;
        if (cl && ct) return WindowEdge.NorthWest;
        if (cr && ct) return WindowEdge.NorthEast;
        if (cl && cb) return WindowEdge.SouthWest;
        if (cr && cb) return WindowEdge.SouthEast;
        if (p.X < band) return WindowEdge.West;
        if (p.X > w - band) return WindowEdge.East;
        if (p.Y < band) return WindowEdge.North;
        if (p.Y > h - band) return WindowEdge.South;
        return null;
    }

    static Cursor CursorFor(WindowEdge? edge) => edge switch
    {
        WindowEdge.West or WindowEdge.East => SizeWE,
        WindowEdge.North or WindowEdge.South => SizeNS,
        WindowEdge.NorthWest or WindowEdge.SouthEast => SizeNWSE,
        WindowEdge.NorthEast or WindowEdge.SouthWest => SizeNESW,
        _ => Cursor.Default,
    };

    void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!Topmost) WindowsChrome.BringToFront(this); // not on top: any click on it brings it forward
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        var p = point.Position;
        if (EdgeAt(p) is { } edge)
        {
            _resizing = true;
            BeginResizeDrag(edge, e);
            return;
        }
        _press = e;
        _pressPoint = p;
        _pressTile = (e.Source as Visual)?.FindAncestorOfType<Tile>(includeSelf: true);
        _pressToggle = (e.Source as Visual)?.FindAncestorOfType<IconToggle>(includeSelf: true);
    }

    void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_press is null)
        {
            Root.Cursor = CursorFor(EdgeAt(p)); // the tiles inherit it
            return;
        }
        if (Math.Abs(p.X - _pressPoint.X) > 4 || Math.Abs(p.Y - _pressPoint.Y) > 4)
        {
            var press = _press;
            _press = null;
            _pressTile = null;
            _pressToggle = null;
            _resizing = false;
            BeginMoveDrag(press);
        }
    }

    void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_press is null) return;
        _press = null;
        if (_pressTile is { } tile)
        {
            // a click on a graph pins the readout of the sample there; elsewhere on the card (its title line, the
            // CPU's cores) it pins the card's details row
            if (!tile.PinReadout(e.GetPosition(tile)))
                SetPinned(_pinnedKey == tile.Key ? null : tile.Key);
        }
        else if (_pressToggle == _snapToggle)
            ToggleSnap();
        else if (_pressToggle == _onTopToggle)
            ToggleOnTop();
        _pressTile = null;
        _pressToggle = null;
    }

    // ---- context menu --------------------------------------------------------------------------

    void OnMenuOpening(object? sender, CancelEventArgs e)
    {
        foreach (var item in OpacityMenu.Items.OfType<MenuItem>())
            item.IsChecked = item.Tag is string tag && double.TryParse(tag, CultureInfo.InvariantCulture, out var v) && Math.Abs(v - _settings.Opacity) < 0.01;
        SnapItem.IsChecked = _settings.SnapToCorner;
        OnTopItem.IsChecked = _settings.AlwaysOnTop;
        ClickThroughItem.IsChecked = _clickThrough;
        FullScreenItem.IsChecked = _settings.HideOnFullScreen;
        VirtualItem.IsChecked = _settings.ShowVirtualAdapters;
        WiredItem.IsChecked = _settings.HideWiredWhenWifi;
        InternetItem.IsChecked = _settings.CheckInternet;
        GraphsItem.IsChecked = _settings.ShowGraphs;
        BatteryItem.IsChecked = _settings.ShowBattery;
        AutostartItem.Header = OperatingSystem.IsWindows() ? "Start with Windows" : "Start at login";
        AutostartItem.IsChecked = Autostart.IsEnabled();
    }

    void OnSpeed(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && double.TryParse(tag, CultureInfo.InvariantCulture, out var seconds))
        {
            _loop.Interval = TimeSpan.FromSeconds(seconds);
            _settings.UpdateSeconds = seconds;
            if (!_ephemeral) _settings.Save();
        }
    }

    void OnPreset(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag }) return;
        if (tag == "reset") { ApplyPreset(Math.Max(1, Tiles.Rows), scale: 1); return; }
        int rows = tag == "column" ? Math.Max(1, _tiles.Count) : int.Parse(tag, CultureInfo.InvariantCulture);
        ApplyPreset(rows);
    }

    void OnOpacity(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && double.TryParse(tag, CultureInfo.InvariantCulture, out var opacity))
        {
            _settings.Opacity = Math.Clamp(opacity, 0.2, 1);
            ApplyLayering();
            if (!_ephemeral) _settings.Save();
        }
    }

    void OnSnap(object? sender, RoutedEventArgs e) => ToggleSnap();

    void OnAlwaysOnTop(object? sender, RoutedEventArgs e) => ToggleOnTop();

    void OnClickThrough(object? sender, RoutedEventArgs e) => ToggleClickThrough();

    void OnHideFullScreen(object? sender, RoutedEventArgs e)
    {
        _settings.HideOnFullScreen = !_settings.HideOnFullScreen;
        if (!_ephemeral) _settings.Save();
        CheckFullScreen();
    }

    void OnAutostart(object? sender, RoutedEventArgs e) => Autostart.Set(!Autostart.IsEnabled());

    void OnGraphs(object? sender, RoutedEventArgs e)
    {
        _settings.ShowGraphs = !_settings.ShowGraphs;
        ApplyMetrics(TileMetrics.At(_metrics.Scale, _settings.ShowGraphs));
        RefreshDetails();
        FitHeightToContent();
        if (!_ephemeral) _settings.Save();
    }

    void OnShowBattery(object? sender, RoutedEventArgs e)
    {
        _settings.ShowBattery = !_settings.ShowBattery;
        RefreshBattery(_battery);
        if (!_ephemeral) _settings.Save();
    }

    void OnHideWired(object? sender, RoutedEventArgs e)
    {
        _settings.HideWiredWhenWifi = !_settings.HideWiredWhenWifi;
        MetricsOptions.HideWiredWhenWifi = _settings.HideWiredWhenWifi; // the next snapshot reconciles the tiles
        if (!_ephemeral) _settings.Save();
    }

    void OnCheckInternet(object? sender, RoutedEventArgs e)
    {
        _settings.CheckInternet = !_settings.CheckInternet;
        MetricsOptions.CheckInternet = _settings.CheckInternet; // the next sample starts or drops the check
        if (!_ephemeral) _settings.Save();
    }

    void OnVirtualAdapters(object? sender, RoutedEventArgs e)
    {
        _settings.ShowVirtualAdapters = !_settings.ShowVirtualAdapters;
        MetricsOptions.IncludeVirtualAdapters = _settings.ShowVirtualAdapters;
        _provider.NotifyDeviceChange(); // the adapter list is re-read at the next tick and the tiles reconcile
        if (!_ephemeral) _settings.Save();
    }

    void OnUnpin(object? sender, RoutedEventArgs e) => SetPinned(null);

    void OnOpenTaskManager(object? sender, RoutedEventArgs e) => OpenSystemMonitor();

    void OnAbout(object? sender, RoutedEventArgs e) => AboutWindow.Open();

    public static void OpenSystemMonitor()
    {
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS()) Process.Start(new ProcessStartInfo("open", "-a \"Activity Monitor\"") { UseShellExecute = false });
            else Process.Start(new ProcessStartInfo("gnome-system-monitor") { UseShellExecute = false });
        }
        catch (Exception ex) { Log.Write("open monitor failed: " + ex.Message); }
    }

    void OnExit(object? sender, RoutedEventArgs e) => Close();

    // ---- debugging aids ----------------------------------------------------------------------

    string? ArgValue(string name)
    {
        int i = Array.IndexOf(_args, name);
        return i >= 0 && i + 1 < _args.Length ? _args[i + 1] : null;
    }

    static bool TryParseSize(string? text, out double w, out double h)
    {
        w = h = 0;
        if (text is null) return false;
        var parts = text.Split('x', 'X');
        return parts.Length == 2
            && double.TryParse(parts[0], CultureInfo.InvariantCulture, out w)
            && double.TryParse(parts[1], CultureInfo.InvariantCulture, out h)
            && w > 0 && h > 0;
    }

    /// <summary>Renders the window content to a PNG after a delay and exits.</summary>
    void ScheduleScreenshot(string path, double delaySeconds)
    {
        DispatcherTimer.RunOnce(() =>
        {
            try
            {
                double scale = RenderScaling;
                var size = new PixelSize((int)Math.Ceiling(Root.Bounds.Width * scale), (int)Math.Ceiling(Root.Bounds.Height * scale));
                using var bitmap = new RenderTargetBitmap(size, new Vector(96 * scale, 96 * scale));
                bitmap.Render(Root);
                bitmap.Save(path);
                Log.Write($"screenshot saved to {path} ({size.Width}x{size.Height}) position={Position} client={ClientSize} columns={Tiles.Columns} rows={Tiles.Rows} scale={_metrics.Name} lastSampleMs={_loop.LastSampleMs:0.00}");
                Log.Write("tile texts: " + string.Join(" ; ", _tiles.Select(t => t.DebugText)) + (Battery.IsVisible ? " ; battery|" + Battery.Text : ""));
            }
            catch (Exception ex) { Log.Write("screenshot failed: " + ex); }
            Close();
        }, TimeSpan.FromSeconds(delaySeconds));
    }
}
