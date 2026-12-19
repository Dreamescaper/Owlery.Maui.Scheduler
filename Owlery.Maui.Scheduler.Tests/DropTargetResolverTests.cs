using Owlery.Maui.Scheduler.Internal;

namespace Owlery.Maui.Scheduler.Tests;

[TestFixture]
public class DropTargetResolverTests
{
    private static readonly DateOnly Monday = new(2026, 8, 24);
    private const double PageWidth = 350;
    private const double PageOffset = PageWidth;

    private static SchedulerGeometry Geometry(int visibleDays = 7) => new()
    {
        ViewportWidth = PageWidth,
        VisibleDays = visibleDays,
        HourHeight = 50,
        StartHour = 8,
        EndHour = 23
    };

    private static DropTarget Resolve(
        SchedulerGeometry geometry,
        double x,
        double y,
        double appointmentHeight = 50,
        int snapMinutes = 15) =>
        DropTargetResolver.Resolve(
            geometry, Monday, new Point(x, y), Point.Zero, PageOffset, appointmentHeight, snapMinutes);

    [Test]
    public void Resolves_the_column_the_appointment_would_sit_in()
    {
        var geometry = Geometry();
        var target = Resolve(geometry, PageOffset + (2 * geometry.DayWidth), 0);

        Assert.Multiple(() =>
        {
            Assert.That(target.DayIndex, Is.EqualTo(2));
            Assert.That(target.Start.Date, Is.EqualTo(Monday.AddDays(2).ToDateTime(TimeOnly.MinValue)));
        });
    }

    [Test]
    public void Rounds_to_the_nearest_boundary_rather_than_the_containing_one()
    {
        // Cell selection rounds down; a drop rounds to the nearest, so the appointment does not trail
        // behind the finger. 10:53 is nearer 11:00 than 10:45.
        var geometry = Geometry();
        var target = Resolve(geometry, PageOffset, geometry.YFromMinutes((10 * 60) + 53));

        Assert.That(target.Start.TimeOfDay, Is.EqualTo(TimeSpan.FromHours(11)));
    }

    [Test]
    public void Never_starts_before_the_window_opens()
    {
        var geometry = Geometry();
        var target = Resolve(geometry, PageOffset, -500);

        Assert.That(target.SnappedMinutes, Is.EqualTo(geometry.WindowStartMinutes));
    }

    [Test]
    public void Keeps_the_whole_appointment_inside_the_window()
    {
        // A two-hour appointment cannot start at 22:00 in a window that closes at 23:00.
        var geometry = Geometry();
        var target = Resolve(geometry, PageOffset, 100000, appointmentHeight: 100);

        Assert.That(target.Start.TimeOfDay, Is.EqualTo(TimeSpan.FromHours(21)));
    }

    [Test]
    public void The_column_is_bounded_by_the_page_not_by_a_week()
    {
        var geometry = Geometry(visibleDays: 3);
        var target = Resolve(geometry, PageOffset + (10 * geometry.DayWidth), 0);

        Assert.That(target.DayIndex, Is.EqualTo(2));
    }

    [Test]
    public void The_grabbed_point_stays_under_the_finger()
    {
        // Grabbing an appointment half a column in should not shift it half a column when dropped.
        var geometry = Geometry();
        var grab = new Point(geometry.DayWidth / 2, 0);

        var target = DropTargetResolver.Resolve(
            geometry,
            Monday,
            new Point(PageOffset + (3 * geometry.DayWidth) + (geometry.DayWidth / 2), 0),
            grab,
            PageOffset,
            50,
            15);

        Assert.That(target.DayIndex, Is.EqualTo(3));
    }

    [Test]
    public void The_day_is_the_column_the_appointment_lines_up_with_not_the_nearest_to_its_left_edge()
    {
        // An appointment sharing Wednesday from 60% of the way across: its left edge is nearer
        // Thursday's column, and it is still on Wednesday.
        var geometry = Geometry();
        var target = DropTargetResolver.Resolve(
            geometry, Monday, new Point(PageOffset + (2.6 * geometry.DayWidth), 0), Point.Zero, PageOffset, 50, 15, 0.6);

        Assert.That(target.DayIndex, Is.EqualTo(2));
    }

    [Test]
    public void Keeps_its_place_across_the_column()
    {
        var geometry = Geometry();
        var target = DropTargetResolver.Resolve(
            geometry, Monday, new Point(PageOffset + (4.6 * geometry.DayWidth), 0), Point.Zero, PageOffset, 50, 15, 0.6);

        Assert.That(target.XWithinPage(geometry), Is.EqualTo(4.6 * geometry.DayWidth).Within(1e-9));
    }

