using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using Owlery.Maui.Scheduler.Internal;

namespace Owlery.Maui.Scheduler;

/// <summary>Turning appointments into placed views, and the day-count transition.</summary>
public partial class SchedulerView
{
    private PageSlot CreateSlot()
    {
        var header = new Grid();

        headerSurface.Add(header);

        return new PageSlot { Header = header };
    }

    /// <summary>How many columns a page's header has, which is not the same question in each mode.</summary>
    private int HeaderColumns => ViewMode switch
    {
        SchedulerViewMode.Month => MonthGeometry.Columns,
        SchedulerViewMode.Timeline => geometry.VisibleDays,
        // An agenda names its days down the list rather than across the top of one.
        SchedulerViewMode.Agenda => 0,
        _ => throw new NotSupportedException($"{ViewMode} has no header columns."),
    };

    /// <summary>
    /// Whether a page's header is built for the surface currently showing.
    /// </summary>
    /// <remarks>
    /// The column count alone does not answer this. A week and a month are both seven columns wide,
    /// but only the week has day numbers — so a header built for one fitted the other by width, was
    /// left alone, and then the timeline indexed number labels a month header never made. Which way
    /// it broke depended on the order a host pushed <c>ViewMode</c> and <c>VisibleDays</c>, so it
    /// crashed only sometimes.
    /// </remarks>
    private bool SlotHeaderMatchesMode(PageSlot slot) =>
        slot.DayNameLabels.Length == HeaderColumns
        && slot.DayNumberLabels.Length == (ViewMode is SchedulerViewMode.Timeline ? HeaderColumns : 0)
        && slot.DayNumberRings.Length == slot.DayNumberLabels.Length;

    /// <summary>
    /// Builds one page's header.
    /// </summary>
    /// <remarks>
    /// A month gets one of these per page too, rather than a single fixed row. The columns do mean
    /// the same thing on every month — every page starts on <see cref="FirstDayOfWeek"/> — but a row
    /// that stays put while the pages slide under it reads as though the calendar has come apart from
    /// its own heading. Moving with the page costs three more label rows and looks like one object.
    /// </remarks>
    private void BuildSlotHeader(PageSlot slot)
    {
        var columns = HeaderColumns;

        slot.Header.Clear();
        slot.Header.ColumnDefinitions =
            [.. Enumerable.Range(0, columns).Select(_ => new ColumnDefinition(GridLength.Star))];

        var header = slot.Header;
        var nameLabels = new Label[columns];
        var numberLabels = ViewMode is SchedulerViewMode.Timeline ? new Label[columns] : [];
        var numberRings = ViewMode is SchedulerViewMode.Timeline ? new Border[columns] : [];

        for (var day = 0; day < columns; day++)
        {
            var stack = new VerticalStackLayout { Spacing = 4, Padding = new Thickness(0, 4) };

            nameLabels[day] = new Label
            {
                FontSize = 11,
                HorizontalTextAlignment = TextAlignment.Center,
                TextColor = SecondaryTextColor
            };

            stack.Add(nameLabels[day]);

            // A month names its columns and stops there; the day numbers belong in the cells, where
            // they are painted with the grid.
            if (numberLabels.Length > 0)
            {
                numberLabels[day] = new Label
                {
                    FontSize = 16,
                    HorizontalTextAlignment = TextAlignment.Center,
                    VerticalTextAlignment = TextAlignment.Center,
#if WINDOWS
                    // Temporary workaround: Windows places digits low in the label; see MonthGridDrawable.WindowsDigitLift
                    // and remove this once dotnet/maui#41800 is fixed and released.
                    TranslationY = -MonthGridDrawable.WindowsDigitLift
#endif
                };

                // The circle lives here even when today is elsewhere, so a header built once can mark
                // whichever column turns out to be today after the weeks rotate — building it on the
                // day it is needed would cost the strip a layout pass mid-rotation. Its fill is
                // toggled by UpdateSlotHeader. It is not free: a Border is a platform view of its own,
                // and on Android it carries a hardware layer whether or not it is filled.
                numberRings[day] = new Border
                {
                    StrokeShape = new Ellipse(),
                    StrokeThickness = 0,
                    Padding = 0,
                    WidthRequest = 26,
                    HeightRequest = 26,
                    HorizontalOptions = LayoutOptions.Center,
                    Content = numberLabels[day]
                };

                stack.Add(numberRings[day]);
            }

            header.Add(stack, day);
        }

        slot.DayNameLabels = nameLabels;
        slot.DayNumberLabels = numberLabels;
        slot.DayNumberRings = numberRings;
    }

    private void RebuildAll(DateOnly centrePage)
    {
        if (navigationSliding)
            EndNavigationSlide();

        slots[0].PageStart = pageSurface.PreviousPage(centrePage);
        slots[1].PageStart = centrePage;
        slots[2].PageStart = pageSurface.NextPage(centrePage);

        for (var i = 0; i < slots.Length; i++)
            PopulateSlot(slots[i], i);

        SyncSlotStarts();
        UpdateSelectionView();
        RaiseVisibleDatesChanged();
        ApplyContentExtent();
        Recentre();
    }

