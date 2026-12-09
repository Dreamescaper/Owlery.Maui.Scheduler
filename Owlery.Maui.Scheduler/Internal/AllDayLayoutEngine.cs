namespace Owlery.Maui.Scheduler.Internal;

/// <summary>An all-day appointment placed on a line of the timeline's all-day strip.</summary>
/// <param name="Appointment">The appointment shown.</param>
/// <param name="FirstDay">The column it starts in, already clipped to the page.</param>
/// <param name="DaySpan">How many columns it covers on this page.</param>
/// <param name="Line">Which line of the strip it is on, from the top.</param>
/// <param name="ContinuesBefore">Whether the appointment began before the page.</param>
/// <param name="ContinuesAfter">Whether it goes on past the page.</param>
internal sealed record AllDayPlacement(
    ISchedulerAppointment Appointment,
    int FirstDay,
    int DaySpan,
    int Line,
    bool ContinuesBefore = false,
    bool ContinuesAfter = false) : IAppointmentPlacement;

/// <summary>A page's all-day strip: what it shows, how tall it is, and what it could not fit.</summary>
/// <param name="Placements">The bars shown, in the order they were packed.</param>
/// <param name="Lines">How many lines the strip needs for this page, the overflow marker's included.</param>
/// <param name="OverflowByDay">Indexed by column. Zero where everything fitted.</param>
internal sealed record AllDayPageLayout(
    IReadOnlyList<IAppointmentPlacement> Placements,
    int Lines,
    IReadOnlyList<int> OverflowByDay);

/// <summary>
/// Packs all-day appointments into lines across a run of day columns — the timeline's strip, and the
/// bars across a month's week rows.
/// </summary>
/// <remarks>
/// Greedy and order-dependent on purpose, like every calendar that does this: earliest first, then
/// longest, then in the order the host supplied them, each on the lowest line free across every day
/// it covers. A bar never changes line part-way along, which is what makes it read as one object.
/// </remarks>
internal static class AllDayLayoutEngine
{
    /// <summary>An all-day appointment clipped to a run of columns, before it has a line.</summary>
    /// <remarks>
    /// <see cref="ContinuesBefore"/> and <see cref="ContinuesAfter"/> record whether clipping cut it,
    /// which once it is clipped can no longer be told from <see cref="First"/> and <see cref="Last"/>.
    /// </remarks>
    internal readonly record struct Span(
        ISchedulerAppointment Appointment,
        int First,
        int Last,
        bool ContinuesBefore = false,
        bool ContinuesAfter = false);

    /// <summary>Something occupying a line across columns, for <see cref="Hide"/> to weigh.</summary>
    internal readonly record struct Occupant(int First, int Last, int Line);

    /// <summary>Lays out one timeline page's strip.</summary>
    public static AllDayPageLayout Layout(
        IEnumerable<ISchedulerAppointment> appointments,
        DateOnly pageStart,
        int dayCount,
        int maxLines)
    {
        var spans = SpansIn(appointments, pageStart, dayCount);

        if (spans.Count == 0)
            return new AllDayPageLayout([], 0, new int[dayCount]);

        var lines = Pack(spans);
        var occupants = new Occupant[spans.Count];

        for (var i = 0; i < spans.Count; i++)
            occupants[i] = new Occupant(spans[i].First, spans[i].Last, lines[i]);

        var (visible, overflow) = Hide(occupants, dayCount, maxLines);

        var placements = new List<IAppointmentPlacement>(spans.Count);
        var used = 0;

        for (var i = 0; i < spans.Count; i++)
        {
            if (!visible[i])
                continue;

            placements.Add(new AllDayPlacement(
                spans[i].Appointment,
                spans[i].First,
                spans[i].Last - spans[i].First + 1,
                lines[i],
                spans[i].ContinuesBefore,
                spans[i].ContinuesAfter));
            used = Math.Max(used, lines[i] + 1);
        }

        // A column showing a marker needs the line it is drawn on, even where every bar above it is
        // shorter. Hide only ever reserves the last line it allows, so that is the strip's height.
        if (overflow.Any(hidden => hidden > 0))
            used = Math.Max(0, maxLines);

        return new AllDayPageLayout(placements, used, overflow);
    }

