namespace Owlery.Maui.Scheduler.Internal;

/// <summary>
/// The chevron in the corner beside the all-day strip: pointing down while lines are folded away,
/// up while the strip is unfolded.
/// </summary>
/// <remarks>
/// Painted rather than a glyph, so it does not depend on which symbols the platform's font has.
/// </remarks>
internal sealed class AllDayChevronDrawable : IDrawable
{
    public Color Color { get; set; } = null!;

    public bool PointsUp { get; set; }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        const float halfWidth = 5;
        const float halfHeight = 2.5f;

        var x = dirtyRect.Center.X;
        var y = dirtyRect.Center.Y;
        var tip = PointsUp ? -halfHeight : halfHeight;

        canvas.StrokeColor = Color;
        canvas.StrokeSize = 1.5f;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeLineJoin = LineJoin.Round;

        var path = new PathF();
        path.MoveTo(x - halfWidth, y - tip);
        path.LineTo(x, y + tip);
        path.LineTo(x + halfWidth, y - tip);
        canvas.DrawPath(path);
    }
}