    private void SyncSlotStarts()
    {
        for (var i = 0; i < slots.Length; i++)
            ActiveGeometry.SlotStarts[i] = slots[i].PageStart;

        gridView.Invalidate();
    }

    /// <summary>Brings one slot's appointment views in line with the data, reusing what is already there.</summary>
    /// <remarks>
    /// This reconciles rather than rebuilds. Releasing every view and renting them back would hide and
    /// re-show each one, and the pool is a stack, so the views would come back in reverse order — each
    /// bound to a *different* appointment than before. A refresh that returned identical data would
    /// still repaint every appointment on screen, which reads as a flash.
    /// <para>
    /// Views are therefore matched to appointments by <see cref="ISchedulerAppointment.Key"/>: a view
    /// already showing an appointment keeps showing it, is rebound to an equivalent item, renders
    /// identically, and nothing visibly happens. Only a genuine surplus or shortfall touches the pool.
    /// </para>
    /// <para>
    /// Reusing them positionally instead would be cheaper and is what this used to do, but it only
    /// holds while the page's contents are unchanged. Insert one appointment in the morning and every
    /// view after it is rebound to a different item — a repaint of the whole page for one arrival,
    /// which is the case the reconciliation exists to avoid.
    /// </para>
    /// </remarks>
    private void PopulateSlot(PageSlot slot, int slotIndex)
    {
        if (ViewMode is SchedulerViewMode.Agenda && slotIndex != CentreSlot)
        {
            ReleaseSlot(slot);
            return;
        }

        UpdateSlotHeader(slot, slotIndex);

        IReadOnlyList<IAppointmentPlacement> positions;

        if (ActiveTemplate is null || ItemsSource is null || ActiveGeometry.ViewportWidth <= 0)
        {
            positions = [];
            slot.Overflow = [];

            // Nothing to lay out — and the agenda answers SectionsFor from its last slice, so leaving
            // it alone would keep the previous window's headings and day markers on screen, placed
            // over the space every appointment row has just been released from.
            if (ViewMode is SchedulerViewMode.Agenda)
                agendaSurface.ClearWindow();
        }
        else
        {
            positions = pageSurface.Layout(LayoutItems(), slot.PageStart);

            // Read straight after the layout it belongs to, as OverflowFor requires. The month
            // drawable paints its "+N more" markers from this, so a page left holding nothing here
            // draws every overflowing cell as though it were complete.
            slot.Overflow = pageSurface.OverflowFor(slot.PageStart);
        }

        if (ViewMode is SchedulerViewMode.Agenda)
        {
            var shift = agendaSurface.TakeContentShift();

            if (Math.Abs(shift) >= 0.5)
            {
                ShiftContentAbove(shift);
                positions = agendaSurface.Slice();
            }
        }

        // Index what this slot already has by the identity of what it is showing. Reused across
        // calls: this runs three times per rebuild, and again for every page rotation.
        reusableByKey.Clear();
        var available = reusableByKey;

        for (var i = 0; i < slot.Views.Count; i++)
        {
            var view = slot.Views[i];

            if (!appointmentsByView.TryGetValue(view, out var bound))
            {
                // On a page but bound to nothing, so no position can claim it and the clear below is
                // the last reference to it. Skipping it left it drawn and owned by nobody — see
                // PlacedViews.
                Discard(view);
                continue;
            }

            // Matched by what the view was placed as, which is its appointment's key unless the
            // appointment is in several pieces on this page — see IAppointmentPlacement.Identity.
            // The two lists are parallel, which DetachFromSlot keeps true.
            var identity = i < slot.Positions.Count ? slot.Positions[i].Identity : bound.Key;

            // Two views on one page showing the same key is out of contract (section 9), but the
            // dictionary would quietly drop whichever came first — leaving it visible, owned by no
            // page, and drifting over whatever scrolled past. Hand it straight back instead.
            if (available.TryGetValue(identity, out var displaced))
                Discard(displaced);

            available[identity] = view;
        }

        reusableArrangedViews.Clear();
        reusableArrangedViews.EnsureCapacity(positions.Count);
        var arranged = reusableArrangedViews;

        // First pass: every position that recognises a view on this page takes it, so an appointment
        // already showing keeps the very view it was showing in. A position that recognises nothing
        // leaves a gap rather than filling one, so the list stays in step with positions — and what
        // is left in `available` afterwards is what no position wanted.
        var gaps = 0;

        foreach (var position in positions)
        {
            if (!available.Remove(position.Identity, out var view))
                gaps++;

            arranged.Add(view!);
        }

        // Copied out because the passes below hand these to positions one at a time, and indexing is
        // the only way to say which are left over at the end.
        reusableSurplus.Clear();
        reusableSurplus.AddRange(available.Values);

        // Second pass: a gap takes a surplus view already standing at its bounds. See
        // ReuseSurplusAtSameBounds for why; it only reorders which leftover fills which gap.
        if (gaps > 0 && reusableSurplus.Count > 0)
            ReuseSurplusAtSameBounds(arranged, positions);

        // Third pass: fill the remaining gaps from this page's own surplus before renting anything,
        // then bind. A page rotated onto shares no appointment with the page its slot was showing, so
        // without this every view on it went back to the pool and was rented straight out again —
        // hidden, unbound, its translation, opacity and z-order zeroed, then re-shown and bound and
        // positioned back. The resets are the expensive half: each is a write the rebind has to
        // undo, and the guards in PositionAppointmentView cannot skip a value the pool just cleared.
        //
        // It has to come after matching by key. Handing a leftover to the first position that wants
        // one would give away a view a later position was going to recognise — the positional reuse
        // this reconciliation exists to avoid, which repaints the appointment that kept its view and
        // flashes the one that took it. Nothing recycled here was ever going to stay: it was on its
        // way to the pool, and the position taking it was on its way to renting one.
        var taken = 0;

        for (var i = 0; i < arranged.Count; i++)
        {
            if (arranged[i] is null)
            {
                while (taken < reusableSurplus.Count && reusableSurplus[taken] is null)
                    taken++;

                if (taken < reusableSurplus.Count)
                {
                    arranged[i] = reusableSurplus[taken++]!;
                }
                else if (pool.Rent() is { } rented)
                {
                    arranged[i] = rented;
                }
                else
                {
                    // No template, so nothing after this can be placed either. A position further
                    // down may have matched a view, and dropping it without handing it back would
                    // leave it drawn and owned by no page. Unreachable in practice: the pool's
                    // template tracks ActiveTemplate, and nothing is laid out without one.
                    DiscardFrom(arranged, i);
                    break;
                }
            }

            BindAppointmentView(arranged[i], positions[i], slot, slotIndex);
        }

        // Surplus no position claimed is genuinely gone from this slot. The second pass may have
        // taken some from past `taken`, and those are placed now.
        for (var i = taken; i < reusableSurplus.Count; i++)
        {
            if (reusableSurplus[i] is { } unclaimed)
                Discard(unclaimed);
        }

        slot.Positions.Clear();

        // AddRange over a Take iterator cannot pre-size the list, and in the ordinary case there is
        // nothing to take — every position found a view.
        if (arranged.Count == positions.Count)
        {
            slot.Positions.AddRange(positions);
        }
        else
        {
            for (var i = 0; i < arranged.Count; i++)
                slot.Positions.Add(positions[i]);
        }

        slot.Views.Clear();
        slot.Views.AddRange(arranged);

        PopulateSections(slot, slotIndex);
        PopulateAllDay(slot, slotIndex);
        MeasureAgendaRows(slot, slotIndex);
    }

