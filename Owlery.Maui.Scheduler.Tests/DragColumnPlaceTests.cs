namespace Owlery.Maui.Scheduler.Tests;

/// <summary>
/// A dragged appointment that shares its day keeps its place across the column (DND-46).
/// </summary>
/// <remarks>
/// Two appointments at the same time sit side by side, each across part of the column. The one on
/// the right is the case that went wrong: its follower jumped to the column's left edge, and in a week
/// its left edge, past the middle of the day, resolved to the next day before it had moved at all.
/// </remarks>
[TestFixture]
public class DragColumnPlaceTests
{
    private static readonly DateTime Monday = new(2026, 8, 24);

    private static SchedulerHarness SideBySide(int visibleDays, DateTime day) => new(
        day,
        [
            TestAppointment.At(day, "10:00", 1, "left"),
            TestAppointment.At(day, "10:00", 1, "right"),
        ],
        visibleDays);

    /// <summary>The centre of whichever of the two is drawn further right, in surface coordinates.</summary>
    private static (TestAppointmentView View, Point Centre) RightHand(SchedulerHarness harness)
    {
        var view = harness.CentrePageAppointments.OrderBy(v => harness.BoundsOf(v).X).Last();
        var bounds = harness.BoundsOf(view);
        return (view, new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
    }

    [Test]
    public void A_drop_where_it_was_picked_up_keeps_its_day()
    {
        var wednesday = Monday.AddDays(2);
        var harness = SideBySide(7, wednesday);
        var (_, centre) = RightHand(harness);

        harness.LongPressDrag(centre.X, centre.Y, centre.X, centre.Y);

        Assert.That(harness.Drops.Single().DropStart.WallClock, Is.EqualTo(wednesday.AddHours(10)));
    }

    [Test]
    public void The_follower_stays_where_the_appointment_was_across_its_day()
    {
        var harness = SideBySide(1, Monday);
        var (view, centre) = RightHand(harness);
        var pageX = harness.BoundsOf(view).X - harness.PageStride;

        harness.BeginDrag(centre);
        harness.DragTo(new Point(centre.X, centre.Y + harness.Scheduler.HourHeight));

        Assert.That(
            harness.DraggedAppointmentBounds.X,
            Is.EqualTo(SchedulerHarness.GutterWidth + pageX).Within(0.5));
    }

    [Test]
    public void Moved_to_another_day_it_takes_the_same_place_across_that_one()
    {
        var wednesday = Monday.AddDays(2);
        var harness = SideBySide(7, wednesday);
        var (view, centre) = RightHand(harness);
        var acrossItsDay = harness.BoundsOf(view).X - harness.PageStride - 2 * harness.ColumnWidth;

        harness.BeginDrag(centre);
        harness.DragTo(new Point(centre.X + 2 * harness.ColumnWidth, centre.Y));

        Assert.That(
            harness.DraggedAppointmentBounds.X,
            Is.EqualTo(SchedulerHarness.GutterWidth + 4 * harness.ColumnWidth + acrossItsDay).Within(0.5));
    }
}
