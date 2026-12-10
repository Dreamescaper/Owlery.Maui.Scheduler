namespace Owlery.Maui.Scheduler.Internal;

/// <summary>One appointment placed on a line of a month cell, or a bar across several.</summary>
/// <param name="Appointment">The appointment shown.</param>
/// <param name="CellIndex">The cell it starts in. A bar continuing from the row above starts in the row's first.</param>
/// <param name="Line">Which line of the cell it is on, beneath the day number.</param>
/// <param name="CellSpan">How many cells it covers, all in one week row. One for a timed appointment.</param>
/// <param name="ContinuesBefore">Whether a bar began before this row, or before the grid.</param>
/// <param name="ContinuesAfter">Whether a bar goes on past this row, or past the grid.</param>
internal sealed record MonthPlacement(
    ISchedulerAppointment Appointment,
    int CellIndex,
    int Line,
    int CellSpan = 1,
    bool ContinuesBefore = false,
    bool ContinuesAfter = false) : IAppointmentPlacement
{
    /// <summary>
    /// A multi-day bar is placed once per week row it crosses, so the row it starts in is part of
    /// what it is.
    /// </summary>
    public object Identity => Appointment.IsAllDay ? (Appointment.Key, CellIndex) : Appointment.Key;
}

/// <summary>
/// A month page's chips, plus how many appointments each cell could not show.
/// </summary>
/// <param name="Placements">Bars first, row by row, then the timed chips in cell order.</param>
/// <param name="OverflowByCell">
/// Indexed by cell. Zero where everything fitted; otherwise the number the "+N more" marker stands
/// for, which includes the appointment whose line the marker took.
/// </param>
internal sealed record MonthPageLayout(
    IReadOnlyList<IAppointmentPlacement> Placements,
    IReadOnlyList<int> OverflowByCell);

/// <summary>
/// Assigns each appointment a cell and a line within it, capping a cell at what it can show.
/// </summary>
/// <remarks>
/// Far simpler than <see cref="AppointmentLayoutEngine"/>, and deliberately so. A month cell has no
/// time axis, so timed appointments never overlap and need no columns — they are listed in the order
/// they start. There is no visible-hours window either: a 06:00 lesson is shown in a month whether or
/// not the timeline would have it on screen.
/// <para>
/// All-day appointments go first, as bars packed across each week row by
/// <see cref="AllDayLayoutEngine"/>, and a bar crossing into the next week is cut there and carried on
/// in the next row. Timed appointments then follow on beneath the lowest bar in their cell. A
/// timed appointment running past midnight is still placed on the day it starts, matching the
/// timeline (docs/design/README.md §14).
/// </para>
/// </remarks>
internal static class MonthLayoutEngine
{
    /// <summary>An appointment with its times already resolved into the view's zone.</summary>
    private readonly record struct Resolved(ISchedulerAppointment Appointment, DateTime Start, DateTime End);

    public static MonthPageLayout Layout(
        IEnumerable<ISchedulerAppointment> appointments,
        DateOnly gridStart,
        int linesPerCell,
        TimeZoneInfo view)
    {
        var buckets = new List<Resolved>?[MonthGeometry.CellCount];
        List<ISchedulerAppointment>? allDay = null;

        foreach (var appointment in appointments)
        {
            if (appointment.IsAllDay)
            {
                (allDay ??= []).Add(appointment);
                continue;
            }

            var start = appointment.StartIn(view);
            var cell = DateOnly.FromDateTime(start).DayNumber - gridStart.DayNumber;

            if (cell < 0 || cell >= MonthGeometry.CellCount)
                continue;

            (buckets[cell] ??= []).Add(new Resolved(appointment, start, appointment.EndIn(view)));
        }

        var placements = new List<IAppointmentPlacement>();
        var overflow = new int[MonthGeometry.CellCount];

        // Reused across rows: which lines of each of the row's cells a bar has taken.
        var taken = new List<int>?[MonthGeometry.Columns];

        for (var row = 0; row < MonthGeometry.Rows; row++)
        {
            var rowStart = row * MonthGeometry.Columns;
            var spans = allDay is null
                ? []
                : AllDayLayoutEngine.SpansIn(allDay, gridStart.AddDays(rowStart), MonthGeometry.Columns);
            var lines = AllDayLayoutEngine.Pack(spans);

            Array.Clear(taken);

            for (var i = 0; i < spans.Count; i++)
            {
                for (var c = spans[i].First; c <= spans[i].Last; c++)
                    (taken[c] ??= []).Add(lines[i]);
            }

            // Every bar, then every timed chip, competing for the same lines of the same cells.
            var occupants = new List<AllDayLayoutEngine.Occupant>(spans.Count);
            var timed = new List<(ISchedulerAppointment Appointment, int Column, int Line)>();

            for (var i = 0; i < spans.Count; i++)
                occupants.Add(new AllDayLayoutEngine.Occupant(spans[i].First, spans[i].Last, lines[i]));

            for (var column = 0; column < MonthGeometry.Columns; column++)
            {
                if (buckets[rowStart + column] is not { } bucket)
                    continue;

                // Ordered the way the day reads. OrderBy is stable, so appointments that start
                // together keep the order the host supplied them in — which is what lets PopulateSlot
                // reuse views positionally across a refresh without repainting them.
                var ordered = bucket
                    .OrderBy(a => a.Start)
                    .ThenByDescending(a => a.End - a.Start)
                    .Select(a => a.Appointment);

                // Below the day's lowest bar, not merely on a free line: a bar packed onto a lower line
                // for the sake of another day can leave a gap above it here, and a chip in that gap
                // would read as coming before the day's all-day appointments.
                var line = taken[column] is { } bars ? bars.Max() + 1 : 0;

                foreach (var appointment in ordered)
                {
                    timed.Add((appointment, column, line));
                    occupants.Add(new AllDayLayoutEngine.Occupant(column, column, line));
                    line++;
                }
            }

            var (visible, hidden) = AllDayLayoutEngine.Hide(occupants, MonthGeometry.Columns, linesPerCell);

            for (var i = 0; i < spans.Count; i++)
            {
                if (visible[i])
                {
                    placements.Add(new MonthPlacement(
                        spans[i].Appointment,
                        rowStart + spans[i].First,
                        lines[i],
                        spans[i].Last - spans[i].First + 1,
                        spans[i].ContinuesBefore,
                        spans[i].ContinuesAfter));
                }
            }

            for (var i = 0; i < timed.Count; i++)
            {
                if (visible[spans.Count + i])
                    placements.Add(new MonthPlacement(timed[i].Appointment, rowStart + timed[i].Column, timed[i].Line));
            }

            for (var column = 0; column < MonthGeometry.Columns; column++)
                overflow[rowStart + column] = hidden[column];
        }

        return new MonthPageLayout(placements, overflow);
    }
}
