namespace Owlery.Maui.Scheduler.Internal;

internal enum AgendaRowKind
{
    Appointment,
    MonthSection,
    WeekSection
}

/// <summary>
/// One row of the agenda, and the only thing in this control whose height is not known up front.
/// </summary>
/// <remarks>
/// Mutable on purpose. <see cref="Height"/> starts as an estimate and is replaced by what the row
/// actually measured, and <see cref="Top"/> is then corrected for every row below it. Storing the
/// offset rather than recomputing it is what makes finding the rows on screen a binary search and
/// placing one of them a field read.
/// </remarks>
internal sealed class AgendaRow
{
    public required AgendaRowKind Kind { get; init; }

    public required DateOnly Date { get; init; }

    /// <summary>The appointment on this row, or <see langword="null"/> on a section row.</summary>
    public ISchedulerAppointment? Appointment { get; init; }

    /// <summary>Whether this row is the first of its day, and so carries the day marker beside it.</summary>
    public bool StartsDay { get; init; }

    /// <summary>How many appointments that day has, for the marker to report.</summary>
    public int DayCount { get; init; }

    /// <summary>This row's position in the table, so a correction can find it without a search.</summary>
    public int Index { get; set; }

    public double Top { get; set; }

    public double Height { get; set; }

    /// <summary>Whether <see cref="Height"/> is what the row measured, rather than the estimate.</summary>
    public bool Measured { get; set; }

    public double Bottom => Top + Height;

    /// <summary>
    /// This row's placement, made once and kept.
    /// </summary>
    /// <remarks>
    /// A placement is the row plus the appointment on it, and neither changes for as long as the row
    /// exists — a height correction moves the row rather than replacing it, which is why the
    /// placement carries the row instead of a copy of its position. Slicing therefore has nothing to
    /// build. It allocated one per realized row per pass, and on an agenda a pass is a scroll frame.
    /// </remarks>
    public AgendaPlacement Placement => placement ??= new AgendaPlacement(Appointment!, this);

    /// <summary>The section this row stands for, or announces beside it. Made once, for the same reason.</summary>
    /// <remarks>
    /// One row is asked for exactly one kind, which is what makes a single cached section correct: a
    /// heading row is its own kind, and an appointment row is only ever asked for the day marker in
    /// its gutter. The kind is therefore read on the first call and not checked again.
    /// </remarks>
    public SchedulerAgendaSection SectionFor(SchedulerAgendaSectionKind kind) =>
        section ??= new SchedulerAgendaSection(Date.ToDateTime(TimeOnly.MinValue), kind, DayCount);

    private AgendaPlacement? placement;
    private SchedulerAgendaSection? section;
}

/// <summary>The rows of one agenda, and how tall they are together.</summary>
internal sealed record AgendaPageLayout(IReadOnlyList<AgendaRow> Rows, double ContentHeight);

/// <summary>An appointment on an agenda row.</summary>
/// <remarks>
/// Carries the row rather than a copy of its position, so a placement that is already on screen
/// follows a height correction without being laid out again.
/// </remarks>
internal sealed record AgendaPlacement(ISchedulerAppointment Appointment, AgendaRow Row) : IAppointmentPlacement
{
    /// <summary>A multi-day all-day appointment has a row on each of its days, so the day is part of it.</summary>
    public object Identity => Appointment.IsAllDay ? (Appointment.Key, Row.Date) : Appointment.Key;
}

/// <summary>A heading to draw, and where.</summary>
/// <remarks>
/// A struct because one is made per heading per slice, and a slice is a scroll frame. Nothing holds
/// one past the pass that reads it, and it never crosses an interface, so there is nothing to box.
/// </remarks>
internal readonly record struct AgendaSectionPlacement(SchedulerAgendaSection Section, Rect Bounds);

