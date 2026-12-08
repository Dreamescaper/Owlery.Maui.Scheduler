namespace Owlery.Maui.Scheduler.Tests;

/// <summary>
/// A drop target is resolved only while the pager is at rest on the centre page. A drag that never
/// saw it at rest has no target, and releasing it reports nothing (DND-47).
/// </summary>
[TestFixture]
public class DropWithoutTargetTests
{
    private static readonly DateTime Monday = new(2026, 8, 24);
    private const int CentreSlot = 1;

    // A few pixels off the centre page: further than the pager may be and still count as at rest.
    private const double OffRest = 3;

    private static SchedulerHarness Loaded() => new(Monday, [TestAppointment.At(Monday.AddDays(2), "10:00", 1, "session")]);

    private static Point Grab(SchedulerHarness harness) => harness.PointAt(CentreSlot, 2, TimeSpan.Parse("10:30"));

    private static void DragDown(SchedulerHarness harness, Point grab, double by)
    {
        var target = new Point(grab.X, grab.Y + by);

        harness.BeginDrag(grab);
        harness.DragTo(target);
        harness.Release(target);
    }

    [Test]
    public void A_drag_that_never_resolved_a_target_reports_no_drop()
    {
        var harness = Loaded();
        harness.ScrollPagerTo(harness.PageStride + OffRest);

        DragDown(harness, Grab(harness), 100);

        Assert.That(harness.Drops, Is.Empty, "with no target there is no date to report; reporting one sent the host 0001-01-01");
    }

    [Test]
    public void A_drag_that_never_resolved_a_target_does_not_repeat_the_previous_drop()
    {
        var harness = Loaded();
        var grab = Grab(harness);

        DragDown(harness, grab, 100);
        var first = harness.Drops.Single().DropStart;

        harness.ScrollPagerTo(harness.PageStride + OffRest);
        DragDown(harness, grab, 200);

        Assert.That(
            harness.Drops.Select(d => d.DropStart),
            Is.EqualTo(new[] { first }),
            "the second drag resolved nothing, so it must not report the first one's time again");
    }

    [Test]
    public void A_drag_without_a_target_leaves_nothing_stranded()
    {
        var harness = Loaded();
        harness.ScrollPagerTo(harness.PageStride + OffRest);

        DragDown(harness, Grab(harness), 100);

        Assert.Multiple(() =>
        {
            Assert.That(harness.OrphanedAppointments, Is.Empty);
            Assert.That(harness.CentrePageAppointments, Has.Count.EqualTo(1));
        });
    }
}