    /// <summary>
    /// Places a page's bars in the timeline's all-day strip, and resizes the strip to suit.
    /// </summary>
    /// <remarks>
    /// The same reconciliation as the hour grid's, by appointment key, in miniature: a strip holds a
    /// handful of bars, so the surplus is reused in order without the passes that keep a busy grid's
    /// layout writes down.
    /// </remarks>
    private void PopulateAllDay(PageSlot slot, int slotIndex)
    {
        if (ViewMode is not SchedulerViewMode.Timeline
            || AppointmentTemplate is null
            || ItemsSource is null
            || geometry.ViewportWidth <= 0)
        {
            ReleaseAllDayViews(slot);
            UpdateAllDayStrip();
            allDayView.Invalidate();
            return;
        }

        var layout = timelineSurface.LayoutAllDay(LayoutItems(), slot.PageStart);

        slot.AllDayLines = layout.Lines;
        slot.AllDayOverflow = layout.OverflowByDay;

        reusableByKey.Clear();
        var available = reusableByKey;

        foreach (var view in slot.AllDayViews)
        {
            if (!appointmentsByView.TryGetValue(view, out var bound) || !available.TryAdd(bound.Key, view))
                DiscardAllDay(view);
        }

        reusableArrangedViews.Clear();
        var arranged = reusableArrangedViews;

        foreach (var position in layout.Placements)
        {
            available.Remove(position.Identity, out var view);
            arranged.Add(view!);
        }

        // What no bar recognised fills the gaps before anything is rented.
        using var surplus = available.Values.GetEnumerator();
        allDayPool.Template ??= AppointmentTemplate;

        slot.AllDayPositions.Clear();
        slot.AllDayViews.Clear();

        for (var i = 0; i < arranged.Count; i++)
        {
            var view = arranged[i] ?? (surplus.MoveNext() ? surplus.Current : allDayPool.Rent());

            if (view is null)
                break;

            BindAppointmentView(view, layout.Placements[i], slot, slotIndex);

            // Not on the scrolling surface, so not a slot's in the sense a drag means.
            slotsByView.Remove(view);

            slot.AllDayViews.Add(view);
            slot.AllDayPositions.Add(layout.Placements[i]);
        }

        while (surplus.MoveNext())
            DiscardAllDay(surplus.Current);

        UpdateAllDayStrip();
        allDayView.Invalidate();
    }

