using System.Globalization;
using Microsoft.Maui.Layouts;
using Owlery.Maui.Scheduler.Internal;

namespace Owlery.Maui.Scheduler;

/// <summary>Taps, cell selection, and drag-and-drop.</summary>
public partial class SchedulerView
{
    /// <summary>
    /// Places the marker on the selected cell, where there is one to mark.
    /// </summary>
    /// <remarks>
    /// A month does not show it. The affordance means "tap again to create something here", and a
    /// month cell has no time to create anything at — tapping one opens that day instead. Selection
    /// itself still happens, so <see cref="SelectedSlot"/> and <c>CellTapped</c> report as usual.
    /// </remarks>
    private void UpdateSelectionView() => cellSelection.Update(
        ViewMode is SchedulerViewMode.Timeline ? SelectedSlot : null,
        slots,
        ActiveGeometry,
        pageSurface,
        TimeFormat);

    // All input for the scrolling surface is handled here, on the drawing surface, rather than by
    // gesture recognizers attached to each appointment.
    //
    // The reason is StartInteraction: GraphicsView reports the raw touch lifecycle, so a press is
    // known at touch-down, before any movement. PanGestureRecognizer cannot provide that -- it only
    // reports Started once the platform has already recognised a pan, i.e. after the finger has
    // moved -- which makes "hold still to pick an appointment up" impossible to detect with it.
    // Handling everything here also means pooled views need no recognizers attached at all.
    private void OnSurfaceStartInteraction(object? sender, TouchEventArgs e)
    {
        if (e.Touches.Length == 0 || ActiveGeometry.ViewportWidth <= 0)
            return;

        var point = new Point(e.Touches[0].X, e.Touches[0].Y);

        interactionStart = point;
        interactionMoved = false;
        pressedView = HitTestAppointment(point);

        if (pressedView is not null && DraggingEnabled)
            BeginDragCandidate(pressedView, point);
    }

    private void OnSurfaceDragInteraction(object? sender, TouchEventArgs e)
    {
        if (e.Touches.Length == 0)
            return;

#if WINDOWS
        // Moves of a captured drag come from the platform; see OnCapturedPointerMoved.
        if (surfacePointerCaptured && dragArmed)
            return;
#endif

        var point = new Point(e.Touches[0].X, e.Touches[0].Y);
        var travelled = Math.Abs(point.X - interactionStart.X) + Math.Abs(point.Y - interactionStart.Y);

        if (travelled > TapMovementToleranceDp)
            interactionMoved = true;

        if (dragArmed)
        {
            UpdateDragPosition(point);
            return;
        }

        // Moving before the press has been held long enough means the user is scrolling.
        if (travelled > DragMovementToleranceDp)
            CancelDragCandidate();
    }

    // Raised when an ancestor scroll view claims the gesture. That is a far better "this is a scroll,
    // not a drag" signal than inferring it from a distance threshold, because it is the platform's
    // own decision.
    private void OnSurfaceCancelInteraction(object? sender, EventArgs e)
    {
        pressedView = null;
        CancelDragCandidate();
    }

    private void OnSurfaceEndInteraction(object? sender, TouchEventArgs e)
    {
#if WINDOWS
        // The pointer leaving the view, not the button being released: the capture carries on the drag.
        if (surfacePointerCaptured && dragArmed && !e.IsInsideBounds)
            return;
#endif
        if (dragArmed)
        {
            CompleteDrag();
            return;
        }

        var candidate = pressedView;
        var moved = interactionMoved;

        pressedView = null;
        CancelDragCandidate();

        if (moved || e.Touches.Length == 0)
            return;

        if (candidate is not null)
        {
            if (appointmentsByView.TryGetValue(candidate, out var appointment))
                AppointmentTapped?.Invoke(this, new SchedulerAppointmentTappedEventArgs(Resolve(appointment)));

            return;
        }

        if (pageSurface.SlotAt(new Point(e.Touches[0].X, e.Touches[0].Y), slots) is not { } slot)
            return;

        SelectedSlot = slot;
        CellTapped?.Invoke(this, new SchedulerCellTappedEventArgs(slot));
    }

