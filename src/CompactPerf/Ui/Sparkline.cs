using Avalonia;
using Avalonia.Media;

namespace CompactPerf.Ui;

/// <summary>
/// Sixty samples (one minute at Task Manager's normal speed) and the drawing of them: area wash, 1.5 DIP line,
/// end dot with a surface-colored ring. Newer samples are on the right; a partially filled window is right-aligned,
/// so every series of a graph shares the same sixty slots along x whatever its count (SlotAt, SlotX).
/// </summary>
public sealed class Sparkline
{
    public const int Capacity = 60;
    const double Pad = 1.5; // inset at the top and bottom of the graph, so the line is not cut at 0 and at the maximum

    readonly float[] _ring = new float[Capacity];
    readonly long[] _times = new long[Capacity]; // Environment.TickCount64 at each push, for the readout's "12 s ago"
    int _head, _count;

    /// <summary>Top of the scale: 100 for percentages, a round maximum for network throughput.</summary>
    public float Max { get; set; } = 100;

    public int Count => _count;

    /// <summary>Sample i, 0 the oldest.</summary>
    public float this[int i] => At(i);

    public void Push(float value)
    {
        _ring[_head] = value;
        _times[_head] = Environment.TickCount64;
        _head = (_head + 1) % Capacity;
        _count = Math.Min(_count + 1, Capacity);
    }

    public float Peak()
    {
        float peak = 0;
        for (int i = 0; i < _count; i++) peak = Math.Max(peak, At(i));
        return peak;
    }

    float At(int i) => _ring[(_head - _count + i + Capacity) % Capacity];

    /// <summary>How long before the newest sample sample i was taken: pauses (a locked screen, a hidden widget) and
    /// a changed update speed count as they happened.</summary>
    public TimeSpan AgeAt(int i) => _count == 0 ? TimeSpan.Zero
        : TimeSpan.FromMilliseconds(_times[(_head - 1 + Capacity) % Capacity] - _times[(_head - _count + i + Capacity) % Capacity]);

    /// <summary>The slot nearest to x in a graph drawn in that rect: 0 at its left edge, Capacity - 1 (the newest sample) at its right.</summary>
    public static int SlotAt(Rect rect, double x) =>
        rect.Width <= 0 ? Capacity - 1 : (int)Math.Clamp(Math.Round((x - rect.X) * (Capacity - 1) / rect.Width), 0, Capacity - 1);

    /// <summary>Where a slot is along x in a graph drawn in that rect.</summary>
    public static double SlotX(Rect rect, int slot) => rect.X + slot * rect.Width / (Capacity - 1);

    /// <summary>The sample of a series of <paramref name="count"/> samples in a slot, 0 the oldest; null left of the oldest one.</summary>
    public static int? IndexInSlot(int slot, int count)
    {
        int i = slot - (Capacity - count);
        return i >= 0 && i < count ? i : null;
    }

    /// <summary>The sample in a slot, 0 the oldest; null left of the oldest one.</summary>
    public int? IndexInSlot(int slot) => IndexInSlot(slot, _count);

    /// <summary>Where sample i is drawn in a graph of that rect.</summary>
    public Point PointAt(Rect rect, int i)
    {
        double innerH = rect.Height - 2 * Pad;
        float max = Max <= 0 ? 1 : Max;
        return new Point(SlotX(rect, Capacity - _count + i), rect.Y + Pad + innerH - Math.Clamp(At(i) / max, 0, 1) * innerH);
    }

    /// <param name="area">Wash under the line, or null for a line-only series (the dashed "send" line).</param>
    /// <param name="dotFill">End-dot fill, or null for no dot.</param>
    public void Draw(DrawingContext context, Rect rect, IBrush? area, IPen line, IBrush? dotFill, IPen? dotRing, double dotRadius = 2.2)
    {
        if (_count == 0) return;
        double bottom = rect.Bottom - Pad;

        if (area is not null && _count >= 2)
        {
            var fill = new StreamGeometry();
            using (var c = fill.Open())
            {
                var first = PointAt(rect, 0);
                c.BeginFigure(new Point(first.X, bottom), true);
                for (int i = 0; i < _count; i++) c.LineTo(PointAt(rect, i));
                c.LineTo(new Point(PointAt(rect, _count - 1).X, bottom));
                c.EndFigure(true);
            }
            context.DrawGeometry(area, null, fill);
        }

        if (_count >= 2)
        {
            var stroke = new StreamGeometry();
            using (var c = stroke.Open())
            {
                c.BeginFigure(PointAt(rect, 0), false);
                for (int i = 1; i < _count; i++) c.LineTo(PointAt(rect, i));
                c.EndFigure(false);
            }
            context.DrawGeometry(null, line, stroke);
        }

        if (dotFill is not null)
            context.DrawEllipse(dotFill, dotRing, PointAt(rect, _count - 1), dotRadius, dotRadius);
    }
}
