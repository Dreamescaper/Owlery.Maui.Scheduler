namespace Owlery.Maui.Scheduler.Internal;

/// <summary>
/// Draws the entire scrollable background — every day column, hour line and shading for all three
/// rendered weeks — onto one canvas. See docs/design/grid-and-scrolling.md for why this is not a
/// grid of cell views.
/// </summary>
internal sealed class SchedulerGridDrawable(SchedulerGeometry geometry) : IDrawable
{
    /// <summary>
    /// Painted under everything else. The view's own background is not enough: Windows does not
    /// paint a <see cref="GraphicsView"/>'s background behind its canvas.
    /// </summary>
    public Color BackgroundColor { get; set; } = Colors.Transparent;

    public Color GridLineColor { get; set; } = null!;

    public Color MinorGridLineColor { get; set; } = null!;

    /// <summary>How often to mark inside the hour. Anything that would land on the hour draws nothing.</summary>
    public int MinorGridLineMinutes { get; set; } = 30;

    public Color NonWorkingDaysBackgroundColor { get; set; } = null!;

    public Color NonWorkingHoursBackgroundColor { get; set; } = null!;

    public Color CurrentDayBackgroundColor { get; set; } = null!;

    public Color CurrentTimeIndicatorColor { get; set; } = null!;

    public bool ShowNonWorkingDaysShading { get; set; }

    public bool ShowCurrentDayBackground { get; set; }

    public bool ShowNonWorkingHoursShading { get; set; }

    public SchedulerWorkingTime WorkingTime { get; set; } = null!;

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        if (BackgroundColor.Alpha > 0)
        {
            canvas.FillColor = BackgroundColor;
            canvas.FillRectangle(dirtyRect);
        }

        if (geometry.ViewportWidth <= 0 || geometry.ContentHeight <= 0)
            return;

        if (geometry.AnimationOffsetX != 0)
        {
            canvas.SaveState();
            canvas.Translate((float)geometry.AnimationOffsetX, 0);
        }

        var dayWidth = (float)geometry.DayWidth;
        var height = (float)geometry.ContentHeight;
        var today = DateOnly.FromDateTime(geometry.Now);

        DrawDayBackgrounds(canvas, dayWidth, height, today);
        DrawNonWorkingHours(canvas, dayWidth);
        DrawHourLines(canvas);
        DrawDaySeparators(canvas, dayWidth, height);
        DrawCurrentTimeLine(canvas, today);

        if (geometry.AnimationOffsetX != 0)
            canvas.RestoreState();
    }

    private void DrawDayBackgrounds(ICanvas canvas, float dayWidth, float height, DateOnly today)
    {
        for (var slot = 0; slot < SchedulerGeometry.SlotCount; slot++)
        {
            var slotOffset = (float)(slot * geometry.PageSpan);

            for (var day = 0; day < geometry.VisibleDays; day++)
            {
                var date = geometry.SlotStarts[slot].AddDays(day);

                var fill = ShowCurrentDayBackground && date == today
                    ? CurrentDayBackgroundColor
                    : ShowNonWorkingDaysShading && !WorkingTime.IsWorkingDay(date)
                        ? NonWorkingDaysBackgroundColor
                        : null;

                if (fill is null)
                    continue;

                canvas.FillColor = fill;
                canvas.FillRectangle(slotOffset + day * dayWidth, 0, dayWidth, height);
            }
        }
    }

    private void DrawNonWorkingHours(ICanvas canvas, float dayWidth)
    {
        if (!ShowNonWorkingHoursShading)
            return;

        for (var slot = 0; slot < SchedulerGeometry.SlotCount; slot++)
        {
            var slotOffset = (float)(slot * geometry.PageSpan);

            for (var day = 0; day < geometry.VisibleDays; day++)
            {
                var date = geometry.SlotStarts[slot].AddDays(day);
                if (!WorkingTime.IsWorkingDay(date))
                    continue;

                var x = slotOffset + day * dayWidth;

                // Shade every gap around the day's working intervals, which arrive sorted and merged.
                var cursor = geometry.WindowStartMinutes;
                foreach (var (start, end) in WorkingTime.WorkingMinutes(date))
                {
                    FillMinuteRange(canvas, x, dayWidth, cursor, start);
                    cursor = end;
                }
                FillMinuteRange(canvas, x, dayWidth, cursor, geometry.WindowEndMinutes);
            }
        }
    }

    private void FillMinuteRange(ICanvas canvas, float x, float width, double start, double end)
    {
        var clippedStart = Math.Clamp(start, geometry.WindowStartMinutes, geometry.WindowEndMinutes);
        var clippedEnd = Math.Clamp(end, geometry.WindowStartMinutes, geometry.WindowEndMinutes);
        if (clippedEnd <= clippedStart)
            return;

        var y = (float)geometry.YFromMinutes(clippedStart);
        var height = (float)(geometry.YFromMinutes(clippedEnd) - y);

        canvas.FillColor = NonWorkingHoursBackgroundColor;
        canvas.FillRectangle(x, y, width, height);
    }

    private void DrawHourLines(ICanvas canvas)
    {
        var width = (float)geometry.SurfaceWidth;
        canvas.StrokeSize = 1;

        for (var hour = geometry.StartHour; hour <= geometry.EndHour; hour++)
        {
            var y = (float)geometry.YFromMinutes(hour * 60.0);

            canvas.StrokeColor = GridLineColor;
            canvas.DrawLine(0, y, width, y);

            if (hour >= geometry.EndHour || MinorGridLineMinutes is <= 0 or >= 60)
                continue;

            canvas.StrokeColor = MinorGridLineColor;

            for (var minute = MinorGridLineMinutes; minute < 60; minute += MinorGridLineMinutes)
            {
                var minorY = (float)geometry.YFromMinutes(hour * 60.0 + minute);
                canvas.DrawLine(0, minorY, width, minorY);
            }
        }
    }

    private void DrawDaySeparators(ICanvas canvas, float dayWidth, float height)
    {
        canvas.StrokeColor = GridLineColor;
        canvas.StrokeSize = 1;

        for (var slot = 0; slot < SchedulerGeometry.SlotCount; slot++)
        {
            var slotOffset = (float)(slot * geometry.PageSpan);

            for (var column = 0; column <= geometry.VisibleDays; column++)
                canvas.DrawLine(slotOffset + column * dayWidth, 0, slotOffset + column * dayWidth, height);
        }
    }

    private void DrawCurrentTimeLine(ICanvas canvas, DateOnly today)
    {
        var minutes = geometry.Now.TimeOfDay.TotalMinutes;

        if (minutes < geometry.WindowStartMinutes || minutes > geometry.WindowEndMinutes)
            return;

        var y = (float)geometry.YFromMinutes(minutes);
        var dayWidth = (float)geometry.DayWidth;

        for (var slot = 0; slot < SchedulerGeometry.SlotCount; slot++)
        {
            var dayIndex = today.DayNumber - geometry.SlotStarts[slot].DayNumber;
            if (dayIndex < 0 || dayIndex >= geometry.VisibleDays)
                continue;

            var dayLeft = (float)(slot * geometry.PageSpan) + dayIndex * dayWidth;

            canvas.StrokeColor = CurrentTimeIndicatorColor;
            canvas.StrokeSize = 2;
            canvas.DrawLine(dayLeft, y, dayLeft + dayWidth, y);

            canvas.FillColor = CurrentTimeIndicatorColor;
            canvas.FillCircle(dayLeft + 4, y, 4);
        }
    }
}
