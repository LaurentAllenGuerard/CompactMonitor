using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace CompactPerf.Ui;

/// <summary>
/// The Task Manager right-pane facts for the pinned tile, as one wrapping row under the grid:
/// an optional leading name (truncated), then "label value" pairs in muted/bright ink.
/// </summary>
public sealed class DetailsRow : Border
{
    readonly WrapPanel _panel = new() { Orientation = Orientation.Horizontal };
    string _shown = "";

    public DetailsRow()
    {
        BorderBrush = Palette.Hair;
        BorderThickness = new Thickness(0, 1, 0, 0);
        Padding = new Thickness(12, 5, 12, 4);
        Margin = new Thickness(0, 3, 0, 0);
        Child = _panel;
        IsVisible = false;
    }

    /// <returns>true when the content changed (and the row may have changed height).</returns>
    public bool Show(string? leading, IReadOnlyList<(string Label, string Value)> fields, TileMetrics metrics)
    {
        string signature = metrics.Name + "|" + leading + "|" + string.Join("|", fields.Select(f => f.Label + "=" + f.Value));
        if (IsVisible && signature == _shown) return false;
        _shown = signature;

        _panel.Children.Clear();
        double size = metrics.SubSize;
        if (!string.IsNullOrWhiteSpace(leading))
        {
            _panel.Children.Add(new TextBlock
            {
                Text = leading,
                FontFamily = Palette.Font,
                FontSize = size,
                Foreground = Palette.Ink2,
                MaxWidth = 200,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 14, 3),
            });
        }
        foreach (var (label, value) in fields)
        {
            var block = new TextBlock { FontFamily = Palette.Font, FontSize = size, Margin = new Thickness(0, 0, 14, 3) };
            block.Inlines!.Add(new Run(label + " ") { Foreground = Palette.Ink3 });
            block.Inlines.Add(new Run(value) { Foreground = Palette.Ink1 });
            _panel.Children.Add(block);
        }
        IsVisible = true;
        return true;
    }

    public void Hide()
    {
        if (!IsVisible) return;
        IsVisible = false;
        _shown = "";
        _panel.Children.Clear();
    }
}