    /// <summary>Sizes the strip to the page on screen, so it is empty exactly when that page is.</summary>
    /// <remarks>
    /// The neighbours do not count at rest: sizing to them reserved an empty strip on a day with
    /// nothing all-day, because the day beside it had something. Part-way through a swipe the strip
    /// shows the two pages' heights blended by how far across the swipe is, so it grows or shrinks
    /// with the page under the finger and has already arrived when the swipe settles.
    /// <para>
    /// Three heights, so that a frame of the swipe costs no layout (<see cref="StripAt"/>). The body
    /// is laid out against the smaller of the two pages' strips and the header against the larger,
    /// each written once as the swipe starts or settles; what the frames move is only the body's
    /// translation, by <see cref="ApplyStripOverlay"/>, uncovering or covering the header's strip
    /// above it. <see cref="HoldHoursAcrossStripChange"/> keeps the hours still on screen when the
    /// layout does change.
    /// </para>
    /// <para>
    /// Skipped while recentring: the rotation repopulates pages before the offset is put back on the
    /// centre, and the two read together only once both are done. The settle calls this again then.
    /// </para>
    /// </remarks>
    private void UpdateAllDayStrip()
    {
        if (recentring)
            return;

        var timeline = ViewMode is SchedulerViewMode.Timeline;
        var limit = timeline && geometry.AllDayExpanded
            ? Math.Max(0, ContentHeight - HeaderHeight)
            : double.PositiveInfinity;
        var (laidOut, reach, shown, chevronExtent, canToggle) = timeline
            ? StripAt(pagerScroll.ScrollX, limit)
            : (0, 0, 0, 0, false);

        // Unfolding or folding: the same three heights a swipe uses, between where the strip was
        // and where it is going, so a frame of it lays nothing out either.
        if (timeline && allDayFoldFrom is { } from)
        {
            from = Math.Min(from, limit);
            laidOut = Math.Min(from, shown);
            reach = Math.Max(from, shown);
            shown = from + (shown - from) * allDayFoldProgress;
        }

        // Owed to the scroll once the body has actually been resized, which is a layout pass away.
        if (initialised && ViewMode is SchedulerViewMode.Timeline)
            pendingStripShift += laidOut - allDayStripHeight;

        allDayStripHeight = laidOut;
        allDayStripReach = reach;
        allDayStripShown = shown;
        ApplyHeaderStripHeight();
        ApplyStripOverlay();
        UpdateAllDayChevron(chevronExtent, canToggle);
    }

    /// <summary>Moves and fades the chevron with the visible strips of the paging transition.</summary>
    private void UpdateAllDayChevron(double chevronExtent, bool canToggle)
    {
        var visible = canToggle || chevronExtent > 0;

        if (allDayChevron.IsVisible != visible)
            allDayChevron.IsVisible = visible;

        var gutterVisible = canToggle && TimeGutterWidth > 0;

        if (allDayGutter.IsVisible != gutterVisible)
            allDayGutter.IsVisible = gutterVisible;

        if (!visible)
            return;

        // Reserve the header fallback for a small viewport or gutter. When paging, the chevron
        // fades below the day header as the portion of a page that can overflow grows or shrinks.
        var available = Math.Max(0, ContentHeight - HeaderHeight);
        var shown = Math.Min(available, allDayStripShown);
        var useHeader = TimeGutterWidth < AllDayChevronHeight || available < AllDayChevronHeight;
        var top = useHeader
            ? Math.Max(0, Math.Min(ContentHeight, HeaderHeight) - AllDayChevronHeight)
            : HeaderHeight + Math.Max(0, shown - AllDayChevronHeight);
        var opacity = Math.Clamp((useHeader ? chevronExtent : Math.Min(chevronExtent, shown)) / AllDayChevronHeight, 0, 1);
        var ignoreTap = !canToggle || opacity < 1;

        if (Math.Abs(allDayChevron.TranslationY - top) >= 0.01)
            allDayChevron.TranslationY = top;

        if (allDayChevron.Opacity != opacity)
            allDayChevron.Opacity = opacity;

        if (allDayChevron.InputTransparent != ignoreTap)
            allDayChevron.InputTransparent = ignoreTap;

        if (allDayChevronDrawable.PointsUp != geometry.AllDayExpanded)
        {
            allDayChevronDrawable.PointsUp = geometry.AllDayExpanded;
            allDayChevron.Invalidate();
        }

        var description = geometry.AllDayExpanded ? "Show fewer all-day appointments" : "Show all all-day appointments";

        if (SemanticProperties.GetDescription(allDayChevron) != description)
            SemanticProperties.SetDescription(allDayChevron, description);
    }

