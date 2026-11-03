using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace CompactPerf.Ui;

/// <summary>
/// The column of toggles right of the cards, folded into a slim bar until the pointer comes over it. Unfolded, it
/// widens to the left over the cards' edge instead of taking layout width, so the cards never move or rescale, and
/// it folds again a moment after the pointer leaves. The window reserves <see cref="FoldedWidth"/> for it. Toggles
/// that do not fit the cards' height wrap into a second column further left.
/// </summary>
public sealed class ToggleColumn : Border
{
    /// <summary>The bar with 2 DIP either side: the gap between two cards.</summary>
    public const double FoldedWidth = 8;

    readonly Border _bar = new() { Width = 4, CornerRadius = new CornerRadius(2), Background = Palette.Card };
    readonly WrapPanel _toggles = new()
    {
        Orientation = Orientation.Vertical, ItemSpacing = 2, LineSpacing = 2, Margin = new Thickness(2, 0), IsVisible = false,
    };
    readonly DispatcherTimer _foldTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    public ToggleColumn()
    {
        Width = FoldedWidth;
        HorizontalAlignment = HorizontalAlignment.Right;
        Background = Brushes.Transparent; // the whole folded column takes the pointer, not only the bar
        CornerRadius = new CornerRadius(4);
        Child = new Panel { Children = { _bar, _toggles } };
        _foldTimer.Tick += (_, _) => { _foldTimer.Stop(); Unfold(false); };
    }

    public void Add(IconToggle toggle) => _toggles.Children.Add(toggle);

    void Unfold(bool open)
    {
        Width = open ? double.NaN : FoldedWidth; // open: as wide as the toggles' columns
        Background = open ? Palette.Surface : Brushes.Transparent;
        _bar.IsVisible = !open;
        _toggles.IsVisible = open;
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        _foldTimer.Stop();
        Unfold(true);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _foldTimer.Start(); // a pointer that slips off and back within the delay does not make it flicker
    }
}
