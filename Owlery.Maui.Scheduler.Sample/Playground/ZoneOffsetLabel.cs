namespace Owlery.Maui.Scheduler.Sample.Playground;

/// <summary>
/// The scheduler's zone as an offset ("GMT+1"), kept in step with <see cref="SchedulerView.TimeZone"/>:
/// what a host puts in <see cref="SchedulerView.HeaderCorner"/> to show which zone the hours are in.
/// </summary>
internal sealed class ZoneOffsetLabel : Label
{
    public ZoneOffsetLabel(SchedulerView scheduler)
    {
        FontSize = 10;
        TextColor = Theme.Muted;
        HorizontalTextAlignment = TextAlignment.Center;
        VerticalTextAlignment = TextAlignment.End;

        Text = Offset(scheduler.TimeZone);
        scheduler.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == SchedulerView.TimeZoneProperty.PropertyName)
                Text = Offset(scheduler.TimeZone);
        };
    }

    private static string Offset(TimeZoneInfo zone)
    {
        var offset = zone.GetUtcOffset(DateTime.UtcNow);
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        return offset.Minutes == 0
            ? $"GMT{sign}{Math.Abs(offset.Hours)}"
            : $"GMT{sign}{Math.Abs(offset.Hours)}:{Math.Abs(offset.Minutes):00}";
    }
}