    /// <summary>
    /// Reports the all-day appointment, or else the day, whose header was tapped.
    /// </summary>
    /// <remarks>
    /// The strip carries all three pages and is translated by the pager offset, so a position taken
    /// against the strip is already in the same space the columns were laid out in — the same space
    /// <see cref="TimelineSurface.DateAt"/> resolves the grid in. Nothing has to undo the scroll.
    /// <para>
    /// The all-day bars sit on this strip rather than on the drawing surface, so this is where they are
    /// hit-tested too. A tap on a column's count expands the strip. A tap beside the bars and count
    /// is a tap on that day's header.
    /// </para>
    /// <para>
    /// Silent outside the timeline. A month header names weekdays rather than dates, and an agenda
    /// names its days down the list instead of in the fixed strip.
    /// </para>
    /// </remarks>
    private void OnHeaderTapped(object? sender, TappedEventArgs e)
    {
        if (ViewMode is not SchedulerViewMode.Timeline)
            return;

        if (e.GetPosition(headerSurface) is not { } point || point.Y >= HeaderHeight + allDayStripShown)
            return;

        if (HitTestAllDay(point) is { } tapped)
        {
            AppointmentTapped?.Invoke(this, new SchedulerAppointmentTappedEventArgs(Resolve(tapped)));
            return;
        }

        if (IsOnAllDayOverflow(point))
        {
            IsAllDayExpanded = true;
            return;
        }

        if (HeaderTapped is null)
            return;

        if (timelineSurface.DateAt(point.X, slots) is not { } date)
            return;

        HeaderTapped.Invoke(this, new SchedulerHeaderTappedEventArgs(Moment(date.ToDateTime(TimeOnly.MinValue))));
    }

    private void OnAllDayGutterTapped(object? sender, TappedEventArgs e)
    {
        // The header is laid out to the furthest edge of the transition. Only the part currently
        // uncovered above the hour grid toggles the all-day strip.
        if (allDayGutter.IsVisible && e.GetPosition(allDayGutter) is { Y: >= 0 } point && point.Y < allDayStripShown)
            IsAllDayExpanded = !IsAllDayExpanded;
    }

    /// <summary>Whether the tapped column has a count on the strip's final line.</summary>
    private bool IsOnAllDayOverflow(Point point)
    {
        if (geometry.AllDayExpanded || geometry.PageSpan <= 0 || geometry.DayWidth <= 0)
            return false;

        var top = SchedulerGeometry.AllDayLineTop(geometry.AllDayMaxLines - 1) + HeaderHeight;

        if (point.Y < top || point.Y >= top + SchedulerGeometry.AllDayLineHeight)
            return false;

        // Use the same animated column positions as the count's drawing.
        var x = point.X - geometry.AnimationOffsetX;
        var slot = (int)Math.Floor(x / geometry.PageSpan);

        if (slot < 0 || slot >= slots.Length)
            return false;

        var day = (int)((x - slot * geometry.PageSpan) / geometry.DayWidth);
        var overflow = slots[slot].AllDayOverflow;

        return day < overflow.Count && overflow[day] > 0;
    }

    /// <summary>Reports the time the hour gutter was tapped at, snapped like a cell tap.</summary>
    private void OnGutterTapped(object? sender, double minutes)
    {
        if (TimeGutterTapped is null)
            return;

        var snapped = timelineSurface.Snap(minutes);

        TimeGutterTapped.Invoke(this, new SchedulerTimeGutterTappedEventArgs(TimeSpan.FromMinutes(snapped)));
    }

    /// <summary>The all-day appointment under a point on the header strip, if any.</summary>
    private ISchedulerAppointment? HitTestAllDay(Point point)
    {
        if (point.Y < HeaderHeight)
            return null;

        foreach (var slot in slots)
        {
            foreach (var view in slot.AllDayViews)
            {
                var bounds = AbsoluteLayout.GetLayoutBounds(view);

                if (bounds.Offset(view.TranslationX, view.TranslationY).Contains(point)
                    && appointmentsByView.TryGetValue(view, out var appointment))
                {
                    return appointment;
                }
            }
        }

        return null;
    }

    /// <summary>Finds the topmost appointment under a surface point, mirroring the paint order.</summary>
    private View? HitTestAppointment(Point point)
    {
        for (var i = slots.Length - 1; i >= 0; i--)
        {
            var views = slots[i].Views;

            for (var v = views.Count - 1; v >= 0; v--)
            {
                var view = views[v];
                var bounds = AbsoluteLayout.GetLayoutBounds(view);
                var rect = new Rect(
                    bounds.X + view.TranslationX,
                    bounds.Y + view.TranslationY,
                    bounds.Width,
                    bounds.Height);

                if (rect.Contains(point))
                    return view;
            }
        }

        return null;
    }

