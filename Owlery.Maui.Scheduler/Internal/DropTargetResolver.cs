namespace Owlery.Maui.Scheduler.Internal;

/// <summary>
/// Where a dragged appointment would land if it were released now. <c>ColumnFraction</c> is its place
/// across the day column, kept from where it was picked up.
/// </summary>
internal readonly record struct DropTarget(int DayIndex, double SnappedMinutes, DateTime Start, double ColumnFraction)
{
    /// <summary>Left edge of the appointment within its page, in surface coordinates.</summary>
    public double XWithinPage(SchedulerGeometry geometry) => (DayIndex + ColumnFraction) * geometry.DayWidth;

    public double Y(SchedulerGeometry geometry) => geometry.YFromMinutes(SnappedMinutes);
}

/// <summary>
/// Resolves a touch point into the day and time an appointment would take.
/// </summary>
/// <remarks>
/// Kept apart from the control because it is the part of dragging that is arithmetic rather than
/// view manipulation, and the part most worth pinning down: the rounding differs from cell selection
/// (nearest, not containing), the clamp has to keep the whole appointment inside the visible hours,
/// and the column has to be bounded by the page rather than by a week.
/// </remarks>
internal static class DropTargetResolver
{
    /// <summary>
    /// Where a left edge, given in the page's own coordinates, sits across its day column: from 0 at the
    /// column's left to just under 1.
    /// </summary>
    public static double ColumnFraction(SchedulerGeometry geometry, double xWithinPage)
    {
        if (geometry.DayWidth <= 0)
            return 0;

        var columns = xWithinPage / geometry.DayWidth;
        return Math.Clamp(columns - Math.Floor(columns), 0, 1);
    }

    /// <summary>
    /// The day and time under the finger. <c>columnFraction</c> is the appointment's place across its
    /// day column when it was picked up (see <see cref="ColumnFraction"/>); it keeps that place in
    /// whichever column it is dragged to.
    /// </summary>
    public static DropTarget Resolve(
        SchedulerGeometry geometry,
        DateOnly pageStart,
        Point point,
        Point grabOffset,
        double pageOffsetX,
        double appointmentHeight,
        int snapMinutes,
        double columnFraction = 0)
    {
        // Where the appointment's top-left wants to be, keeping the grabbed point under the finger.
        var desiredX = point.X - grabOffset.X - pageOffsetX;
        var desiredY = point.Y - grabOffset.Y;

        // The column is the one the appointment's *own column* would line up with, not the one its left
        // edge is nearest to. An appointment sharing its day sits part-way across the column; rounding
        // its left edge put one in the right half of its day on the next day before it had moved.
        var columnLeft = desiredX - columnFraction * geometry.DayWidth;
        var dayIndex = Math.Clamp((int)Math.Round(columnLeft / geometry.DayWidth), 0, geometry.VisibleDays - 1);

        var snap = Math.Max(1, snapMinutes);
        var minutes = geometry.MinutesFromY(desiredY);

        // Nearest boundary rather than the containing one: under a moving finger, rounding down would
        // make the appointment trail behind where it looks like it is being put.
        var snapped = Math.Round(minutes / snap) * snap;

        // Clamped so the whole appointment stays inside the window, not just its top edge.
        snapped = Math.Clamp(
            snapped,
            geometry.WindowStartMinutes,
            Math.Max(geometry.WindowStartMinutes, geometry.WindowEndMinutes - (appointmentHeight / geometry.HourHeight * 60)));

        // Unspecified on purpose, not by accident of the arithmetic: this is a position on the grid,
        // and it becomes an instant only when a host asks SchedulerMoment to resolve it.
        var start = DateTime.SpecifyKind(
            pageStart.AddDays(dayIndex).ToDateTime(TimeOnly.MinValue).AddMinutes(snapped),
            DateTimeKind.Unspecified);

        return new DropTarget(dayIndex, snapped, start, columnFraction);
    }
}
