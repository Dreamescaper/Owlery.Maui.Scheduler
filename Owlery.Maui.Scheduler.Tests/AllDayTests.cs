using Owlery.Maui.Scheduler.Internal;

namespace Owlery.Maui.Scheduler.Tests;

/// <summary>
/// All-day appointments as the control shows them: the timeline's strip, a month's bars and an
/// agenda's rows.
/// </summary>
[TestFixture]
public class AllDayTests
{
    private static readonly DateTime Monday = new(2026, 8, 24);
    private const int CentreSlot = 1;

    private static double OneLineStrip => SchedulerGeometry.AllDayStripHeight(1);

    [Test]
    public void A_week_with_nothing_all_day_has_no_strip()
    {
        var harness = new SchedulerHarness(Monday, [TestAppointment.At(Monday, "10:00", 1)]);

        Assert.Multiple(() =>
        {
            Assert.That(harness.AllDayBars, Is.Empty);
            Assert.That(harness.HeaderStripHeight, Is.EqualTo(harness.Scheduler.HeaderHeight));
        });
    }

    [Test]
    public void An_all_day_appointment_is_a_bar_beneath_the_headers_and_not_on_the_grid()
    {
        var harness = new SchedulerHarness(
            Monday,
            [TestAppointment.AllDay(Monday.AddDays(1), 2, "holiday"), TestAppointment.At(Monday, "10:00", 1, "timed")]);

        var bar = harness.AllDayBars.Single();
        var bounds = harness.BoundsOf(bar);
        var column = harness.PageStride / 7;

        Assert.Multiple(() =>
        {
            Assert.That(((ISchedulerAppointment)bar.BindingContext).Subject, Is.EqualTo("holiday"));
            Assert.That(harness.VisibleAppointments.Select(v => ((ISchedulerAppointment)v.BindingContext).Subject),
                Is.EqualTo(new[] { "timed" }));

            Assert.That(harness.HeaderStripHeight, Is.EqualTo(harness.Scheduler.HeaderHeight + OneLineStrip));
            Assert.That(bounds.Y, Is.GreaterThanOrEqualTo(harness.Scheduler.HeaderHeight));
            Assert.That(bounds.X, Is.EqualTo(CentreSlot * harness.PageStride + column).Within(2));
            Assert.That(bounds.Width, Is.EqualTo(2 * column).Within(2));
            Assert.That(harness.OrphanedAppointments, Is.Empty);
        });
    }

    [Test]
    public void The_strip_is_sized_by_the_page_on_screen_and_not_its_neighbours()
    {
        // Two lines next week, none this week. Reserving them here would leave an empty strip over a
        // week with nothing all-day in it.
        var harness = new SchedulerHarness(
            Monday,
            [TestAppointment.AllDay(Monday.AddDays(7), 1, "a"), TestAppointment.AllDay(Monday.AddDays(7), 1, "b")]);

        Assert.That(harness.HeaderStripHeight, Is.EqualTo(harness.Scheduler.HeaderHeight));
    }

    [Test]
    public void The_strip_grows_with_a_swipe_onto_a_busier_page_and_has_arrived_when_it_settles()
    {
        // Two lines next week, none this one. A quarter of the way across, a quarter of the strip is
        // uncovered; settled, all of it is — and the hours have not moved on screen at any point.
        var harness = new SchedulerHarness(
            Monday,
            [TestAppointment.AllDay(Monday.AddDays(7), 1, "a"), TestAppointment.AllDay(Monday.AddDays(7), 1, "b")]);
        harness.OpenAt(new TimeOnly(10, 0));
        var header = harness.Scheduler.HeaderHeight;
        var full = SchedulerGeometry.AllDayStripHeight(2);
        var scroll = harness.TimelineScrollY;

        harness.ScrollPagerTo(harness.PageStride * 1.25);
        harness.Relayout();
        var quarterTop = harness.BodyDrawnTop;
        var quarterLaidOut = harness.BodyTop;
        var quarterScroll = harness.TimelineScrollY;
        var quarterContent = harness.ContentTranslationY;

        harness.ScrollPagerTo(harness.PageStride * 2);
        harness.SettlePager();
        harness.Relayout();

        Assert.Multiple(() =>
        {
            Assert.That(quarterTop, Is.EqualTo(header + full / 4).Within(0.5));
            // Nothing is laid out again for a frame of the swipe.
            Assert.That(quarterLaidOut, Is.EqualTo(header).Within(0.5));
            Assert.That(quarterScroll, Is.EqualTo(scroll).Within(0.5));
            Assert.That(quarterContent, Is.EqualTo(-full / 4).Within(0.5));

            Assert.That(harness.BodyDrawnTop, Is.EqualTo(header + full).Within(0.5));
            Assert.That(harness.BodyTop, Is.EqualTo(header + full).Within(0.5));
            Assert.That(harness.TimelineScrollY - scroll, Is.EqualTo(full).Within(0.5));
            Assert.That(harness.ContentTranslationY, Is.Zero.Within(0.5));
        });
    }