    /// <summary>
    /// The all-day appointments touching a run of <paramref name="columns"/> days, clipped to it and
    /// in the order they are packed.
    /// </summary>
    public static List<Span> SpansIn(IEnumerable<ISchedulerAppointment> appointments, DateOnly start, int columns)
    {
        var found = new List<(Span Span, DateOnly First, DateOnly Last)>();

        foreach (var appointment in appointments)
        {
            if (!appointment.IsAllDay)
                continue;

            var (first, last) = AppointmentTime.DaysOf(appointment);
            var from = first.DayNumber - start.DayNumber;
            var to = last.DayNumber - start.DayNumber;

            if (to < 0 || from >= columns)
                continue;

            found.Add((
                new Span(appointment, Math.Max(0, from), Math.Min(columns - 1, to), from < 0, to >= columns),
                first,
                last));
        }

        // OrderBy is stable, so appointments that tie keep the host's order — and with it their lines,
        // which is what lets a refresh hand each one the view it already had.
        return [.. found
            .OrderBy(f => f.First)
            .ThenByDescending(f => f.Last.DayNumber - f.First.DayNumber)
            .Select(f => f.Span)];
    }

    /// <summary>Assigns each span, in order, the lowest line free across all of its columns.</summary>
    public static int[] Pack(IReadOnlyList<Span> spans)
    {
        var lines = new int[spans.Count];

        // The last column each line is taken up to. Spans arrive in order of their first column, so a
        // line is free for a span once whatever was put on it last has ended before it starts.
        var lineEnds = new List<int>();

        for (var i = 0; i < spans.Count; i++)
        {
            var line = lineEnds.FindIndex(end => end < spans[i].First);

            if (line < 0)
            {
                line = lineEnds.Count;
                lineEnds.Add(spans[i].Last);
            }
            else
            {
                lineEnds[line] = spans[i].Last;
            }

            lines[i] = line;
        }

        return lines;
    }

    /// <summary>
    /// Decides what fits in <paramref name="capacity"/> lines, giving a column's last line over to a
    /// "+N" marker wherever anything in it does not.
    /// </summary>
    /// <returns>Whether each occupant is shown, and how many each column hides.</returns>
    /// <remarks>
    /// The rule a month cell has always followed — everything fits, or the last line goes to the
    /// marker and one fewer shows — extended to things that cover more than one column. A bar is
    /// shown only if it fits in every column it crosses, so hiding one can push a neighbouring column
    /// into overflow, which can hide another bar there. That only ever adds overflow, so it settles,
    /// and in practice in a pass or two.
    /// </remarks>
    public static (bool[] Visible, int[] HiddenByColumn) Hide(
        IReadOnlyList<Occupant> occupants,
        int columns,
        int capacity)
    {
        var overflowing = new bool[columns];

        foreach (var occupant in occupants)
        {
            if (occupant.Line < capacity)
                continue;

            for (var c = occupant.First; c <= occupant.Last; c++)
                overflowing[c] = true;
        }

        var visible = new bool[occupants.Count];
        bool changed;

        do
        {
            changed = false;

            for (var i = 0; i < occupants.Count; i++)
            {
                var occupant = occupants[i];
                var fits = true;

                for (var c = occupant.First; c <= occupant.Last && fits; c++)
                    fits = occupant.Line < (overflowing[c] ? capacity - 1 : capacity);

                visible[i] = fits;

                if (fits)
                    continue;

                for (var c = occupant.First; c <= occupant.Last; c++)
                {
                    if (!overflowing[c])
                    {
                        overflowing[c] = true;
                        changed = true;
                    }
                }
            }
        }
        while (changed);

        var hidden = new int[columns];

        for (var i = 0; i < occupants.Count; i++)
        {
            if (visible[i])
                continue;

            for (var c = occupants[i].First; c <= occupants[i].Last; c++)
                hidden[c]++;
        }

        return (visible, hidden);
    }
}
