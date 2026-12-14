# Navigation and the time axis

How the scheduler decides what is on screen, and how someone moves around it.

## The visible week

**NAV-1** The view shows a run of consecutive days, side by side, one column each.

**NAV-1a** How many days is configurable: a week, three days, or a single day. Anything from one to
seven works, so a working week of five is available too. Seven is the default.

**NAV-1b** The columns divide the width between them, so fewer days means wider columns.

**NAV-2** Which day the week starts on is configurable. Monday is the default. It applies only when a
full week is shown; a shorter run starts on the date being displayed, so that today leads.

**NAV-3** Each day column is headed by an abbreviated day name and the day number, both in the
person's language and regional format.

**NAV-4** Day headers stay in place while the timeline is scrolled vertically. They move with the days
when weeks are changed.

## Moving between weeks

**NAV-5** Swiping horizontally moves to the previous or next week. There is no limit in either
direction — any week, past or future, can be reached by continuing to swipe.

**NAV-6** One swipe moves exactly one page — a week, three days or a day, whichever is being shown.

**NAV-7** The view commits to a week when the finger is lifted, not after the movement has come to
rest. A flick is enough; the person does not have to wait for the calendar to stop moving to find out
which week they landed on.

**NAV-8** A drag that is released without travelling far enough returns to the week it started on.

**NAV-9** Weeks that have not been swiped to are still prepared, so moving to an adjacent week does
not show a blank or partially drawn calendar.

**NAV-28** Changing how many days are shown expands or contracts the columns into their new width
rather than cutting from one layout to the other, so it is clear that the same calendar is being
looked at differently.

**NAV-28a** Opening a day that is on screen — changing the date and the day count together — reads as
one movement onto that day, in whichever order the host sets the two. It never expands onto the day
last opened and then travels to the one asked for. Opening a day that is *not* on screen is a change
of period as well, and shows as one when the date is set first.

**NAV-27** Neither axis rubber-bands past its content. There is no first or last week to come up
against, and pulling the grid away from the edge would only expose empty space behind it.

**NAV-10** The view reports the week currently shown, so the host can keep a title or date indicator
in step with it.

**NAV-11** The host can jump to any date. The view then shows the week containing that date. Jumping
to a date inside the week already shown changes nothing.

**NAV-11a** Jumping to another week slides across to it, in the direction it lies, rather than cutting
to it. A "next week" button moves the calendar the same way a swipe does, so it is clear which way it
went. A week further off than the one either side slides in the same way, by one page: a date in the
future comes in from the right and one in the past from the left, whatever the distance. The weeks in
between are not travelled through.

**NAV-11b** While a jump is sliding, the calendar takes no swipe; it answers one again as soon as the
slide has finished. The week being left keeps its appointments on screen until it has slid away.

**NAV-30** The host can turn swiping off, for when it moves between periods with its own buttons. The
calendar then takes no sideways swipe — nor, on Windows, a horizontal wheel or touchpad gesture — in
the timeline or the month, and keeps refusing them after a jump, a drag or a change of view. Jumps
(NAV-11) still slide, and an appointment held against an edge still pages to the next period (DND-25)
unless that is turned off too. Turning swiping back on takes effect at once, or when a slide in
progress ends (NAV-11b).

**NAV-29** Tapping the header above a day reports that day, so a host can offer the usual way into a
single day from a week. A month does not report it: its header names weekdays rather than dates, and
one column stands for six of them.

**NAV-29a** The all-day strip (APT-20) is part of the header. A tap on one of its bars reports that
appointment. A tap on a hidden-appointment count expands the strip (APT-23a). A tap in the remaining
space reports the day, as NAV-29.

## The vertical timeline

**NAV-12** Time runs from top to bottom over a configurable range of hours — 08:00 to 23:00 by
default. Times outside that range are not shown.

**NAV-13** Hour boundaries are marked, with lighter marks inside the hour, so a position can be read
off the grid without counting. How often those inner marks fall is configurable — every half hour by
default — and they can be turned off entirely, leaving the hour boundaries alone.

**NAV-14** Hour labels run down a fixed column on the leading edge and stay aligned with the grid as
it scrolls.

**NAV-15** Hour labels use the person's regional time format, 12- or 24-hour.

**NAV-16** The timeline scrolls vertically as one surface across all seven days: the days cannot get
out of vertical alignment with each other.

**NAV-17** Changing week does not change the vertical position. Somebody looking at 14:00 who swipes
to next week is still looking at 14:00.

**NAV-18** On opening, the view scrolls to shortly before the current time rather than to the top of
the day, so what is relevant now is on screen. If the current time falls before the day window, the
view opens at the start of it. A host can name the time it opens at instead, and that time is used in
place of the current one.

**NAV-18a** Coming back to the timeline from a month or an agenda opens it the same way as loading
does, at the named time or shortly before the current one. The surfaces share one vertical scroll and
a month has nothing to scroll, so the position the timeline was left at does not survive the visit;
arriving back at the top of the day window is not where anybody was. Where the opening time is too
late in the day for the hours below it to fill the screen, the view settles as far down as the day
goes rather than refusing to move.

## Today and the current time

**NAV-19** When current-day background highlighting is enabled, today's column is visually
distinguished from the rest of the week whenever it is on screen. When disabled, no background is
applied.

**NAV-19a** When the current-day circle is enabled, today's day number is drawn inside a filled circle
in the header, on the same column, whenever it is on screen. It is independent of the background:
either treatment may be enabled without the other. When disabled, the number is drawn like any other.

**NAV-20** A line across today's column marks the current time.

**NAV-21** The current-time line keeps up as time passes, without the person interacting with the
calendar.

**NAV-22** The current-time line is not drawn when the current time falls outside the day window.

**NAV-23** When the date changes while the calendar is open and either current-day treatment is
enabled, both the highlighted column and the circled day number move to the new day.

**NAV-24** When non-working-day shading is enabled, days outside the configured recurring working
week are shaded differently. Monday through Friday are working by default.

**NAV-24a** When non-working-hour shading is enabled, time before and after the configured same-day
working interval is shaded on working days. It is disabled by default, and an empty or reversed
interval draws no hour shading.

**NAV-24b** Changing shading, working-time or colour settings redraws the visible chrome without
rebuilding appointment content.

**NAV-24c** A host may instead give each weekday its own working intervals, including several on one
day. A weekday with at least one interval is a working day, and time outside its intervals is shaded
when non-working-hour shading is enabled; every other day is a non-working day. A reversed interval is
ignored.

## Time zone

**NAV-25** The whole calendar — appointment positions, today, the current-time line — is drawn in one
declared time zone, which need not be the device's own.

**NAV-26** The time zone in use is indicated on screen, so a person working in a zone other than their
device's is not misled about what the times mean.