    /// <summary>
    /// The body and header heights, the shown height and the chevron's change over the same swipe.
    /// A page contributes to the chevron only if its collapsed strip would overflow.
    /// </summary>
    private (double LaidOut, double Reach, double Shown, double ChevronExtent, bool CanToggle)
        StripAt(double scrollX, double limit)
    {
        var centre = slots[CentreSlot];
        var from = Math.Min(limit, SchedulerGeometry.AllDayStripHeight(centre.AllDayLines));
        var canToggle = CanToggleAllDayStrip(centre);
        var fromChevron = ChevronExtent(from, canToggle);
        var width = geometry.ViewportWidth;
        var progress = width > 0 ? Math.Clamp((scrollX - width) / width, -1, 1) : 0;

        if (progress == 0)
            return (from, from, from, fromChevron, canToggle);

        var neighbour = slots[CentreSlot + Math.Sign(progress)];
        var toward = Math.Min(limit, SchedulerGeometry.AllDayStripHeight(neighbour.AllDayLines));
        var towardChevron = ChevronExtent(toward, CanToggleAllDayStrip(neighbour));
        var amount = Math.Abs(progress);

        return (
            Math.Min(from, toward),
            Math.Max(from, toward),
            from + (toward - from) * amount,
            fromChevron + (towardChevron - fromChevron) * amount,
            canToggle);
    }

    private bool CanToggleAllDayStrip(PageSlot slot) => geometry.AllDayExpanded
        ? slot.AllDayLines > geometry.AllDayMaxLines
        : slot.AllDayOverflow.Any(hidden => hidden > 0);

    // A compact viewport still shows the full chevron in the day header at rest.
    private static double ChevronExtent(double height, bool canToggle) =>
        canToggle ? Math.Max(height, AllDayChevronHeight) : 0;

    /// <summary>Gives each gap a surplus view already standing at the gap's bounds.</summary>
    /// <remarks>
    /// On a rotation this is usually the same recurring session a week or a month earlier. Its bounds
    /// do not change, so <see cref="PositionAppointmentView"/> skips the layout write, and a template
    /// that sets its content from the appointment mostly writes values it already holds.
    /// <para>
    /// The in-order fill used to get this by accident when every week had the same sessions, since
    /// surplus and positions both come out in start order. One cancelled, moved or extra event puts
    /// the rest of that day out of step, so every later session moves onto a neighbour's view. With a
    /// tenth of occurrences like that, the in-order fill kept 176 of the 440 views that could have
    /// stayed put; docs/design/appointment-views.md (§6) has the measurements.
    /// </para>
    /// <para>
    /// Nothing about it is visible: every view handed out here was on its way to some other appointment
    /// anyway. Two views on one page do not share bounds — overlaps get columns, month chips get rows —
    /// so a collision only means the later one is left to the in-order fill.
    /// </para>
    /// </remarks>
    private void ReuseSurplusAtSameBounds(List<View> arranged, IReadOnlyList<IAppointmentPlacement> positions)
    {
        reusableSurplusByBounds.Clear();

        for (var s = 0; s < reusableSurplus.Count; s++)
            reusableSurplusByBounds.TryAdd(AbsoluteLayout.GetLayoutBounds(reusableSurplus[s]!), s);

        for (var i = 0; i < arranged.Count; i++)
        {
            if (arranged[i] is null
                && reusableSurplusByBounds.Remove(pageSurface.BoundsFor(positions[i]), out var s))
            {
                arranged[i] = reusableSurplus[s]!;
                reusableSurplus[s] = null;
            }
        }
    }

    /// <summary>Hands back everything still placed from <paramref name="from"/> on, and drops it.</summary>
    private void DiscardFrom(List<View> arranged, int from)
    {
        for (var i = from; i < arranged.Count; i++)
        {
            if (arranged[i] is { } stranded)
                Discard(stranded);
        }

        arranged.RemoveRange(from, arranged.Count - from);
    }

    /// <summary>
    /// Places the agenda's headings and day markers, reconciled by the date they name.
    /// </summary>
    /// <remarks>
    /// The same shape as the appointment reconciliation above, keyed by date and kind instead of by
    /// appointment. They are kept in their own list rather than among <see cref="PageSlot.Views"/>
    /// because hit-testing walks that one and resolves what it finds to an appointment — a heading in
    /// there would be picked up as a press and then do nothing at all.
    /// </remarks>
    private void PopulateSections(PageSlot slot, int slotIndex)
    {
        if (ViewMode is not SchedulerViewMode.Agenda)
        {
            ReleaseSectionViews(slot);
            return;
        }

        var sections = pageSurface.SectionsFor(slot.PageStart);

        sectionPool.Template ??= ActiveSectionTemplate;

        reusableSections.Clear();
        var spare = reusableSections;

        foreach (var existing in slot.SectionViews)
        {
            if (existing.BindingContext is not SchedulerAgendaSection section)
            {
                sectionPool.Return(existing);
                continue;
            }

            var key = (section.Date, section.Kind);

            if (!spare.TryAdd(key, existing))
                sectionPool.Return(existing);
        }

        slot.SectionViews.Clear();

        // Read once for the whole pass rather than per heading: both are the same value for every one
        // of them, and each read is a trip through the bindable store in a loop that runs on scroll.
        var appearance = AgendaSectionAppearance;
        var emptyText = AgendaEmptyText;

        foreach (var placement in sections)
        {
            var key = (placement.Section.Date, placement.Section.Kind);

            if (!spare.Remove(key, out var view))
            {
                view = sectionPool.Rent();

                if (view is null)
                    break;
            }

            slot.SectionViews.Add(view);
            BindSectionView(view, placement, slotIndex, appearance, emptyText);
        }

        foreach (var surplus in spare.Values)
            sectionPool.Return(surplus);
    }

