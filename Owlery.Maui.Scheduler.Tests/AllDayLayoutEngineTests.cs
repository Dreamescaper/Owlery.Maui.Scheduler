using Owlery.Maui.Scheduler.Internal;

namespace Owlery.Maui.Scheduler.Tests;

/// <summary>
/// Which dates an all-day appointment covers, and how a run of them is packed into lines.
/// </summary>
[TestFixture]
public class AllDayLayoutEngineTests
{
    /// <summary>A Monday, opening a seven-day page.</summary>
    private static readonly DateOnly PageStart = new(2026, 8, 24);

    private static readonly DateTime Monday = PageStart.ToDateTime(TimeOnly.MinValue);

    private static AllDayPageLayout Layout(int maxLines, params ISchedulerAppointment[] appointments) =>
        AllDayLayoutEngine.Layout(appointments, PageStart, 7, maxLines);

    private static List<AllDayPlacement> Bars(AllDayPageLayout layout) =>
        [.. layout.Placements.Cast<AllDayPlacement>()];

    private static (DateOnly First, DateOnly Last) DaysOf(DateTime start, DateTime end) =>
        AppointmentTime.DaysOf(new TestAppointment(start, end) { IsAllDay = true });

    [Test]
    public void An_end_at_midnight_is_the_day_after_the_last()
    {
        Assert.That(
            DaysOf(new DateTime(2026, 12, 24), new DateTime(2026, 12, 27)),
            Is.EqualTo((new DateOnly(2026, 12, 24), new DateOnly(2026, 12, 26))));
    }

    [Test]
    public void An_end_during_a_day_includes_that_day()
    {
        // The other shape hosts send: the last moment of the last day rather than the midnight after it.
        Assert.That(
            DaysOf(new DateTime(2026, 12, 24), new DateTime(2026, 12, 26, 23, 59, 0)),
            Is.EqualTo((new DateOnly(2026, 12, 24), new DateOnly(2026, 12, 26))));
    }

    [Test]
    public void An_end_on_or_before_the_start_is_one_day()
    {
        var day = new DateTime(2026, 12, 24);

        Assert.Multiple(() =>
        {
            Assert.That(DaysOf(day, day), Is.EqualTo((DateOnly.FromDateTime(day), DateOnly.FromDateTime(day))));
            Assert.That(DaysOf(day, day.AddDays(-2)), Is.EqualTo((DateOnly.FromDateTime(day), DateOnly.FromDateTime(day))));
            // An End the host never set is the earliest date there is, which has no day before it.
            Assert.That(DaysOf(day, default), Is.EqualTo((DateOnly.FromDateTime(day), DateOnly.FromDateTime(day))));
            Assert.That(DaysOf(default, default), Is.EqualTo((DateOnly.MinValue, DateOnly.MinValue)));
        });
    }

    [Test]
    public void Dates_are_read_as_given_whatever_their_kind_or_zone()
    {
        // A birthday at UTC midnight is still on the 7th. Converting it as an instant would put it on
        // the 6th for anyone west of Greenwich, which is the whole reason all-day is a separate rule.
        var tokyo = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo");
        var utc = new TestAppointment(
            new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc)) { IsAllDay = true };
        var zoned = new ZonedAllDay(new DateTime(2026, 12, 7), new DateTime(2026, 12, 8), tokyo);

