# Appointments

How existing items are placed and presented on the grid.

## Placement

**APT-1** An appointment appears in the column for its day, with its top edge at its start time and
its bottom edge at its end time, less the one-pixel inset described in APT-16, so its position and
length can be read directly off the timeline.

**APT-2** An appointment shorter than a slot is still drawn large enough to be seen and
comfortably tapped.

**APT-3** An appointment that starts before the day window opens, or ends after it closes, is trimmed
to the visible hours. Its remaining portion stays in the correct position.

**APT-4** A timed appointment continuing past midnight is shown only on the day it starts. Only
all-day appointments span days (APT-17 onwards).

**APT-5** Appointments outside the visible week are not drawn.

**APT-16** An appointment's box keeps a one-pixel inset on all four edges — the same breathing space
vertically as horizontally. Where one appointment ends as another begins, both boxes pull back from
the shared edge, so the grid line they meet on stays visible instead of being covered from both
sides.

## Overlapping appointments

**APT-6** Appointments that overlap in time on the same day are shown side by side within that day's
column. None is hidden behind another.

**APT-7** Overlapping appointments share the width of the day column equally.

**APT-8** Appointments that do not overlap each use the full width of the column, even when other
appointments elsewhere on the same day are sharing.

**APT-9** A group of overlapping appointments is laid out independently of the rest of the day: a
crowded morning does not narrow an uncontested afternoon.

## Appearance

**APT-10** The appearance of an appointment — colour, text, icons, layout — is supplied by the host
app, not fixed by the view. This is what allows different kinds of item to be told apart at a glance:
cancelled, unpaid, imported from elsewhere, and so on.

**APT-11** The view positions and sizes appointments; it does not alter what the host draws inside
them.

**APT-12** When an appointment's details change, its appearance updates in place without the person
losing their scroll position or the calendar flickering.

**APT-13** Appointments are drawn above the grid and below anything being dragged.

## All-day appointments

**APT-17** The host can mark an appointment as all-day. It then covers whole calendar dates rather
than a span of time, and is never drawn on the hour grid.

**APT-18** An all-day appointment's dates are the dates the host gave, for every viewer. They are not
moved by the calendar's time zone, the appointment's own zone, or how the host's values are stamped:
a birthday on the 7th is on the 7th everywhere.

**APT-19** An all-day appointment ending at midnight ends the day before; one ending at any other time
includes the day it ends on. One whose end is not after its start covers its start day alone.

**APT-20** On the timeline, all-day appointments sit in a strip beneath the day headers, each one a
single bar across every visible day it covers, cut at the edges of the visible days. The strip stays
in place while the hours scroll beneath it.

**APT-21** Bars that share a day are stacked rather than overlapped: earliest first, then longest,
otherwise in the host's order, each on the highest line free across all of its days. A bar keeps one
line along its whole length.

**APT-22** The strip is only as tall as the days on screen need, and takes no space at all when none
of them has anything all-day; days off screen, including the ones a swipe would bring in, do not
count at rest. During a swipe or navigation slide its height moves from one page's to the other's in
step with the pages, so it has arrived when the slide settles. Throughout, the hours stay where they
were on screen: the strip covers the top of them rather than pushing them down. The one exception is
a strip closing while the timeline is scrolled to within its height of the top of the day, where the
hours move down by the difference. A drag in progress keeps tracking the time under the finger.

**APT-23** The strip starts collapsed and shows up to three lines by default. The host can change
that limit. A day with more than fits gives its last line to a count of what is hidden. A bar that
does not fit on all its days is counted on each of them so that it never appears to end early.

**APT-23a** Tapping the count expands the strip. It can take the entire area below the day
headers. Any part beyond the bottom of the calendar is clipped, without vertical scrolling or a
hidden-appointment count. On pages that can overflow when collapsed, tapping the chevron or anywhere
in the gutter beside the visible strip toggles it. The chevron sits beside the last line when
collapsed and at the bottom of the visible strip when expanded. As a swipe shrinks the strip, the
chevron stops at the edge of the day header and fades with the remaining strip. In a short viewport
or narrow gutter, the chevron sits in the day header so the strip can still be collapsed. The expanded state remains selected
through navigation, including pages with a short or empty strip. The host can also read or set
that state.

**APT-24** All-day appointments are drawn from the same template as timed ones, which can tell them
apart.

**APT-24a** A bar cut at the edge of a page or of a month's week row tells its template which ends
were cut, so an appointment that runs on past the days in view can be drawn differently from one
that ends there.

## Reacting to changes

**APT-14** When the host supplies a different set of appointments, the calendar reflects it without
requiring the person to navigate away and back.

**APT-15** Adding, removing or moving appointments does not disturb the visible week or the scroll
position.
