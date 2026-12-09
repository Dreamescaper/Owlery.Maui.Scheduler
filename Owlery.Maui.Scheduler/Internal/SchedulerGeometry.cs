namespace Owlery.Maui.Scheduler.Internal;

/// <summary>
/// Geometry for the timeline surface, where the vertical axis is time.
/// </summary>
internal sealed class SchedulerGeometry : PageGeometry
{
    /// <summary>How many days a page shows. Seven for a week, one for a day, and anything between.</summary>
    public int VisibleDays { get; set; } = 7;

    /// <summary>
    /// Day width to use instead of the one implied by <see cref="VisibleDays"/>, while a change of
    /// day count is being animated. Everything measures through <see cref="DayWidth"/>, so setting
    /// this widens or narrows the grid, the appointments and the headers together.
    /// </summary>
    public double? DayWidthOverride { get; set; }

    public double HourHeight { get; set; } = 50;

    public int StartHour { get; set; } = 8;

    public int EndHour { get; set; } = 23;

    public double DayWidth => DayWidthOverride ?? ViewportWidth / Math.Max(1, VisibleDays);

    /// <summary>
    /// How far apart the pages sit. Normally one viewport, but while a day count change is animating
    /// the columns are not yet their final width, so the pages have to be spaced by what they
    /// currently measure or they would overlap each other.
    /// </summary>
    public override double PageSpan => VisibleDays * DayWidth;

    public override double ContentHeight => Math.Max(0, EndHour - StartHour) * HourHeight;

    public double WindowStartMinutes => StartHour * 60.0;

    public double WindowEndMinutes => EndHour * 60.0;

    /// <summary>Height of one all-day bar in the strip beneath the day headers.</summary>
    public const double AllDayLineHeight = 20;

    /// <summary>Space between all-day lines, and above the first and below the last.</summary>
    public const double AllDayLineGap = 2;

    /// <summary>
    /// The most lines the folded all-day strip shows. Past this a column gives its last line to a
    /// count of what it could not show, the way a month cell does. <c>AllDayMaxLines</c>.
    /// </summary>
    /// <remarks>
    /// The strip is taken from the hours below it rather than scrolled with them, so an uncapped one
    /// could leave a phone with no timeline at all on a busy week.
    /// </remarks>
    public int AllDayMaxLines { get; set; } = 3;

    /// <summary>Whether the strip is unfolded to show every line. <c>IsAllDayExpanded</c>.</summary>
    public bool AllDayExpanded { get; set; }

    /// <summary>How many lines the strip packs into: every one unfolded, the cap folded.</summary>
    public int AllDayLineLimit => AllDayExpanded ? int.MaxValue : AllDayMaxLines;

    /// <summary>Where the all-day strip begins in the header's coordinate space.</summary>
    public double AllDayTop { get; set; }

    /// <summary>Where a line of the all-day strip starts, from the top of the strip.</summary>
    public static double AllDayLineTop(int line) => AllDayLineGap + line * (AllDayLineHeight + AllDayLineGap);

    /// <summary>How tall the all-day strip is for a number of lines. Nothing at all for none.</summary>
    public static double AllDayStripHeight(int lines) =>
        lines <= 0 ? 0 : lines * (AllDayLineHeight + AllDayLineGap) + AllDayLineGap;

    public double YFromMinutes(double minutesOfDay) => (minutesOfDay - WindowStartMinutes) / 60.0 * HourHeight;

    public double MinutesFromY(double y) => y / HourHeight * 60.0 + WindowStartMinutes;
}
