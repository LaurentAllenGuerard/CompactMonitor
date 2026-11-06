using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CompactPerf.Sampling;

namespace CompactPerf.Ui;

/// <summary>
/// The memory card's graph as layers under the used-memory curve: the biggest apps from the bottom up, biggest first,
/// each as thick as its share of the physical memory, then the rest of the used memory up to the curve, in shades of
/// purple from the rest, darkest, to the biggest app, lightest (Palette.MemoryShades). Layers go by rank, so the first
/// is whichever app is biggest at that moment. Same sixty samples and x mapping as the curve's Sparkline, which draws
/// the line and the end dot on top.
/// </summary>
public sealed class MemoryLayers
{
    const int Capacity = Sparkline.Capacity;
    const double Pad = 1.5; // the Sparkline's inset at the top and bottom of the graph

    static readonly IPen Seam = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#2a2a2a"), 0.7), 1);

    readonly float[] _used = new float[Capacity];                                    // percent of the physical memory
    readonly IReadOnlyList<AppMemory>?[] _apps = new IReadOnlyList<AppMemory>?[Capacity]; // the same list for the 5 s it lasts
    int _head, _count;

    public double TotalGB { get; set; }

    public void Push(float usedPercent, IReadOnlyList<AppMemory>? apps)
    {
        _used[_head] = usedPercent;
        _apps[_head] = apps;
        _head = (_head + 1) % Capacity;
        _count = Math.Min(_count + 1, Capacity);
    }

    /// <summary>Top of the scale for a used-memory peak: the next 10 % step with some headroom, 100 at most.</summary>
    public static float NiceMax(float peakPercent) => Math.Min(100, MathF.Ceiling((peakPercent + 2) / 10) * 10);

    int Slot(int i) => (_head - _count + i + Capacity) % Capacity;

    /// <summary>The share of app <paramref name="rank"/> at sample i in percent, 0 when there is no such app.</summary>
    float Share(int i, int rank) =>
        _apps[Slot(i)] is { } apps && rank < apps.Count && TotalGB > 0 ? (float)(apps[rank].GB / TotalGB * 100) : 0;

    /// <summary>The top of layer <paramref name="rank"/> at sample i: the shares of the apps up to it, never above the curve.</summary>
    float Top(int i, int rank)
    {
        float sum = 0;
        for (int r = 0; r <= rank; r++) sum += Share(i, r);
        return Math.Min(sum, _used[Slot(i)]);
    }

    public void Draw(DrawingContext context, Rect rect, float max)
    {
        if (_count < 2 || max <= 0) return;
        double innerH = rect.Height - 2 * Pad, bottom = rect.Bottom - Pad;
        double X(int i) => rect.X + (Capacity - _count + i) * rect.Width / (Capacity - 1);
        double Y(float percent) => bottom - Math.Clamp(percent / max, 0, 1) * innerH;

        // the band between two boundaries: along the upper one left to right, back along the lower one
        void Band(Func<int, float> lower, Func<int, float> upper, IBrush brush)
        {
            var geometry = new StreamGeometry();
            using (var c = geometry.Open())
            {
                c.BeginFigure(new Point(X(0), Y(upper(0))), true);
                for (int i = 1; i < _count; i++) c.LineTo(new Point(X(i), Y(upper(i))));
                for (int i = _count - 1; i >= 0; i--) c.LineTo(new Point(X(i), Y(lower(i))));
                c.EndFigure(true);
            }
            context.DrawGeometry(brush, null, geometry);
        }

        int layers = Apps(_count - 1);
        Band(i => layers > 0 ? Top(i, layers - 1) : 0, i => _used[Slot(i)], Palette.MemoryShades[0]);
        for (int rank = 0; rank < layers; rank++)
        {
            int r = rank;
            Band(i => r == 0 ? 0 : Top(i, r - 1), i => Top(i, r), LayerBrush(r));
        }
        // a seam on each app's top edge, so two layers of the same color stay two
        for (int rank = 0; rank < layers; rank++)
        {
            var seam = new StreamGeometry();
            using (var c = seam.Open())
            {
                c.BeginFigure(new Point(X(0), Y(Top(0, rank))), false);
                for (int i = 1; i < _count; i++) c.LineTo(new Point(X(i), Y(Top(i, rank))));
                c.EndFigure(false);
            }
            context.DrawGeometry(null, Seam, seam);
        }
    }

    /// <summary>The apps sample i has layers for.</summary>
    int Apps(int i) => Math.Min(TopApps.Count, _apps[Slot(i)]?.Count ?? 0);

    /// <summary>A layer's shade by rank: the rest (-1) the darkest, the biggest app (0) the lightest, a step darker per rank.</summary>
    internal static IBrush LayerBrush(int rank) => rank < 0 ? Palette.MemoryShades[0] : Palette.MemoryShades[TopApps.Count - Math.Clamp(rank, 0, TopApps.Count - 1)];

    /// <summary>
    /// The sample under the point and its layer there: the app's rank from 0, the number of apps for the rest of the
    /// used memory, -1 above the curve; null off the graph or left of the oldest sample.
    /// </summary>
    (int Sample, int Layer)? Hit(Rect rect, float max, Point p)
    {
        if (max <= 0 || rect.Width <= 0 || !rect.Contains(p)) return null;
        if (Sparkline.IndexInSlot(Sparkline.SlotAt(rect, p.X), _count) is not { } i) return null;
        double innerH = rect.Height - 2 * Pad, bottom = rect.Bottom - Pad;
        float value = (float)((bottom - p.Y) / innerH * max);
        if (value > _used[Slot(i)]) return (i, -1);
        int n = Apps(i);
        for (int rank = 0; rank < n; rank++)
            if (value <= Top(i, rank)) return (i, rank);
        return (i, n);
    }

    /// <summary>
    /// Every layer of the sample under the point, top to bottom as stacked: the rest (rank -1), then the apps from the
    /// smallest to the biggest, each "name · amount", the one under the pointer flagged; null off the graph. The
    /// card's tooltip (Tile.Readout) lists them under the used memory, each with a swatch of its LayerBrush.
    /// </summary>
    internal List<(int Rank, string Text, bool Hovered)>? Rows(Rect rect, float max, Point p)
    {
        if (Hit(rect, max, p) is not { } hit) return null;
        int i = hit.Sample, n = Apps(i);
        var apps = _apps[Slot(i)];
        double restGB = (_used[Slot(i)] - (n > 0 ? Top(i, n - 1) : 0)) / 100 * TotalGB;
        var rows = new List<(int, string, bool)>(n + 1) { (-1, Line("Everything else", restGB), hit.Layer == n) };
        for (int rank = n - 1; rank >= 0; rank--) rows.Add((rank, Line(apps![rank].Name, apps[rank].GB), hit.Layer == rank));
        return rows;
    }

    static string Line(string name, double gb) => name + " · " + (gb >= 1 ? gb.ToString("0.0") + " GB" : (gb * 1024).ToString("0") + " MB");
}