    private void BindSectionView(
        View view,
        AgendaSectionPlacement placement,
        int slotIndex,
        AgendaSectionAppearance appearance,
        string emptyText)
    {
        // Set the appearance before the binding context: assigning it renders the heading, and Render
        // reads this state. A heading that has not changed renders again from the context change.
        if (view is AgendaSectionView built)
        {
            built.EmptyText = emptyText;
            built.UpdateAppearance(appearance);
        }

        var wasShowing = view.BindingContext as SchedulerAgendaSection;

        if (wasShowing != placement.Section)
            view.BindingContext = placement.Section;

        // A heading is what a screen reader uses to find its way down the list, so it is described
        // rather than left as decoration — and only rewritten when it actually says something new.
        if (wasShowing is null || wasShowing.Date != placement.Section.Date || wasShowing.Kind != placement.Section.Kind)
        {
            SemanticProperties.SetDescription(
                view,
                placement.Section.Date.ToString("D", CultureInfo.CurrentUICulture));
        }

        if (AbsoluteLayout.GetLayoutBounds(view) != placement.Bounds)
        {
            AbsoluteLayout.SetLayoutFlags(view, AbsoluteLayoutFlags.None);
            AbsoluteLayout.SetLayoutBounds(view, placement.Bounds);
        }

        view.TranslationX = slotIndex * ActiveGeometry.PageSpan + ActiveGeometry.AnimationOffsetX;
        view.TranslationY = 0;
        view.ZIndex = AppointmentZIndex;
    }

    /// <summary>
    /// Measures the agenda rows just placed, and corrects the table where the estimate was wrong.
    /// </summary>
    /// <remarks>
    /// The one place in this control that measures anything. Every other surface knows a view's size
    /// before it builds it — a timeline from the appointment's duration, a month from a fixed chip —
    /// but an agenda row is as tall as its content, and its content is the host's.
    /// <para>
    /// A row is measured once. The result is kept on the row, so scrolling back over it costs
    /// nothing, and a correction reflows only the rows below the first one that moved.
    /// </para>
    /// </remarks>
    private void MeasureAgendaRows(PageSlot slot, int slotIndex)
    {
        if (ViewMode is not SchedulerViewMode.Agenda)
            return;

        List<(AgendaRow Row, double Height)>? measured = null;

        for (var i = 0; i < slot.Views.Count && i < slot.Positions.Count; i++)
        {
            if (slot.Positions[i] is not AgendaPlacement placement || placement.Row.Measured)
                continue;

            var bounds = agendaGeometry.RowBounds(placement.Row);
            var size = slot.Views[i].Measure(bounds.Width, double.PositiveInfinity);

            (measured ??= []).Add((placement.Row, size.Height));
        }

        if (measured is null)
        {
            ApplyContentExtent();
            return;
        }

        var correction = agendaSurface.ApplyMeasuredHeights(measured);

        ApplyContentExtent();
        ShiftContentAbove(correction.ShiftAbove);

        if (!correction.LayoutChanged)
            return;

        // Corrected rows have moved, and shorter ones may have brought more into view. Running the
        // pass again re-places what is showing and realizes anything newly revealed; the cap is what
        // keeps a template that cannot settle on a height from taking the frame with it.
        if (agendaMeasurePasses >= MaxAgendaMeasurePasses)
            return;

        agendaMeasurePasses++;

        try
        {
            PopulateSlot(slot, slotIndex);
        }
        finally
        {
            agendaMeasurePasses--;
        }
    }

    /// <summary>Hands a page's headings back, without touching the appointments beside them.</summary>
    private void ReleaseSectionViews(PageSlot slot)
    {
        foreach (var view in slot.SectionViews)
            sectionPool.Return(view);

        slot.SectionViews.Clear();
    }