/// <summary>
/// Turns appointments into the flat list of rows an agenda shows.
/// </summary>
/// <remarks>
/// Three grouping rules, which are not symmetric and are not meant to be. A month heading is emitted
/// for every month in the range, empty or not, so scrolling through a quiet stretch still says where
/// you are. A week heading is emitted only when that week has something in it. A day is not a row at
/// all: it is a marker beside its first appointment, so a day costs nothing beyond the appointments
/// it holds, and an empty day costs nothing at all.
/// </remarks>
internal static class AgendaLayoutEngine
{
    public static AgendaPageLayout Layout(
        IEnumerable<ISchedulerAppointment> items,
        DateOnly rangeStart,
        DateOnly rangeEnd,
        DayOfWeek firstDayOfWeek,
        double estimatedRowHeight,
        double monthSectionHeight,
        double weekSectionHeight,
        double dayGap,
        TimeZoneInfo view)
    {
        var byDay = BucketByDay(items, rangeStart, rangeEnd, view);

        var rows = new List<AgendaRow>();
        var top = 0.0;
        var gapPending = false;

        var month = default(DateOnly?);
        var week = default(DateOnly?);

        void Add(AgendaRow row)
        {
            // A new group following a day is owed the space between them. Consumed here, before the
            // first row of the next day's content — heading or appointment —, so it is never added
            // twice and empty days in between cost nothing.
            if (gapPending)
            {
                top += dayGap;
                gapPending = false;
            }

            row.Top = top;
            rows.Add(row);
            top += row.Height;
        }

        for (var date = rangeStart; date <= rangeEnd; date = date.AddDays(1))
        {
            // The month heading comes first and comes always, even for a month holding nothing —
            // it is the one heading that keeps an empty stretch legible.
            var monthStart = new DateOnly(date.Year, date.Month, 1);
            if (month != monthStart)
            {
                month = monthStart;
                Add(new AgendaRow
                {
                    Kind = AgendaRowKind.MonthSection,
                    Date = monthStart,
                    DayCount = CountAppointments(byDay, monthStart, monthStart.AddMonths(1).AddDays(-1)),
                    Height = monthSectionHeight,
                    Measured = true
                });
            }

            if (!byDay.TryGetValue(date, out var appointments))
                continue;

            // A week heading describes a whole week, so only a week lying entirely inside the loaded
            // range earns one. A week straddling the range's edge has days the control has not loaded
            // — Monday and Tuesday before the range, say — and would advertise them, then have the
            // content shift up when they arrive. Tracking the week across the loop rather than per day
            // is what stops a week that straddles a month boundary being announced twice. (A week is
            // still skipped when it has nothing in it, by the check above.)
            var weekStart = StartOfWeek(date, firstDayOfWeek);
            if (week != weekStart)
            {
                week = weekStart;

                if (weekStart >= rangeStart && weekStart.AddDays(6) <= rangeEnd)
                {
                    Add(new AgendaRow
                    {
                        Kind = AgendaRowKind.WeekSection,
                        Date = weekStart,
                        DayCount = CountAppointments(byDay, weekStart, weekStart.AddDays(6)),
                        Height = weekSectionHeight,
                        Measured = true
                    });
                }
            }

            for (var i = 0; i < appointments.Count; i++)
            {
                Add(new AgendaRow
                {
                    Kind = AgendaRowKind.Appointment,
                    Date = date,
                    Appointment = appointments[i],
                    StartsDay = i == 0,
                    DayCount = appointments.Count,
                    Height = estimatedRowHeight
                });
            }

            // The day's rows are done; the next day's group is owed this much space between them.
            gapPending = true;
        }

        for (var i = 0; i < rows.Count; i++)
            rows[i].Index = i;

        return new AgendaPageLayout(rows, top);
    }

    /// <summary>
    /// Rewrites every offset from <paramref name="from"/> down, after a row changed height.
    /// </summary>
    /// <returns>The new total height.</returns>
    public static double Reflow(IReadOnlyList<AgendaRow> rows, int from, double dayGap)
    {
        var top = from > 0 ? rows[from - 1].Bottom : 0;

        // The row before the reflow point may have closed a day, and the gap that followed it is
        // still owed to what comes next.
        if (from > 0 && ClosesDay(rows, from - 1))
            top += dayGap;

        for (var i = from; i < rows.Count; i++)
        {
            rows[i].Top = top;
            top += rows[i].Height;

            if (ClosesDay(rows, i))
                top += dayGap;
        }

        return top;
    }

    /// <summary>Whether a row is the last the day has, and so is followed by the day gap.</summary>
    private static bool ClosesDay(IReadOnlyList<AgendaRow> rows, int index)
    {
        if (rows[index].Kind is not AgendaRowKind.Appointment)
            return false;

        var next = index + 1;

        return next < rows.Count
            && (rows[next].Kind is not AgendaRowKind.Appointment
            || rows[next].Date != rows[index].Date);
    }

