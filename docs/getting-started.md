# Getting started

The shortest path from a new .NET MAUI app to a calendar the control draws. It stops at the first
working screen; [`API.md`](API.md) has the full surface, and
[the sample](../Owlery.Maui.Scheduler.Sample/README.md) is a complete host.

## 1. Add the package

```sh
dotnet add package Owlery.Maui.Scheduler
```

## 2. Register the handler

MAUI gives a library no way to register a handler on its own, so the host has to add one line:

```csharp
using Owlery.Maui.Scheduler;

builder
    .UseMauiApp<App>()
    .UseOwleryScheduler();
```

Without it the horizontal pager falls back to the handler for its base type and does not scroll.

## 3. Describe an appointment

Implement `ISchedulerAppointment` on your own type. Keep the domain object on it too — the instance
is the binding context the appointment template receives.

```csharp
using Owlery.Maui.Scheduler;

public sealed record Lesson(
    int Id,
    DateTime Start,
    DateTime End,
    string Title) : ISchedulerAppointment
{
    public object Key => Id;
    public string? Subject => Title;
}
```

`Key` is a stable identity: the control matches views to appointments by it, and resolves an event's
appointment against your current collection by key before handing it back. Plain `DateTime`s without
a `Kind` are floating — 10:00 is drawn at 10:00 in every
zone, which is the zero-configuration case. A `Utc` or `Local` value is treated as an instant instead;
the [contract](API.md#ischedulerappointment) has the table.

An appointment is a snapshot. The control watches the collection, never the properties on an
appointment, so a change is a new instance with the same `Key` rather than a mutation in place.

## 4. Give it a template

**The library does not provide a default appointment template.** The grid still draws without one,
but no appointments appear — what an appointment looks like is the host's decision. The smallest
template that shows something is a `Border` with one label:

```csharp
using Microsoft.Maui.Controls.Shapes;

public sealed class LessonView : Border
{
    private readonly Label title = new()
    {
        FontSize = 12,
        FontAttributes = FontAttributes.Bold
    };

    public LessonView()
    {
        Padding = 6;
        StrokeThickness = 0;
        StrokeShape = new RoundRectangle { CornerRadius = 6 };
        Content = title;
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();

        if (BindingContext is not Lesson lesson)
            return;

        BackgroundColor = Color.FromArgb("#DCE9F7");
        title.Text = lesson.Title;
    }
}
```

```csharp
var scheduler = new SchedulerView
{
    AppointmentTemplate = new DataTemplate(() => new LessonView())
};
```

### Template rules

- Views are pooled and rebound, never rebuilt. Build the whole subtree once, and read the current
  appointment in `OnBindingContextChanged` rather than capturing one in the constructor.
- One template serves every appointment. A `DataTemplateSelector` is refused where it is assigned;
  build the variants inside the template and show the one that applies.
- `Month` and `Agenda` fall back to `AppointmentTemplate` when their own template is unset. They work,
  but a timeline box rarely reads well as a one-line chip — provide `MonthAppointmentTemplate` and
  `AgendaAppointmentTemplate` when you use those surfaces.
- An all-day appointment uses the same template. Branch inside it on your own `IsAllDay`; the timeline
  strip gives each bar one line about 20 units tall.

[`API.md`](API.md#data-and-templates) covers the pooling contract and the alternative of returning
the same instance for an unchanged appointment.

## 5. Load the dates it asks for

The control fetches nothing. It reports the range it needs and the host supplies the items:

```csharp
using Owlery.Maui.Scheduler;

public sealed class CalendarPage : ContentPage
{
    public CalendarPage()
    {
        var scheduler = new SchedulerView
        {
            AppointmentTemplate = new DataTemplate(() => new LessonView())
        };

        scheduler.VisibleDatesChanged += async (_, e) =>
        {
            scheduler.ItemsSource = await LoadLessonsAsync(
                e.PrefetchFrom.WallClock,
                e.PrefetchTo.WallClock);
        };

        Content = scheduler;
    }
}
```

`LoadLessonsAsync` is the host's own loader: a backend call, a device calendar query, or an in-memory
list. `VisibleDatesChanged` is raised on first layout and whenever the visible period changes.
`PrefetchFrom`–`PrefetchTo` is wider than the pixels on screen: loading that range is what keeps the
next swipe from showing an empty page. Each value is a `SchedulerMoment` — wall-clock time in the
calendar's `TimeZone` plus that zone. Read `WallClock` for a wall-clock backend, or call
`ToDateTimeUtc()` for one that stores instants.

That is the whole first-run setup: a week of appointments, paged by swiping.

## What the library leaves to you

The control is a renderer and an input reporter. Anything that depends on what an appointment *means*
in your application is deliberately left out, because two calendars rarely agree on it.

### Appointment appearance

There is no built-in template and no default colours for your items. That is the point of
`AppointmentTemplate`: the control owns the grid, you own the content. [Step 4](#4-give-it-a-template)
has the minimal version; [the design notes](design/appointment-views.md) explain why templates are
pooled.

### Device calendar integration

The library never reads or writes the device calendar. It does not use EventKit or CalendarContract,
request calendar permissions, or sync in either direction. Map whatever source you already have to
`ISchedulerAppointment`:

- A read-only host loads device events and draws them.
- A write-through host also applies `AppointmentDropped` with the platform's event store.
- A server-backed host ignores the device calendar entirely.

Those are different products, so the control does not choose one.

### Recurrences

There is no `RRULE`, series object, or "edit this occurrence" model. Expand recurrences in the host
into one appointment per occurrence, each with its own `Key`. Whether changing an occurrence changes
the series, the exception list, or only that instance is your domain's decision, not the calendar's.

### Creating, editing and saving

The control reports intent — `CellTapped`, `AppointmentTapped`, `AppointmentDropped` — but opens no
editor and owns no storage. A host that creates appointments on tap, one that opens a detail page, and
one that is read-only all start from the same events.

## Next

- [`API.md`](API.md) — every property, event and contract.
- [`requirements/`](requirements/README.md) — what the control does, as behaviour.
- [`design/`](design/README.md) — why it is built this way.
- [`Owlery.Maui.Scheduler.Sample/`](../Owlery.Maui.Scheduler.Sample/README.md) — the sample host, with a
  knobs drawer that writes straight to the public properties.