    /// <summary>
    /// Every view a page is currently showing, plus the drag's own while there is one.
    /// </summary>
    /// <remarks>
    /// Exists so the tests can hold the control to the rule that nothing else is drawn. A view that
    /// is visible and on no page reads as an appointment and then refuses to be pressed —
    /// <c>HitTestAppointment</c> walks the pages, so the press falls through to the cell underneath —
    /// and because only a page's views are translated when the weeks rotate, it stays on the column
    /// it was last left at while every other week scrolls past it. The drag's view is the one
    /// legitimate exception: it is deliberately out of the pages while it is being carried, and only
    /// for that long — the drop lays the calendar out again. So is the follower on the overlay, for as
    /// long as a drag is armed.
    /// </remarks>
    internal IEnumerable<View> PlacedViews
    {
        get
        {
            foreach (var slot in slots)
            {
                foreach (var view in slot.Views)
                    yield return view;

                foreach (var view in slot.AllDayViews)
                    yield return view;

                foreach (var view in slot.SectionViews)
                    yield return view;
            }

            if (floatingView is not null)
                yield return floatingView;

            // The follower on the overlay, which is legitimate only for as long as a finger is
            // carrying it. It is not on the scrolling surface and it takes no input, so one left
            // behind sits over the calendar at a fixed place and cannot be pressed.
            if (dragArmed && dragOverlayView is not null)
                yield return dragOverlayView;
        }
    }

    /// <summary>
    /// The appointments the weeks lay out. An appointment being dragged is excluded: it is represented
    /// by a floating view that belongs to no week, which is what lets the weeks rotate underneath it
    /// while it stays under the finger.
    /// </summary>
    private IEnumerable<ISchedulerAppointment> LayoutItems()
    {
        var items = ItemsSource ?? [];

        // Matched by key, not by instance: the collection may have been rebuilt since the drag began.
        return floatingAppointment is null
            ? items
            : items.Where(item => !Equals(item.Key, floatingAppointment.Key));
    }

    /// <summary>
    /// Exchanges an appointment for whichever instance currently represents it.
    /// </summary>
    /// <remarks>
    /// Everything the control hands back to the host goes through here, so a handler that acts on
    /// what it was given is acting on something the host is still displaying. Without it, an
    /// appointment picked up before a reload would be reported afterwards as an orphan, and mutating
    /// it would silently do nothing.
    /// </remarks>
    private ISchedulerAppointment Resolve(ISchedulerAppointment appointment)
    {
        if (ItemsSource is null)
            return appointment;

        foreach (var item in ItemsSource)
        {
            if (Equals(item.Key, appointment.Key))
                return item;
        }

        return appointment;
    }

    private void BindAppointmentView(View view, IAppointmentPlacement position, PageSlot slot, int slotIndex)
    {
        var appointment = position.Appointment;

        // Before the binding context, so a template reading them as it rebinds sees this piece's.
        // Compared first: a write of an unchanged value is cheap, but this runs for every view on
        // every pass.
        if (GetContinuesBefore(view) != position.ContinuesBefore)
            view.SetValue(ContinuesBeforePropertyKey, position.ContinuesBefore);

        if (GetContinuesAfter(view) != position.ContinuesAfter)
            view.SetValue(ContinuesAfterPropertyKey, position.ContinuesAfter);

        if (!ReferenceEquals(view.BindingContext, appointment))
            view.BindingContext = appointment;

        // Only when the appointment actually changed. Three date formats — one of them the long date
        // pattern — plus a semantic write is the largest per-appointment cost here, and a reload that
        // changed nothing used to pay it for every appointment on all three pages. Resolving the
        // times to compare them cost nearly as much as writing them, so the comparison is by
        // instance and describedByView says why that is enough.
        if (!describedByView.TryGetValue(view, out var described) || !ReferenceEquals(described, appointment))
        {
            if (appointment.IsAllDay)
            {
                SetAllDaySemantics(view, appointment);
            }
            else
            {
                SetAppointmentSemantics(
                    view,
                    appointment.StartIn(TimeZone),
                    appointment.EndIn(TimeZone),
                    appointment.Subject);
            }

            describedByView[view] = appointment;
        }

        appointmentsByView[view] = appointment;
        slotsByView[view] = slot;

        PositionAppointmentView(view, position, slotIndex);
    }

    /// <remarks>Times are the ones already resolved into <see cref="TimeZone"/>, not the host's raw values.</remarks>
    private void SetAppointmentSemantics(View view, DateTime start, DateTime end, string? subject)
    {
        var culture = CultureInfo.CurrentUICulture;
        var range = $"{start.ToString(TimeFormat, culture)} - {end.ToString(TimeFormat, culture)}";
        var day = start.ToString("D", culture);

        SemanticProperties.SetDescription(view, string.IsNullOrEmpty(subject)
            ? $"{day}, {range}"
            : $"{subject}, {day}, {range}");
    }