    /// <summary>The first row whose bottom edge is past <paramref name="y"/>, or the row count.</summary>
    /// <remarks>
    /// Rows are ordered by <see cref="AgendaRow.Top"/> and never overlap, so the window on screen is
    /// a binary search rather than a scan of everything the range holds.
    /// </remarks>
    public static int IndexAt(IReadOnlyList<AgendaRow> rows, double y)
    {
        var low = 0;
        var high = rows.Count;

        while (low < high)
        {
            var middle = (low + high) / 2;

            if (rows[middle].Bottom > y)
                high = middle;
            else
                low = middle + 1;
        }

        return low;
    }

    /// <summary>How many different appointments a run of days holds.</summary>
    /// <remarks>
    /// Distinct rather than summed: an all-day appointment has a row on every day it covers, and a
    /// three-day holiday is one appointment in the week heading, not three.
    /// </remarks>
    private static int CountAppointments(
        IReadOnlyDictionary<DateOnly, List<ISchedulerAppointment>> byDay,
        DateOnly from,
        DateOnly to)
    {
        var count = 0;
        HashSet<object>? spanning = null;

        for (var date = from; date <= to; date = date.AddDays(1))
        {
            if (!byDay.TryGetValue(date, out var appointments))
                continue;

            foreach (var appointment in appointments)
            {
                // Only an all-day appointment can be on more than one day, so only those need
                // remembering — the common case counts without allocating anything.
                if (!appointment.IsAllDay || (spanning ??= []).Add(appointment.Key))
                    count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Groups appointments by day, dropping anything outside the range.
    /// </summary>
    /// <remarks>
    /// A timed appointment belongs to the day it starts on, even one running past midnight. An
    /// all-day appointment belongs to every day it covers, and comes before that day's timed ones —
    /// earliest first, then longest, the order the month packs its bars in. Timed appointments are
    /// ordered the way the month engine orders a cell — by start, then longest first — and the
    /// stability of that sort is load-bearing for the same reason: a row's index in the day is its
    /// position on screen.
    /// </remarks>
    private static Dictionary<DateOnly, List<ISchedulerAppointment>> BucketByDay(
        IEnumerable<ISchedulerAppointment> items,
        DateOnly rangeStart,
        DateOnly rangeEnd,
        TimeZoneInfo view)
    {
        var byDay = new Dictionary<DateOnly, List<ISchedulerAppointment>>();
        var resolved = new Dictionary<ISchedulerAppointment, (DateTime Start, DateTime End)>();

        foreach (var item in items)
        {
            if (item.IsAllDay)
            {
                var (first, last) = AppointmentTime.DaysOf(item);

                if (last < rangeStart || first > rangeEnd)
                    continue;

                for (var date = first < rangeStart ? rangeStart : first; date <= last && date <= rangeEnd; date = date.AddDays(1))
                {
                    if (!byDay.TryGetValue(date, out var covered))
                        byDay[date] = covered = [];

                    covered.Add(item);
                }

                // Read as dates, so they sort with the timed ones by the midnight that opens them.
                resolved[item] = (first.ToDateTime(TimeOnly.MinValue), last.ToDateTime(TimeOnly.MinValue));
                continue;
            }

            var start = item.StartIn(view);
            var startDate = DateOnly.FromDateTime(start);

            if (startDate < rangeStart || startDate > rangeEnd)
                continue;

            if (!byDay.TryGetValue(startDate, out var day))
                byDay[startDate] = day = [];

            day.Add(item);
            resolved[item] = (start, item.EndIn(view));
        }

        // OrderBy, not List.Sort: the framework's sort is not stable, and appointments starting at
        // the same minute must keep the order the host supplied them in — a row's index in its day
        // is its position on screen, so an unstable sort would shuffle rows between refreshes.
        foreach (var date in byDay.Keys.ToList())
        {
            byDay[date] = [.. byDay[date]
                .OrderByDescending(a => a.IsAllDay)
                .ThenBy(a => resolved[a].Start)
                .ThenByDescending(a => resolved[a].End - resolved[a].Start)];
        }

        return byDay;
    }

    private static DateOnly StartOfWeek(DateOnly date, DayOfWeek firstDayOfWeek)
    {
        var offset = ((int)date.DayOfWeek - (int)firstDayOfWeek + 7) % 7;

        return date.AddDays(-offset);
    }
}
