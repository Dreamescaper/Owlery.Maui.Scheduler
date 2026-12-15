namespace Owlery.Maui.Scheduler.Tests;

/// <summary>
/// A host that pages with its own buttons can turn the user's sideways swipe off, and every path that
/// hands the pager back to the user afterwards must respect that.
/// </summary>
[TestFixture]
public class SwipePagingTests
{
    private static readonly DateTime Monday = new(2026, 8, 24);
    private const int CentreSlot = 1;

    [Test]
    public void Swiping_is_on_by_default()
    {
        var harness = new SchedulerHarness(Monday);

        Assert.That(harness.PagerAcceptsSwipes, Is.True);
    }

    [TestCase(SchedulerViewMode.Timeline)]
    [TestCase(SchedulerViewMode.Month)]
    public void Turned_off_before_the_view_is_shown_the_pager_takes_no_swipe(SchedulerViewMode mode)
    {
        var harness = new SchedulerHarness(Monday, viewMode: mode, configure: view => view.AllowSwipePaging = false);

        Assert.That(harness.PagerAcceptsSwipes, Is.False);
    }

    [Test]
    public void Turning_it_off_and_on_again_takes_effect_at_once()
    {
        var harness = new SchedulerHarness(Monday);

        harness.Scheduler.AllowSwipePaging = false;
        Assert.That(harness.PagerAcceptsSwipes, Is.False, "off");

        harness.Scheduler.AllowSwipePaging = true;
        Assert.That(harness.PagerAcceptsSwipes, Is.True, "on again");
    }

    [Test]
    public void The_host_still_moves_the_period_and_the_pager_stays_off_afterwards()
    {
        var harness = new SchedulerHarness(Monday);
        harness.Scheduler.AllowSwipePaging = false;
        harness.PagerScrolls.Clear();

        harness.Scheduler.DisplayDate = Monday.AddDays(7);

        Assert.Multiple(() =>
        {
            Assert.That(harness.Scheduler.DisplayDate, Is.EqualTo(Monday.AddDays(7)));
            Assert.That(harness.PagerScrolls.Last(), Is.EqualTo((SchedulerHarness.PageWidth, true)), "slid onto the week");
            Assert.That(harness.PagerAcceptsSwipes, Is.False, "settled");
        });
    }

    [Test]
    public void Turned_off_mid_slide_the_pager_is_not_handed_back_when_the_slide_ends()
    {
        var harness = new SchedulerHarness(Monday);
        harness.DeferPagerScrolls = true;

        harness.Scheduler.DisplayDate = Monday.AddDays(21);
        harness.Scheduler.AllowSwipePaging = false;
        harness.CompletePendingScrolls();

        Assert.That(harness.PagerAcceptsSwipes, Is.False);
    }

    [Test]
    public void Turned_on_mid_slide_the_pager_still_waits_for_the_slide_to_end()
    {
        var harness = new SchedulerHarness(Monday, configure: view => view.AllowSwipePaging = false);
        harness.DeferPagerScrolls = true;

        harness.Scheduler.DisplayDate = Monday.AddDays(21);
        harness.Scheduler.AllowSwipePaging = true;

        Assert.That(harness.PagerAcceptsSwipes, Is.False, "mid-slide");

        harness.CompletePendingScrolls();

        Assert.That(harness.PagerAcceptsSwipes, Is.True, "settled");
    }

    [Test]
    public void A_drag_still_pages_against_an_edge_and_does_not_hand_swipes_back_when_dropped()
    {
        var harness = new SchedulerHarness(Monday,
            [TestAppointment.At(Monday.AddDays(2), "10:00", 1, "session")],
            configure: view => view.AllowSwipePaging = false);

        var grab = harness.PointAt(CentreSlot, 2, TimeSpan.Parse("10:30"));
        harness.BeginDrag(grab);
        harness.DragTo(harness.TrailingEdge(grab.Y));
        harness.FireEdgePagingTimer();
        harness.Release(harness.PointAt(CentreSlot, 2, TimeSpan.Parse("10:30")));

        Assert.Multiple(() =>
        {
            Assert.That(harness.Scheduler.DisplayDate, Is.EqualTo(Monday.AddDays(7)), "paged during the drag");
            Assert.That(harness.Drops, Has.Count.EqualTo(1), "dropped");
            Assert.That(harness.PagerAcceptsSwipes, Is.False, "after the drop");
        });
    }

    [Test]
    public void Switching_between_month_and_timeline_keeps_it_off()
    {
        var harness = new SchedulerHarness(Monday, configure: view => view.AllowSwipePaging = false);

        harness.Scheduler.ViewMode = SchedulerViewMode.Month;
        Assert.That(harness.PagerAcceptsSwipes, Is.False, "month");

        harness.Scheduler.ViewMode = SchedulerViewMode.Timeline;
        Assert.That(harness.PagerAcceptsSwipes, Is.False, "timeline");
    }
}
