namespace Owlery.Maui.Scheduler.Internal;

/// <summary>
/// Decides whether a dragged appointment is being held against an edge, and which way that points.
/// </summary>
/// <remarks>
/// Separated from the control because the zone arithmetic is the kind that drifts unnoticed: the
/// bands are measured from the visible page rather than the surface, and they have to stay narrow
/// enough that dragging onto the first or last column is still possible.
/// </remarks>
internal static class EdgePagingDetector
{
    /// <summary>How close to an edge counts as holding against it.</summary>
    public const double ZoneDp = 32;

    /// <summary>
    /// How far back from the edge the finger must come to cancel a countdown already running.
    /// </summary>
    /// <remarks>
    /// Wider than <see cref="ZoneDp"/> so that a finger wobbling on the zone's inner boundary does not
    /// restart the dwell every time it crosses it: the edge on the trailing side is the glass itself,
    /// where a finger cannot rest precisely.
    /// </remarks>
    public const double ReleaseDp = 2 * ZoneDp;

    /// <summary>
    /// How far past the page edge the dragged appointment itself must be pushed to count as holding
    /// against it, wherever the finger is.
    /// </summary>
    /// <remarks>
    /// A wide appointment grabbed in its middle reaches the edge long before the finger does. The
    /// margin keeps an appointment dropped on the first or last column, which sits flush with the
    /// edge, out of it.
    /// </remarks>
    public const double OverflowDp = 24;

    /// <summary>-1 towards the previous period, +1 towards the next, 0 for anywhere else.</summary>
    public static int DirectionFor(SchedulerGeometry geometry, Point point)
        => DirectionFor(geometry, point, grabOffsetX: 0, appointmentWidth: 0, current: 0);

    /// <summary>
    /// -1 towards the previous period, +1 towards the next, 0 for anywhere else, for an appointment
    /// <paramref name="appointmentWidth"/> wide held <paramref name="grabOffsetX"/> from its left edge.
    /// <paramref name="current"/> is the direction already counting down, if any: it is kept until the
    /// finger comes back past <see cref="ReleaseDp"/> and the appointment no longer overflows that edge.
    /// </summary>
    public static int DirectionFor(SchedulerGeometry geometry, Point point, double grabOffsetX, double appointmentWidth, int current)
    {
        var width = geometry.ViewportWidth;

        if (width <= 0)
            return 0;

        // The pager rests on the centre page for the whole of a drag, so the visible page begins one
        // viewport into the surface.
        var xInPage = point.X - width;

        // Where the appointment would be if it followed the finger freely, before any snapping.
        var left = xInPage - grabOffsetX;
        var right = left + appointmentWidth;
        // Only with several days on the page, where an appointment is one narrow column and the
        // finger stays far from the edge. With one day it spans the page: a few dp of wobble would
        // push it past an edge, and there is no other column to aim for, so the finger alone counts.
        var hasAppointment = appointmentWidth > 0 && geometry.VisibleDays > 1;

        if (xInPage <= ZoneDp || (hasAppointment && left <= -OverflowDp))
            return -1;

        if (xInPage >= width - ZoneDp || (hasAppointment && right >= width + OverflowDp))
            return 1;

        if (current < 0 && (xInPage <= ReleaseDp || (hasAppointment && left < 0)))
            return -1;

        if (current > 0 && (xInPage >= width - ReleaseDp || (hasAppointment && right > width)))
            return 1;

        return 0;
    }
}