    /// <summary>
    /// Describes an all-day appointment by its dates alone.
    /// </summary>
    /// <remarks>
    /// No times, because it has none, and no words of the control's own: the dates are the culture's,
    /// and that is all that separates this from a timed description.
    /// </remarks>
    private static void SetAllDaySemantics(View view, ISchedulerAppointment appointment)
    {
        var culture = CultureInfo.CurrentUICulture;
        var (first, last) = AppointmentTime.DaysOf(appointment);
        var days = first == last
            ? first.ToString("D", culture)
            : $"{first.ToString("D", culture)} - {last.ToString("D", culture)}";

        SemanticProperties.SetDescription(view, string.IsNullOrEmpty(appointment.Subject)
            ? days
            : $"{appointment.Subject}, {days}");
    }

    /// <summary>Forgets an all-day bar and hands it back to the strip's own pool.</summary>
    private void DiscardAllDay(View view)
    {
        appointmentsByView.Remove(view);
        describedByView.Remove(view);
        slotsByView.Remove(view);
        allDayPool.Return(view);
    }

    private void ReleaseAllDayViews(PageSlot slot)
    {
        foreach (var view in slot.AllDayViews)
            DiscardAllDay(view);

        slot.AllDayViews.Clear();
        slot.AllDayPositions.Clear();
        slot.AllDayLines = 0;
        slot.AllDayOverflow = [];
    }

    /// <summary>Forgets a view and hands it back to the pool.</summary>
    private void Discard(View view)
    {
        appointmentsByView.Remove(view);
        describedByView.Remove(view);
        slotsByView.Remove(view);
        pool.Return(view);
    }

    private void ReleaseSlot(PageSlot slot)
    {
        foreach (var view in slot.Views)
            Discard(view);

        slot.Views.Clear();
        ReleaseSectionViews(slot);
        ReleaseAllDayViews(slot);
    }

    private void UpdateSlotHeader(PageSlot slot, int slotIndex)
    {
        var culture = CultureInfo.CurrentUICulture;

        if (ViewMode is not SchedulerViewMode.Timeline)
        {
            for (var column = 0; column < slot.DayNameLabels.Length; column++)
            {
                var day = (DayOfWeek)(((int)FirstDayOfWeek + column) % 7);

                slot.DayNameLabels[column].Text = culture.DateTimeFormat
                    .GetAbbreviatedDayName(day)
                    .ToUpper(culture);
                slot.DayNameLabels[column].TextColor = SecondaryTextColor;
            }

            slot.Header.TranslationX = slotIndex * ActiveGeometry.PageSpan + ActiveGeometry.AnimationOffsetX;
            return;
        }

        var today = DateOnly.FromDateTime(geometry.Now);

        for (var day = 0; day < slot.DayNameLabels.Length; day++)
        {
            var date = slot.PageStart.AddDays(day);

            slot.DayNameLabels[day].Text = culture.DateTimeFormat
                .GetAbbreviatedDayName(date.DayOfWeek)
                .ToUpper(culture);
            slot.DayNameLabels[day].TextColor = SecondaryTextColor;

            var number = slot.DayNumberLabels[day];
            number.Text = date.Day.ToString(culture);

            // The circle marks today; it is independent of the cell background, which the drawable
            // paints. Only write a value that changed: this runs on every scroll event.
            var circle = slot.DayNumberRings[day];
            var marked = ShowCurrentDayCircle && date == today;
            var fill = marked ? CurrentDayCircleColor : null;

            if (circle.BackgroundColor != fill)
                circle.BackgroundColor = fill;

            var textColor = marked ? CurrentDayTextColor : PrimaryTextColor;

            if (number.TextColor != textColor)
                number.TextColor = textColor;
        }

        slot.Header.TranslationX = slotIndex * geometry.PageSpan + geometry.AnimationOffsetX;
    }

    private void PositionAppointmentView(View view, IAppointmentPlacement position, int slotIndex)
    {
        // Only write bounds that actually changed: an unchanged write still costs a layout pass.
        var bounds = pageSurface.BoundsFor(position);

        if (AbsoluteLayout.GetLayoutBounds(view) != bounds)
        {
            AbsoluteLayout.SetLayoutFlags(view, AbsoluteLayoutFlags.None);
            AbsoluteLayout.SetLayoutBounds(view, bounds);
        }

        // The slot offset lives in TranslationX so rotating pages never triggers a layout pass.
        var translationX = slotIndex * ActiveGeometry.PageSpan + ActiveGeometry.AnimationOffsetX;

        if (Math.Abs(view.TranslationX - translationX) >= 0.5)
            view.TranslationX = translationX;

        if (Math.Abs(view.TranslationY) >= 0.5)
            view.TranslationY = 0;

        if (view.ZIndex != AppointmentZIndex)
            view.ZIndex = AppointmentZIndex;
    }

    /// <summary>Moves an untouched week to a new physical position — the cheap half of a rotation.</summary>
    private void ShiftSlot(PageSlot slot, int slotIndex)
    {
        var offset = slotIndex * ActiveGeometry.PageSpan;

        foreach (var view in slot.Views)
            view.TranslationX = offset;

        foreach (var view in slot.AllDayViews)
            view.TranslationX = offset;

        slot.Header.TranslationX = offset;
    }
}