    [TestCase(0.0, 0.0)]
    [TestCase(1.0, 0.0)]
    [TestCase(2.25, 0.25)]
    [TestCase(6.5, 0.5)]
    public void A_left_edge_is_measured_across_its_own_column(double columns, double expected)
    {
        var geometry = Geometry();

        Assert.That(
            DropTargetResolver.ColumnFraction(geometry, columns * geometry.DayWidth),
            Is.EqualTo(expected).Within(1e-9));
    }

    [TestCase(0, -1)]
    [TestCase(10, -1)]
    [TestCase(PageWidth / 2, 0)]
    [TestCase(PageWidth - 10, 1)]
    [TestCase(PageWidth, 1)]
    public void Edge_zones_are_measured_from_the_visible_page(double xInPage, int expected)
    {
        var geometry = Geometry();

        Assert.That(
            EdgePagingDetector.DirectionFor(geometry, new Point(PageOffset + xInPage, 0)),
            Is.EqualTo(expected));
    }

    // A finger that has reached a zone may come back up to ReleaseDp without cancelling the countdown;
    // further back it is cancelled, and without a countdown the same places are outside any zone.
    [TestCase(PageWidth - EdgePagingDetector.ZoneDp - 10, 1, 1)]
    [TestCase(PageWidth - EdgePagingDetector.ReleaseDp - 10, 1, 0)]
    [TestCase(PageWidth - EdgePagingDetector.ZoneDp - 10, 0, 0)]
    [TestCase(EdgePagingDetector.ZoneDp + 10, -1, -1)]
    [TestCase(EdgePagingDetector.ReleaseDp + 10, -1, 0)]
    [TestCase(EdgePagingDetector.ZoneDp + 10, 0, 0)]
    public void A_countdown_survives_a_finger_wobbling_back_from_the_edge(double xInPage, int current, int expected)
    {
        var geometry = Geometry();

        Assert.That(
            EdgePagingDetector.DirectionFor(geometry, new Point(PageOffset + xInPage, 0), grabOffsetX: 0, appointmentWidth: 0, current),
            Is.EqualTo(expected));
    }

    [Test]
    public void A_wide_appointment_pushed_past_the_edge_pages_before_the_finger_reaches_it()
    {
        var geometry = Geometry();
        const double width = 200;
        const double grab = 100;

        // The finger is well inside the page, but the appointment's right edge is past it by the margin.
        var xInPage = PageWidth - (width - grab) + EdgePagingDetector.OverflowDp;
        Assert.That(xInPage, Is.LessThan(PageWidth - EdgePagingDetector.ZoneDp));

        Assert.That(
            EdgePagingDetector.DirectionFor(geometry, new Point(PageOffset + xInPage, 0), grab, width, current: 0),
            Is.EqualTo(1));
    }

    [Test]
    public void An_appointment_flush_with_the_last_column_does_not_page()
    {
        var geometry = Geometry();
        var width = geometry.DayWidth;
        var grab = width / 2;

        // Dropped on the last column: its right edge on the page edge, the finger in its middle.
        var xInPage = PageWidth - width + grab;

        Assert.That(
            EdgePagingDetector.DirectionFor(geometry, new Point(PageOffset + xInPage, 0), grab, width, current: 0),
            Is.EqualTo(xInPage >= PageWidth - EdgePagingDetector.ZoneDp ? 1 : 0),
            "only the finger zone, as before, can start a countdown there");
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void In_a_day_view_a_page_wide_appointment_nudged_past_an_edge_does_not_page(int side)
    {
        var geometry = Geometry(visibleDays: 1);
        const double grab = PageWidth / 2;

        // The finger in the middle of the page, the appointment pushed past an edge by twice the margin.
        var xInPage = grab + side * 2 * EdgePagingDetector.OverflowDp;

        Assert.That(
            EdgePagingDetector.DirectionFor(geometry, new Point(PageOffset + xInPage, 0), grab, PageWidth, current: 0),
            Is.EqualTo(0));
    }

    [Test]
    public void In_a_day_view_the_finger_at_the_edge_still_pages()
    {
        var geometry = Geometry(visibleDays: 1);
        const double grab = PageWidth / 2;
        var xInPage = PageWidth - EdgePagingDetector.ZoneDp / 2;

        Assert.That(
            EdgePagingDetector.DirectionFor(geometry, new Point(PageOffset + xInPage, 0), grab, PageWidth, current: 0),
            Is.EqualTo(1));
    }

    [Test]
    public void No_edge_is_detected_before_the_control_has_a_width()
    {
        Assert.That(EdgePagingDetector.DirectionFor(new SchedulerGeometry(), new Point(0, 0)), Is.EqualTo(0));
    }
}
