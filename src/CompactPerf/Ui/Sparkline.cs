using Avalonia;
using Avalonia.Media;

namespace CompactPerf.Ui;

/// <summary>
/// Sixty samples (one minute at Task Manager's normal speed) and the drawing of them: area wash, 1.5 DIP line,
/// end dot with a surface-colored ring. Newer samples are on the right; a partially filled window is right-aligned.
/// </summary>
public sealed class Sparkline
{
    public const int Capacity = 60;

    readonly float[] _ring = new float[Capacity];
    int _head, _count;

    /// <summary>Top of the scale: 100 for percentages, a round maximum for network throughput.</summary>
    public float Max { get; set; } = 100;

    public int Count => _count;

    public void Push(float value)
    {
        _ring[_head] = value;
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

    /// <param name="area">Wash under the line, or null for a line-only series (the dashed "send" line).</param>
    /// <param name="dotFill">End-dot fill, or null for no dot.</param>
    public void Draw(DrawingContext context, Rect rect, IBrush? area, IPen line, IBrush? dotFill, IPen? dotRing, double dotRadius = 2.2)
    {
        if (_count == 0) return;
        const double pad = 1.5;
        double innerH = rect.Height - 2 * pad;
        double bottom = rect.Bottom - pad;
        float max = Max <= 0 ? 1 : Max;

        Point P(int i)
        {
            double x = rect.X + (Capacity - _count + i) * rect.Width / (Capacity - 1);
            double y = rect.Y + pad + innerH - Math.Clamp(At(i) / max, 0, 1) * innerH;
            return new Point(x, y);
        }

        if (area is not null && _count >= 2)
        {
            var fill = new StreamGeometry();
            using (var c = fill.Open())
            {
                var first = P(0);
                c.BeginFigure(new Point(first.X, bottom), true);
                for (int i = 0; i < _count; i++) c.LineTo(P(i));
                c.LineTo(new Point(P(_count - 1).X, bottom));
                c.EndFigure(true);
            }
            context.DrawGeometry(area, null, fill);
        }

        if (_count >= 2)
        {
            var stroke = new StreamGeometry();
            using (var c = stroke.Open())
            {
                c.BeginFigure(P(0), false);
                for (int i = 1; i < _count; i++) c.LineTo(P(i));
                c.EndFigure(false);
            }
            context.DrawGeometry(null, line, stroke);
        }

        if (dotFill is not null)
            context.DrawEllipse(dotFill, dotRing, P(_count - 1), dotRadius, dotRadius);
    }
}
