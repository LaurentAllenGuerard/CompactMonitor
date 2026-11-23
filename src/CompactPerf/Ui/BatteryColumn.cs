using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using CompactPerf.Sampling;

namespace CompactPerf.Ui;

/// <summary>
/// The battery as a slim card right of the others, which the window shows only while the computer runs on its
/// battery: the charge on the cards' text line and, in the graph area under it, ten bars that fill from the bottom,
/// one per started 10 %. The bars are green above 25 %, yellow from 25 % down and red from 15 % down, and the number
/// takes their color from 25 % down (above, the cards' ink). Without the graph area the bars are a thin row under
/// the number. To keep the card slim the number goes without its % sign (the tooltip has it) and the bars come
/// close to the card's sides; the card reserves the width of "100", so a digit less never moves it. The tooltip adds
/// the system's estimate of the time left.
/// </summary>
public sealed class BatteryColumn : Control
{
    public const int Bars = 10;
    /// <summary>Yellow at 25 % and below, red at 15 % and below.</summary>
    public const int WarnAt = 25, CritAt = 15;

    TileMetrics _m = TileMetrics.Default;
    int? _percent;
    bool _set;
    string _text = "–", _tip = "";
    IImmutableBrush _ink = Palette.Ink1, _lit = Palette.Battery;
    TextLayout? _textLayout;
    readonly Dictionary<TileMetrics, double> _widths = new();

    public TileMetrics Metrics
    {
        get => _m;
        set
        {
            if (_m.Equals(value)) return;
            _m = value;
            _textLayout = null;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    /// <summary>The number as drawn, for the log and tests.</summary>
    public string Text => _text;

    public void Set(BatterySample battery)
    {
        string tip = Describe(battery);
        if (tip != _tip)
        {
            _tip = tip;
            ToolTip.SetTip(this, tip);
        }
        if (_set && battery.Percent == _percent) return;
        _set = true;
        _percent = battery.Percent;
        _text = Number(_percent);
        _lit = BarBrush(_percent);
        _ink = _percent <= WarnAt ? _lit : Palette.Ink1;
        _textLayout = null;
        InvalidateVisual();
    }

    /// <summary>The number drawn: the charge without its % sign, "–" when unknown.</summary>
    internal static string Number(int? percent) => percent is { } p ? p.ToString(CultureInfo.InvariantCulture) : "–";

    /// <summary>The bars lit for a charge: one per started 10 % (5 % lights one, 100 % all ten), none when unknown.</summary>
    internal static int LitBars(int? percent) => percent is { } p ? Math.Clamp((p + 9) / 10, 0, Bars) : 0;

    /// <summary>Green above 25 %, the warning yellow from 25 % down, red from 15 % down.</summary>
    internal static IImmutableBrush BarBrush(int? percent) => percent switch
    {
        <= CritAt => Palette.Crit,
        <= WarnAt => Palette.Warn,
        _ => Palette.Battery,
    };

    /// <summary>The tooltip: "On battery: 37%, about 1 h 35 min left. Battery saver is on."</summary>
    internal static string Describe(BatterySample b)
    {
        var sb = new StringBuilder(b.OnBattery ? "On battery: " : "Plugged in: ").Append(Fmt.Pct(b.Percent));
        if (b.TimeLeft is { } left) sb.Append(", about ").Append(Fmt.TimeLeft(left)).Append(" left");
        sb.Append('.');
        if (b.Saver) sb.Append(" Battery saver is on.");
        return sb.ToString();
    }

    /// <summary>The card's padding left and right of the number and the bars: half the cards' vertical padding.</summary>
    static double Side(TileMetrics m) => Math.Max(1, Math.Round(3 * m.Scale));

    /// <summary>
    /// The card at these metrics: as wide as the widest number, "100", with the cards' margin and its own slim side
    /// padding; as tall as a card with the graph area (the window stretches it over every row of cards).
    /// </summary>
    public Size SizeFor(TileMetrics m)
    {
        if (!_widths.TryGetValue(m, out double w))
        {
            w = 2 * m.CardMargin + 2 * Side(m) + Math.Ceiling(new TextLayout("100", Palette.Bold, m.ValueSize, Palette.Ink1).Width);
            if (_widths.Count >= 32) _widths.Clear(); // a drag-resize passes through many scales
            _widths[m] = w;
        }
        return new Size(w, m.TileHeight(m.GraphH));
    }

    protected override Size MeasureOverride(Size availableSize) => SizeFor(_m);

    public override void Render(DrawingContext context)
    {
        var m = _m;
        double margin = m.CardMargin, pad = Side(m);
        var card = new Rect(margin, margin, Math.Max(0, Bounds.Width - 2 * margin), Math.Max(0, Bounds.Height - 2 * margin));
        context.DrawRectangle(Palette.Card, null, card, m.Radius, m.Radius);

        // the number, centered on the cards' text line
        var text = _textLayout ??= new TextLayout(_text, Palette.Bold, m.ValueSize, _ink);
        double lineTop = card.Y + m.PadV;
        double baseline = lineTop + (m.ValueLine - text.Height) / 2 + text.Baseline;
        text.Draw(context, new Point(card.X + (card.Width - text.Width) / 2, baseline - text.Baseline));

        double x = card.X + pad, width = Math.Max(0, card.Width - 2 * pad);
        int lit = LitBars(_percent);
        if (m.Graphs)
        {
            double top = lineTop + m.ValueLine + m.TextGap, bottom = card.Bottom - m.PadV;
            DrawStack(context, new Rect(x, top, width, Math.Max(0, bottom - top)), lit, m);
        }
        else
        {
            double h = Math.Max(2, Math.Round(2 * m.Scale));
            DrawRow(context, new Rect(x, Math.Round(baseline + (card.Bottom - baseline - h) / 2), width, h), lit, m);
        }
    }

    /// <summary>The ten bars from the bottom of the rect up, on whole DIPs so their edges stay crisp.</summary>
    void DrawStack(DrawingContext context, Rect r, int lit, TileMetrics m)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        double gap = m.CoreGap, pitch = (r.Height + gap) / Bars, radius = 1.5 * Math.Sqrt(m.Scale);
        for (int i = 0; i < Bars; i++)
        {
            double bottom = Math.Round(r.Bottom - i * pitch);
            double top = Math.Min(bottom - 1, Math.Round(r.Bottom - (i + 1) * pitch + gap));
            var bar = new Rect(r.X, top, r.Width, bottom - top);
            double corner = Math.Min(radius, bar.Height / 2);
            context.DrawRectangle(i < lit ? _lit : Palette.BatteryEmpty, null, bar, corner, corner);
        }
    }

    /// <summary>Without the graph area: the ten bars side by side in a thin row under the number, filling from the left.</summary>
    void DrawRow(DrawingContext context, Rect r, int lit, TileMetrics m)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        double gap = Math.Max(1, Math.Round(m.Scale)), pitch = (r.Width + gap) / Bars;
        for (int i = 0; i < Bars; i++)
        {
            double left = Math.Round(r.X + i * pitch), right = Math.Max(left + 1, Math.Round(r.X + (i + 1) * pitch - gap));
            context.FillRectangle(i < lit ? _lit : Palette.BatteryEmpty, new Rect(left, r.Y, right - left, r.Height));
        }
    }
}
