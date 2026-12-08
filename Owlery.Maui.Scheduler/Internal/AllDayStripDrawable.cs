using System.Globalization;

namespace Owlery.Maui.Scheduler.Internal;

/// <summary>
/// Paints the count each column of the timeline's all-day strip could not fit, behind its bars.
/// </summary>
/// <remarks>
/// One canvas for all three pages, like the grid's, with its counts read from the slots so the two
/// describe the same page. The bars are views — they carry the host's template — so only what is
/// not an appointment is painted here. The rule beneath the strip is a view of its own rather than
/// painted here: it follows the strip's height on every frame of a swipe, and repainting a canvas
/// three pages wide for that is what animating the strip would otherwise cost.
/// </remarks>
internal sealed class AllDayStripDrawable(SchedulerGeometry geometry, PageSlot[] slots) : IDrawable
{
    public Color OverflowTextColor { get; set; } = null!;

    /// <summary>How tall the strip is laid out. Zero while it is closed.</summary>
    public double Height { get; set; }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        if (geometry.ViewportWidth <= 0 || Height <= 0)
            return;

        var culture = CultureInfo.InvariantCulture;
        var markerY = (float)(SchedulerGeometry.AllDayLineGap
            + (SchedulerGeometry.MaxAllDayLines - 1) * (SchedulerGeometry.AllDayLineHeight + SchedulerGeometry.AllDayLineGap));

        canvas.FontColor = OverflowTextColor;
        canvas.FontSize = 10;
        canvas.Font = Microsoft.Maui.Graphics.Font.Default;

        for (var slot = 0; slot < slots.Length; slot++)
        {
            var overflow = slots[slot].AllDayOverflow;
            var offset = slot * geometry.PageSpan + geometry.AnimationOffsetX;

            for (var day = 0; day < overflow.Count; day++)
            {
                if (overflow[day] <= 0)
                    continue;

                // Only a number: a timeline column can be a seventh of a phone, and a phrase that
                // fits a month cell does not fit that.
                canvas.DrawString(
                    string.Format(culture, "+{0}", overflow[day]),
                    (float)(offset + day * geometry.DayWidth + TimelineSurface.AppointmentGap),
                    markerY,
                    (float)Math.Max(1, geometry.DayWidth - TimelineSurface.AppointmentGap * 2),
                    (float)SchedulerGeometry.AllDayLineHeight,
                    HorizontalAlignment.Center,
                    VerticalAlignment.Center);
            }
        }
    }
}