    private void BeginDragCandidate(View view, Point point)
    {
        CancelDragCandidate();

        if (!appointmentsByView.ContainsKey(view))
            return;

        dragView = view;
        dragOriginalBounds = AbsoluteLayout.GetLayoutBounds(view);

        // Remember where inside the appointment the finger landed so it does not jump on pick-up.
        dragGrabOffset = new Point(
            point.X - (dragOriginalBounds.X + view.TranslationX),
            point.Y - (dragOriginalBounds.Y + view.TranslationY));

        // The bounds are page coordinates (the page's offset lives in TranslationX), so the remainder
        // of a column is the appointment's place across its own day.
        dragColumnFraction = DropTargetResolver.ColumnFraction(geometry, dragOriginalBounds.X);

        // The timer starts at touch-down, so holding still is what wins. This is the whole reason
        // interaction is handled on the drawing surface -- see OnSurfaceStartInteraction.
        longPressTimer = Dispatcher.CreateTimer();
        longPressTimer.Interval = TimeSpan.FromMilliseconds(LongPressDelayMs);
        longPressTimer.IsRepeating = false;
        longPressTimer.Tick += (_, _) => ArmDrag();
        longPressTimer.Start();
    }

    private void ArmDrag()
    {
        longPressTimer?.Stop();
        longPressTimer = null;

        if (dragView is null || !appointmentsByView.TryGetValue(dragView, out var appointment))
            return;

        var args = new SchedulerAppointmentDragStartingEventArgs(Resolve(appointment));
        AppointmentDragStarting?.Invoke(this, args);

        if (args.Cancel)
        {
            CancelDragCandidate();
            return;
        }

        // The appointment leaves its week. Its original view stays put in the surface as a faded
        // ghost — it belongs to the week it came from and should travel with it — while a separate
        // view on the overlay follows the finger, clear of anything that scrolls.
        floatingAppointment = appointment;
        floatingView = dragView;

        DetachFromSlot(floatingView);
        floatingView.Opacity = GhostOpacity;

        if (!ShowDraggedAppointment())
        {
            // Handed back rather than merely forgotten. The view is already out of its week, so
            // clearing the fields below drops the last reference to something still being drawn —
            // and a view in no page cannot be pressed and is never translated again, which is the
            // phantom described on PlacedViews. Repopulating gives the appointment a view again.
            Discard(floatingView);
            floatingAppointment = null;
            floatingView = null;
            CancelDragCandidate();
            RepopulateAllSlots();
            return;
        }

        dragArmed = true;
        lastDropTarget = null;
        SetScrollingEnabled(false);

        UpdateDragPosition(new Point(
            dragOriginalBounds.X + dragView.TranslationX + dragGrabOffset.X,
            dragOriginalBounds.Y + dragView.TranslationY + dragGrabOffset.Y));
    }

    /// <summary>
    /// Prepares the overlay view that follows the finger, creating it on first use.
    /// </summary>
    /// <remarks>
    /// One instance is enough — only one appointment can be dragged at a time — so it is kept rather
    /// than rented, and never reparented. The pool's views all live on the scrolling surface.
    /// </remarks>
    private bool ShowDraggedAppointment()
    {
        if (floatingAppointment is null)
            return false;

        if (dragOverlayView is null)
        {
            if (AppointmentTemplate?.CreateContent() is not View created)
                return false;

            created.InputTransparent = true;
            dragOverlay.Add(created);
            dragOverlayView = created;
        }

        dragOverlayView.BindingContext = floatingAppointment;
        SetAppointmentSemantics(
            dragOverlayView,
            floatingAppointment.StartIn(TimeZone),
            floatingAppointment.EndIn(TimeZone),
            floatingAppointment.Subject);
        dragOverlayView.Opacity = LiftedOpacity;
        dragOverlayView.IsVisible = true;

        AbsoluteLayout.SetLayoutFlags(dragOverlayView, AbsoluteLayoutFlags.None);

        return true;
    }

    private void CancelDragCandidate()
    {
        longPressTimer?.Stop();
        longPressTimer = null;

        var wasArmed = dragArmed;

        dragArmed = false;
        dragView = null;
        dropAfterSlide = false;

        // Unconditional, for the reason given in CompleteDrag.
        HideDraggedAppointment();

        if (!wasArmed)
            return;

        StopEdgePaging();
        StopEdgeScrolling();
        SetScrollingEnabled(true);
        gutter.ClearIndicator();
        RepopulateAllSlots();
    }

    /// <summary>Takes a view out of its week so rotation and reconciliation leave it alone.</summary>
    /// <remarks>
    /// <see cref="PageSlot.Views"/> and <see cref="PageSlot.Positions"/> are parallel:
    /// <c>ApplyDayWidth</c> re-places the one at the other's index. Dropping a view without its
    /// position leaves everything after it re-placed at its neighbour's, which is what a change of
    /// column width during a drag would then draw.
    /// </remarks>
    private void DetachFromSlot(View view)
    {
        if (slotsByView.TryGetValue(view, out var slot))
        {
            var index = slot.Views.IndexOf(view);

            if (index >= 0)
            {
                slot.Views.RemoveAt(index);

                if (index < slot.Positions.Count)
                    slot.Positions.RemoveAt(index);
            }
        }

        slotsByView.Remove(view);
    }

