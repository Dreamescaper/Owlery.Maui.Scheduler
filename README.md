# Owlery.Maui.Scheduler

A .NET MAUI week-view scheduler control, built from plain MAUI primitives — no XAML, no Blazor, and
exactly one package reference of its own.

[![NuGet](https://img.shields.io/nuget/v/Owlery.Maui.Scheduler.svg)](https://www.nuget.org/packages/Owlery.Maui.Scheduler/)

- Infinite horizontal paging through weeks, three days or a single day, plus month and agenda surfaces.
- Drag-and-drop rescheduling, including across weeks by holding at the edge.
- A drawn grid — hour lines, configurable sub-hour marks, non-working days and hours, today.
- Semantic colours as ordinary bindable properties, so a MAUI `Style` or `AppThemeBinding` is the theme.
- Appointment views are pooled and rebound, never rebuilt.
- Android, iOS and Windows.

![A week in the scheduler: coloured appointment boxes, all-day bars under the day headers, today's column shaded and circled, and a red current-time line](docs/images/timeline-week.png)

*The sample app: a week of generated appointments, all-day bars in the strip under the day headers,
today's column shaded and circled, and the current time marked in red.*

## Getting started

```sh
dotnet add package Owlery.Maui.Scheduler
```

The control needs one line from the host, because MAUI gives a library no way to register a handler
for itself:

```csharp
builder.UseOwleryScheduler();
```

Then supply appointments and respond to what the user did:

```csharp
new SchedulerView
{
    ItemsSource = appointments,          // IEnumerable<ISchedulerAppointment>
    AppointmentTemplate = template,
    SlotMinutes = 60,                    // a tap selects a whole hour
    DragSnapMinutes = 15,                // a drag lands on the quarter
}
```

`VisibleDatesChanged` is the data-loading hook: it reports the range on screen plus a prefetch window,
including on first layout.

See [`docs/getting-started.md`](docs/getting-started.md) for a complete first page — a minimal
appointment template, the data-loading loop, and what the control deliberately leaves to the host.

## The three surfaces

The same control shows a run of days as a timeline, a calendar month, or a continuous agenda. They are
different surfaces rather than skins of one layout, so not every property carries over — the
[API reference](docs/API.md#view-mode) says which.

| Three days | Month | Agenda |
|---|---|---|
| <img src="docs/images/timeline-three-days.png" width="270" alt="Timeline with three day columns, all-day bars cut at the page edges and marked as continuing"> | <img src="docs/images/month.png" width="270" alt="Month view: six week rows, appointment chips, all-day bars and a +2 more marker"> | <img src="docs/images/agenda.png" width="270" alt="Agenda: a vertical list grouped by day, with all-day and timed rows"> |

*`VisibleDays = 3`; `ViewMode = Month`; `ViewMode = Agenda`. The screenshots are the sample app on a
simulator with generated data; its knobs drawer writes straight to these properties, so each can be
tried live.*

## Documentation

| Document | Answers |
|---|---|
| [`docs/getting-started.md`](docs/getting-started.md) | The shortest path to a first working page |
| [`docs/API.md`](docs/API.md) | The public surface — properties, events, contracts, defaults |
| [`docs/design/`](docs/design/README.md) | Why it is built this way — decisions, alternatives rejected, costs |
| [`docs/requirements/`](docs/requirements/README.md) | What it does, as behaviour |
| [`AGENTS.md`](Owlery.Maui.Scheduler/AGENTS.md) | How to work on it |

## Repository layout

| Project | |
|---|---|
| `Owlery.Maui.Scheduler` | The control. Targets `net10.0`, `net10.0-android`, `net10.0-ios`, and `net10.0-windows10.0.19041.0` when built on Windows. |
| `Owlery.Maui.Scheduler.Sample` | A bare MAUI playground with a drawer of knobs bound to the public properties. |
| `Owlery.Maui.Scheduler.Tests` | Headless NUnit tests on `net10.0` — no simulator, no device. |

```sh
dotnet test Owlery.Maui.Scheduler.Tests/Owlery.Maui.Scheduler.Tests.csproj
dotnet build Owlery.Maui.Scheduler.Sample/Owlery.Maui.Scheduler.Sample.csproj -f net10.0-ios -t:Run
```

## Releasing

Versions come from [Nerdbank.GitVersioning](https://github.com/dotnet/Nerdbank.GitVersioning)
(`version.json`), so a release on tag `v0.1.4` publishes `0.1.4`.

Run the **Create release tag** workflow against a branch or commit. It tags that commit with the
version NBGV computes for it and pushes the tag — you never type a version number, so the tag and the
package cannot disagree.

Then create a GitHub release on that tag by hand — the GitHub UI, or
`gh release create <tag> --generate-notes --verify-tag`. Publishing that release runs
`.github/workflows/publish-nuget.yml`, which builds every target framework, runs the tests, and
pushes the package and symbols to nuget.org.

Creating the release by hand is deliberate. A release created with the built-in `GITHUB_TOKEN` raises
no event, so the publish workflow would never run, and a PAT would mean keeping a `RELEASE_TAG_TOKEN`
secret. Using your own identity raises the event without either. Authentication to nuget.org is
[Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing) — the workflow
proves its identity with a short-lived OIDC token, so there is no API key stored anywhere. That also
means the policy on nuget.org names this workflow file: renaming or moving it breaks publishing until
the policy is updated to match.

`workflow_dispatch` builds and packs without pushing, so the whole pipeline can be exercised before a
real release.

## License

MIT — see [LICENSE](LICENSE).
