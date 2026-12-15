# Owlery.Maui.Scheduler — API reference

A scheduler control for .NET MAUI. This document covers the public surface. For *what it
does*, see the [functional requirements](requirements/README.md); for *why* it is built the way it is,
see the [design notes](design/README.md).

Namespace: `Owlery.Maui.Scheduler`

---

## Contents

- [Setup](#setup)
- [Quick start](#quick-start)
- [SchedulerView](#schedulerweekview)
  - [View mode](#view-mode)
  - [Data and templates](#data-and-templates)
  - [Time window and layout](#time-window-and-layout)
  - [Month layout](#month-layout)
  - [Agenda layout](#agenda-layout)
  - [Interaction](#interaction)
  - [Appearance and state](#appearance-and-state)
  - [Events](#events)
  - [Methods](#methods)
- [Contracts](#contracts)
  - [`ISchedulerAppointment`](#ischedulerappointment)
  - [`SchedulerMoment`](#schedulermoment)
  - [`SchedulerTimeSlot`](#schedulertimeslot)
  - [`SchedulerAppointmentCollection<T>`](#schedulerappointmentcollectiont)
- [Event argument types](#event-argument-types)
- [Using it from Blazor](#using-it-from-blazor)
- [Behaviour worth knowing](#behaviour-worth-knowing)

---

`Owlery.Maui.Scheduler` is a plain .NET MAUI control library. Its only package reference is
`Microsoft.Maui.Controls`, and any MAUI host can use it — templates are ordinary `DataTemplate`s, the
public surface is bindable properties and CLR events. `Owlery.Maui.Scheduler.Sample` is a bare MAUI
app showing exactly that, with no Blazor involved.

The screenshots below are that sample app on a simulator with its generated playground data. Each
caption names the property and value being shown; where a caption does not say otherwise, the
remaining properties are at their defaults.

## Setup

The control ships one platform handler of its own, and MAUI gives a library no way to register a
handler on its own behalf. Add this line to `MauiProgram`:

```csharp
builder
    .UseMauiApp<App>()
    .UseOwleryScheduler();
```

Without it the horizontal pager falls back to the handler for its base type and does not scroll. It
is the only setup the control requires; everything behind it is internal.

## Quick start

```csharp
var scheduler = new SchedulerView
{
    TimeZone = TimeZoneInfo.Local,
    StartHour = 8,
    EndHour = 23,
    AppointmentTemplate = new DataTemplate(() => new MyAppointmentView())
};

scheduler.VisibleDatesChanged += async (_, e) =>
    scheduler.ItemsSource = await LoadAsync(e.PrefetchFrom, e.PrefetchTo);

scheduler.AppointmentTapped += (_, e) => OpenDetail(e.Appointment);
```

The control fetches nothing itself. It tells you which dates it needs through `VisibleDatesChanged`;
you assign `ItemsSource`. [`getting-started.md`](getting-started.md) builds the same page step by step,
including a minimal appointment template.

---

## SchedulerView

`public class SchedulerView : ContentView`

Every property below is backed by a `BindableProperty` named `<PropertyName>Property`.

### View mode

| Property | Type | Default | Description |
|---|---|---|---|
| `ViewMode` | `SchedulerViewMode` | `Timeline` | Whether the control shows columns of hours, a calendar month, or a grouped agenda. |

```csharp
public enum SchedulerViewMode { Timeline, Month, Agenda }
```

| Timeline | Month | Agenda |
|---|---|---|
| <img src="images/timeline-week.png" width="270" alt="Timeline: seven day columns with appointments placed by time, and all-day bars in a strip under the day headers"> | <img src="images/month.png" width="270" alt="Month: a six-row calendar grid with appointment chips, all-day bars and a +2 more marker"> | <img src="images/agenda.png" width="270" alt="Agenda: a vertical list grouped by day, with all-day and timed rows"> |

*The three surfaces on the sample data: a week in `Timeline`, a month, and a run of days in `Agenda`.*

The three are different surfaces rather than settings of one, so a fair amount does not carry over.
In `Month`:

- `VisibleDays`, `StartHour`, `EndHour`, `HourHeight`, `InitialScrollTime` and `TimeGutterWidth` are
  ignored. There is no hour gutter, and a month is never taller than the viewport — it does not
  scroll. Leaving it for the timeline re-applies the timeline's opening time, because a surface that
  cannot scroll has not kept the one it was left at.
- Every appointment on a day is shown regardless of the hour it starts at, whereas the timeline clips
  to `StartHour`..`EndHour`.
- Dragging is not offered, whatever `AllowDragAndDrop` says, so `AppointmentDragStarting` and
  `AppointmentDropped` are never raised. `ScrollToTime` does nothing.
- `CellTapped` reports a slot a **day** long rather than `SlotMinutes` — a month cell has no finer
  target. The `Duration` is what tells the two apart.
- `VisibleDatesChanged` reports all 42 days of the grid, and its prefetch range spans the grids either
  side — roughly four months rather than three weeks. Size your queries accordingly.

The grid is always six rows, so a short month beginning on `FirstDayOfWeek` shows two full rows of the
next one. Leading and trailing days from the neighbouring months are drawn muted but behave normally:
they hold appointments and can be tapped.

In `Agenda`:

- One continuous vertical list replaces the horizontal pager, day-header strip and hour gutter.
- Full-width month headings are always present. Non-empty weeks get an inset heading, empty days are
  omitted, and each non-empty day gets one marker in the leading gutter.
- Appointment rows are content-sized and virtualized. A row is estimated until it first appears,
  then measured; views outside the viewport buffer return to the same pool used by the other modes.
- Approaching either vertical edge extends the loaded range by another month. Prepending keeps the
  row under the reader fixed while the new range and any later-arriving data are inserted above it.
- Dragging and selected-cell chrome are not offered. `HeaderTapped` and `TimeGutterTapped` are silent.
- `ScrollToTime` and `InitialScrollTime` do nothing: the list is laid out against dates, not an hour
  axis. Returning to the timeline re-applies its opening time, since the two share one scroll.
- `VisibleDatesChanged.VisibleDates` is the whole loaded agenda range, not only the pixels currently
  in the viewport; every date in that range is reachable by vertical scrolling.

### Data and templates

| Property | Type | Default | Description |
|---|---|---|---|
| `ItemsSource` | `IEnumerable<ISchedulerAppointment>?` | `null` | Every appointment the host has loaded, across as many weeks as it likes. The control selects what belongs to each rendered week. Honours `INotifyCollectionChanged` — an in-place change refreshes, as does assigning a new collection instance. The control filters the visible period itself, so keep the whole loaded range in one collection and change it in place; `SchedulerAppointmentCollection<T>` adds the range methods for doing that in one event. |
| `AppointmentTemplate` | `DataTemplate?` | `null` | Template for one appointment box. Its binding context is the `ISchedulerAppointment`. The grid still draws without it, but no appointments appear. |
| `MonthAppointmentTemplate` | `DataTemplate?` | `null` | Template for one appointment chip in a month cell. Falls back to `AppointmentTemplate` when not set — which renders, but rarely reads well: a chip is one line about 16 units tall, not a box sized by its duration. |
| `AgendaAppointmentTemplate` | `DataTemplate?` | `null` | Template for one content-sized agenda row. Falls back to `AppointmentTemplate` when not set. |
| `AgendaSectionTemplate` | `DataTemplate?` | `null` | One template for month, week and day chrome, bound to `SchedulerAgendaSection`. A built-in section view is used when unset. |
| `CellSelectionTemplate` | `DataTemplate?` | `null` | Optional template for the selected-cell affordance, bound to the selected `SchedulerTimeSlot`. In a month it is stretched across the whole day cell. When `null` the control draws a bordered **+** box. |

> Views created from `AppointmentTemplate` are **pooled and rebound**, never rebuilt. A template must
> therefore tolerate its binding context changing — build the whole subtree up front and toggle it,
> rather than assuming one instance per appointment.

> **A `DataTemplateSelector` is not accepted** and throws where it is assigned. Every view comes from
> one template so that any view can be reused for any appointment. Vary the content *inside* a single
> template instead: build each variant once and show the one that applies.
>
> ```csharp
> protected override void OnBindingContextChanged()
> {
>     base.OnBindingContextChanged();
>
>     if (BindingContext is not MyAppointment appointment)
>         return;
>
>     logo.IsVisible = appointment.IsExternal;      // built in the constructor,
>     subject.IsVisible = !appointment.IsExternal;  // shown or hidden here
> }
> ```
>
> This is faster as well as simpler. Switching between variants inside a live view constructs nothing,
> so it costs a rebind (~0.25ms) rather than a fresh build (~3ms) — see [design §6](design/appointment-views.md).

> **Hand back the same instance for an appointment that has not changed.** Binding contexts are
> compared by reference, so an unchanged appointment that arrives as a new object re-renders its
> template for nothing, and a host that reloads in chunks pays that for everything on screen on every
> chunk. Conversely an appointment that *has* changed must be a **new** instance: mutating one in
> place changes nothing the control can see, and it will keep showing — and describing — the old
> values. Treat them as immutable snapshots.

> A template built from MAUI primitives binds roughly a third faster than the equivalent written as a
> Blazor component through generated bindings — measured per *fresh* bind, which is what a page
> rotation pays for. Rebinding a reused view is unaffected. See [design §6](design/appointment-views.md) if that matters
> to you; either kind of template works.

> Assigning `ItemsSource` repeatedly is fine. Several assignments arriving together are collapsed into
> a single rebuild on the next tick, so loading in chunks costs one rebuild rather than one per chunk.

### Time window and layout

| Property | Type | Default | Description |
|---|---|---|---|
| `StartHour` | `int` | `8` | First hour shown on the timeline. |
| `EndHour` | `int` | `23` | Last hour shown. Content height is `(EndHour - StartHour) * HourHeight`. |
| `HourHeight` | `double` | `50` | Height in device-independent pixels of one hour row. |
| `InitialScrollTime` | `TimeOnly?` | `null` | The time of day the timeline opens at, on load and each time `ViewMode` returns to `Timeline` from another surface. `null` opens shortly before the current time. A time too late in the day to bring to the top settles as far down as the hours reach; one before `StartHour` opens at the start of the window. Setting it does not move a timeline already on screen — use `ScrollToTime` for that. Takes invariant `HH:mm` text from XAML. |
| `VisibleDays` | `int` | `7` | How many days a timeline page shows. `7` is a week, `3` a three-day view, `1` a single day; `5` gives a working week. Changing it animates the columns to their new width. Ignored outside `Timeline`. |
| `FirstDayOfWeek` | `DayOfWeek` | `Monday` | Which day starts the week. Only applies when `VisibleDays` is 7 — shorter pages start on `DisplayDate` instead, which is what puts today in the leading column. |
| `TimeGutterWidth` | `double` | `52` | Width of the fixed left column holding the hour labels. |
| `HeaderHeight` | `double` | `52` | Height of the day-name/day-number strip above the grid. A timeline's all-day strip, when there is one, sits beneath it and adds to the header; this value does not include it. |
| `AllDayMaxLines` | `int` | `3` | Maximum lines shown in the collapsed all-day strip, including any `+N` count on the last line. Values below 1 are treated as 1. |
| `IsAllDayExpanded` | `bool` | `false` | Two-way. Expands the all-day strip to the available height below the day headers. Tapping `+N` sets it to true. Tapping the chevron or the gutter beside the strip toggles it. The value is retained across navigation. |
| `TimeFormat` | `string` | `"HH:mm"` | Format string for hour-gutter labels and the drag time indicator. |
| `TimeZone` | `TimeZoneInfo` | `TimeZoneInfo.Local` | The zone the calendar is displayed in: the axis appointments are placed on, and the clock behind *today* and the current-time line. It does not decide what your data means — see [`ISchedulerAppointment`](#ischedulerappointment). |
| `HeaderCorner` | `View?` | `null` | What the timeline shows in the corner above the hour gutter, `TimeGutterWidth` wide and `HeaderHeight` high: a label, an icon, a button. Empty by default. The month and the agenda have no corner and leave it out. The control shows no zone of its own there: to show which zone the hours are in, put a `Label` with the offset of `TimeZone` (the sample's `ZoneOffsetLabel` does). |

| `VisibleDays = 3` | `VisibleDays = 1` |
|---|---|
| <img src="images/timeline-three-days.png" width="400" alt="Three day columns starting on 9 December, with all-day bars cut at both page edges"> | <img src="images/timeline-day.png" width="400" alt="One day column for 11 December, with the whole current-day column shaded and non-working hours showing through"> |

*Fewer days divide the width between them, so the columns get wider; a shorter page starts on
`DisplayDate` rather than `FirstDayOfWeek`. Each page cuts an all-day bar at its edges and flags the
continuation with `«` and `»`.*

Appointments falling outside `StartHour`–`EndHour` are clipped to the visible window; a timed
appointment running past midnight is clipped to its own day. All-day appointments are not on the hour
grid at all — see [All-day appointments](#all-day-appointments).

Changing timeline geometry can rebuild all three rendered weeks. The all-day properties only
rebuild the all-day strips. `InitialScrollTime` is read the next time the timeline appears.

### Working time and shading

| Property | Type | Default | Description |
|---|---|---|---|
| `ShowNonWorkingDaysShading` | `bool` | `true` | Whether non-working days have a distinct background in timeline and month views: days absent from `WorkingDays`, or, when `WeeklyWorkingHours` is set, days without an entry there. |
| `ShowCurrentDayBackground` | `bool` | `true` | Whether today's column, cell or agenda rows receive `CurrentDayBackgroundColor`. Independent of `ShowCurrentDayCircle` and of the current-time indicator. |
| `ShowCurrentDayCircle` | `bool` | `true` | Whether today's day number is drawn inside a filled circle on every surface. The circle is filled with `CurrentDayCircleColor` and the number drawn in `CurrentDayTextColor`. Independent of `ShowCurrentDayBackground`: mark the day without shading its cells, or the reverse. |
| `ShowNonWorkingHoursShading` | `bool` | `false` | Whether time outside working hours is shaded on working days: before and after the shared interval, or, when `WeeklyWorkingHours` is set, everywhere outside that day's intervals, including the gaps of a split day. Ignored in month view. |
| `WorkingDays` | `IReadOnlyCollection<DayOfWeek>` | Monday–Friday | Days regarded as working. Replace the collection to report a change; in-place mutations are not observed. An empty collection makes every day non-working, and `null` restores the default week rather than throwing later from inside a draw. |
| `WorkingHoursStart` | `TimeOnly` | `09:00` | Beginning of the same-day working interval. |
| `WorkingHoursEnd` | `TimeOnly` | `17:00` | End of the same-day working interval. Equal or earlier than `WorkingHoursStart` suppresses hour shading rather than throwing. |
| `WeeklyWorkingHours` | `IReadOnlyCollection<SchedulerWorkingInterval>?` | `null` | Working intervals per weekday, for a week whose days do not share one interval. When set it replaces `WorkingDays`, `WorkingHoursStart` and `WorkingHoursEnd`: a weekday with at least one interval is a working day and time outside its intervals is non-working time; every other day is non-working. A weekday may have several intervals, and overlapping ones merge. An entry whose `End` is not after its `Start` is ignored rather than thrown on. Replace the collection to report a change; in-place mutations are not observed. `null` uses the shared properties. |

`SchedulerWorkingInterval` has `Day` (`DayOfWeek`), `Start` and `End` (`TimeOnly`), settable through its
constructor or as properties. Its endpoints take the same invariant `HH:mm` text in XAML.

On a working current day, non-working-hour bands are painted over the current-day background so both
states remain visible. A current non-working day keeps the current-day background. Overnight working
intervals and date-specific exceptions are not modelled. The dark-theme screenshot under
[Appearance and state](#appearance-and-state) shows both shadings with the bands clearly visible.

The whole group is settable from XAML. The endpoints take invariant `HH:mm` text, so a page reads the
same on every device regardless of the phone's locale:

```xml
<scheduler:SchedulerView WorkingHoursStart="09:00"
                         WorkingHoursEnd="17:30"
                         ShowNonWorkingHoursShading="True">
    <scheduler:SchedulerView.WorkingDays>
        <x:Array Type="{x:Type sys:DayOfWeek}">
            <sys:DayOfWeek>Monday</sys:DayOfWeek>
            <sys:DayOfWeek>Tuesday</sys:DayOfWeek>
            <sys:DayOfWeek>Wednesday</sys:DayOfWeek>
            <sys:DayOfWeek>Thursday</sys:DayOfWeek>
        </x:Array>
    </scheduler:SchedulerView.WorkingDays>
</scheduler:SchedulerView>
```

with `xmlns:sys="clr-namespace:System;assembly=System.Runtime"`.

A week with different hours on different days:

```csharp
scheduler.WeeklyWorkingHours =
[
    new(DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(18, 0)),
    new(DayOfWeek.Tuesday, new TimeOnly(9, 0), new TimeOnly(18, 0)),
    new(DayOfWeek.Friday, new TimeOnly(10, 0), new TimeOnly(15, 0)),
    // A split day: two intervals on one weekday.
    new(DayOfWeek.Saturday, new TimeOnly(10, 0), new TimeOnly(12, 0)),
    new(DayOfWeek.Saturday, new TimeOnly(14, 0), new TimeOnly(16, 0))
];
```

### Month layout

Only meaningful while `ViewMode` is `Month`.

| Property | Type | Default | Description |
|---|---|---|---|
| `MonthOverflowFormat` | `string` | `"+{0} more"` | Composed with the number of appointments a day could not show. Cell capacity comes from the control's height; when a day has more than fits, the last line becomes this marker, so one *fewer* appointment is shown than would physically fit and `{0}` counts the one the marker displaced. |

### Agenda layout

Only meaningful while `ViewMode` is `Agenda`.

| Property | Type | Default | Description |
|---|---|---|---|
| `AgendaEstimatedRowHeight` | `double` | `64` | Estimated row height before the row first appears. The measured height is cached by appointment `Key`; a close estimate keeps the initial scrollbar extent accurate and minimizes correction. |
| `AgendaRowHeight` | `Func<ISchedulerAppointment, double>?` | `null` | Authoritative row-height function. When set, the agenda lays every appointment row out at the returned height and skips view measurement and correction passes. The value is clamped to the minimum row height, and a non-finite result falls back to `AgendaEstimatedRowHeight`. Because the height is fixed the row's content is arranged within it: too short clips, too long leaves white space. Default (`null`): row is measured on first realisation and reflowed, which on a live scroll reads as the content wobbling for a frame. Use the default when height depends on width, wrapping, font scale or other view state. **Setting this is highly recommended for an agenda — see below.** |
| `AgendaDayGutterWidth` | `double` | `56` | Width of the leading gutter holding one marker beside each non-empty day. |
| `AgendaEmptyText` | `string` | `"No appointments"` | Text shown beneath the built-in heading of a month with no appointments. A custom `AgendaSectionTemplate` owns its empty presentation. |

**Setting `AgendaRowHeight` is highly recommended for an agenda.** Unlike the timeline and month
surfaces, an agenda row's height is not arithmetic — it is whatever the host's template renders, so by
default the control estimates it and then measures and corrects each row the first time it appears.
That correction runs on the scroll path, and because MAUI applies the offset change on a later pass
than the gesture that caused it, the reader can see the row content wobble up and down for a frame or
two (worst at a slow scrolling pace). A host that can state the height from the appointment alone
avoids the entire measure-and-correct pass. This is especially worthwhile when the template is
dynamically sized — rows that grow or shrink with their content invoke a fresh correction for each
distinct height. When the template's height is genuinely fixed or can be computed, supply a
`Func<ISchedulerAppointment, double>`; when it depends on width, wrapping, font scale or localization,
keep the measured default (see DESIGN §14).

`AgendaSectionTemplate` receives this binding context:

```csharp
public enum SchedulerAgendaSectionKind { Month, Week, Day }

public sealed record SchedulerAgendaSection(
    DateTime Date,
    SchedulerAgendaSectionKind Kind,
    int AppointmentCount);
```

Use one template and switch pre-built variants on `Kind`; a `DataTemplateSelector` is rejected for
the same pooling reason as appointment templates. `AppointmentCount` is the number of appointments
in that day, week or month within the loaded range.

### Interaction

| Property | Type | Default | Description |
|---|---|---|---|
| `DisplayDate` | `DateTime` | `DateTime.Today` | A date identifying the period to show. **Two-way**: after horizontal navigation the control writes back the start of the new centre period; while an agenda scrolls, it writes back the date at the viewport anchor. An agenda uses the month containing an externally assigned date as its range identity and scrolls to the first appointment on or after the exact date. |
| `SelectedSlot` | `SchedulerTimeSlot?` | `null` | The currently selected empty cell, or `null`. **Two-way**: set by the control when empty space is tapped, and settable by the host to move or clear the affordance. |
| `SlotMinutes` | `int` | `15` | How long a slot is: the timeline is divided into slots of this length, and a tap anywhere inside one selects the whole of it. This is the `Duration` reported by `CellTapped`, not just a rounding — the start falls **down** to the containing slot and never past the point touched. Also the granularity of `TimeGutterTapped.Time`. A month cell ignores it and reports a whole day. |
| `DragSnapMinutes` | `int` | `15` | Granularity a dragged appointment lands on, rounded to the **nearest** boundary so a drop goes where it looks like it is going. Independent of `SlotMinutes`: offering whole hours to book does not mean an existing lesson cannot be nudged by a quarter. |
| `AllowDragAndDrop` | `bool` | `true` | When `false`, appointments cannot be picked up at all and no drag events are raised. |
| `ShowDragTimeIndicator` | `bool` | `true` | Whether the time an appointment would take is shown in the hour gutter while it is being dragged. Turning it off does not affect rescheduling itself — only the readout. |
| `AllowDragAcrossPeriods` | `bool` | `true` | Whether holding a dragged appointment against the leading or trailing edge pages to the adjacent period — here, the adjacent week — after a short dwell. When `false`, an appointment can only be moved within the period it started in. Has no effect unless `AllowDragAndDrop` is also `true`. Named for the period rather than the week because the behaviour belongs to paging itself. |
| `AllowSwipePaging` | `bool` | `true` | Whether the user can change the period by swiping the pages sideways — on Windows also with a horizontal wheel, a shift-wheel or a touchpad. When `false`, the period changes only through the host: setting `DisplayDate` still slides to it, and dragging an appointment against an edge still pages unless `AllowDragAcrossPeriods` is `false` too. Vertical scrolling is not affected; an agenda, which only scrolls vertically, ignores it. |

Tapping empty space sets `SelectedSlot` **and** raises `CellTapped` on every tap. The control does not
implement tap-to-arm-then-tap-to-confirm; that is host policy.

### Appearance and state

| Property | Type | Default | Description |
|---|---|---|---|
| `IsBusy` | `bool` | `false` | Shows a non-blocking activity indicator over the grid. |
| `GridBackgroundColor` | `Color` | `Colors.White` | Fill behind the grid and the time gutter. Keep it opaque: the drawing surface must reliably receive touches, since it handles all input. The inherited `BackgroundColor` still covers the control and its header container. |
| `GridLineColor` | `Color` | `#E0E0E0` | Hour lines, day separators and month grid lines. |
| `MinorGridLineColor` | `Color` | `#F0F0F0` | The marks inside the hour. |
| `MinorGridLineMinutes` | `int` | `30` | How often the timeline is marked inside the hour. `30` draws the half hour, `15` the quarters. `60` asks for hour lines only — every mark would land on an hour line, so none is drawn; `0` and negatives are treated the same rather than throwing. Independent of `SlotMinutes` and `DragSnapMinutes`: this is what the grid shows, those are what a tap and a drag land on. The pattern restarts at every hour rather than running through the day, so marks stay hour-aligned; a value that does not divide 60 simply leaves a short gap before the hour (`57` marks `:57` and nothing else). Ignored in month view, which has no hours. |
| `PrimaryTextColor` | `Color` | `#212121` | Ordinary day numbers. |
| `SecondaryTextColor` | `Color` | `#6E6E6E` | Weekday names, time-zone text, gutter labels and month overflow text. |
| `NonWorkingDaysBackgroundColor` | `Color` | `#FAFAFA` | Background of a shaded non-working day. |
| `NonWorkingHoursBackgroundColor` | `Color` | `#FAFAFA` | Background of shaded time outside the working interval. |
| `CurrentDayBackgroundColor` | `Color` | `#F3E8FC` | Background used when `ShowCurrentDayBackground` is enabled, including today's agenda rows. |
| `CurrentDayCircleColor` | `Color` | `#4458C8` | Fill of the circle drawn behind today's day number. |
| `CurrentDayTextColor` | `Color` | `Colors.White` | Colour of today's day number while it is drawn on the circle. Only applies while `ShowCurrentDayCircle` is enabled. |
| `CurrentTimeIndicatorColor` | `Color` | `#FD4225` | Current-time line and dot. |
| `AdjacentMonthBackgroundColor` | `Color` | `#F5F5F5` | Background of leading and trailing month cells. |
| `AdjacentMonthTextColor` | `Color` | `#B0B0B0` | Day number of a leading or trailing month cell. |
| `CellSelectionBackgroundColor` | `Color` | `#F3E8FC` | Built-in selected-cell background; ignored by a custom `CellSelectionTemplate`. |
| `CellSelectionBorderColor` | `Color` | `#DAB8F4` | Built-in selected-cell border; ignored by a custom template. |
| `CellSelectionTextColor` | `Color` | `#6B3FA0` | Built-in selected-cell text; ignored by a custom template. |
| `DragTimeIndicatorBackgroundColor` | `Color` | `#212121` | Background of the time chip shown while dragging. |
| `DragTimeIndicatorTextColor` | `Color` | `Colors.White` | Text in the drag-time chip. |
| `BusyIndicatorColor` | `Color?` | `null` | Activity-indicator colour; `null` preserves the platform default. |

These are ordinary bindable properties, so a MAUI style is the theme. Appointment templates and a
custom selection template keep ownership of their own colours:

```xml
<Style x:Key="DarkScheduler" TargetType="scheduler:SchedulerView">
    <Setter Property="BackgroundColor" Value="#121212" />
    <Setter Property="GridBackgroundColor" Value="#121212" />
    <Setter Property="PrimaryTextColor" Value="#F2F2F2" />
    <Setter Property="SecondaryTextColor" Value="#A8A8A8" />
    <Setter Property="GridLineColor" Value="#3A3A3A" />
    <Setter Property="MinorGridLineColor" Value="#292929" />
    <Setter Property="NonWorkingDaysBackgroundColor" Value="#181818" />
    <Setter Property="CurrentDayBackgroundColor" Value="#28213D" />
    <Setter Property="CurrentDayCircleColor" Value="#4E5FCF" />
    <Setter Property="CurrentDayTextColor" Value="White" />
</Style>
```

Changing an appearance property updates native chrome and redraws the canvas. It does not rebuild or
rebind appointment views.

<img src="images/dark-theme.png" width="600" alt="The same week with a dark theme: dark grid, light text, magenta current-day column, and visibly darker bands outside working hours">

*The dark theme above is nothing but the colour properties — the same setters as the `Style` example —
with `ShowNonWorkingHoursShading` and `ShowNonWorkingDaysShading` on. The bands outside 09:00–17:00 and
the weekend are darker than the grid; appointment boxes keep the colours their template gives them.*

### Events

| Event | Argument type | Raised when |
|---|---|---|
| `CellTapped` | `SchedulerCellTappedEventArgs` | Empty grid space is tapped. `SelectedSlot` has already been updated. |
| `AppointmentTapped` | `SchedulerAppointmentTappedEventArgs` | An appointment is tapped without dragging it. |
| `AppointmentDragStarting` | `SchedulerAppointmentDragStartingEventArgs` | A long press has been held on an appointment, before it lifts. **Cancellable.** |
| `AppointmentDropTargetChanged` | `SchedulerAppointmentDropTargetChangedEventArgs` | A drag comes to rest on a different boundary. Not a movement event — silent while the finger travels within one boundary, and silent when the appointment is first picked up. |
| `AppointmentDropped` | `SchedulerAppointmentDroppedEventArgs` | A dragged appointment is released. Apply the move to your data before returning. |
| `HeaderTapped` | `SchedulerHeaderTappedEventArgs` | The header above a timeline day column is tapped, including empty space in the all-day strip. Silent outside `Timeline`. |
| `TimeGutterTapped` | `SchedulerTimeGutterTappedEventArgs` | The timeline hour gutter is tapped. Silent outside `Timeline`. |
| `VisibleDatesChanged` | `SchedulerVisibleDatesChangedEventArgs` | The visible period changes, including on first layout and when an agenda extends at either edge. This is the data-loading hook. When a `DisplayDate` change slides to the new period, it is raised once the slide has finished — `DisplayDate` itself changes at once — so a period you have not loaded yet slides in empty and fills when your collection changes. |

### Methods

| Method | Description |
|---|---|
| `void ScrollToTime(TimeSpan time)` | Scrolls the timeline so `time` sits near the top of the viewport, held inside what the hours can reach. The control calls this itself whenever the timeline appears, to open at `InitialScrollTime` or near the current time. Does nothing outside `Timeline`. |
| `void ScrollToDate(DateTime date)` | Brings a date into view. On a timeline or month this changes `DisplayDate`; in an agenda it also scrolls the first appointment on or after that date to the top. |

---

## Contracts

### `ISchedulerAppointment`

What the control needs to know about an item.

```csharp
public interface ISchedulerAppointment
{
    object Key { get; }
    DateTime Start { get; }
    DateTime End { get; }
    string? Subject { get; }
    TimeZoneInfo? TimeZone => null;
    bool IsAllDay => false;
}
```

| Member | Description |
|---|---|
| `Key` | Stable identity, compared with `Equals`. Any stable value will do — an id, a composite string. |
| `Start` | Start of the appointment. How it is read is below. |
| `End` | End. Items shorter than 15 minutes still get a tappable box. |
| `Subject` | Short text used to build the accessibility description. May be `null`. |
| `TimeZone` | `TimeZoneInfo?`, default `null`. The zone `Start` and `End` are written in, when their `Kind` does not already say. A default interface member, so existing implementations keep compiling. |
| `IsAllDay` | `bool`, default `false`. Whether the appointment covers whole days rather than a span of time — see [All-day appointments](#all-day-appointments). A default interface member, like `TimeZone`. |

**How your times are read.** `DateTimeKind` decides, and `TimeZone` speaks only when the kind is
silent:

| `Start.Kind` | `TimeZone` | Means | Drawn |
|---|---|---|---|
| `Unspecified` | `null` | floating | exactly as given, whatever the view's zone is |
| `Unspecified` | set | wall-clock in that zone | converted to the view's zone |
| `Utc` | — | an instant | converted; `TimeZone` is **ignored** |
| `Local` | — | an instant on this device | converted; `TimeZone` is **ignored** |

The first row is the default and the zero-configuration case: supply plain `DateTime`s and 10:00 is
drawn at 10:00, always. The two ignoring rows are deliberate — a `Utc` or `Local` value already carries
a complete instant, so a zone beside it is redundant or contradictory, and ignoring beats guessing.

Your appointment's zone says what its times *mean*. It does not ask for the appointment to be drawn on
that zone's clock: the grid has one time axis, and placing items on different ones would put them in
the wrong order relative to each other. To label an appointment with its own zone, render that in your
template — it binds to your type.

Two clock readings have no honest answer, and are resolved rather than thrown: a reading its zone
skipped is moved forward by the gap, and a reading that happens twice is taken as its first occurrence.

**Cost.** Floating appointments, and any already in the view's zone, are drawn without touching the
time-zone database. Reading them as instants costs roughly 4× the layout, and as wall-clock in another
zone roughly 16× — per rendered page, over your whole loaded collection. Worth knowing before putting a
zone on every appointment across a wide range; `docs/design/verification.md` has the numbers.

#### All-day appointments

Return `true` from `IsAllDay` and `Start` and `End` are read as **calendar dates**, nothing else:

| | |
|---|---|
| First day | The date of `Start`. |
| Last day | The date of `End` — exclusive when `End` is midnight, inclusive otherwise. So 24 Dec 00:00 → 27 Dec 00:00 and 24 Dec 00:00 → 26 Dec 23:59 both cover the 24th, 25th and 26th. |
| `End` on or before `Start` | One day. |
| `Kind`, `TimeZone` | **Ignored.** Nothing is converted into the view's `TimeZone`. |
| Time of day | Ignored, except that an `End` of exactly midnight is exclusive, per the row above. |

The last two rows are the point. A birthday on the 7th is not an instant, and converting one as if it were
moves it onto the 6th or the 8th for some viewer. However your backend stores it, the date you hand
over is the date drawn.

Where it appears:

| Surface | Shown as |
|---|---|
| `Timeline` | A bar in a strip beneath the day headers, spanning the columns it covers, cut at the page's edges. The strip stays above the hours and takes no space when the page has no all-day appointments. While collapsed it shows up to `AllDayMaxLines` lines, using the last line for `+N` wherever bars are hidden. While expanded it can take the entire area below the day headers. Rows that extend past the calendar's lower edge are clipped. The expanded strip has no `+N` count or vertical scrolling. During a swipe it grows or shrinks in step with the pages. |
| `Month` | A bar across its days, above that day's timed appointments, carried on into the next row when it crosses a week. Timed chips follow on below the day's lowest bar; a cell that cannot show everything gives its last line to `MonthOverflowFormat` as usual, counting hidden bars with hidden chips. |
| `Agenda` | A row on **every** day it covers, ahead of that day's timed rows. Month and week headings count it once. |

| Folded to one line | Expanded |
|---|---|
| <img src="images/all-day-folded.png" width="400" alt="All-day strip folded to one line: a Recital bar on Friday and Saturday, with +2 on Tuesday and +1 on Wednesday"> | <img src="images/all-day-expanded.png" width="400" alt="The same week with every all-day bar: Conference Tuesday to Wednesday, Workshop Tuesday, and Recital Friday to Saturday"> |

*`AllDayMaxLines = 1` on the left, `IsAllDayExpanded = true` on the right, on a small sample week. The
Friday bar still fits on the one line; Tuesday's and Wednesday's hidden bars are counted instead.
Expanding gives every bar its line back. The chevron in the hour gutter toggles the two.*

Every surface draws it from the same template as a timed appointment — `AppointmentTemplate`,
`MonthAppointmentTemplate` or `AgendaAppointmentTemplate` — so branch inside the template on your own
type's `IsAllDay`: the timeline's strip gives each bar a single line about 20 units tall, and a time
of day would read as midnight to midnight. Assistive technology is given its subject and dates rather
than times.

A bar is cut where the page ends, and in a month where the week row ends, so on its own an appointment
running Tuesday to Thursday looks the same on Wednesday of a one-day view as one lasting only that day.
The control says where it cut, on the view itself:

| Attached property | |
|---|---|
| `SchedulerView.ContinuesBefore` | `bool`, read-only. The appointment began before this bar's first day. |
| `SchedulerView.ContinuesAfter` | `bool`, read-only. The appointment goes on past this bar's last day. |

Read them with `SchedulerView.GetContinuesBefore(view)` / `GetContinuesAfter(view)`. They are set
before the view's `BindingContext`, so `OnBindingContextChanged` sees this bar's values, and they can
also change without a rebind — the same appointment on the next day's page — so watch them in
`OnPropertyChanged` or bind to them (`{Binding Source={RelativeSource Self}, Path=(scheduler:SchedulerView.ContinuesBefore)}`).
Always `false` on a timed appointment and on an agenda row. The control draws no marks of its own.

It can be tapped — `AppointmentTapped` — but not dragged; a long press does nothing. On a timeline a
tap on the strip beside a bar, or on a `+N`, is reported as `HeaderTapped` for that day.

Implement this on your own type and keep the domain object on it — that instance is the template's
binding context, so the template can read whatever it needs.

**Make it immutable.** The control observes your *collection*, never the appointments in it: none of
these are bindable properties, nothing here derives from `BindableObject`, and the contract does not
ask for `INotifyPropertyChanged`. Changing an appointment in place changes nothing on screen — and
then the display disagrees with your model until something unrelated makes the control re-read the
collection, at which point the repaint arrives looking like a bug rather than like the change it is.

A change is a new instance carrying the same `Key`, put into the collection in place of the old one.
A record makes that a line:

```csharp
public sealed record Lesson(int Id, DateTime Start, DateTime End, string? Subject)
    : ISchedulerAppointment
{
    public object Key => Id;
}

// moving one, in the host:
var moved = lesson with { Start = newStart, End = newStart + (lesson.End - lesson.Start) };
appointments.ReplaceRange(appointments.IndexOf(lesson), 1, [moved]);
```

Because the key has not moved, the control reconciles `moved` onto the view already showing `lesson`
and repaints it, rather than building a fresh view. `Owlery.Maui.Scheduler.Sample.Data.SampleAppointment`
is the reference shape.

`Key` is what makes the control safe to use with a collection you rebuild. It never assumes it is
handed the same object twice: views are matched to appointments by key, so an unchanged reload repaints
nothing and an insert does not disturb its neighbours, and everything reported back to you is looked up
in your *current* collection first. Two appointments sharing a key within one period is not meaningful;
give recurring instances distinct keys.

### `SchedulerMoment`

Everything the control hands back — a tapped cell, a drop, a tapped header, the visible dates — is one
of these rather than a bare `DateTime`.

```csharp
public readonly record struct SchedulerMoment(DateTime WallClock, TimeZoneInfo Zone)
{
    public DateTime ToDateTimeUtc();
    public DateTime ToDateTimeLocal();
}
```

| Member | Type | Description |
|---|---|---|
| `WallClock` | `DateTime` | The reading on the calendar's own clock, always `Kind = Unspecified`. |
| `Zone` | `TimeZoneInfo` | The zone that clock keeps — `SchedulerView.TimeZone`. |
| `ToDateTimeUtc()` | `DateTime` | The instant it names, `Kind = Utc`. |
| `ToDateTimeLocal()` | `DateTime` | The same instant on this device. |

Two kinds of host want two different answers from the same value, and neither should have to convert
for the other. If you think in wall-clock, read `WallClock` and you will never meet a time zone. If
your backend stores instants, call `ToDateTimeUtc()`. There is no default that is wrong for half of
you.

There is deliberately **no implicit conversion** to `DateTime`. The whole point of the type is that
"which of these two did I get?" cannot be answered by accident.

`ToDateTimeUtc()` always answers, even for a reading the view's zone never had — the grid draws a
uniform day, so it can offer 02:30 on a morning that went 02:00 → 03:00. Such a reading is moved
forward by the gap, and a reading that occurs twice is taken as its first occurrence.

### `SchedulerTimeSlot`

```csharp
public readonly record struct SchedulerTimeSlot(SchedulerMoment Start, TimeSpan Duration)
```

| Member | Type | Description |
|---|---|---|
| `Start` | `SchedulerMoment` | Start of the slot. |
| `Duration` | `TimeSpan` | Slot length — `SlotMinutes` for a cell tapped on the timeline, one day for a cell tapped in a month. |
| `End` | `SchedulerMoment` | `Start + Duration`. |
| `Date` | `DateOnly` | Calendar day the slot falls on. |

### `SchedulerAppointmentCollection<T>`

An observable appointments collection with range methods, so a host can mutate its data in bulk.
Optional: it is a convenience for keeping one collection and changing it in place, not a requirement.
`ItemsSource` accepts any `IEnumerable<ISchedulerAppointment>`, with or without change notification.
`T` is your own appointment type — any class implementing `ISchedulerAppointment`.

```csharp
public class SchedulerAppointmentCollection<T> : ObservableCollection<T>
    where T : class, ISchedulerAppointment
{
    public SchedulerAppointmentCollection();
    public SchedulerAppointmentCollection(IEnumerable<T> items);

    public void AddRange(IEnumerable<T> items);
    public void RemoveRange(IEnumerable<T> items);
    public void RemoveRange(int index, int count);
    public void ReplaceRange(int index, int count, IEnumerable<T> items);
}
```

| Member | Raises one | Carrying |
|---|---|---|
| `AddRange` | `Add` | the appended items, from the index the first landed on |
| `RemoveRange(IEnumerable<T>)` | `Remove`, or `Reset` when the items did not sit together | the removed items and where the run began |
| `RemoveRange(int, int)` | `Remove` | the removed items and `index` |
| `ReplaceRange(int, int, IEnumerable<T>)` | `Replace`, or `Add`/`Remove` when one side is empty, or `Reset` when the lengths differ | the new and old items and `index` |

The framework's `ObservableCollection<T>` deliberately has no range methods
(see <https://github.com/dotnet/runtime/issues/18087>), so adding a month of appointments means one
event per appointment, and a host loading several months pays hundreds of events. This collection's
range methods change a whole range and raise a single event for it. Keep everything you have loaded
in one instance and append with `AddRange` rather than rebuilding and re-assigning `ItemsSource`. To
reload everything at once, `ReplaceRange(0, Count, everything)` is the one-event way to do it.

**The event says what changed.** Each range method reports the precise action, with `NewItems`,
`OldItems` and the starting index, for every change a single notification can describe. Some cannot
be described by one: `NotifyCollectionChangedEventArgs` states a multi-item add or remove as a run of
items from a single index, so a scattered removal — or a replacement of a different length than the
range it replaces — has no faithful single-event form. Those report `Reset`, meaning "re-read the
collection", rather than a payload that would put items in the wrong place. Handle `Reset` whatever
you do with the payloads; a plain `Clear()` raises one too.

The scheduler itself reads no payload — it repopulates on any change and coalesces bursts, which is
why a `Reset` costs it nothing. The payloads are for your other consumers: the same collection bound
to a list elsewhere, or your own diagnostics.

Null sources throw `ArgumentNullException`, a range that changes nothing raises nothing, and an
out-of-range `index`/`count` throws as `List<T>` would. `RemoveRange(IEnumerable<T>)` matches items
with `EqualityComparer<T>.Default`, **not** by `ISchedulerAppointment.Key` — so pass the instance
that is in the collection, not the new one you built to replace it.

---

## Event argument types

### `SchedulerCellTappedEventArgs`

| Member | Type | Description |
|---|---|---|
| `Slot` | `SchedulerTimeSlot` | The tapped cell. |

### `SchedulerAppointmentTappedEventArgs`

| Member | Type | Description |
|---|---|---|
| `Appointment` | `ISchedulerAppointment` | The tapped appointment. |

### `SchedulerAppointmentDragStartingEventArgs`

| Member | Type | Description |
|---|---|---|
| `Appointment` | `ISchedulerAppointment` | The appointment about to be picked up. |
| `Cancel` | `bool` (settable) | Set `true` to refuse the drag. The press falls through as an ordinary touch. |

This is the right place to veto a drag — read-only items, items owned by an external calendar, or an
offline app. It is raised synchronously.

### `SchedulerAppointmentDropTargetChangedEventArgs`

| Member | Type | Description |
|---|---|---|
| `Appointment` | `ISchedulerAppointment` | The appointment being dragged, resolved against the current `ItemsSource`. |
| `DropStart` | `SchedulerMoment` | The boundary it has moved to. Where it would land if released now; the drag may still move on or be cancelled. |

Raised once per boundary crossed, which makes it the hook for feedback a person should feel one step
at a time — a short haptic tick is the obvious use. Do not treat it as a commitment: only
`AppointmentDropped` says where the appointment actually went. Edge paging into an adjacent week
raises it too, since the drop target genuinely moved.

### `SchedulerAppointmentDroppedEventArgs`

| Member | Type | Description |
|---|---|---|
| `Appointment` | `ISchedulerAppointment` | The dropped appointment. |
| `DropStart` | `SchedulerMoment` | Snapped start it was dropped on. |

There is nothing to cancel: the calendar is laid out from `ItemsSource` as it reads the moment your
handler returns, so making the change is how a drop is accepted and doing nothing is how it is
refused.

```csharp
scheduler.AppointmentDropped += async (_, e) =>
{
    var lesson = (Lesson)e.Appointment;
    var start = e.DropStart.WallClock;
    var moved = lesson with { Start = start, End = start + (lesson.End - lesson.Start) };

    // Applied before the first await, so the lesson is drawn at its new time straight away.
    appointments.Replace(lesson, moved);

    if (!await api.MoveAsync(moved.Id, e.DropStart.ToDateTimeUtc()))
        appointments.Replace(moved, lesson);
};
```

Applying the move after an `await` is not wrong, only visibly worse: the appointment is drawn back at
its old time when the handler returns and jumps forward when the change lands.

### `SchedulerHeaderTappedEventArgs`

| Member | Type | Meaning |
|---|---|---|
| `Date` | `SchedulerMoment` | Midnight on the day whose header was tapped. |

Raised only while `ViewMode` is `Timeline`. The all-day strip is part of the header: a tap on one of
its bars is `AppointmentTapped`. A tap on a `+N` count expands the strip, and a tap on empty space
reports that column's day here. A month's header names weekdays rather than dates, while an agenda
names days in its leading gutter. Tap a month cell or agenda space instead — `CellTapped`
reports the whole day.

A natural use is drilling in from a week to a single day:

```csharp
scheduler.HeaderTapped += (_, e) =>
{
    scheduler.DisplayDate = e.Date.WallClock;
    scheduler.VisibleDays = 1;
};
```

The two may be set in either order — which matters for a host that binds both, where the order is the
framework's rather than yours. Either way you get one transition onto the day asked for, rather than an
expansion onto the day last opened followed by a move across to this one.

That holds for a day the calendar is already showing, which is what a header tap gives you. Opening a
day on another page is a change of period as well as a change of day count: set `VisibleDays` first and
it is one movement, set `DisplayDate` first and the calendar travels to that period before zooming.

### `SchedulerTimeGutterTappedEventArgs`

| Member | Type | Meaning |
|---|---|---|
| `Time` | `TimeSpan` | Time of day at the point tapped, floored to `SlotMinutes` and held inside the day window. |

A time of day rather than a `DateTime`, because the gutter runs alongside every day on the page at
once — a tap on it names an hour, not a date. Read `DisplayDate` if you need to pair it with one.

Floored, the same way `CellTapped` is: what a tap names begins at or before the point touched,
so tapping just below an hour line gives that hour rather than the next. The last slot of the day
starts one interval before `EndHour`.

### `SchedulerVisibleDatesChangedEventArgs`

| Member | Type | Description |
|---|---|---|
| `VisibleDates` | `IReadOnlyList<SchedulerMoment>` | The dates the active surface exposes: `VisibleDays` on a timeline, 42 on a month, and the whole loaded range in an agenda. |
| `PrefetchFrom` | `SchedulerMoment` | Beginning of the range the host should have loaded. |
| `PrefetchTo` | `SchedulerMoment` | End of the range the host should have loaded. |

Timeline and month surfaces render three pages. Loading `PrefetchFrom`–`PrefetchTo` rather than just
`VisibleDates` is what keeps the next swipe from showing an empty page. An agenda has one vertical
surface, so all three values describe its current loaded range.

---

## Using it from Blazor

The control has no Blazor dependency. A wrapper is generated by
`BlazorBindings.Maui.ComponentGenerator` from an attribute in the host app's `Properties/Elements.cs`:

```csharp
[assembly: GenerateComponent(typeof(SchedulerView),
    MakeItemsGeneric = false,
    PropertyChangedEvents = [nameof(SchedulerView.DisplayDate), nameof(SchedulerView.SelectedSlot)],
    GenericProperties =
    [
        $"{nameof(SchedulerView.AppointmentTemplate)}:Owlery.Maui.Scheduler.ISchedulerAppointment",
        $"{nameof(SchedulerView.MonthAppointmentTemplate)}:Owlery.Maui.Scheduler.ISchedulerAppointment",
        $"{nameof(SchedulerView.AgendaAppointmentTemplate)}:Owlery.Maui.Scheduler.ISchedulerAppointment",
        $"{nameof(SchedulerView.AgendaSectionTemplate)}:Owlery.Maui.Scheduler.SchedulerAgendaSection"
    ])]
```

Names differ on the Blazor side:

| MAUI member | Blazor parameter |
|---|---|
| `AppointmentTemplate` (`DataTemplate`) | `AppointmentTemplate` (`RenderFragment<ISchedulerAppointment>`) |
| `AgendaAppointmentTemplate` (`DataTemplate`) | Generated generic template parameter for `ISchedulerAppointment` when included in the host's generator configuration. |
| `AgendaSectionTemplate` (`DataTemplate`) | Generated generic template parameter for `SchedulerAgendaSection` when included in the host's generator configuration. |
| `CellSelectionTemplate` (`DataTemplate`) | `CellSelectionTemplate` (`RenderFragment`, no context) |
| `DisplayDate` | `DisplayDate` + `DisplayDateChanged` → `@bind-DisplayDate` |
| `SelectedSlot` | `SelectedSlot` + `SelectedSlotChanged` → `@bind-SelectedSlot` |
| `VisibleDays` | `VisibleDays` + `VisibleDaysChanged` → `@bind-VisibleDays` |
| `CellTapped` | `OnCellTapped` |
| `AppointmentTapped` | `OnAppointmentTapped` |
| `AppointmentDragStarting` | `OnAppointmentDragStarting` |
| `AppointmentDropTargetChanged` | `OnAppointmentDropTargetChanged` |
| `AppointmentDropped` | `OnAppointmentDropped` |
| `HeaderTapped` | `OnHeaderTapped` |
| `TimeGutterTapped` | `OnTimeGutterTapped` |
| `VisibleDatesChanged` | `OnVisibleDatesChanged` |

Value properties keep their names and become nullable parameters. Example:

```razor
<SchedulerView @bind-DisplayDate="displayDate"
                   @bind-SelectedSlot="selectedSlot"
                   @bind-VisibleDays="visibleDays"
                   ItemsSource="appointments"
                   TimeZone="TimeZoneHelper.GetSelectedTimeZone()"
                   StartHour="8"
                   EndHour="23"
                   OnVisibleDatesChanged="OnVisibleDatesChanged"
                   OnAppointmentTapped="OnAppointmentTapped">
    <AppointmentTemplate>
        @if (context is SessionAppointment appointment)
        {
            <WeekViewAppointment Session="appointment.Session" />
        }
    </AppointmentTemplate>
</SchedulerView>
```

Regenerate with `dotnet generate-maui-blazor-components` after changing the control's public surface.

---

## Behaviour worth knowing

**Keep everything loaded; the control filters.** `ItemsSource` may hold any span the host likes — the
control picks out what belongs to each rendered week, month or agenda window. Do not trim the collection
when a period scrolls off screen: keep the whole loaded range in one collection and change it in place.
`SchedulerAppointmentCollection<T>` is the easiest way to do a bulk change in one event; the framework's
`ObservableCollection<T>` has no range methods, so without it a bulk change is one event per item.

The control watches your collection only while it is loaded — it unsubscribes on `Unloaded` and
subscribes again on `Loaded`, so a collection that outlives the view does not keep the view alive.
Nothing is missed by that: the collection is read again on reload, so changes made while the view was
off screen show up when it comes back.

**Appointments are immutable; the collection is what changes.** The control watches the collection
and rebuilds from it — it never watches an appointment's properties, so mutating one in place is
invisible to it. Replace the instance instead, keeping its `Key`. See
[`ISchedulerAppointment`](#ischedulerappointment).

**You are never made to convert.** Supply plain `DateTime`s and nothing is converted — 10:00 is drawn
at 10:00 and reported back as 10:00. Supply UTC and it is placed where that instant falls on the view's
clock, and `SchedulerMoment.ToDateTimeUtc()` gives you UTC back. Neither host has to do the other one's
conversion; see [`ISchedulerAppointment`](#ischedulerappointment) and
[`SchedulerMoment`](#schedulermoment).

**The grid is not daylight-saving aware.** Every day is a uniform `StartHour`–`EndHour` band, so on the
two days a year the view's own zone shifts: an hour that occurs twice is drawn once and appointments in
it stack, an hour that does not occur is still drawn, and an appointment spanning the change is drawn
an hour short or long. Asking a reading in the missing hour for its instant resolves rather than
throwing.

**`Cancel` is read synchronously.** `AppointmentDragStarting` — the one cancellable event — checks
`Cancel` the moment the handler returns. An `async` handler must do its validation *before* its first
`await`; anything after it is too late to veto. Checks that must block a drag therefore belong there
rather than at the drop.

**Events hand you a live instance.** Dragging across periods pages the calendar, which raises
`VisibleDatesChanged` and will typically make you load data and rebuild your collection mid-gesture.
The appointment carried by `AppointmentTapped`, `AppointmentDragStarting` and `AppointmentDropped` is
resolved against your current `ItemsSource` by `Key` before the event is raised, so acting on what you
were given acts on something you are still displaying. This is why `Key` is on the interface.

**A drop settles from your model, not from the gesture.** The control never mutates your data, and it
holds nothing back waiting to hear from you: when your `AppointmentDropped` handler returns, the
calendar is laid out from `ItemsSource` as it reads at that moment. Apply the move there and the
appointment is drawn at its new time; leave the model alone and it is drawn where it already was.
Nothing further is owed — an update that fails later is put right by changing the appointments back,
which the control observes like any other change.

**A drag leaves a faded copy behind.** While an appointment is being moved, the place it came from
keeps showing it at half opacity. Both that copy and the one under the finger come from
`AppointmentTemplate`, so nothing extra is needed to support it.

**Not supported.** Multi-week grids; timed appointments spanning midnight, which are drawn on the day
they start; dragging an all-day appointment; resizing an appointment by its edges. See [design §14](design/README.md).