    /// <summary>Hands the drag's view back to the pool so the appointment is laid out normally again.</summary>
    private void ReleaseFloatingAppointment()
    {
        if (floatingView is not null)
        {
            appointmentsByView.Remove(floatingView);
            pool.Return(floatingView);
        }

        floatingView = null;
        floatingAppointment = null;
    }

    /// <summary>Takes the follower off the overlay. Done as soon as the finger lifts, whatever the outcome.</summary>
    private void HideDraggedAppointment()
    {
        if (dragOverlayView is null)
            return;

        dragOverlayView.IsVisible = false;
        dragOverlayView.BindingContext = null;
    }

    /// <summary>
    /// One-time platform setup for the timeline's vertical scrolling.
    /// </summary>
    /// <remarks>
    /// The pager needs none of this any more: paging, bouncing and the touch delay all belong to
    /// <see cref="PagingScrollView"/> now, which is the point of it existing.
    /// <para>
    /// A UIScrollView holds back touchesBegan while it decides whether a touch is the start of a
    /// scroll. The long press that picks an appointment up needs to know about the press the moment
    /// the finger lands, so that delay is turned off.
    /// </para>
    /// </remarks>
    private void ConfigurePlatformScrolling()
    {
#if IOS || MACCATALYST
        if (verticalScroll.Handler?.PlatformView is UIKit.UIScrollView verticalPlatformScroll)
        {
            verticalPlatformScroll.DelaysContentTouches = false;

            // Likewise vertically: past the first or last hour there is only blank surface below the
            // grid, which reads as the calendar coming apart rather than as an affordance.
            verticalPlatformScroll.Bounces = false;
        }
#elif WINDOWS
        // The pointer behind the latest press on the surface, kept so an armed drag can capture it.
        // Handled presses included: the surface's own handler may mark them handled.
        if (gridView.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement surface)
        {
            if (!ReferenceEquals(surface, pointerSurface))
                ReleasePlatformScrolling();
            pointerSurface = surface;

            surfacePointerPressedHandler ??= WeakSurfaceHandler(static (view, _, e) => view.surfacePointer = e.Pointer);
            surfacePointerMovedHandler ??= WeakSurfaceHandler(static (view, sender, e) => view.OnCapturedPointerMoved(sender, e));
            surfacePointerReleasedHandler ??= WeakSurfaceHandler(static (view, sender, e) => view.OnCapturedPointerReleased(sender, e));
            surfacePointerCaptureLostHandler ??= WeakSurfaceHandler(static (view, sender, e) => view.OnSurfacePointerCaptureLost(sender, e));

            Subscribe(surface, Microsoft.UI.Xaml.UIElement.PointerPressedEvent, surfacePointerPressedHandler);
            Subscribe(surface, Microsoft.UI.Xaml.UIElement.PointerMovedEvent, surfacePointerMovedHandler);
            Subscribe(surface, Microsoft.UI.Xaml.UIElement.PointerReleasedEvent, surfacePointerReleasedHandler);
            Subscribe(surface, Microsoft.UI.Xaml.UIElement.PointerCaptureLostEvent, surfacePointerCaptureLostHandler);
        }

        // Handled events included: the surface's own handlers may mark them handled. Removed first so a
        // control loaded again does not handle every event twice.
        static void Subscribe(Microsoft.UI.Xaml.UIElement element, Microsoft.UI.Xaml.RoutedEvent routedEvent, Microsoft.UI.Xaml.Input.PointerEventHandler handler)
        {
            element.RemoveHandler(routedEvent, handler);
            element.AddHandler(routedEvent, handler, handledEventsToo: true);
        }
#endif
    }

