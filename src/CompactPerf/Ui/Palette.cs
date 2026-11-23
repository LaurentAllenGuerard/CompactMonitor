using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace CompactPerf.Ui;

/// <summary>The validated palette from PLAN.md §4.2 and the typefaces, all immutable and shared.</summary>
public static class Palette
{
    public static readonly IImmutableBrush Surface = Solid("#202020");
    public static readonly IImmutableBrush Card = Solid("#2a2a2a");
    public static readonly IImmutableBrush CardHover = Solid("#333333");

    /// <summary>A card's fill from its alert level: the card color at 0, dark red at 1 (the main number is at 100 %).</summary>
    static readonly IImmutableBrush[] AlertRamp = Ramp("#2a2a2a", "#5c1f1f"), AlertHoverRamp = Ramp("#333333", "#6b2828");
    public static IImmutableBrush CardAt(double alert, bool hover) =>
        (hover ? AlertHoverRamp : AlertRamp)[(int)Math.Round(Math.Clamp(alert, 0, 1) * (AlertRamp.Length - 1))];
    public static Color CardColorAt(double alert, bool hover) => ((ImmutableSolidColorBrush)CardAt(alert, hover)).Color;

    static IImmutableBrush[] Ramp(string from, string to) =>
        Enumerable.Range(0, 33).Select(i => (IImmutableBrush)new ImmutableSolidColorBrush(Lerp(Color.Parse(from), Color.Parse(to), i / 32.0))).ToArray();
    /// <summary>The per-core graphs: a white line and wash over the heat-colored cell.</summary>
    public static readonly IImmutableBrush CoreInk = new ImmutableSolidColorBrush(Colors.White, 0.85);
    public static readonly IImmutableBrush CoreWash = new ImmutableSolidColorBrush(Colors.White, 0.18);
    public static readonly IImmutableBrush Ink1 = Solid("#f0efec");
    public static readonly IImmutableBrush Ink2 = Solid("#c3c2b7");
    public static readonly IImmutableBrush Ink2Dim = new ImmutableSolidColorBrush(Color.Parse("#c3c2b7"), 0.3);
    public static readonly IImmutableBrush Ink3 = Solid("#898781");
    public static readonly IImmutableBrush Hair = new ImmutableSolidColorBrush(Colors.White, 0.08);
    public static readonly IImmutableBrush Warn = Solid("#fab219");
    public static readonly IImmutableBrush Crit = Solid("#ec6a5a");
    /// <summary>The battery column's bars above 25 % (yellow Warn, then red Crit below); the unlit bars show the gauge's extent.</summary>
    public static readonly IImmutableBrush Battery = Solid("#44ad49");
    public static readonly IImmutableBrush BatteryEmpty = new ImmutableSolidColorBrush(Colors.White, 0.08);

    public static readonly IPen PinPen = new ImmutablePen(Ink3, 1);
    public static readonly IPen GridPen = new ImmutablePen(Solid("#2c2c2a"), 1);
    public static readonly IPen BaselinePen = new ImmutablePen(Solid("#383835"), 1);
    public static readonly IPen CardRing = new ImmutablePen(Card, 1.5);
    /// <summary>The hairline across a graph at the sample the hover readout shows.</summary>
    public static readonly IPen MarkerPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#c3c2b7"), 0.45), 1);

    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI, Inter, sans-serif");
    public static readonly Typeface Regular = new(Font, FontStyle.Normal, FontWeight.Normal);
    public static readonly Typeface SemiBold = new(Font, FontStyle.Normal, FontWeight.SemiBold);
    public static readonly Typeface Bold = new(Font, FontStyle.Normal, FontWeight.Bold);

    /// <summary>Per-core heat: blue at 0 % through teal to green at 100 %, one brush per percent so cells allocate nothing.</summary>
    static readonly IImmutableBrush[] HeatBrushes = Enumerable.Range(0, 101)
        .Select(i => new ImmutableSolidColorBrush(Lerp(Color.Parse("#1384ca"), Color.Parse("#44ad49"), i / 100.0)))
        .ToArray<IImmutableBrush>();

    public static IImmutableBrush Heat(double percent) => HeatBrushes[(int)Math.Clamp(Math.Round(percent), 0, 100)];

    /// <summary>
    /// The memory graph's layers, shades of the memory purple from dark to light: [0] the rest of the used memory,
    /// then the apps from the fifth biggest to the biggest, the lightest.
    /// </summary>
    public static readonly IImmutableBrush[] MemoryShades = Enumerable.Range(0, 6)
        .Select(i => new ImmutableSolidColorBrush(Lerp(Color.Parse("#3a2b52"), Color.Parse("#c4a6ff"), i / 5.0)))
        .ToArray<IImmutableBrush>();

    static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    public static Color SeriesColor(TileKind kind) => Color.Parse(kind switch
    {
        TileKind.Cpu => "#1384ca",
        TileKind.Memory => "#a86ffa",
        TileKind.Disk => "#44ad49",
        TileKind.Net => "#ec5198",
        _ => "#c98212",
    });

    /// <summary>Value text turns amber at 80 % and red at 95 %; the number itself still carries the information.</summary>
    public static IImmutableBrush Threshold(double? value, IImmutableBrush normal) =>
        value is { } v ? (v >= 95 ? Crit : v >= 80 ? Warn : normal) : normal;

    static IImmutableBrush Solid(string hex) => new ImmutableSolidColorBrush(Color.Parse(hex));
}
