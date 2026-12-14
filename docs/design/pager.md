# 19. The pager is our own scroll view

`PagingScrollView` replaces MAUI's `ScrollView` on the horizontal axis. It exists because MAUI's
cannot do two things this control needs, and cannot be made to.

**It cannot page.** Paging is a platform setting MAUI does not surface, so a week only ever snapped
on iOS, where `UIScrollView.PagingEnabled` was reached for through `Handler.PlatformView`. Android
had nothing, which is what NAV-7 was about.

**Its offset arrives late.** `ScrollToAsync` goes through the handler and lands on a later pass. That
is the gap a frame was drawn in, between rotating the ring buffer and recentring on it ([section 3](paging.md)).

Subclassing was not an option on Android. The platform view there is a
`MauiScrollView : NestedScrollView` that grows an internal `MauiHorizontalScrollView` child when a
horizontal orientation is asked for, so paging would have had to be imposed across two nested view
classes participating in nested scrolling, neither of them ours.

## What each half does

The cross-platform half owns the offset, the request plumbing and `PageSettled`. `ScrollTo` is
deliberately a method and deliberately not awaitable: the caller needs the offset *changed* on
return, not merely requested.

On **iOS** the handler is thin — a `UIScrollView` with `PagingEnabled`, `Bounces = false` and
`DelaysContentTouches = false`, all of which the scheduler used to set on it from the outside.

On **Android** the snap is written by hand, following React Native's `ReactHorizontalScrollView`: a
fling is never allowed to run its course, a throwaway `OverScroller` predicts where it *would* have
landed, and that point is rounded to the nearest page. Rounding the predicted landing rather than the
offset at release is what makes a short flick move a page while a slow drag does not.

The snap is animated by a scroller this control owns, **not** `SmoothScrollTo`. That drives the
scroller inside `HorizontalScrollView`, which cannot be reached to stop — so the recentre that
follows a settle was overwritten on the scroller's next frame, and one swipe compounded into
several. Owning it also makes "has it arrived" exact instead of polled for.

On **Windows** the handler is a WinUI `ScrollViewer`, which is the closest of the three to iOS: it
snaps natively once its content supplies regular snap points, and the content panel supplies one per
page (`HorizontalSnapPointsType.MandatorySingle`, so one page per release). The vertical axis is
disabled rather than hidden, so the content is measured against the height the pages must fill.

What Windows lacks is one "scrolling has come to rest" callback covering a touch release, a touchpad
swipe and an animated `ChangeView` alike. Rest is therefore read from the last `ViewChanged` of a
change, the one whose `IsIntermediate` is false. A touch brackets its scroll with
`DirectManipulationStarted`/`Completed`; a touchpad or a horizontal wheel raises neither, so a move
that nothing asked for and no relayout explains is taken to be the user's, followed live and settled
when it comes to rest. A rest between two pages, which the snap points should prevent but do not
promise, is snapped to the nearest one from there. The handler holds the offset the control last
asked for as the truth outside a user's scroll, for the reason the next section gives.

A mouse cannot drag a `ScrollViewer`. With a mouse, periods change through the host's navigation
(`DisplayDate`), a horizontal wheel or a shift-wheel, one page per notch; a touchpad swipes one page per swipe, and a touch
screen should, though none has been tried (§15). A **vertical** wheel over the pages scrolls the hours rather than turning the page: a
`ScrollViewer` that can only scroll sideways turns a vertical wheel into sideways scrolling, so the
content panel handles the wheel before the pager sees it and scrolls the vertical scroll view above
by hand — handling it there also keeps it from ever reaching that scroll view. A touchpad can emit
separate wheel events for both axes in one gesture. In the Windows sample, small sideways deltas
during a vertical scroll could trigger the pager's native snap.

Two Windows-only prototypes put both axes in a single scroller with rails and horizontal snap
points. The `ScrollViewer` version still paged during mostly vertical touchpad input. The newer
`ScrollView` version could change both offsets in the same gesture. On the tested touchpad,
combining the two scroll surfaces therefore did not provide reliable axis locking.

The content panel therefore handles **horizontal** wheel input too, so the `ScrollViewer` never
scrolls on a wheel or a touchpad. Left to it, a touchpad swipe, a stream of small horizontal wheel
events, went to the next snap point again and again and ran on over several days. Windows reports no
start or end of a touchpad gesture, only its steps (no `DirectManipulation` events either, on the
touchpad measured), so the handler infers them:

- A gesture ends after 200ms without an event, or after 80ms when the last step was tiny (10 or
  less): a swipe's inertia fades to steps of 3 to 7 before it stops.
- A gesture is locked to the axis it moves along first (20 units in). A vertical gesture scrolls
  the hours and ignores sideways steps, which is the axis locking the prototypes lacked; a
  horizontal one ignores vertical steps.
