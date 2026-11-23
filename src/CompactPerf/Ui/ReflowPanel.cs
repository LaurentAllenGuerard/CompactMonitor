using Avalonia;
using Avalonia.Controls;

namespace CompactPerf.Ui;

/// <summary>
/// Lays its children out in the most columns that fit the available width (then rows follow), sizes each column
/// to its widest child, shares any spare width between the columns, lets a lone child on the last row span the
/// whole width, and shares spare height between the rows.
/// </summary>
public sealed class ReflowPanel : Panel
{
    public int MaxColumns { get; set; } = 8;

    int _fixedColumns;
    /// <summary>When set, exactly this many columns (fewer only with fewer children) instead of the most that fit the width.</summary>
    public int FixedColumns
    {
        get => _fixedColumns;
        set { if (_fixedColumns != value) { _fixedColumns = value; InvalidateMeasure(); } }
    }

    public int Columns { get; private set; } = 1;
    public int Rows { get; private set; } = 1;

    double[] _colW = Array.Empty<double>();
    double[] _rowH = Array.Empty<double>();
    double[] _colX = Array.Empty<double>();
    double[] _rowY = Array.Empty<double>();
    bool _lastSpans;

    /// <summary>Natural size of the given child sizes in <paramref name="cols"/> columns.</summary>
    public static (double Width, double Height, double[] ColW, double[] RowH, bool LastSpans) Natural(IReadOnlyList<Size> sizes, int cols)
    {
        int n = sizes.Count;
        cols = Math.Max(1, Math.Min(cols, n));
        int rows = (n + cols - 1) / cols;
        bool lastSpans = cols > 1 && n % cols == 1;
        var colW = new double[cols];
        var rowH = new double[rows];
        for (int i = 0; i < n; i++)
        {
            int r = i / cols, c = i % cols;
            rowH[r] = Math.Max(rowH[r], sizes[i].Height);
            if (!(lastSpans && i == n - 1)) colW[c] = Math.Max(colW[c], sizes[i].Width);
        }
        double w = colW.Sum();
        if (lastSpans) w = Math.Max(w, sizes[n - 1].Width);
        return (w, rowH.Sum(), colW, rowH, lastSpans);
    }

    /// <summary>The most columns (down to one) whose natural width fits.</summary>
    public static (int Cols, double Width, double Height) Fit(IReadOnlyList<Size> sizes, double availableWidth, int maxColumns)
    {
        int n = sizes.Count;
        if (n == 0) return (1, 0, 0);
        for (int cols = Math.Min(n, maxColumns); cols >= 1; cols--)
        {
            var nat = Natural(sizes, cols);
            if (nat.Width <= availableWidth + 0.5 || cols == 1) return (cols, nat.Width, nat.Height);
        }
        return (1, 0, 0);
    }

    /// <summary>
    /// The column count and uniform scale at which the given unit-scale sizes are biggest inside the box: for each
    /// column count the scale is the smaller of the width and height ratios, and the largest wins (ties go to
    /// more columns, i.e. fewer rows). <paramref name="extraWidth"/> is the unit-scale width of a column beside the
    /// grid that spans all its rows (the battery column), added at every column count.
    /// </summary>
    public static (int Cols, double Scale) BestFit(IReadOnlyList<Size> unitSizes, double availableWidth, double availableHeight, int maxColumns, double extraWidth = 0)
    {
        int n = unitSizes.Count;
        if (n == 0) return (1, 1);
        int bestCols = 1;
        double best = 0;
        for (int cols = Math.Min(n, maxColumns); cols >= 1; cols--)
        {
            var nat = Natural(unitSizes, cols);
            if (nat.Width <= 0 || nat.Height <= 0) continue;
            double s = Math.Min(availableWidth / (nat.Width + extraWidth), availableHeight / nat.Height);
            if (s > best + 1e-6) { best = s; bestCols = cols; }
        }
        return (bestCols, best);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = Children;
        int n = children.Count;
        if (n == 0) return new Size();
        var sizes = new Size[n];
        for (int i = 0; i < n; i++)
        {
            children[i].Measure(Size.Infinity);
            sizes[i] = children[i].DesiredSize;
        }
        int first = FixedColumns > 0 ? Math.Min(n, FixedColumns) : Math.Min(n, MaxColumns);
        for (int cols = first; cols >= 1; cols--)
        {
            var nat = Natural(sizes, cols);
            if (FixedColumns > 0 || nat.Width <= availableSize.Width + 0.5 || cols == 1)
            {
                Columns = cols;
                Rows = nat.RowH.Length;
                _colW = nat.ColW;
                _rowH = nat.RowH;
                _lastSpans = nat.LastSpans;
                return new Size(nat.Width, nat.Height);
            }
        }
        return new Size();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = Children;
        int n = children.Count;
        if (n == 0 || _colW.Length == 0) return finalSize;
        int cols = Columns;
        // spare width is shared between the columns and spare height between the rows (whole pixels, so the
        // hairlines stay crisp): the tiles' graphs grow into both
        double extra = Math.Floor(Math.Max(0, finalSize.Width - _colW.Sum()) / cols);
        double extraH = Math.Floor(Math.Max(0, finalSize.Height - _rowH.Sum()) / _rowH.Length);

        _colX = new double[cols + 1];
        for (int c = 0; c < cols; c++) _colX[c + 1] = _colX[c] + _colW[c] + extra;
        _rowY = new double[_rowH.Length + 1];
        for (int r = 0; r < _rowH.Length; r++) _rowY[r + 1] = _rowY[r] + _rowH[r] + extraH;

        for (int i = 0; i < n; i++)
        {
            int r = i / cols, c = i % cols;
            bool spans = _lastSpans && i == n - 1;
            double rowH = _rowY[r + 1] - _rowY[r];
            var rect = spans
                ? new Rect(0, _rowY[r], finalSize.Width, rowH)
                : new Rect(_colX[c], _rowY[r], _colX[c + 1] - _colX[c], rowH);
            children[i].Arrange(rect);
        }
        return new Size(finalSize.Width, _rowY[^1]);
    }
}
