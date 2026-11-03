using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;

namespace CompactPerf;

public partial class App : Application
{
    TrayIcon? _tray;
    NativeMenuItem? _showHideItem, _clickThroughItem;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            var window = new MainWindow(desktop.Args ?? Array.Empty<string>());
            desktop.MainWindow = window;
            if (!window.IsEphemeral) SetupTray(window);
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// The notification-area icon (Windows keeps it behind the taskbar's "show hidden icons" arrow until the user
    /// drags it out): a left click shows or hides the widget; the menu toggles click-through, opens the system
    /// monitor or the About dialog and exits — the way out when the widget is click-through or hidden.
    /// </summary>
    void SetupTray(MainWindow window)
    {
        try
        {
            _showHideItem = new NativeMenuItem("Hide widget");
            _showHideItem.Click += (_, _) => window.ToggleVisibility();
            _clickThroughItem = new NativeMenuItem("Click-through  (Ctrl+Alt+Shift+P)") { ToggleType = NativeMenuItemToggleType.CheckBox };
            _clickThroughItem.Click += (_, _) => window.ToggleClickThrough();
            var monitor = new NativeMenuItem(OperatingSystem.IsWindows() ? "Open Task Manager" : "Open system monitor");
            monitor.Click += (_, _) => MainWindow.OpenSystemMonitor();
            var about = new NativeMenuItem("About CompactPerf");
            about.Click += (_, _) => AboutWindow.Open();
            var exit = new NativeMenuItem("Exit");
            exit.Click += (_, _) => window.Close();

            var menu = new NativeMenu();
            menu.Items.Add(_showHideItem);
            menu.Items.Add(_clickThroughItem);
            menu.Items.Add(monitor);
            menu.Items.Add(about);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(exit);

            _tray = new TrayIcon
            {
                Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://CompactPerf/Assets/app.ico"))),
                ToolTipText = "CompactPerf",
                Menu = menu,
            };
            _tray.Clicked += (_, _) => window.ToggleVisibility();
            TrayIcon.SetIcons(this, new TrayIcons { _tray });
            window.TrayStateChanged += UpdateTray;
            UpdateTray(window);
        }
        catch (Exception ex) { Log.Write("tray: icon unavailable: " + ex.Message); }
    }

    void UpdateTray(MainWindow window)
    {
        if (_showHideItem is not null) _showHideItem.Header = window.IsVisible ? "Hide widget" : "Show widget";
        if (_clickThroughItem is not null) _clickThroughItem.IsChecked = window.IsClickThrough;
    }
}