        Assert.Multiple(() =>
        {
            Assert.That(AppointmentTime.DaysOf(utc), Is.EqualTo((new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 7))));
            Assert.That(AppointmentTime.DaysOf(zoned), Is.EqualTo((new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 7))));
        });
    }

    [Test]
    public void A_bar_spans_the_columns_of_its_days()
    {
        var bars = Bars(Layout(3, TestAppointment.AllDay(Monday.AddDays(1), 3)));

        Assert.That(bars, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(bars[0].FirstDay, Is.EqualTo(1));
            Assert.That(bars[0].DaySpan, Is.EqualTo(3));
            Assert.That(bars[0].Line, Is.Zero);
        });
    }

    [Test]
    public void A_bar_running_off_either_edge_of_the_page_is_cut_at_it()
    {
        var bars = Bars(Layout(3, TestAppointment.AllDay(Monday.AddDays(-2), 14)));

        Assert.Multiple(() =>
        {
            Assert.That(bars.Single().FirstDay, Is.Zero);
            Assert.That(bars.Single().DaySpan, Is.EqualTo(7));
        });
    }

    [Test]
    public void A_cut_bar_records_which_edges_cut_it()
    {
        // Starts before the page, ends inside it; starts inside, ends after; and one that fits.
        var bars = Bars(Layout(
            3,
            TestAppointment.AllDay(Monday.AddDays(-1), 2, "before"),
            TestAppointment.AllDay(Monday.AddDays(5), 4, "after"),
            TestAppointment.AllDay(Monday.AddDays(2), 2, "inside")));

        Assert.That(
            bars.Select(b => (b.Appointment.Subject, b.ContinuesBefore, b.ContinuesAfter)),
            Is.EquivalentTo(new[] { ("before", true, false), ("after", false, true), ("inside", false, false) }));
    }

    [Test]
    public void Appointments_off_the_page_and_timed_ones_are_left_out()
    {
        var layout = Layout(
            3,
            TestAppointment.AllDay(Monday.AddDays(-3), 3),
            TestAppointment.AllDay(Monday.AddDays(7), 1),
            TestAppointment.At(Monday, "10:00", 1));

        Assert.Multiple(() =>
        {
            Assert.That(layout.Placements, Is.Empty);
            Assert.That(layout.Lines, Is.Zero);
        });
    }

    [Test]
    public void Overlapping_bars_take_separate_lines_and_a_later_one_reuses_a_freed_line()
    {
        var bars = Bars(Layout(
            3,
            TestAppointment.AllDay(Monday, 3, "long"),
            TestAppointment.AllDay(Monday.AddDays(1), 1, "overlaps"),
            TestAppointment.AllDay(Monday.AddDays(3), 2, "after")));

        Assert.That(
            bars.Select(bar => (bar.Appointment.Subject, bar.Line)),
            Is.EqualTo(new[] { ("long", 0), ("overlaps", 1), ("after", 0) }));
    }

    [Test]
    public void The_longer_of_two_bars_starting_together_takes_the_upper_line()
    {
        var bars = Bars(Layout(
            3,
            TestAppointment.AllDay(Monday, 1, "short"),
            TestAppointment.AllDay(Monday, 4, "long")));

        Assert.That(bars.Single(bar => bar.Appointment.Subject == "long").Line, Is.Zero);
    }

    [Test]
    public void Past_the_cap_a_column_gives_its_last_line_to_a_count()
    {
        // Four on one day, three lines: two show, and the third line counts the other two.
        var layout = Layout(
            3,
            [.. Enumerable.Range(0, 4).Select(n => TestAppointment.AllDay(Monday.AddDays(2), 1, $"a{n}"))]);

        Assert.Multiple(() =>
        {
            Assert.That(layout.Placements, Has.Count.EqualTo(2));
            Assert.That(layout.OverflowByDay[2], Is.EqualTo(2));
            Assert.That(layout.Lines, Is.EqualTo(3));
        });
    }

    [Test]
    public void A_bar_that_cannot_show_in_one_of_its_columns_is_counted_in_all_of_them()
    {
        // Wednesday overflows, so its third line becomes a count. The bar on that line runs on into
        // Thursday, where it would have fitted — but half a bar would read as one ending there.
        var layout = Layout(
            3,
            TestAppointment.AllDay(Monday, 3, "a"),
            TestAppointment.AllDay(Monday.AddDays(1), 2, "b"),
            TestAppointment.AllDay(Monday.AddDays(2), 2, "spans"),
            TestAppointment.AllDay(Monday.AddDays(2), 1, "d"));

        Assert.Multiple(() =>
        {
            Assert.That(Bars(layout).Select(bar => bar.Appointment.Subject), Does.Not.Contain("spans"));
            Assert.That(layout.OverflowByDay[2], Is.EqualTo(2));
            Assert.That(layout.OverflowByDay[3], Is.EqualTo(1));
        });
    }

    [Test]
    public void Exactly_filling_the_cap_shows_everything()
    {
        var layout = Layout(
            3,
            [.. Enumerable.Range(0, 3).Select(n => TestAppointment.AllDay(Monday, 1, $"a{n}"))]);

        Assert.Multiple(() =>
        {
            Assert.That(layout.Placements, Has.Count.EqualTo(3));
            Assert.That(layout.OverflowByDay, Has.All.Zero);
        });
    }

    private sealed record ZonedAllDay(DateTime Start, DateTime End, TimeZoneInfo Zone) : ISchedulerAppointment
    {
        public object Key => Start;

        public string? Subject => null;

        public TimeZoneInfo? TimeZone => Zone;

        public bool IsAllDay => true;
    }
}