    /// <summary>
    /// Undoes <see cref="ConfigurePlatformScrolling"/> when the view is unloaded.
    /// </summary>
    /// <remarks>
    /// <see cref="ConfigurePlatformScrolling"/> adds the handlers again on the next load. Removing them
    /// is not enough on its own to free the view, see <c>WeakSurfaceHandler</c> (Windows only, hence no cref).
    /// </remarks>
    private void ReleasePlatformScrolling()
    {
#if WINDOWS
        if (pointerSurface is not null)
        {
            Unsubscribe(pointerSurface, Microsoft.UI.Xaml.UIElement.PointerPressedEvent, surfacePointerPressedHandler);
            Unsubscribe(pointerSurface, Microsoft.UI.Xaml.UIElement.PointerMovedEvent, surfacePointerMovedHandler);
            Unsubscribe(pointerSurface, Microsoft.UI.Xaml.UIElement.PointerReleasedEvent, surfacePointerReleasedHandler);
            Unsubscribe(pointerSurface, Microsoft.UI.Xaml.UIElement.PointerCaptureLostEvent, surfacePointerCaptureLostHandler);
            pointerSurface = null;
        }

        surfacePointer = null;

        static void Unsubscribe(Microsoft.UI.Xaml.UIElement element, Microsoft.UI.Xaml.RoutedEvent routedEvent, Microsoft.UI.Xaml.Input.PointerEventHandler? handler)
        {
            if (handler is not null)
                element.RemoveHandler(routedEvent, handler);
        }
#endif
    }

#if WINDOWS
    /// <summary>
    /// A handler for the native surface that reaches this view through a weak reference.
    /// </summary>
    /// <remarks>
    /// A delegate given to WinUI's <c>AddHandler</c> stays alive while WinUI holds it, and WinUI was
    /// measured holding it after <c>RemoveHandler</c> too. A delegate targeting this view kept the
    /// view, its pages and the host's appointments alive after the page showing them was closed: one
    /// whole scheduler per visit, hundreds of MB with a few thousand appointments. Through the weak
    /// reference only the small forwarder is kept.
    /// </remarks>
    private Microsoft.UI.Xaml.Input.PointerEventHandler WeakSurfaceHandler(
        Action<SchedulerView, object, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs> forward)
    {
        var view = new WeakReference<SchedulerView>(this);
        return (sender, e) =>
        {
            if (view.TryGetTarget(out var target))
                forward(target, sender, e);
        };
    }
#endif

#if WINDOWS
    // MAUI's Windows GraphicsView ends an interaction as soon as the pointer leaves the view, captured or
    // not, and the view is clipped to the visible page: a drag taken to the edge to reach the next period
    // was dropped there, and no further moves arrived. While a drag holds the pointer captured, the drag
    // is driven from the surface's own pointer events instead, wherever the pointer goes.

    private Point SurfacePoint(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var position = e.GetCurrentPoint((Microsoft.UI.Xaml.UIElement)sender).Position;
        return new Point(position.X, position.Y);
    }

    private void OnCapturedPointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (surfacePointerCaptured && dragArmed)
            UpdateDragPosition(SurfacePoint(sender, e));
    }

    private void OnCapturedPointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        // Inside the view MAUI has already ended the drag by now; outside, it no longer reports it.
        if (surfacePointerCaptured && dragArmed)
        {
            lastDragPoint = SurfacePoint(sender, e);
            CompleteDrag();
        }
    }

    private void OnSurfacePointerCaptureLost(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var wasCaptured = surfacePointerCaptured;
        surfacePointerCaptured = false;

        // Lost to something else — another window, the system — rather than released by the drag ending:
        // put the appointment down rather than leave a drag that nothing can finish.
        if (wasCaptured && dragArmed)
            CompleteDrag();
    }
