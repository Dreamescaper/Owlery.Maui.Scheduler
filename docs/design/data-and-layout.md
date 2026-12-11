# Data and layout

What the control asks of a host, and how a day's overlapping appointments are packed into columns.

## 9. Data contract

The control does not fetch anything. It exposes:

- `ItemsSource` — a flat collection of `ISchedulerAppointment`, covering as wide a range as the host
  likes. The control picks out what belongs to the active surface. `INotifyCollectionChanged` is
  honoured, so the host can keep one collection and change it in place; assigning a new collection
  instance also works, and is what the page does today. The control filters the visible period itself,
  so the host keeps the whole loaded range and never trims it for periods that scrolled off screen.
  A bulk change is best made through a range operation — `SchedulerAppointmentCollection<T>` adds
  them, because the framework's `ObservableCollection` deliberately does not
  (<https://github.com/dotnet/runtime/issues/18087>) — so a month of appointments changed costs one
  notification instead of one per item. The control treats any change notification as "re-read the
  collection and repopulate the window", coalescing bursts into one rebuild, so a range method's
  single event is all it needs.

  Those range events carry their payload — `Add`, `Remove` or `Replace` with the items and the index
  — even though the control does not read it. The collection is public, so it is not only the
  scheduler's consumer: the same instance may be bound to a list elsewhere, and a notification that
  says what changed is worth more there than one that says only "something did". Where a single
  notification cannot describe the change faithfully the action is `Reset`, and there are exactly two
  such cases, both a limit of `NotifyCollectionChangedEventArgs` rather than a choice: a multi-item
  `Add`/`Remove` states one starting index for a run, so a scattered removal cannot be expressed, and
  neither can a replacement of a different length than the range it replaces, which is a removal and
  an addition at once. Reporting `Reset` there is the honest answer; a payload with an index the
  items were never at is not.

  Per-item incremental *rendering* remains out of scope, and the payload does not open it up.
  Appointments in a day are packed into overlap clusters (§10), so one added item changes the width
  and position of everything it overlaps, transitively — and the agenda is a measured row table where
  an inserted row shifts every row below it. There is no such thing as redrawing only the item that
  arrived. What would look like the saving is already taken: `PopulateSlot` reconciles by
  `ISchedulerAppointment.Key`, reusing views rather than rebuilding them, and rebinding writes only
  the values that actually differ, so an untouched appointment costs a lookup and two comparisons.
  Deriving the delta from identity rather than trusting an event's payload is also what lets it
  survive a host rebuilding its collection mid-gesture.

  The subscription lasts as long as the view is loaded, not as long as the property is set: it is
  dropped on `Unloaded` and taken again on `Loaded`. Telling hosts to keep one long-lived collection
  means the collection routinely outlives the view drawing it, and a subscription is a reference from
  the collection back to the view — so a view that never let go would be held alive by data it no
  longer draws, for as long as the host holds it. Nothing is lost by letting go: the collection is
  read afresh on every repopulate, so a change made while the view was away arrives with the rebuild
  that follows its reload.
- `ISchedulerAppointment` — implemented by the host's own type, and expected to be immutable. The
  control observes the collection, not its items: no member of the contract is a bindable property,
  nothing in it derives from `BindableObject`, and it does not require `INotifyPropertyChanged`. That
  is deliberate. Watching every appointment would mean a subscription per item — thousands of them at
  the range hosts are told to keep loaded — to catch a change the control already learns about from
  the collection, and it would put the host's model on a second notification path whose ordering
  against the first nobody would want to reason about. The cost of the choice is that a host mutating
  an appointment in place sees nothing happen, and then sees a repaint later when something unrelated
  reloads the window; the contract's documentation says so plainly, and a `record` with `with` makes
  the alternative a single line. Identity is `Key`, so a replaced instance lands on the view already
  showing it (§6).
- **Time zones.** `TimeZone` is the zone the calendar is displayed in: the axis appointments are
  placed on, and the clock behind *today* and the current-time line. It is not a claim about what the
  host's data means — that is the appointment's own business, and it says so two ways. `DateTimeKind`
  decides first: `Utc` and `Local` already carry a complete instant, so they are converted and the
  appointment's own zone is ignored beside them. `Unspecified` carries no instant, so
  `ISchedulerAppointment.TimeZone` speaks: `null` means floating and the time is drawn exactly as
  given, and a zone means the time is wall-clock there and is converted. `AppointmentTime.In` is the
  only place any of this is decided.

  The appointment's zone says what its times *mean*, never where to draw them. The grid has one time
  axis: if a per-item zone moved placement, an itinerary departing 14:00 Tokyo and arriving 18:00
  London would draw the departure four hours before the arrival on a London grid, when it is seven.
  Placement is always by resolved position. A host wanting to label an appointment in its own zone
  renders that in its template, which binds to the host's own type and can already say anything.

  Two readings have no honest answer and are given one anyway rather than throwing: a reading its
  zone skipped is moved forward by the gap, and a reading that happens twice is taken as its first
  occurrence. Throwing inside a layout pass over tens of thousands of items is not an option, and the
  same rule resolves `SchedulerMoment.ToDateTimeUtc`, so the question is answered identically from
  either direction.

  The floating and same-zone short-circuits are a design point, not an optimisation to be tidied away.
  §15 has the numbers: reading appointments as instants costs about 4× the layout, and as wall-clock
  in another zone about 16×, per slot, three slots per rebuild, over a range hosts are told to keep
  wholly loaded.

  There is no DST-aware geometry: every day is a uniform `StartHour`–`EndHour` band. Four things
  follow, all confined to two days a year in the view's zone, and all accepted. On the fall-back day
  01:00–02:00 occurs twice and is drawn once, so two appointments an hour apart stack. On the
  spring-forward day the grid draws an hour that does not exist, so a tap there names a reading its
  zone never had — hence the resolution rule above. An appointment spanning a transition is drawn an
  hour short or long. And one unusable band appears in spring. Making the geometry DST-aware is
  additive to all of this if it ever earns its place.
- **What the control reports back** is `SchedulerMoment`: a wall-clock reading plus the zone the
  calendar keeps. A fixed representation could not serve both kinds of host — wall-clock taxes a host
  whose backend stores instants, an instant taxes a host that never wanted to know what a zone is, and
  the control cannot infer which it is talking to, because a tap on empty space has no appointment to
  take a hint from. Carrying both and letting the caller ask needs no configuration and has no default
  that is wrong for half of them. Deliberately no implicit conversion to `DateTime`: the type exists
  so that "which of the two is this?" cannot be answered by accident.
- `VisibleDatesChanged` — raised whenever the active period changes, carrying the dates the surface
  exposes plus its prefetch range. A timeline reports its day columns and three pages, a month its 42
  cells and neighbouring grids, and an agenda its whole loaded vertical range.

This is what keeps recycling free of network latency: the host is told about a range wider than the
visible period, so horizontal rotation binds data that is already in memory.

**Time zones are the host's problem, deliberately.** Every `DateTime` crossing the API is wall-clock in
`TimeZone`. The control never converts. The mobile adapter (`SessionAppointment`) converts the UTC
timestamps once, in one place. This is a direct reaction to the timezone workarounds the Syncfusion
implementation needed.

---

## 10. Overlapping appointments

`AppointmentLayoutEngine` groups a day's appointments into clusters of transitively overlapping items,
then greedily assigns each item the first column free at its start time. Width is `1 / columnCount` of
the day, so a cluster of three renders as three equal columns.

Positions are produced as **fractions** of a day column rather than pixels, so a viewport resize
re-positions views without recomputing overlaps.

`TimelineSurface.BoundsFor` turns a position into a rectangle with a one-pixel gap on all four sides.
The horizontal gap keeps side-by-side columns apart; the vertical one does the same job on the time
axis. An appointment ending at 13:00 and one starting at 13:00 would otherwise meet exactly on the
13:00 grid line and cover it from both sides, and the line would disappear even though neither box is
hiding a line inside itself. The inset is applied unconditionally, so the result does not depend on
what else happens to be in the day.

It is only edges this fixes: an hour line that falls inside a single long appointment is still covered
by that appointment's box.

Appointments shorter than 15 minutes are still given a 15-minute box so they stay tappable, and a
timed appointment running past midnight is clipped to the visible window of its own day.

## 23. All-day appointments

An appointment opts in with `ISchedulerAppointment.IsAllDay`, a default interface member like
`TimeZone`, so existing implementations compile unchanged. Inferring it instead — a start and an end
both on midnight — was rejected: a timed booking from 00:00 to 24:00 is a real thing, and there would be
no way to say "this one is timed" short of nudging it off midnight.

### Dates, not instants

An all-day appointment's `Start` and `End` are read as calendar dates by `AppointmentTime.DaysOf`, and
nothing else about them is consulted — not the time of day, not `DateTimeKind`, not the appointment's
`TimeZone`, not the view's. That is the second of the two places a host's `DateTime` is interpreted,
beside `AppointmentTime.In`, and it deliberately does not route through `In`. The time-zone model
(`docs/plan/2026-09-03-timezone-model.md`) named this as the case where an instant is actively wrong: a
birthday stored as UTC midnight is the 6th for anyone west of Greenwich once converted. Hosts with an
instant-storing backend still get the right answer without having to know there is a question.

`End` is exclusive at midnight and inclusive otherwise, because hosts send both shapes — the midnight
after the last day (iCalendar's `DTEND`) and the last moment of the last day — and both mean the same
three days. An end on or before the start is one day rather than nothing, so a host that sends
`End == Start` for a single date gets that date.

### Packing

`AllDayLayoutEngine` packs bars greedily into lines across a run of columns: earliest first, then
longest, then the host's order, each on the lowest line free across all of its days. Greedy is what
every calendar does and what a reader expects; an optimal packing would move bars between lines as
neighbouring days change, which reads as the strip shuffling. A bar never changes line part-way
along. The same packer lays out the timeline's strip and each week row of a month.

What does not fit is decided by one rule for both, generalising the month cell's (§18): a column whose
contents all fit shows them all, otherwise its last line becomes a count. A bar spanning several
columns is shown only if it fits in every one; one that does not is counted in all of them rather than
drawn as a stub, which would read as the appointment ending early. Hiding it can push a neighbouring
column into overflow, which can hide a bar there in turn, so the rule is iterated to a fixed point — it
only ever adds overflow, so it settles, in practice in a pass or two.

### The timeline's strip lives in the header

The bars are on the header strip — the three-page `AbsoluteLayout` that already carries the day
headers and is translated by the pager offset (§8) — not on the scrolling surface. A row at the top of
the scrolling content would scroll away with the hours, and every calendar keeps it pinned. The header
strip is already outside the vertical scroll view and already mirrored to the pager, so it gets both
for free, and the header's existing `TapGestureRecognizer` is allowed there for exactly that reason
(§11). Taps on bars are resolved by arithmetic in `OnHeaderTapped`; the views stay input-transparent.

That puts them on a different parent from the grid's views, so they have a pool of their own
(`allDayPool`). It is still filled from `AppointmentTemplate` — one template (§6) — and only exists
because renting a view across two parents would reparent it on every rotation. The views are kept in
`PageSlot.AllDayViews`, apart from `PageSlot.Views` for the reason `SectionViews` is: hit-testing the
grid walks `Views` in surface space. `ShiftSlot`, `ApplyDayWidth` and `PlacedViews` each cover them, so
the rule that every drawn view belongs to a page (§6) holds for them too.

**Its height.** The strip is as tall as the page on screen needs. Sizing it to the busiest of the
three rendered pages was tried first, so that its height would hold still while a swipe showed two
pages at once; it reserved an empty strip over a day with nothing all-day whenever the day beside it
had something, which read as a bug. So at rest the height is the centre page's, and part-way through
a swipe or a navigation slide the strip shows the two pages' heights blended by the pager's progress,
recomputed on every pager scroll event. It has arrived by the time the slide settles, so the rotation
changes nothing on screen; the rotation itself is skipped while recentring, because its pages and its
offset only agree once both are written. A navigation slide jumps to the outgoing page before
animating, and at that offset the blend is the outgoing page's height, so the jump is invisible too.

A frame of that animation must not lay anything out. The first version did — it resized the header
and the body on every frame — and at a week of 500 appointments a month it took late frames from
19–23% to 26–29% and the worst from ~160 to ~215 ms (`PerfRun`, iOS 26.5 simulator, two runs each).
So `StripAt` gives three heights. The body is laid out against the smaller of the two pages' strips
and the header against the larger, each written once, as the swipe starts or settles. What a frame
moves is the body's `TranslationY`, down by however much of the strip is shown past where the body is
laid out, with the gutter and the pager translated back up by as much so the hours stay put; the
header, which spans both rows of the root grid and sits beneath the body, shows through above it. The
rule beneath the strip is a `BoxView` translated to the shown height rather than painted on the
strip's canvas, which is three pages wide and was being repainted every frame to move one line. The
root grid clips, because a translated body would otherwise draw its bottom edge over whatever the
host put below the control. Measured the same way, that version came out at 20–24% and ~180 ms.

What makes that acceptable is that the hours do not move. The strip comes out of the body's height,
and `HoldHoursAcrossStripChange` scrolls the timeline by exactly what its laid-out height grew, so every hour
stays where it was on screen and the strip covers the top of the day instead of pushing it down. The
scroll has to land in the same frame as the header's new height, and the two arrive differently: the
height on the next layout pass, a scroll at once. So the change is recorded where the strip is sized
and applied from the body's own resize, which is that layout pass — along with the body's
translation, which is measured against the height the body actually has. A strip closing near the top of the
day has less above it to give back than it took, so there the hours move by the shortfall — and a drag
is corrected by that residue, since touch points arrive in the timeline's coordinates.

The collapsed strip uses the host's `AllDayMaxLines` (three by default). Overflow is drawn as
`+N` to fit even a narrow day column. Tapping a count or the gutter chevron sets the two-way
`IsAllDayExpanded` property. The expanded strip uses the same layout and packs every line.
Its visible height is capped by the arranged calendar content below the day headers. The header's
clip hides lines beyond that edge while leaving the collapsed line budget intact. The cap reads the
whole content height because the time grid may shrink to zero. The chevron translates with the
bottom edge of the shown strip, in line with `+N` when collapsed. Both directions of a swipe use
the same progress for the strip heights and the chevron fade. A page contributes its strip height
to the fade if it can overflow when collapsed, and zero otherwise. The chevron fades over one
line of that contribution and stops at the top of the strip. Its hit target is transparent while
it fades or until its page becomes current. The day header is a fallback for a short viewport or
narrow gutter. A separate touch target spans the gutter alongside the current strip so a tap can
toggle it at a fixed position. Its layout follows the strip's reach while its hit test uses the
height currently shown. It is a transparent `ContentView` rather than a `BoxView`: on Android a
`BoxView` whose colour is transparent or unset paints black. The chevron supplies the accessible action. The expansion state belongs
to the control.

Folding and unfolding reuse the three-height layout and scroll compensation from paging. The
transition lays out the all-day bars once and moves the edge of the body. During the transition the
scroll viewport uses the grid's background to cover bars below that edge, including between timed
appointments. When a swipe starts, the strip follows the pager again.

**A height change must not rebuild.** The strip changes the body's height, and a height change
reaches `UpdateViewport`, which used to apply geometry — re-laying out all three pages — for any
change on either axis. That height change happens on the very swipe or navigation slide that brought a
busier week in, and a rebuild there ends the slide (`RebuildAll` cuts it short) and repopulates pages
the rotation had just placed. A timeline lays nothing out against the body's height — its content is
measured in hours, and what reads the viewport reads it live — so a height-only change on a timeline
now stores the value and stops. A month still re-applies on height alone; its rows are a function of
it (§18).

### One appointment, several pieces

A month row and an agenda day each hold *a piece* of a multi-day appointment, so one appointment can be
two placements on one page: a bar from Saturday to Tuesday is two pieces of a month, and a three-day
holiday is three agenda rows. Reconciliation matched views by `Key` (§6), and treated two views
claiming one key as the out-of-contract duplicate it guards against — handing one back to the pool, to
be rented straight out again: the same views, but a rebind and a repaint on every refresh.

Placements therefore carry an `Identity`, which is the key unless the appointment is in pieces, in
which case it is the key plus where the piece sits — the row's first cell in a month, the date in an
agenda. Reconciliation reads a view's identity from the placement at its index, since
`PageSlot.Views` and `PageSlot.Positions` are parallel (and `DetachFromSlot` keeps them so). Identity
is not a wider key: everything handed back to the host still goes through `Resolve` by `Key`, and a
piece is still the host's appointment.

A piece also says whether it was cut. Once a bar is clipped to a page or a week row, its first and last
columns no longer say whether the appointment went on past them, so `AllDayLayoutEngine.SpansIn`
records it as it clips, and the placement carries it as `ContinuesBefore` / `ContinuesAfter`. The
control hands those to the template as read-only attached properties on the view rather than drawing
marks itself: the bar is the host's template, and the host knows how its own bars should say "goes on".
They are written before the binding context, because a pooled template typically reads everything in
`OnBindingContextChanged`; and they change without a rebind when a page is laid out one day later
and the same view is kept for the same appointment. Agenda rows do not carry them — a row is one day,
not a bar, and its section already shows which day it is.

### Interaction

All-day appointments can be tapped and not dragged. They are never in `PageSlot.Views` on a timeline,
so the long press never finds them, and on a month or agenda nothing is draggable anyway. Dragging one
to another day is a different gesture — it moves in whole days, along the strip — and dragging one onto
the grid turns it into a timed appointment with a duration nobody chose; neither was worth the
machinery for a first cut. A tap on the strip that misses a bar is a header tap for that column, so the
strip never swallows the tap a host uses to open a day.
