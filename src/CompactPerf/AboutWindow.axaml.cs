using Avalonia.Controls;
using Avalonia.Input;

namespace CompactPerf;

/// <summary>The About dialog: the version, a line on what the widget is, and the support and source links.</summary>
public partial class AboutWindow : Window
{
    static AboutWindow? _open;

    public AboutWindow()
    {
        InitializeComponent();
        var version = typeof(AboutWindow).Assembly.GetName().Version;
        VersionText.Text = version is null ? "" : $"Version {version.ToString(3)}";
        // a support link still on its placeholder account name would lead to a missing page: leave it out
        bool kofi = Links.IsSet(Links.KoFi), patreon = Links.IsSet(Links.Patreon);
        KoFiLink.IsVisible = kofi;
        PatreonLink.IsVisible = patreon;
        if (!kofi && !patreon) SupportText.Text = "Free and open source.";
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    /// <summary>Shows the dialog, or brings the open one forward: there is never more than one.</summary>
    public static void Open()
    {
        if (_open is { } open) { open.Activate(); return; }
        _open = new AboutWindow();
        _open.Closed += (_, _) => _open = null;
        _open.Show();
    }
}
