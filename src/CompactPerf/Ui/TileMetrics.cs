using System.Globalization;

namespace CompactPerf.Ui;

/// <summary>
/// Every size a card is drawn with, in DIP, as one design at a uniform scale: the window picks the scale that
/// fits its client area, so dragging the window bigger makes the text and graphs bigger. Graphs adds the
/// graph area under the card's one text line.
/// </summary>
public sealed record TileMetrics(double Scale, bool Graphs)
{
    public const double MinScale = 0.5, MaxScale = 4;
    public static readonly TileMetrics Default = new(1, true);

    /// <summary>Clamps to [MinScale, MaxScale] and quantizes to 0.01 so equal fits compare equal.</summary>
    public static TileMetrics At(double scale, bool graphs) =>
        new(Math.Clamp(Math.Floor(scale * 100 + 1e-6) / 100, MinScale, MaxScale), graphs);

    public double CardMargin => Math.Round(2 * Scale);   // half the gap between cards
    public double Radius => 6 * Scale;
    public double PadH => Math.Round(10 * Scale);
    public double PadV => Math.Round(6 * Scale);
    public double Gap => Math.Round(8 * Scale);           // between the texts of the line
    public double TextGap => Math.Round(3 * Scale);       // between the line and the graph
    public double KeyW => Math.Round(10 * Scale);         // legend key line before a number
    /// <summary>The one text line: name, main number and the CPU clock, all bold at this size.</summary>
    public double ValueSize => Half(16 * Scale);
    /// <summary>The secondary values over the graph, the details row and the axis maximum.</summary>
    public double SubSize => Half(14 * Scale);
    /// <summary>Natural height of the graph area (0 without graphs); the panel may give it more.</summary>
    public double GraphH => Graphs ? Math.Round(64 * Scale) : 0;
    public double GraphMinW => Math.Round(120 * Scale);
    public double CoreCellW => Math.Round(28 * Scale);
    public double CoreCellH => Math.Round(16 * Scale);
    public double CoreGap => Math.Max(1, Math.Round(2 * Scale));

    public double ValueLine => Math.Ceiling(ValueSize * 1.2);
    /// <summary>Card height around a graph area of the given height (0 = no graph).</summary>
    public double TileHeight(double graphH) =>
        2 * CardMargin + 2 * PadV + ValueLine + (graphH > 0 ? TextGap + graphH : 0);
    public string Name => Scale.ToString("0.00", CultureInfo.InvariantCulture) + "x" + (Graphs ? "+graphs" : "");

    static double Half(double v) => Math.Round(v * 2) / 2;
}