#endif

    /// <summary>
    /// Stops the scroll views from competing with an armed drag.
    /// </summary>
    /// <remarks>
    /// The pager answers for itself. What is left is the timeline's vertical scroll, and it is the
    /// only place the control still reaches past MAUI. <c>IsEnabled = false</c> is not usable: it
    /// disables interaction for the whole subtree and cancels the very touch that is driving the
    /// drag. Neither is <c>ScrollOrientation.Neither</c>, tempting as it looks — it maps to
    /// <c>ScrollEnabled</c> on iOS but on Android leaves <c>OnInterceptTouchEvent</c> unguarded, so
    /// the ancestor still steals the gesture and then declines to scroll with it. See
    /// docs/design/pager.md.
    /// </remarks>
    private void SetScrollingEnabled(bool enabled)
    {
        // A drag ending mid-slide must not hand the pager back while its neighbours are still stale,
        // nor hand it back at all to a host that turned swiping off.
        pagerScroll.IsScrollEnabled = enabled && !navigationSliding && AllowSwipePaging;

#if IOS || MACCATALYST
        if (verticalScroll.Handler?.PlatformView is UIKit.UIScrollView verticalPlatformScroll)
            verticalPlatformScroll.ScrollEnabled = enabled;
#elif ANDROID
        // Android ancestors keep intercepting until a descendant opts out for the rest of the gesture.
        if (gridView.Handler?.PlatformView is Android.Views.View platformView)
            platformView.Parent?.RequestDisallowInterceptTouchEvent(!enabled);
#elif WINDOWS
        // A ScrollViewer whose scroll mode is off no longer claims a touch for panning, while the
        // pointer driving the drag keeps arriving at the drawing surface.
        if (verticalScroll.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ScrollViewer verticalPlatformScroll)
        {
            verticalPlatformScroll.VerticalScrollMode = enabled
                ? Microsoft.UI.Xaml.Controls.ScrollMode.Enabled
                : Microsoft.UI.Xaml.Controls.ScrollMode.Disabled;
        }

        // MAUI's Windows GraphicsView does not capture the pointer and ends the interaction when it
        // leaves the view, and the view is clipped to the visible page: a drag carried to the edge to
        // page to the next period was dropped there. Captured, the surface keeps receiving the moves
        // and the release wherever the pointer goes, as a touch does on the other platforms.
        if (gridView.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement surface)
        {
            if (enabled)
            {
                surfacePointerCaptured = false;
                surface.ReleasePointerCaptures();
            }
            else if (surfacePointer is not null)
            {
                surfacePointerCaptured = surface.CapturePointer(surfacePointer);
            }
        }
#endif
    }

    private void UpdateDragPosition(Point point)
    {
        if (floatingView is null)
            return;

        lastDragPoint = point;

        // While a period change is sliding, the pager is between pages, so the drop target cannot be
        // resolved: the maths below assumes the pager is at rest on the centre slot, and a column
        // resolved now belongs to a page that is only half on screen. The *follower* has no such
        // problem — the finger's position on screen is the touch point less the live scroll offsets,
        // whatever the pager is doing — so it keeps tracking. Freezing it too made the appointment sit
        // still for the length of the slide while the calendar moved under it.
        // PageDuringDragAsync recomputes the target from lastDragPoint once the slide settles.
        if (pagingDuringDrag || !PagerAtRest)
        {
            MoveDragOverlayToFinger(point);
            return;
        }

        // Scrolling is frozen for the duration of a drag and the pager always rests on the centre
        // slot, so that is the period being dropped into — whichever one has since been rotated into
        // it by edge paging.
        const int slotIndex = 1;

        var slotOffset = slotIndex * geometry.ViewportWidth;

        var target = DropTargetResolver.Resolve(
            geometry,
            slots[slotIndex].PageStart,
            point,
            dragGrabOffset,
            slotOffset,
            dragOriginalBounds.Height,
            DragSnapMinutes,
            dragColumnFraction);

        var snappedX = target.XWithinPage(geometry);
        var snappedY = target.Y(geometry);

        // Converted out of surface space into the control's own, which is where the overlay lives.
        // Subtracting the live scroll offsets makes this self-correcting: a given finger position
        // resolves to the same place on screen wherever the pager happens to be mid-slide.
        if (dragOverlayView is not null)
        {
            AbsoluteLayout.SetLayoutBounds(dragOverlayView, new Rect(
                TimeGutterWidth + slotOffset + snappedX - pagerScroll.ScrollX,
                ActiveHeaderHeight + snappedY - verticalScroll.ScrollY,
                dragOriginalBounds.Width,
                dragOriginalBounds.Height));
        }

        dragDropStart = target.Start;
        RaiseDropTargetChangedIfMoved();

        // Shown in the time gutter rather than over the grid: anywhere near the appointment is under
        // the finger doing the dragging, which is precisely where it cannot be read.
        if (ShowDragTimeIndicator)
            gutter.ShowIndicator(target.SnappedMinutes, dragDropStart.ToString(TimeFormat, CultureInfo.CurrentUICulture));

        UpdateEdgePaging(point);
        UpdateEdgeScrolling(point);
    }

    /// <summary>Reports a change of boundary, once per boundary rather than once per movement.</summary>
    /// <remarks>
    /// Silent on the first resolve of a drag. Picking an appointment up resolves it where it already
    /// is, and a host tying feedback to this would otherwise buzz on every long press. From then on it
    /// fires whenever the drop target moves, including when edge paging carries it to another week.
    /// </remarks>
    private void RaiseDropTargetChangedIfMoved()
    {
        var previous = lastDropTarget;
        lastDropTarget = dragDropStart;

        if (previous is null || previous == dragDropStart || AppointmentDropTargetChanged is null || floatingAppointment is null)
            return;

        AppointmentDropTargetChanged.Invoke(
            this,
            new SchedulerAppointmentDropTargetChangedEventArgs(Resolve(floatingAppointment), Moment(dragDropStart)));
    }

    /// <summary>
    /// Whether the pager is sitting on the centre page, which is what the drop-target maths assumes.
    /// </summary>
    /// <remarks>
    /// Asked of the offset rather than inferred from <c>pagingDuringDrag</c>. That flag is cleared
    /// when an awaited scroll returns, so anything completing the wait early — a stale finish from
    /// the platform, or a second request abandoning the pending one — let a column be resolved while
    /// the pages were still moving, and the appointment jumped. Rare, and not something tightening
    /// the plumbing can rule out; the position cannot lie.
    /// </remarks>
    private bool PagerAtRest => Math.Abs(pagerScroll.ScrollX - ActiveGeometry.ViewportWidth) < 1;

    /// <summary>
    /// Keeps the follower under the finger, without resolving where it would land.
    /// </summary>
    /// <remarks>
    /// Kept inside the visible grid. With no drop target to bound it — that is the whole point of
    /// this path — the appointment would otherwise be carried out over the gutter or the header by a
    /// finger held past the edge, which is precisely where it is: the edge is what started the paging.
    /// </remarks>
    private void MoveDragOverlayToFinger(Point point)
    {
        if (dragOverlayView is null)
            return;

        var width = dragOriginalBounds.Width;
        var height = dragOriginalBounds.Height;

        var left = TimeGutterWidth;
        var top = ActiveHeaderHeight;

        AbsoluteLayout.SetLayoutBounds(dragOverlayView, new Rect(
            Math.Clamp(
                left + point.X - pagerScroll.ScrollX - dragGrabOffset.X,
                left,
                Math.Max(left, left + ActiveGeometry.ViewportWidth - width)),
            Math.Clamp(
                top + point.Y - verticalScroll.ScrollY - dragGrabOffset.Y,
                top,
                Math.Max(top, top + ActiveGeometry.ViewportHeight - height)),
            width,
            height));
    }

    /// <summary>
    /// Holding a dragged appointment against the leading or trailing edge pages to the adjacent week,
    /// which is how an appointment is moved out of the week it started in.
    /// </summary>
    /// <remarks>
    /// A dwell rather than an immediate flip: the edges are exactly where someone drags to reach the
    /// first and last day of the week, so paging on contact would make those two columns unusable.
    /// The timer repeats, so continuing to hold keeps walking through the weeks. Until the first turn,
    /// the finger may wander back a little (<see cref="EdgePagingDetector.ReleaseDp"/>) without
    /// restarting the countdown; after it, leaving the zone stops at once, so the next period can be
    /// kept without being carried past it.
    /// </remarks>
    private void UpdateEdgePaging(Point point)
    {
        if (!AllowDragAcrossPeriods || !dragArmed)
        {
            StopEdgePaging();
            return;
        }

        var direction = EdgePagingDetector.DirectionFor(
            geometry, point, dragGrabOffset.X, dragOriginalBounds.Width, edgePagingTurned ? 0 : edgePagingDirection);

        if (direction == 0)
        {
            StopEdgePaging();
            return;
        }

        // Already counting down towards this edge — let it run rather than restarting the dwell.
        if (direction == edgePagingDirection)
            return;

        StopEdgePaging();
        edgePagingDirection = direction;

        edgePagingTimer = Dispatcher.CreateTimer();
        edgePagingTimer.Interval = TimeSpan.FromMilliseconds(EdgePagingDwellMs);
        edgePagingTimer.IsRepeating = true;
        edgePagingTimer.Tick += (_, _) =>
        {
            edgePagingTurned = true;
            _ = PageDuringDragAsync();
        };
        edgePagingTimer.Start();
    }

    /// <summary>
    /// Holding a dragged appointment against the top or bottom of the timeline scrolls it, so times
    /// that are off screen can be reached without putting the appointment down first.
    /// </summary>
    /// <remarks>
    /// No dwell here, unlike edge paging. Dragging towards an hour that is off screen means only one
    /// thing, whereas the leading and trailing columns are somewhere a person legitimately wants to
    /// drop, so those needed protecting from an immediate flip.
    /// </remarks>
    private void UpdateEdgeScrolling(Point point)
    {
        if (!dragArmed)
        {
            StopEdgeScrolling();
            return;
        }

        var direction = EdgeScrollDetector.DirectionFor(point.Y - verticalScroll.ScrollY, geometry.ViewportHeight);

        if (direction == 0)
        {
            StopEdgeScrolling();
            return;
        }

        if (direction == edgeScrollDirection)
            return;

        StopEdgeScrolling();
        edgeScrollDirection = direction;

        edgeScrollTimer = Dispatcher.CreateTimer();
        edgeScrollTimer.Interval = TimeSpan.FromMilliseconds(EdgeScrollIntervalMs);
        edgeScrollTimer.IsRepeating = true;
        edgeScrollTimer.Tick += (_, _) => ScrollDuringDrag();
        edgeScrollTimer.Start();
    }

    private void StopEdgeScrolling()
    {
        edgeScrollTimer?.Stop();
        edgeScrollTimer = null;
        edgeScrollDirection = 0;
    }

    private void ScrollDuringDrag()
    {
        if (!dragArmed || edgeScrollDirection == 0)
        {
            StopEdgeScrolling();
            return;
        }

        var furthest = Math.Max(0, geometry.ContentHeight - geometry.ViewportHeight);
        var target = Math.Clamp(verticalScroll.ScrollY + (edgeScrollDirection * EdgeScrollStepDp), 0, furthest);
        var travelled = target - verticalScroll.ScrollY;

        // Already showing as much of the day as there is in that direction.
        if (Math.Abs(travelled) < 0.5)
        {
            StopEdgeScrolling();
            return;
        }

        // The reader's own scroll, by way of the drag. It supersedes an opening offset still being
        // re-asked for, which would otherwise pull the surface back from under the appointment.
        EndTimelineScroll();

        _ = verticalScroll.ScrollToAsync(0, target, false);

        // The finger has not moved, but the hours under it have. Touch points arrive in the timeline's
        // own coordinates rather than the screen's, so the same finger is now over a time further down
        // by exactly what was scrolled.
        lastDragPoint = new Point(lastDragPoint.X, lastDragPoint.Y + travelled);
        UpdateDragPosition(lastDragPoint);
    }

    private void StopEdgePaging()
    {
        edgePagingTimer?.Stop();
        edgePagingTimer = null;
        edgePagingDirection = 0;
        edgePagingTurned = false;
    }

    private async Task PageDuringDragAsync()
    {
        if (!dragArmed || edgePagingDirection == 0)
        {
            StopEdgePaging();
            return;
        }

        // The dwell repeats, and the slide takes a moment; do not start a second one over the top.
        if (pagingDuringDrag)
            return;

        pagingDuringDrag = true;

        try
        {
            await SlideToAdjacentPageAsync(edgePagingDirection > 0);
        }
        finally
        {
            pagingDuringDrag = false;
        }

        // The finger has not moved but the week beneath it has, so the drop target and its label are
        // now for a different date. Done after the flag is cleared, since the guard in
        // UpdateDragPosition holds the target for exactly as long as it is set.
        if (dragArmed)
            UpdateDragPosition(lastDragPoint);

        // Lifted while the slide ran (see CompleteDrag): the target is now resolved on the period
        // that slid in, so the drop can finish.
        if (dropAfterSlide)
        {
            dropAfterSlide = false;
            CompleteDrag();
        }
    }

    /// <summary>Ends an armed drag on the finger lifting: reports the drop, then settles the calendar.</summary>
    private void CompleteDrag()
    {
        // Lifted while edge paging slides to the adjacent period: finished once the slide has
        // (PageDuringDragAsync). Finishing now would report the target resolved before the slide —
        // none is resolved while the pages move — on the period being left, and hand the pager
        // back mid-animation, where it snaps to the nearer page: possibly that same period.
        if (pagingDuringDrag && dragArmed)
        {
            dropAfterSlide = true;
            edgePagingTimer?.Stop();
            return;
        }

        longPressTimer?.Stop();
        longPressTimer = null;
        StopEdgePaging();
        StopEdgeScrolling();

        var wasArmed = dragArmed;
        var appointment = floatingAppointment;

        dragArmed = false;
        dragView = null;
        pressedView = null;

        // Before the guards below, not after them. The follower belongs to a drag that is now over,
        // and it is InputTransparent — so one left behind is drawn over the calendar, refuses every
        // press, and never moves again, since it is positioned in the control's own coordinates
        // rather than on anything that scrolls.
        HideDraggedAppointment();

        if (!wasArmed || appointment is null || floatingView is null)
            return;

        SetScrollingEnabled(true);
        gutter.ClearIndicator();

        // Only a target resolved during this drag is reported. One is resolved only while the pager is at
        // rest, so a drag that never saw it at rest has none: dragDropStart then still holds the previous
        // drag's drop, or no date at all on the first, and reporting it moved the appointment there. Put
        // down like an interrupted drag instead.
        if (lastDropTarget is { } dropStart)
            AppointmentDropped?.Invoke(this, new SchedulerAppointmentDroppedEventArgs(Resolve(appointment), Moment(dropStart)));

        // Settled from the model, whatever the host did with the drop: a host that applied the move
        // renders at the new time, and one that did nothing renders where the appointment already was.
        // Nothing is held back for the host to release later. A view kept out of the pages for that is
        // one nothing can hit-test — an appointment left waiting stops answering a press at all, which
        // is what happens to any drop a host has no work to do for.
        RepopulateAllSlots();
    }
}