    [Test]
    public void The_chevron_fades_below_the_day_header_on_a_swipe_and_recovers_if_it_is_cancelled()
    {
        var items = Enumerable.Range(1, 4).Select(i => TestAppointment.AllDay(Monday, 1, $"event-{i}"));
        var harness = new SchedulerHarness(Monday, items, visibleDays: 1);
        var header = harness.Scheduler.HeaderHeight;
        var chevron = harness.AllDayChevron;
        var stripHeight = SchedulerGeometry.AllDayStripHeight(3);
        var halfVisible = 1 - chevron.HeightRequest / (2 * stripHeight);

        harness.ScrollPagerTo(harness.PageStride * (1 + halfVisible));

        Assert.Multiple(() =>
        {
            Assert.That(chevron.TranslationY, Is.EqualTo(header).Within(0.01));
            Assert.That(chevron.Opacity, Is.EqualTo(0.5).Within(0.01));
            Assert.That(chevron.InputTransparent, Is.True);
        });

        harness.ScrollPagerTo(harness.PageStride * 2);

        Assert.Multiple(() =>
        {
            Assert.That(chevron.TranslationY, Is.EqualTo(header).Within(0.01));
            Assert.That(chevron.Opacity, Is.Zero);
            Assert.That(chevron.InputTransparent, Is.True);
        });

        harness.ScrollPagerTo(harness.PageStride);

        Assert.Multiple(() =>
        {
            Assert.That(harness.AllDayChevronBottom, Is.EqualTo(header + stripHeight).Within(0.01));
            Assert.That(chevron.Opacity, Is.EqualTo(1));
            Assert.That(chevron.InputTransparent, Is.False);
        });
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void The_chevron_fades_in_while_swiping_onto_a_page_with_overflow(int direction)
    {
        var items = Enumerable.Range(1, 4)
            .Select(i => TestAppointment.AllDay(Monday.AddDays(direction), 1, $"event-{i}"));
        var harness = new SchedulerHarness(Monday, items, visibleDays: 1);
        var header = harness.Scheduler.HeaderHeight;
        var chevron = harness.AllDayChevron;
        var stripHeight = SchedulerGeometry.AllDayStripHeight(3);
        var halfVisible = chevron.HeightRequest / (2 * stripHeight);

        Assert.That(chevron.IsVisible, Is.False);

        harness.ScrollPagerTo(harness.PageStride * (1 + direction * halfVisible));

        Assert.Multiple(() =>
        {
            Assert.That(chevron.IsVisible, Is.True);
            Assert.That(chevron.TranslationY, Is.EqualTo(header).Within(0.01));
            Assert.That(chevron.Opacity, Is.EqualTo(0.5).Within(0.01));
            Assert.That(chevron.InputTransparent, Is.True);
            Assert.That(harness.AllDayGutter.IsVisible, Is.False);
        });

        harness.ScrollPagerTo(harness.PageStride * (1 + direction * 0.75));

        Assert.Multiple(() =>
        {
            Assert.That(chevron.Opacity, Is.EqualTo(1));
            Assert.That(harness.AllDayChevronBottom, Is.EqualTo(header + stripHeight * 0.75).Within(0.01));
            Assert.That(chevron.InputTransparent, Is.True);
        });

        harness.ScrollPagerTo(harness.PageStride * (1 + direction));
        harness.SettlePager();

        Assert.Multiple(() =>
        {
            Assert.That(chevron.Opacity, Is.EqualTo(1));
            Assert.That(chevron.InputTransparent, Is.False);
            Assert.That(harness.AllDayGutter.IsVisible, Is.True);
        });
    }

    [Test]
    public void A_frame_of_a_swipe_moves_the_strip_without_repainting_it()
    {
        // The canvas is three pages wide. Repainting it on every frame just to move the rule beneath
        // it was most of what animating the strip cost.
        var harness = new SchedulerHarness(
            Monday,
            [TestAppointment.AllDay(Monday.AddDays(7), 1, "a"), TestAppointment.AllDay(Monday.AddDays(7), 1, "b")]);
        var full = SchedulerGeometry.AllDayStripHeight(2);

        harness.ScrollPagerTo(harness.PageStride * 1.1);
        var repaints = harness.RecordAllDayStripRepaints();

        harness.ScrollPagerTo(harness.PageStride * 1.25);
        harness.ScrollPagerTo(harness.PageStride * 1.5);

        Assert.Multiple(() =>
        {
            Assert.That(repaints.Count(nameof(IGraphicsView.Invalidate)), Is.Zero);
            Assert.That(harness.AllDayRuleY, Is.EqualTo(full / 2).Within(0.5));
        });
    }

    [Test]
    public void The_strip_shrinks_with_a_swipe_onto_a_quieter_page()
    {
        // The reverse: two lines this week, none next. The body is laid out without the strip as the
        // swipe starts, scrolled back by as much, and drawn down over the strip it has not yet
        // uncovered, so again nothing moves on screen.
        var harness = new SchedulerHarness(
            Monday,
            [TestAppointment.AllDay(Monday, 1, "a"), TestAppointment.AllDay(Monday, 1, "b")]);
        harness.OpenAt(new TimeOnly(10, 0));
        var header = harness.Scheduler.HeaderHeight;
        var full = SchedulerGeometry.AllDayStripHeight(2);
        var scroll = harness.TimelineScrollY;

        harness.ScrollPagerTo(harness.PageStride * 1.25);
        harness.Relayout();

        Assert.Multiple(() =>
        {
            Assert.That(harness.BodyTop, Is.EqualTo(header).Within(0.5));
            Assert.That(harness.BodyDrawnTop, Is.EqualTo(header + full * 3 / 4).Within(0.5));
            Assert.That(harness.TimelineScrollY, Is.EqualTo(Math.Max(0, scroll - full)).Within(0.5));
        });
    }

    [Test]
    public void The_hours_stay_where_they_are_on_screen_when_the_strip_opens_and_closes()
    {
        // The strip comes out of the body's height. Scrolling by the same amount keeps each hour at
        // the height it was on screen, with the strip covering the top of the day rather than
        // pushing it down.
        var timed = TestAppointment.At(Monday, "10:00", 1);
        var harness = new SchedulerHarness(Monday, [timed]);
        harness.OpenAt(new TimeOnly(10, 0));
        var before = harness.TimelineScrollY;

        harness.Scheduler.ItemsSource = [timed, TestAppointment.AllDay(Monday, 1)];
        harness.Dispatcher.RunPendingDispatches();
        harness.Relayout();
        var opened = harness.TimelineScrollY;

        harness.Scheduler.ItemsSource = [timed];
        harness.Dispatcher.RunPendingDispatches();
        harness.Relayout();

        Assert.Multiple(() =>
        {
            Assert.That(opened, Is.EqualTo(before + OneLineStrip).Within(0.5));
            Assert.That(harness.TimelineScrollY, Is.EqualTo(before).Within(0.5));
        });
    }

    [Test]
    public void The_strip_closes_when_the_last_all_day_appointment_goes()
    {
        var harness = new SchedulerHarness(Monday, [TestAppointment.AllDay(Monday, 1)]);

        harness.Scheduler.ItemsSource = [TestAppointment.At(Monday, "10:00", 1)];
        harness.Dispatcher.RunPendingDispatches();

        Assert.Multiple(() =>
        {
            Assert.That(harness.AllDayBars, Is.Empty);
            Assert.That(harness.HeaderStripHeight, Is.EqualTo(harness.Scheduler.HeaderHeight));
        });
    }

    [TestCase(52)]
    [TestCase(0)]
    public void Tapping_overflow_expands_the_full_strip_and_the_chevron_folds_it(double gutterWidth)
    {
        const int count = 20;
        var items = Enumerable.Range(1, count).Select(i => TestAppointment.AllDay(Monday, 1, $"event-{i}"));
        var harness = new SchedulerHarness(Monday, items, visibleDays: 1,
            configure: scheduler => scheduler.TimeGutterWidth = gutterWidth);
        var scheduler = harness.Scheduler;
        var collapsed = scheduler.HeaderHeight + SchedulerGeometry.AllDayStripHeight(3);

        Assert.Multiple(() =>
        {
            Assert.That(scheduler.IsAllDayExpanded, Is.False);
            Assert.That(harness.AllDayChevron.IsVisible, Is.True);
            Assert.That(harness.AllDayChevron.WidthRequest, Is.Positive);
            Assert.That(harness.AllDayChevronPointsUp, Is.False);
            Assert.That(harness.HeaderStripHeight, Is.EqualTo(collapsed));
            Assert.That(harness.AllDayChevronBottom, Is.EqualTo(gutterWidth > 0 ? collapsed : scheduler.HeaderHeight));
            Assert.That(harness.AllDayBars, Has.Count.EqualTo(2));
        });

        harness.TapAllDay(CentreSlot, 0, 2);

        Assert.Multiple(() =>
        {
            Assert.That(scheduler.IsAllDayExpanded, Is.True);
            Assert.That(harness.HeaderTaps, Is.Empty);
            Assert.That(harness.AppointmentTaps, Is.Empty);
            Assert.That(harness.AllDayChevronPointsUp, Is.True);
            Assert.That(harness.AllDayBars, Has.Count.EqualTo(count));
            Assert.That(harness.HeaderStripHeight,
                Is.EqualTo(scheduler.HeaderHeight + SchedulerGeometry.AllDayStripHeight(count)));
        });

        harness.TapAllDay(CentreSlot, 0, count - 1);
        Assert.That(harness.AppointmentTaps.Single().Appointment.Subject, Is.EqualTo($"event-{count}"));

        harness.TapAllDayChevron();

        Assert.Multiple(() =>
        {
            Assert.That(scheduler.IsAllDayExpanded, Is.False);
            Assert.That(harness.AllDayChevronPointsUp, Is.False);
            Assert.That(harness.HeaderStripHeight, Is.EqualTo(collapsed));
        });
    }

    [Test]
    public void The_same_point_at_the_top_of_the_all_day_gutter_expands_and_collapses()
    {
        var items = Enumerable.Range(1, 8).Select(i => TestAppointment.AllDay(Monday, 1, $"event-{i}"));
        var harness = new SchedulerHarness(Monday, items, visibleDays: 1);
        var point = new Point(harness.Scheduler.TimeGutterWidth / 2, OneLineStrip / 2);
        var collapsedChevronBottom = harness.AllDayChevronBottom;

        Assert.Multiple(() =>
        {
            Assert.That(harness.AllDayGutter.IsVisible, Is.True);
            Assert.That(harness.AllDayGutter.Margin.Top, Is.EqualTo(harness.Scheduler.HeaderHeight));
            Assert.That(harness.AllDayGutter.HeightRequest, Is.EqualTo(SchedulerGeometry.AllDayStripHeight(3)));
            Assert.That(harness.AllDayGutter.WidthRequest, Is.EqualTo(harness.Scheduler.TimeGutterWidth));
        });

        harness.TapAllDayGutter(new Point(point.X, harness.AllDayGutter.HeightRequest + 1));
        Assert.That(harness.Scheduler.IsAllDayExpanded, Is.False);

        harness.TapAllDayGutter(point);
        Assert.That(harness.Scheduler.IsAllDayExpanded, Is.True);
        Assert.That(harness.AllDayChevronBottom, Is.GreaterThan(collapsedChevronBottom));

        harness.TapAllDayGutter(point);
        Assert.That(harness.Scheduler.IsAllDayExpanded, Is.False);
        Assert.That(harness.AllDayChevronBottom, Is.EqualTo(collapsedChevronBottom));

        harness.SwipeToPage(2);
        Assert.That(harness.AllDayGutter.IsVisible, Is.False);
    }

    [Test]
    public void Expanded_height_stops_at_the_calendar_edge_and_the_chevron_remains_available_after_resize()
    {
        var items = Enumerable.Range(1, 50).Select(i => TestAppointment.AllDay(Monday, 1, $"event-{i}"));
        var harness = new SchedulerHarness(Monday, items, visibleDays: 1,
            configure: scheduler => scheduler.AllDayMaxLines = 5);
        var scheduler = harness.Scheduler;
        var collapsed = scheduler.HeaderHeight + SchedulerGeometry.AllDayStripHeight(5);
        var shortHeight = collapsed + 35;

        Assert.Multiple(() =>
        {
            Assert.That(harness.HeaderStripHeight, Is.EqualTo(collapsed));
            Assert.That(harness.AllDayChevronBottom, Is.EqualTo(collapsed));
            Assert.That(harness.AllDayBars, Has.Count.EqualTo(4));
        });

        harness.TapAllDay(CentreSlot, 0, 4);
        harness.Relayout();

        Assert.Multiple(() =>
        {
            Assert.That(scheduler.IsAllDayExpanded, Is.True);
            Assert.That(harness.HeaderStripHeight, Is.EqualTo(SchedulerHarness.ViewHeight));
            Assert.That(harness.BodyDrawnTop, Is.EqualTo(SchedulerHarness.ViewHeight));
            Assert.That(harness.AllDayChevronBottom, Is.EqualTo(SchedulerHarness.ViewHeight));
        });

        harness.Relayout(shortHeight);
        harness.TapAllDay(CentreSlot, 0, 49);

        Assert.Multiple(() =>
        {
            Assert.That(harness.HeaderStripHeight, Is.EqualTo(shortHeight));
            Assert.That(harness.AllDayChevronBottom, Is.EqualTo(shortHeight));
            Assert.That(harness.AppointmentTaps, Is.Empty);
            Assert.That(harness.HeaderTaps, Is.Empty);
        });

        harness.Relayout(scheduler.HeaderHeight + 8);

        Assert.Multiple(() =>
        {
            Assert.That(harness.AllDayChevronBottom, Is.EqualTo(scheduler.HeaderHeight));
            Assert.That(harness.AllDayChevron.Opacity, Is.EqualTo(1));
            Assert.That(harness.AllDayChevron.InputTransparent, Is.False);
        });

        harness.TapAllDayChevron();
        harness.Relayout(shortHeight);

        Assert.Multiple(() =>
        {
            Assert.That(scheduler.IsAllDayExpanded, Is.False);
            Assert.That(harness.BodyDrawnTop, Is.EqualTo(collapsed));
            Assert.That(harness.AllDayChevronBottom, Is.EqualTo(collapsed));
            Assert.That(harness.AllDayBars, Has.Count.EqualTo(4));
        });
    }

    [Test]
    public void Expanding_retries_the_scroll_compensation_if_the_platform_still_has_the_old_viewport()
    {
        var items = Enumerable.Range(1, 20).Select(i => TestAppointment.AllDay(Monday, 1, $"event-{i}"));
        var harness = new SchedulerHarness(Monday, items, visibleDays: 1);
        harness.OpenAt(new TimeOnly(10, 0));
        var offset = harness.TimelineScrollY;
        var hourGridTop = harness.HourGridDrawnTop;
        var stripGrowth = SchedulerGeometry.AllDayStripHeight(20) - SchedulerGeometry.AllDayStripHeight(3);

        harness.DeferVerticalScrollRequests = true;
        harness.TapAllDayChevron();
        harness.Relayout();

        Assert.That(harness.LastVerticalScrollRequest, Is.EqualTo(offset + stripGrowth).Within(0.5));
        Assert.That(harness.TimelineScrollY, Is.EqualTo(offset).Within(0.5));
        Assert.That(harness.HourGridDrawnTop, Is.EqualTo(hourGridTop).Within(0.5));

        harness.ScrollVerticallyTo(offset + 25);
        Assert.That(harness.HourGridDrawnTop, Is.EqualTo(hourGridTop).Within(0.5));
        harness.DeferVerticalScrollRequests = false;
        harness.FireVerticalScrollRetryTimer();

        Assert.That(harness.TimelineScrollY, Is.EqualTo(offset + stripGrowth).Within(0.5));
        Assert.That(harness.HourGridDrawnTop, Is.EqualTo(hourGridTop).Within(0.5));
    }

    [Test]
    public void Expansion_survives_swiping_through_sparse_and_empty_days()
    {
        var items = new[]
        {
            TestAppointment.AllDay(Monday, 1, "a"),
            TestAppointment.AllDay(Monday, 1, "b"),
            TestAppointment.AllDay(Monday, 1, "c"),
            TestAppointment.AllDay(Monday, 1, "d"),
            TestAppointment.AllDay(Monday.AddDays(1), 1, "e")
        };
        var harness = new SchedulerHarness(Monday, items, visibleDays: 1);
        var scheduler = harness.Scheduler;
        harness.TapAllDayChevron();

        harness.SwipeToPage(2);
        Assert.Multiple(() =>
        {
            Assert.That(scheduler.IsAllDayExpanded, Is.True);
            Assert.That(harness.AllDayChevron.IsVisible, Is.False);
            Assert.That(harness.HeaderStripHeight, Is.EqualTo(scheduler.HeaderHeight + OneLineStrip));
        });

        harness.SwipeToPage(2);
        Assert.Multiple(() =>
        {
            Assert.That(scheduler.IsAllDayExpanded, Is.True);
            Assert.That(harness.AllDayChevron.IsVisible, Is.False);
            Assert.That(harness.HeaderStripHeight, Is.EqualTo(scheduler.HeaderHeight));
        });

        harness.SwipeToPage(0);
        harness.SwipeToPage(0);
        Assert.Multiple(() =>
        {
            Assert.That(scheduler.IsAllDayExpanded, Is.True);
            Assert.That(harness.AllDayChevron.IsVisible, Is.True);
            Assert.That(harness.AllDayChevronPointsUp, Is.True);
            Assert.That(harness.HeaderStripHeight,
                Is.EqualTo(scheduler.HeaderHeight + SchedulerGeometry.AllDayStripHeight(4)));
        });
    }

    [Test]
    public void The_host_can_set_the_collapsed_limit_and_expand_or_collapse_the_strip()
    {
        var items = Enumerable.Range(1, 3).Select(i => TestAppointment.AllDay(Monday, 1, $"event-{i}"));
        var harness = new SchedulerHarness(Monday, items, visibleDays: 1,
            configure: scheduler => scheduler.AllDayMaxLines = 2);
        var scheduler = harness.Scheduler;

        Assert.That(harness.AllDayBars, Has.Count.EqualTo(1));
        scheduler.IsAllDayExpanded = true;
        Assert.That(harness.AllDayBars, Has.Count.EqualTo(3));

        scheduler.AllDayMaxLines = 0;
        Assert.That(harness.AllDayBars, Has.Count.EqualTo(3));

        scheduler.IsAllDayExpanded = false;
        Assert.Multiple(() =>
        {
            Assert.That(scheduler.AllDayMaxLines, Is.EqualTo(1));
            Assert.That(harness.HeaderStripHeight, Is.EqualTo(scheduler.HeaderHeight + OneLineStrip));
            Assert.That(harness.AllDayBars, Is.Empty);
        });

        harness.TapAllDay(CentreSlot, 0, 0);
        Assert.That(scheduler.IsAllDayExpanded, Is.True);
    }

    [Test]
    public void Tapping_a_bar_reports_the_appointment_and_not_the_day()
    {
        var holiday = TestAppointment.AllDay(Monday.AddDays(1), 2, "holiday");
        var harness = new SchedulerHarness(Monday, [holiday]);

        harness.TapAllDay(CentreSlot, 2, 0);

        Assert.Multiple(() =>
        {
            Assert.That(harness.AppointmentTaps.Single().Appointment, Is.SameAs(holiday));
            Assert.That(harness.HeaderTaps, Is.Empty);
        });
    }

    [Test]
    public void Tapping_the_strip_beside_a_bar_reports_that_day()
    {
        var harness = new SchedulerHarness(Monday, [TestAppointment.AllDay(Monday.AddDays(1), 1)]);

        harness.TapAllDay(CentreSlot, 4, 0);

        Assert.Multiple(() =>
        {
            Assert.That(harness.AppointmentTaps, Is.Empty);
            Assert.That(harness.HeaderTaps.Single().Date.WallClock, Is.EqualTo(Monday.AddDays(4)));
        });
    }

    [Test]
    public void Tapping_the_day_name_above_a_bar_still_reports_the_day()
    {
        var harness = new SchedulerHarness(Monday, [TestAppointment.AllDay(Monday, 7)]);

        harness.TapHeader(CentreSlot, 3);

        Assert.Multiple(() =>
        {
            Assert.That(harness.AppointmentTaps, Is.Empty);
            Assert.That(harness.HeaderTaps.Single().Date.WallClock, Is.EqualTo(Monday.AddDays(3)));
        });
    }

    [Test]
    public void A_bar_on_the_grid_cannot_be_pressed_as_an_appointment()
    {
        // A tap at midday on its day reaches the empty cell, not the all-day appointment, which is
        // not on the grid at all.
        var harness = new SchedulerHarness(Monday, [TestAppointment.AllDay(Monday.AddDays(2), 1)]);

        harness.Tap(harness.PageStride * CentreSlot + harness.PageStride / 7 * 2.5, harness.GutterYAt(TimeSpan.FromHours(12)));

        Assert.Multiple(() =>
        {
            Assert.That(harness.AppointmentTaps, Is.Empty);
            Assert.That(harness.CellTaps, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void Bars_travel_with_their_week_when_it_is_swiped()
    {
        var harness = new SchedulerHarness(
            Monday,
            [TestAppointment.AllDay(Monday, 1, "this"), TestAppointment.AllDay(Monday.AddDays(7), 1, "next")]);

        harness.SwipeToPage(2);

        var centre = harness.AllDayBars
            .Where(bar => harness.BoundsOf(bar).X >= harness.PageStride && harness.BoundsOf(bar).X < 2 * harness.PageStride)
            .Select(bar => ((ISchedulerAppointment)bar.BindingContext).Subject);

        Assert.Multiple(() =>
        {
            Assert.That(centre, Is.EqualTo(new[] { "next" }));
            Assert.That(harness.OrphanedAppointments, Is.Empty);
        });
    }

    [Test]
    public void A_bar_cut_by_the_page_says_which_way_the_appointment_continues()
    {
        // Tuesday to Thursday in a one-day view: on Wednesday the bar looks exactly like a one-day
        // appointment unless the template is told it was cut at both ends.
        var tuesday = Monday.AddDays(1);
        var harness = new SchedulerHarness(tuesday.AddDays(1), [TestAppointment.AllDay(tuesday, 3, "trip")], visibleDays: 1);

        var middle = harness.AllDayBars.Single(bar => harness.BoundsOf(bar).X >= CentreSlot * harness.PageStride
            && harness.BoundsOf(bar).X < (CentreSlot + 1) * harness.PageStride);
        var bars = harness.AllDayBars.ToDictionary(bar => (int)(harness.BoundsOf(bar).X / harness.PageStride));

        Assert.Multiple(() =>
        {
            Assert.That(Continues(bars[0]), Is.EqualTo((false, true)), "Tuesday");
            Assert.That(Continues(middle), Is.EqualTo((true, true)), "Wednesday");
            Assert.That(Continues(bars[2]), Is.EqualTo((true, false)), "Thursday");
            // Set before the binding context, so a template that only reads on rebinding is right too.
            Assert.That(middle.ContinuesSeenOnBind, Is.EqualTo((true, true)));
        });

        static (bool, bool) Continues(View view) =>
            (SchedulerView.GetContinuesBefore(view), SchedulerView.GetContinuesAfter(view));
    }

    [Test]
    public void A_bar_inside_the_page_continues_neither_way()
    {
        var harness = new SchedulerHarness(Monday, [TestAppointment.AllDay(Monday.AddDays(1), 2)]);
        var bar = harness.AllDayBars.Single(view => (int)(harness.BoundsOf(view).X / harness.PageStride) == CentreSlot);

        Assert.That(
            (SchedulerView.GetContinuesBefore(bar), SchedulerView.GetContinuesAfter(bar)),
            Is.EqualTo((false, false)));
    }

    [Test]
    public void Refreshing_with_equivalent_data_keeps_each_bar_on_its_view()
    {
        TestAppointment[] Items() =>
        [
            TestAppointment.AllDay(Monday, 2, "a"),
            TestAppointment.AllDay(Monday.AddDays(3), 1, "b")
        ];

        var harness = new SchedulerHarness(Monday, Items());
        var before = harness.AllDayBars.ToDictionary(bar => ((ISchedulerAppointment)bar.BindingContext).Subject!);

        harness.Scheduler.ItemsSource = Items();
        harness.Dispatcher.RunPendingDispatches();

        var after = harness.AllDayBars.ToDictionary(bar => ((ISchedulerAppointment)bar.BindingContext).Subject!);

        Assert.Multiple(() =>
        {
            Assert.That(after["a"], Is.SameAs(before["a"]));
            Assert.That(after["b"], Is.SameAs(before["b"]));
        });
    }

    [Test]
    public void Leaving_the_timeline_takes_the_bars_and_the_strip_with_it()
    {
        var harness = new SchedulerHarness(Monday, [TestAppointment.AllDay(Monday, 1)]);

        harness.Scheduler.ViewMode = SchedulerViewMode.Month;

        Assert.Multiple(() =>
        {
            Assert.That(harness.AllDayBars, Is.Empty);
            Assert.That(harness.HeaderStripHeight, Is.EqualTo(harness.Scheduler.HeaderHeight));
            Assert.That(harness.OrphanedAppointments, Is.Empty);
        });
    }

    [Test]
    public void An_all_day_appointment_is_described_by_its_dates()
    {
        var harness = new SchedulerHarness(Monday, [TestAppointment.AllDay(Monday, 3, "holiday")]);
        var culture = System.Globalization.CultureInfo.CurrentUICulture;

        Assert.That(
            SchedulerHarness.DescriptionOf(harness.AllDayBars.Single()),
            Is.EqualTo($"holiday, {Monday.ToString("D", culture)} - {Monday.AddDays(2).ToString("D", culture)}"));
    }

    [Test]
    public void A_month_draws_every_piece_of_a_bar_that_crosses_a_week()
    {
        // Saturday to Tuesday crosses from one row to the next: two pieces of one appointment on one
        // page. Matched by key alone, reconciliation would treat the second as a duplicate and drop it.
        var weekend = TestAppointment.AllDay(Monday.AddDays(5), 4, "long weekend");
        var harness = new SchedulerHarness(Monday, [weekend], viewMode: SchedulerViewMode.Month);

        Assert.Multiple(() =>
        {
            Assert.That(harness.CentrePageAppointments, Has.Count.EqualTo(2));
            Assert.That(harness.OrphanedAppointments, Is.Empty);
        });

        AssertRefreshRebindsNothing(harness, [weekend]);
    }

    /// <summary>
    /// Hands the same instances over again and checks that no view was unbound and bound back.
    /// </summary>
    /// <remarks>
    /// Counting or identifying views cannot see a piece matched wrongly: the duplicate goes back to
    /// the pool and is rented straight out again, so the same views come back. The round trip is what
    /// shows — it clears the binding and sets it again, a repaint for nothing.
    /// </remarks>
    private static void AssertRefreshRebindsNothing(SchedulerHarness harness, ISchedulerAppointment[] items)
    {
        var before = harness.VisibleAppointments.ToDictionary(view => view, view => view.BindingChanges);

        harness.Scheduler.ItemsSource = items;
        harness.Dispatcher.RunPendingDispatches();

        Assert.That(
            harness.VisibleAppointments.Select(view => view.BindingChanges - before.GetValueOrDefault(view)),
            Has.All.Zero);
    }

    [Test]
    public void An_agenda_lists_a_multi_day_appointment_on_each_of_its_days()
    {
        var holiday = TestAppointment.AllDay(Monday, 3, "holiday");
        var harness = new SchedulerHarness(Monday, [holiday], viewMode: SchedulerViewMode.Agenda);

        Assert.Multiple(() =>
        {
            Assert.That(harness.VisibleAppointments, Has.Count.EqualTo(3));
            Assert.That(harness.VisibleAppointments.Select(v => harness.BoundsOf(v).Y).Distinct().Count(), Is.EqualTo(3));
            Assert.That(harness.OrphanedAppointments, Is.Empty);
        });

        AssertRefreshRebindsNothing(harness, [holiday]);
    }
}
