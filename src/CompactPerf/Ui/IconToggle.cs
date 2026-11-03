using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace CompactPerf.Ui;

public enum ToggleIcon { Snap, OnTop }

/// <summary>
/// A small square toggle for the column right of the cards: on, its icon is bright on a card-colored square; off, it
/// is dim on the window surface; the pointer lightens it. It keeps its size whatever the cards' scale, like a caption
/// button. The window handles the click (a press that does not turn into a drag), so dragging the window and the
/// resize bands work over it as they do over a card.
/// </summary>
public sealed class IconToggle : Control
{
    /// <summary>Width and height in DIP.</summary>
    public const double Side = 20;

    static readonly IPen DimPen = new ImmutablePen(Palette.Ink3, 1), BrightPen = new ImmutablePen(Palette.Ink2, 1);

    bool _on, _hover;
    int _corner = 1;

    public ToggleIcon Icon { get; set; }

    public bool IsOn
    {
        get => _on;
        set { if (_on != value) { _on = value; InvalidateVisual(); } }
    }

    /// <summary>Snap icon: the corner the window snaps to (0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right).</summary>
    public int Corner
    {
        get => _corner;
        set { if (_corner != value) { _corner = value; InvalidateVisual(); } }
    }

    protected override Size MeasureOverride(Size availableSize) => new(Side, Side);

    public override void Render(DrawingContext context)
    {
        // transparent while off and idle: hit testing only finds what is drawn, and the whole square must take the click
        context.DrawRectangle(_hover ? Palette.CardHover : _on ? Palette.Card : Brushes.Transparent, null, new Rect(0, 0, Side, Side), 4, 4);
        switch (Icon)
        {
            case ToggleIcon.Snap: DrawSnap(context); break;
            case ToggleIcon.OnTop: DrawPin(context); break;
        }
    }

    /// <summary>
    /// A screen outline with the widget in it: a solid block tucked into the snap corner while on, a hollow one
    /// floating in the middle while off. Half-pixel coordinates keep the 1-DIP strokes crisp at 100 %.
    /// </summary>
    void DrawSnap(DrawingContext context)
    {
        var pen = _on || _hover ? BrightPen : DimPen;
        context.DrawRectangle(null, pen, new Rect(3.5, 4.5, 13, 11), 2, 2);
        if (_on)
        {
            bool right = (_corner & 1) != 0, bottom = (_corner & 2) != 0;
            context.FillRectangle(Palette.Ink1, new Rect(right ? 9 : 5, bottom ? 10 : 6, 6, 4), 1);
        }
        else context.DrawRectangle(null, pen, new Rect(7.5, 8.5, 5, 3));
    }

    /// <summary>A pushpin: upright and bright while on, tilted 45° and dim while off (an outline is too busy at this size).</summary>
    void DrawPin(DrawingContext context)
    {
        var ink = _on ? Palette.Ink1 : _hover ? Palette.Ink2 : Palette.Ink3;
        using (context.PushTransform(_on ? Matrix.Identity : Tilt))
        {
            context.DrawGeometry(ink, null, Pin);
            context.FillRectangle(ink, new Rect(9, 11, 1, 6)); // the needle
        }
    }

    static Geometry? _pin;
    /// <summary>
    /// Cap, shaft and flange of the pin (the needle is drawn apart). Its axis runs down pixel column 9, so the odd
    /// widths (cap 7, shaft 3, flange 9, needle 1) land on whole pixels. Built on first use: geometry needs the
    /// platform's render interface.
    /// </summary>
    static Geometry Pin => _pin ??= Polygon(new(6, 3), new(13, 3), new(13, 5), new(11, 5), new(11, 9), new(14, 11),
                                             new(5, 11), new(8, 9), new(8, 5), new(6, 5));
    static readonly Matrix Tilt = Matrix.CreateTranslation(-9.5, -10) * Matrix.CreateRotation(Math.PI / 4) * Matrix.CreateTranslation(9.5, 10);

    static Geometry Polygon(params Point[] points)
    {
        var geometry = new StreamGeometry();
        using (var c = geometry.Open())
        {
            c.BeginFigure(points[0], isFilled: true);
            for (int i = 1; i < points.Length; i++) c.LineTo(points[i]);
            c.EndFigure(isClosed: true);
        }
        return geometry;
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        _hover = true;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = false;
        InvalidateVisual();
    }
}
