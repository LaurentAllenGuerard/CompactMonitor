using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace CompactPerf.Ui;

/// <summary>
/// The tooltip over a card's graph: when the sample under the pointer was taken, then one line per value of it,
/// each after the key of its curve (solid or dashed, like the card's legend keys) or a swatch of its memory layer.
/// The same control as long as the lines keep their keys: a new sample or a pointer move then only changes the
/// texts, so the open tooltip is updated in place rather than rebuilt.
/// </summary>
public sealed class GraphTip
{
    public enum Key { Line, Dashed, Swatch }

    /// <param name="Edge">A swatch's edge: the darkest memory shade alone is lost on the tooltip.</param>
    public readonly record struct Row(Key Key, IBrush Brush, string Text, bool Bold = false, IBrush? Edge = null);

    StackPanel? _panel;
    TextBlock? _header;
    readonly List<Row> _rows = new();
    readonly List<TextBlock> _texts = new();

    public Control Show(string header, IReadOnlyList<Row> rows)
    {
        if (_panel is null || !SameKeys(rows)) Build(rows);
        if (_header!.Text != header) _header.Text = header;
        for (int i = 0; i < rows.Count; i++)
        {
            if (_texts[i].Text != rows[i].Text) _texts[i].Text = rows[i].Text;
            var weight = rows[i].Bold ? FontWeight.Bold : FontWeight.Normal;
            if (_texts[i].FontWeight != weight) _texts[i].FontWeight = weight;
        }
        _rows.Clear();
        _rows.AddRange(rows);
        return _panel!;
    }

    bool SameKeys(IReadOnlyList<Row> rows)
    {
        if (rows.Count != _rows.Count) return false;
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Key != _rows[i].Key || !ReferenceEquals(rows[i].Brush, _rows[i].Brush) || !ReferenceEquals(rows[i].Edge, _rows[i].Edge))
                return false;
        return true;
    }

    void Build(IReadOnlyList<Row> rows)
    {
        _header = new TextBlock { Opacity = 0.7 };
        _panel = new StackPanel { Spacing = 3, Children = { _header } };
        _texts.Clear();
        foreach (var row in rows)
        {
            var text = new TextBlock();
            _panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { KeyOf(row), text } });
            _texts.Add(text);
        }
    }

    static Control KeyOf(Row row) => row.Key == Key.Swatch
        ? new Border
        {
            Width = 10, Height = 10, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center,
            Background = row.Brush, BorderBrush = row.Edge, BorderThickness = new Thickness(row.Edge is null ? 0 : 1),
        }
        : new Line
        {
            StartPoint = new Point(0, 1), EndPoint = new Point(10, 1), Width = 10, Height = 2, VerticalAlignment = VerticalAlignment.Center,
            Stroke = row.Brush, StrokeThickness = 2,
            StrokeDashArray = row.Key == Key.Dashed ? new AvaloniaList<double> { 1.5, 1.5 } : null,
        };
}