- A horizontal gesture turns one page once it has moved 60, by an animated scroll to the next page,
  settled like a user's scroll.
- Quick swipes in succession reach the handler as a single stream with no pause, Windows
  accelerating them to steps of thousands. The same gesture may turn another page 400ms after the
  last one if its current step is still 200 or more; one swipe's inertia has faded below that by
  then.

Tried and dropped: ending a gesture when the steps grow again or reverse. A swipe ramps up before
its inertia fades, and often starts with a small step the other way, so both split one swipe into
several and turned extra pages, once even backwards.

`AllowSwipePaging` reuses the pager's `IsScrollEnabled` rather than adding a second switch to the
handlers: it already stops a swipe on every platform (`ScrollEnabled` on iOS, the intercept and the
fling on Android, `HorizontalScrollMode` and the wheel's page turn on Windows) while leaving the
control's own scrolls working, since slides and drags turn it off for themselves. Every place that
hands the pager back to the user — the end of a slide, the end of a drag, a switch to the timeline or
the month — gives it `AllowSwipePaging` instead of `true`.

## Things that were only found by running it

**Plain properties do not reach a handler.** `PageWidth` and `IsScrollEnabled` are not bindable —
nothing binds to them — so the mapper ran once at connect time, while `PageWidth` was still 0, and
never again. With no page width, every fling snapped to page 0 and swiping went *backwards*
regardless of direction. Both setters now call `Handler.UpdateValue`.

**An offset set before the first layout is lost.** UIKit accepts it — reading it straight back
reports exactly what was asked for — then resets it to zero once the view has a frame, so the
calendar opened one page early. Detecting that by reading the offset back therefore cannot work; the
absence of a frame is what identifies it. Android loses it the same way against a scroll range that
is still zero. Both handlers hold the request and re-apply it on layout.

**And a frame is not enough — the content has to reach the offset.** The same deferral, tested only
for a *zero* width, let the defect back in from the other side. Leaving the agenda re-pages the
surface from one viewport to three ([section 2](paging.md)), and the recentre onto the middle page is asked for
while the platform view still measures the agenda's single page: a frame and a content size, both
real, neither wide enough. iOS took the offset and clamped it to the old content on the next layout,
leaving the pager at rest between two pages with nothing outstanding to put it right — a day header
naming the wrong day, and every chip on the page clipped by the gutter's width. Android tested its
scroll range for this from the start; iOS was the one asking only whether the numbers were non-zero,
and now asks Android's question instead — which is also the one its own re-apply on layout was
already asking. §15 has the measurements.

Android's range, though, was read off the content's *measured* width, and `HorizontalScrollView.scrollTo`
clamps against its *laid-out* one. Between a measure and the layout that follows it, those differ. On
a cold start the recentre arrived with the pager 1080px wide and its content measured at 2831px but
still laid out at 0. The offset was judged to fit, written straight away, and clamped to zero. Nothing
was held back to re-apply, so the calendar opened on the leading page: the header and grid showed the
week before the one the title named, until the first navigation. The range is now read off the laid-out
width, which is what the clamp uses, so that request is deferred and applied by the layout that follows.

**State reset on `ACTION_DOWN` is never reset.** A `ViewGroup` does not intercept the down event —
the drawing surface underneath consumes it, which is how long-press-to-drag gets its touch-down — and
interception only begins once a drag is recognised. So a flag cleared on DOWN inside the scroll view's
`OnTouchEvent` is cleared exactly never. The flag saying "this release already flung" therefore stayed
set after the first fling, and every slow release stopped snapping: the pager just stayed wherever the
finger left it, between two pages. Fast flings kept working throughout, because `Fling` snaps without
consulting it — which is what made the failure look like it depended on velocity. The flag is now
scoped to a single release rather than to a gesture.

**An animated scroll on Android completes nothing by itself.** iOS reports a programmatic animation
finishing through `scrollViewDidEndScrollingAnimation`; Android has no counterpart, so an awaited
`ScrollToAsync(..., animated: true)` never returned. Edge-paging mid-drag clears its "a slide is in
flight" flag only once that await comes back, so the flag stayed set and the drop target was never
resolved again — the appointment followed the finger and refused to snap, for the rest of the drag.
The handler now completes any pending request when its own animator stops.

**A fling cut short by leaving the window never settles on iOS.** Switching a Shell tab or pushing a
page while the pager is still decelerating takes it out of the window, and UIKit stops the
deceleration there: the offset jumps to the page the fling was heading for, and `Scrolled` reports the
jump, but `scrollViewDidEndDecelerating` never comes. With no `PageSettled` the control never rotated,
so it came back resting on an outer page — the week before or after — while the title, `DisplayDate`
and the host all still described the centre one. A swipe onto the centre page put them back in step,
since that page needs no rotation, which is what made it look intermittent. The platform view now notes whether the user's scroll was still
moving when it left the window and, once it is back in one, the handler reads the offset afresh and
reports the page settled — a no-op if it is the centre page. §15 has the simulator run.

**A Shell flyout replaces the pager's platform view, and the new one starts at zero.** Moving between
flyout items in a host built on Shell keeps the page and the `SchedulerView` — its pages, its
`ScrollX`, the header strip's translation — but disconnects every handler and connects new ones, so
the pager comes back as a fresh `UIScrollView` at offset 0: the page before the centre one. Whether
anything moved it to the centre depended on what happened to follow. On the simulator a geometry pass
always did: `RebuildAll` recentred, the request was deferred because the new view had no content size
yet, and the layout that came next applied it. Two orderings leave it at zero instead, and they match
the two states seen on a device. If the recentre is deferred after the view's last layout pass, nothing
applies it — and the deferral reports the offset the view is at, so the headers follow the grid to the
week before. If no recentre follows the reconnect at all, the control keeps believing the centre page,
and the headers stay there while the grid shows the week before. That second state reproduces on both
platforms when a host disconnects the handlers itself and puts the view back, which is followed by no
rebuild. A newly connected handler on either platform now applies the offset the control already holds,
and a deferred offset on iOS asks for the layout that applies it rather than waiting for one to happen.
Android needs no counterpart to that half: a view with a deferred offset is always laid out again once
its content is.

**A programmatic slide on Android starts a frame late, on purpose.** A host's navigation lays out the
page it is about to slide onto and then asks for the slide, so the next frame carries that layout.
The scroller used to start the moment it was asked, and it takes its start time from the frame's
vsync — before that frame's layout — so the whole 250ms elapsed inside the one expensive frame and
the frame after it was already at rest. On a software-rendered emulator that frame measured 1.4s
(598ms of layout), and the slide came out as a cut; a device only shortens the problem into a slide
that begins with a jump. The request now records its target, lets one frame draw, and starts the
scroller in the draw after that. A swipe's snap is unaffected: nothing is laid out ahead of it.

One frame is not always enough, so a layout pass also re-arms the slide. On the same emulator running
on the host's GPU, a three-week jump laid the destination out in two passes, 290ms and then 110ms, and
the second landed just after the scroller had started. The scroller front-loads its motion, so the
first frame drawn after that pass was already four-fifths of the way across: a cut followed by a
small settle. A layout pass that arrives while a programmatic slide has armed but not yet moved now
restarts its clock the same way, a frame after the pass. A slide that has started moving is left
alone, so nothing on screen jumps back, and a slide is re-armed at most three times, so a view that
lays out on every frame delays one rather than holding it. On that emulator this turned one of two
recorded distant jumps from a cut into a visible slide; the other had a pass land after it started
moving. That remainder is the cost of laying out a page, which a device pays in tens of milliseconds
rather than hundreds.

**On Windows a slide's animation cancelled its own jump.** A navigation slide is a jump to the page
being left followed at once by an animated scroll to the centre ([section 3](paging.md)). `ChangeView`
applies on a later pass, so the animated call replaced the jump before it happened — from an offset
already at the centre, which moves nothing, raises no `ViewChanged`, and left the slide waiting for
an arrival that never came: the pager stopped taking swipes. The handler now issues the animation only
once the jump is reported landed, with a 100ms timeout in case the viewer coalesces the jump away and
reports nothing.

**On Windows the last page was a rounding error out of reach.** Its snap point sat exactly at the end
of the scroll range, which device-pixel rounding at some display scales put a fraction past the
viewer's maximum; the viewer then snapped a request for it back to the page before, so a slide to the
previous period never jumped. The content panel reports one pixel of blank past the last page, and
`ChangeView` targets are clamped to the scroll range.

**On Windows a relayout moves the offset by itself.** A new page width, or the gutter appearing when
the view mode changes, makes the `ScrollViewer` move or misreport its offset with nothing having asked.
Read as the user, that was a page turn. A move that arrives within 300ms of the viewer or its content
changing size is put back to the offset the control holds rather than reported.

**On Windows a jump during a resize came to rest a page further on.** Restoring a maximized window,
the control asks for the centre page at the new width while the viewer is still wide: the content
shrinks first and clamps the offset, and the jump asked for again once the viewport has shrunk came to
rest a page past it, on the snap point after. Nothing put it back: the jump was waited for, then given
up by its timeout, and the next period stayed on screen under the current one's header. A jump that
comes to rest elsewhere is now asked for again (at most three times), and a jump given up by the
timeout puts the viewer back on the control's offset.

**Android draws scroll content outside the scroll view.** MAUI leaves `ClipChildren` off on its
Android layout views so shadows can spill, which means the pager is drawn without being clipped to
its own bounds — and the pager's content is three pages wide with an opaque background, so the page
parked left of the viewport painted straight over the hour gutter beside it. Neither asking the
scroll view to clip nor clipping the grid around it puts that back. The gutter is drawn last with an
opaque background instead, which is what fixed chrome over scrolling content should have been doing
anyway.

## Measuring is not free once you own the handler

`PagingScrollView` is a `ContentView`, and MAUI would ordinarily give it `ContentViewHandler`, which
measures such a view **by measuring its content**. Writing our own handler on top of
`ViewHandler<PagingScrollView, MauiPagingScrollView>` quietly gave that up: the base implementation
asks the *platform* view how big it wants to be, and a scroll view — `UIScrollView` inheriting
`UIView.sizeThatFits`, and the Android equivalent — answers with its current bounds.

So the pager reported "as tall as I already am". It could still grow, because the hour gutter's own
`HeightRequest` pulls the surrounding grid row up and the pager fills the row, but nothing ever asked
it to shrink. Switching a timeline for a month, or reducing `HourHeight`, left the vertical scroll
view scrolling over a few hundred pixels of nothing. Measured on the simulator at `HourHeight` 60 → 20:

| | hour gutter | grid surface | pager |
|---|---|---|---|
| before | 900 → 300 | 900 → 300 | 900 → **900** |
| after | 900 → 300 | 900 → 300 | 900 → **300** |

`GetDesiredSize` now measures the cross-platform content, as `ContentViewHandler` would have. The
width is deliberately *not* the measured width: the content is three pages across and the pager is one
page wide, which is the entire point of it, so the constraint is returned instead.

The general lesson is worth more than the fix. **Taking over a handler takes over everything that
handler did**, including the parts that were never the reason for taking it over. The pager was
adopted for paging and offset control (above); its measurement came along silently and broke a month
that had not been written yet.

### And the override is iOS-only, which it was not at first

Applied to Android as well, it blanked the control completely. Every drawn thing — grid lines, day
separators, shading — vanished, and so did every appointment, while the hour gutter and the day
headers still rendered. The dividing line is the pager: everything inside it was unsized, everything
beside it was fine. The day headers also fell one page out of step with the title, because a
`PageSpan` of zero stacks all three of them at the same offset.

Measuring the cross-platform content from a handler satisfies MAUI's measure cache. On iOS nothing is
lost, because `LayoutSubviews` measures again on every pass. On Android it starves the pass that
matters: `MauiPagingContentViewGroup` measures *and then arranges* the same content, so a measure
already considered done leaves the arrange working from nothing. Constraining the width differently
does not help — measuring there at all is the problem. Android needs no counterpart, because its
platform view measures its child for itself.

The reason it survived review is worth recording too. The fix was verified on the emulator by reading
`ScrollView.ScrollY` across an injected swipe, and those numbers were correct: the scroll extents
really were fixed. Nothing in that check asked whether the control still drew anything, and a blank
grid scrolls exactly as well as a full one. It is the same trap as the tests in [`AGENTS.md`](../../Owlery.Maui.Scheduler/AGENTS.md) that passed
with and without the fix they were written for — measure the thing you changed, and you will not see
what you broke beside it.

### The gutter and the pager must be aligned the same way

Removing the override from Android exposed the defect underneath, which had been hidden the whole
time behind the blank grid. Whenever the hours are shorter than the screen — a small `HourHeight`, a
narrow day window — the scroll view leaves its row taller than the content, and the two platforms
distribute that slack differently. Measured on the emulator at `HourHeight` 24, with 360dp of hours in
a 675dp row:

| | height | placed at |
|---|---|---|
| `bodyGrid` (the row) | 675 | 0 |
| the surface, inside the pager | 360 | 0 |
| the gutter | 360 | **157.5** |

157.5 is exactly half the slack: Android stretches the pager and *centres* the gutter, which asks for
an explicit height. iOS centres the pager instead. Either way the two children of the row disagreed,
and the hour labels drifted away from the lines they name — by half the slack, in one direction on one
platform and the other direction on the other.

Both are pinned to `LayoutOptions.Start` for that reason. It is not a preference about where short
content should sit; it is the two of them having to agree, since one draws the hours and the other
labels them. Matching whichever alignment a platform happens to pick would only work on that platform.

## Registration

MAUI has no way for a library to register a handler on its own, so a host must call
`builder.UseOwleryScheduler()`. Without it the pager falls back to the handler for its base type and
simply does not scroll. That is the one line this control costs a host, and the reason it is worth
knowing about: everything else here is internal.

