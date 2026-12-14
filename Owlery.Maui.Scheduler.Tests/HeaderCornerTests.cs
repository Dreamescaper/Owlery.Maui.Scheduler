namespace Owlery.Maui.Scheduler.Tests;

/// <summary>
/// The corner above the hour gutter is the host's: empty unless it puts a view there, and only the
/// timeline has one.
/// </summary>
[TestFixture]
public class HeaderCornerTests
{
    private static readonly DateTime Monday = new(2026, 8, 24);

    [Test]
    public void The_corner_is_empty_by_default()
    {
        var harness = new SchedulerHarness(Monday, [], configure: view => view.TimeZone = TimeZoneInfo.Utc);

        Assert.Multiple(() =>
        {
            Assert.That(harness.HeaderCornerContent, Is.Null);
            Assert.That(harness.LabelTexts, Has.None.StartsWith("GMT"), "no zone offset of its own");
        });
    }

    [Test]
    public void The_host_s_view_is_shown_in_the_corner()
    {
        var corner = new Label { Text = "UTC" };

        var harness = new SchedulerHarness(Monday, [], configure: view => view.HeaderCorner = corner);

        Assert.That(harness.HeaderCornerContent, Is.SameAs(corner));
    }

    [Test]
    public void Changing_the_view_replaces_it_and_clearing_it_empties_the_corner()
    {
        var harness = new SchedulerHarness(Monday, []);
        var first = new Label { Text = "first" };
        var second = new Label { Text = "second" };

        harness.Scheduler.HeaderCorner = first;
        harness.Scheduler.HeaderCorner = second;

        Assert.Multiple(() =>
        {
            Assert.That(harness.HeaderCornerContent, Is.SameAs(second), "replaced");
            Assert.That(first.Parent, Is.Null, "the first one let go");
        });

        harness.Scheduler.HeaderCorner = null;

        Assert.That(harness.HeaderCornerContent, Is.Null, "cleared");
    }

    [TestCase(SchedulerViewMode.Month)]
    [TestCase(SchedulerViewMode.Agenda)]
    public void A_view_without_a_corner_leaves_it_out_and_the_timeline_brings_it_back(SchedulerViewMode mode)
    {
        var corner = new Label { Text = "UTC" };
        var harness = new SchedulerHarness(Monday, [], configure: view => view.HeaderCorner = corner);

        harness.Scheduler.ViewMode = mode;
        Assert.That(harness.HeaderCornerContent, Is.Null, mode.ToString());

        harness.Scheduler.ViewMode = SchedulerViewMode.Timeline;
        Assert.That(harness.HeaderCornerContent, Is.SameAs(corner), "timeline again");
    }

    [Test]
    public void Set_while_another_view_is_shown_it_waits_for_the_timeline()
    {
        var corner = new Label { Text = "UTC" };
        var harness = new SchedulerHarness(Monday, [], viewMode: SchedulerViewMode.Month);

        harness.Scheduler.HeaderCorner = corner;
        Assert.That(harness.HeaderCornerContent, Is.Null, "month");

        harness.Scheduler.ViewMode = SchedulerViewMode.Timeline;
        Assert.That(harness.HeaderCornerContent, Is.SameAs(corner), "timeline");
    }
}
