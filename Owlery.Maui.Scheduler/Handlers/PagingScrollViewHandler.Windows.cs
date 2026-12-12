#if WINDOWS
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Owlery.Maui.Scheduler.Internal;
using WSize = Windows.Foundation.Size;
using WOrientation = Microsoft.UI.Xaml.Controls.Orientation;
using WScrollBarVisibility = Microsoft.UI.Xaml.Controls.ScrollBarVisibility;
using WScrollMode = Microsoft.UI.Xaml.Controls.ScrollMode;
using WSnapPointsAlignment = Microsoft.UI.Xaml.Controls.Primitives.SnapPointsAlignment;
using WSnapPointsType = Microsoft.UI.Xaml.Controls.SnapPointsType;
using WZoomMode = Microsoft.UI.Xaml.Controls.ZoomMode;

namespace Owlery.Maui.Scheduler.Handlers;

/// <summary>
/// Hosts a <see cref="PagingScrollView"/> in a WinUI <c>ScrollViewer</c> that pages.
/// </summary>
/// <remarks>
/// The closest of the three platforms to iOS: the <c>ScrollViewer</c> snaps natively once its content
/// supplies regular snap points, which <see cref="MauiPagingContentPanel"/> does, one per page. What
/// Windows lacks is a single "scrolling has come to rest" callback that covers a touch release, a
/// touchpad swipe and an animated <c>ChangeView</c> alike, so rest is read from the last
/// <c>ViewChanged</c> of a change — the one whose <c>IsIntermediate</c> is false — and a rest that is
/// not on a page boundary is snapped from there. See docs/design/pager.md.
/// <para>
/// A mouse cannot drag a <c>ScrollViewer</c>, so with a mouse the periods are changed by the host's own
/// navigation (<c>DisplayDate</c>) or by a horizontal wheel or touchpad gesture.
/// </para>
/// </remarks>
internal partial class PagingScrollViewHandler : ViewHandler<PagingScrollView, ScrollViewer>
{
    private MauiPagingContentPanel? contentHost;

    /// <summary>
    /// The offset the control last asked for. Outside a user's scroll this is the truth, whatever the
    /// viewer reports: a relayout (a new page width, the gutter appearing with a view mode) or a change
    /// of scroll mode can move or misreport the offset, and none of that is the user turning a page.
    /// </summary>
    private double targetOffsetX;

    /// <summary>Whether the request to <see cref="targetOffsetX"/> is animated and not yet there.</summary>
    private bool animatingToTarget;

    /// <summary>Between the start of a user's scroll (touch, touchpad) and its settle.</summary>
    private bool userScrolling;

    protected override ScrollViewer CreatePlatformView()
    {
        contentHost = new MauiPagingContentPanel();

        return new ScrollViewer
        {
            Content = contentHost,
            HorizontalScrollMode = WScrollMode.Enabled,
            HorizontalScrollBarVisibility = WScrollBarVisibility.Hidden,

            // Disabled rather than hidden: the content is then measured against the viewport's height,
            // which is the height the pages have to fill.
            VerticalScrollMode = WScrollMode.Disabled,
            VerticalScrollBarVisibility = WScrollBarVisibility.Disabled,
            ZoomMode = WZoomMode.Disabled,
            IsHorizontalRailEnabled = true,

            // One page per release, like a paging UIScrollView; the snap points come from the content.
            HorizontalSnapPointsType = WSnapPointsType.MandatorySingle,
            HorizontalSnapPointsAlignment = WSnapPointsAlignment.Near
        };
    }

    protected override void ConnectHandler(ScrollViewer platformView)
    {
        base.ConnectHandler(platformView);

        if (contentHost is not null)
            contentHost.CrossPlatformLayout = VirtualView;

        platformView.ViewChanged += OnViewChanged;
        platformView.DirectManipulationStarted += OnDirectManipulationStarted;
        platformView.DirectManipulationCompleted += OnDirectManipulationCompleted;
        platformView.SizeChanged += OnLayoutChanged;
        if (contentHost is not null)
        {
            contentHost.SizeChanged += OnLayoutChanged;
            contentHost.AddHandler(UIElement.PointerWheelChangedEvent, wheelHandler ??= WeakWheelHandler(), handledEventsToo: true);
        }

        VirtualView.ScrollToRequested += OnScrollToRequested;

        // A handler can be reconnected to a view that already has an offset, and a fresh ScrollViewer
        // starts at zero — the same trap the iOS and Android handlers guard against.
        targetOffsetX = VirtualView.ScrollX;
        ApplyTarget(animated: false);
    }

    protected override void DisconnectHandler(ScrollViewer platformView)
    {
        platformView.ViewChanged -= OnViewChanged;
        platformView.DirectManipulationStarted -= OnDirectManipulationStarted;
        platformView.DirectManipulationCompleted -= OnDirectManipulationCompleted;
        platformView.SizeChanged -= OnLayoutChanged;
        if (contentHost is not null)
        {
            contentHost.SizeChanged -= OnLayoutChanged;
            if (wheelHandler is not null)
                contentHost.RemoveHandler(UIElement.PointerWheelChangedEvent, wheelHandler);
            contentHost.CrossPlatformLayout = null;
        }

        VirtualView.ScrollToRequested -= OnScrollToRequested;
        CancelJumpTimeout();
        jumpTimeout = null;
        pendingJumpX = null;

        base.DisconnectHandler(platformView);
    }

    private PointerEventHandler? wheelHandler;

    /// <summary>
    /// The content's wheel handler, reaching this handler through a weak reference.
    /// </summary>
    /// <remarks>
    /// A delegate given to WinUI's <c>AddHandler</c> was measured still held after <c>RemoveHandler</c>.
    /// Pointing at this handler, it kept the handler, the content and the whole scheduler with the
    /// host's appointments alive after the page was closed. Only the small forwarder is kept now.
    /// </remarks>
    private PointerEventHandler WeakWheelHandler()
    {
        var self = new WeakReference<PagingScrollViewHandler>(this);
        return (sender, e) =>
        {
            if (self.TryGetTarget(out var handler))
                handler.OnContentWheelChanged(sender, e);
        };
    }

    /// <summary>The axis a wheel gesture was locked to, once it moved far enough to tell.</summary>
    private enum WheelAxis { None, Vertical, Horizontal }

    private WheelAxis wheelAxis;
    private double wheelDeltaX, wheelDeltaY;
    private bool wheelTurnedPage;
    private long lastWheelTicks;
    private double lastWheelStep;

    /// <summary>A pause longer than this between wheel events ends a gesture. A touchpad's inertia keeps sending events, so a fling stays one gesture.</summary>
    private const long WheelGestureGapMs = 200;

    /// <summary>A shorter pause ends a gesture too when it follows a step no bigger than <see cref="WheelRestStep"/>: the swipe had come to rest.</summary>
    private const long WheelRestGapMs = 80;

    /// <summary>The size of the last steps of a touchpad's inertia (3 to 7 on the touchpad measured).</summary>
    private const double WheelRestStep = 10;

    private long lastWheelTurnTicks;

    /// <summary>
    /// How long after a page turn the same gesture may turn another. One swipe's inertia has faded to
    /// small steps by then (under 40 on the touchpad measured); a stream of quick swipes has not.
    /// </summary>
    private const long WheelRepeatTurnMs = 400;

    /// <summary>A step at least this big, that long after a turn, is a further swipe rather than inertia.</summary>
    private const double WheelRepeatTurnStep = 200;

    /// <summary>How far a gesture moves before its axis is decided. A mouse notch (120) decides at once.</summary>
    private const double WheelAxisLockDelta = 20;

    /// <summary>How far a horizontal gesture moves before it turns the page.</summary>
    private const double WheelPageTurnDelta = 60;

    /// <summary>
    /// Handles the wheel and the touchpad over the pages, before this viewer sees them: a vertical gesture
    /// scrolls the hours, a horizontal one turns one page.
    /// </summary>
    /// <remarks>
    /// A ScrollViewer that can only scroll horizontally turns a vertical wheel into horizontal scrolling,
    /// so over the pages the wheel turned them instead of scrolling the hours. Handled here, on the
    /// content, the event never reaches this viewer — and so never the one above it either, which is
    /// therefore scrolled by hand. Horizontal input is handled here too: left to the viewer, a touchpad
    /// swipe — a stream of small horizontal wheel events — went to the next snap point again and again
    /// and ran over several pages. A gesture is locked to the axis it starts on, so the sideways drift of
    /// a vertical touchpad scroll cannot turn the page, and turns at most one page. See docs/design/pager.md.
    /// </remarks>
    private void OnContentWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;

        var properties = e.GetCurrentPoint(PlatformView).Properties;
        var shift = (e.KeyModifiers & Windows.System.VirtualKeyModifiers.Shift) != 0;
        var delta = properties.MouseWheelDelta;

        // Windows reports no start or end of a touchpad gesture, only its steps. A swipe's inertia fades
        // into tiny steps and stops, so a short pause after a tiny step, or a longer one after any step,
        // ends it. A pause after a big step is a finger that slowed down without lifting.
        var now = Environment.TickCount64;
        var gap = now - lastWheelTicks;
        if (gap > WheelGestureGapMs || (gap > WheelRestGapMs && lastWheelStep <= WheelRestStep))
            ResetWheelGesture();
        lastWheelTicks = now;
        lastWheelStep = Math.Abs(delta);

        // A shifted vertical wheel scrolls sideways: wheel down (a negative delta) goes forward.
        var horizontal = properties.IsHorizontalMouseWheel || shift;
        var deltaX = properties.IsHorizontalMouseWheel ? delta : -delta;

        if (horizontal)
            wheelDeltaX += deltaX;
        else
            wheelDeltaY += delta;
        if (wheelAxis == WheelAxis.None && Math.Abs(wheelDeltaX) + Math.Abs(wheelDeltaY) >= WheelAxisLockDelta)
            wheelAxis = Math.Abs(wheelDeltaX) > Math.Abs(wheelDeltaY) ? WheelAxis.Horizontal : WheelAxis.Vertical;

        if (horizontal)
        {
            if (wheelAxis != WheelAxis.Horizontal)
                return;

            if (!wheelTurnedPage && Math.Abs(wheelDeltaX) >= WheelPageTurnDelta)
            {
                wheelTurnedPage = true;
                lastWheelTurnTicks = now;
                TurnPage(Math.Sign(wheelDeltaX));
            }
            else if (wheelTurnedPage && now - lastWheelTurnTicks >= WheelRepeatTurnMs && Math.Abs(deltaX) >= WheelRepeatTurnStep)
            {
                // Swipes in quick succession reach us as one stream with no pause in it (Windows
                // accelerates them), so they are told from one swipe's fading inertia by their strength.
                lastWheelTurnTicks = now;
                TurnPage(Math.Sign(deltaX));
            }

            return;
        }

        if (wheelAxis == WheelAxis.Horizontal)
            return;

        if (FindVerticalScroller() is not { } vertical || vertical.VerticalScrollMode == WScrollMode.Disabled)
            return;

        var target = Math.Clamp(vertical.VerticalOffset - delta, 0, vertical.ScrollableHeight);
        vertical.ChangeView(null, target, null, disableAnimation: true);
    }

    private void ResetWheelGesture()
    {
        wheelAxis = WheelAxis.None;
        wheelDeltaX = wheelDeltaY = 0;
        wheelTurnedPage = false;
    }

    /// <summary>Slides one page forward (1) or back (-1), and reports it settled on arrival, like a user's scroll.</summary>
    private void TurnPage(int direction)
    {
        var pageWidth = VirtualView?.PageWidth ?? 0;

        if (direction == 0 || pageWidth <= 0 || VirtualView?.IsScrollEnabled == false
            || userScrolling || animatingToTarget || pendingJumpX is not null)
        {
            return;
        }

        targetOffsetX = Math.Clamp(targetOffsetX + direction * pageWidth, 0, Math.Max(0, PlatformView.ScrollableWidth));
        animatingToTarget = true;
        StartAnimation();
    }

    private ScrollViewer? FindVerticalScroller()
    {
        for (var parent = VisualTreeHelper.GetParent(PlatformView); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is ScrollViewer scroller && scroller.ScrollableHeight > 0)
                return scroller;
        }

        return null;
    }

    private void OnScrollToRequested(object? sender, PagingScrollRequestedEventArgs e)
    {
        // A request from the control ends whatever the user was doing: it is the control answering it.
        userScrolling = false;
        targetOffsetX = e.ScrollX;
        animatingToTarget = e.Animated;

        if (e.Animated)
        {
            // A navigation slide is a jump to the page being left followed at once by an animated
            // scroll to the centre. ChangeView applies on a later pass, so issued now the animation
            // would replace the jump before it happened — from an offset already at the centre, which
            // moves nothing, raises no ViewChanged and leaves the slide waiting forever. It starts
            // once the jump has landed.
            if (pendingJumpX is null)
                StartAnimation();

            return;
        }

        CancelJumpTimeout();
        jumpRetries = 0;
        ApplyTarget(animated: false);
        pendingJumpX = AtTarget ? null : e.ScrollX;

        if (pendingJumpX is not null)
            StartJumpTimeout();

        // ChangeView reports the new offset on a later ViewChanged, not by the time it returns, so the
        // cross-platform half is told the offset asked for rather than the one the viewer still reads.
        VirtualView?.SetScrolledPosition(e.ScrollX);
        VirtualView?.SendScrollFinished();
    }

    /// <summary>A non-animated ChangeView issued and not yet reported landed.</summary>
    private double? pendingJumpX;

    private DispatcherQueueTimer? jumpTimeout;

    /// <summary>Starts the animated scroll to <see cref="targetOffsetX"/>, or completes it if there is nothing to move.</summary>
    private void StartAnimation()
    {
        if (!animatingToTarget)
            return;

        if (AtTarget || !PagingOffset.Fits(targetOffsetX, PlatformView.ViewportWidth, PlatformView.ExtentWidth))
        {
            // No movement means no ViewChanged to complete it on.
            animatingToTarget = false;
            VirtualView?.SetScrolledPosition(targetOffsetX);
            VirtualView?.SendScrollFinished();
            VirtualView?.SendPageSettled();
            return;
        }

        ApplyTarget(animated: true);
    }

    /// <summary>The jump has landed (or will not be reported): an animation waiting on it may go.</summary>
    private void CompleteJump()
    {
        pendingJumpX = null;
        CancelJumpTimeout();
        StartAnimation();
    }

    /// <summary>
    /// A safety net: a jump the viewer coalesces away would never be reported, and the slide waiting on
    /// it would never start, which is the hang this whole sequencing exists to prevent.
    /// </summary>
    private void StartJumpTimeout()
    {
        jumpTimeout ??= CreateJumpTimeout();
        jumpTimeout.Start();
    }

    /// <remarks>
    /// The tick reaches this handler through a weak reference: the native timer holds its tick
    /// delegate, and this handler holds the timer, a cycle through native code that the garbage
    /// collector cannot see. Pointing at this handler, it kept the whole scheduler alive after its page
    /// was closed (measured).
    /// </remarks>
    private DispatcherQueueTimer CreateJumpTimeout()
    {
        var timer = PlatformView.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(100);
        timer.IsRepeating = false;
        var self = new WeakReference<PagingScrollViewHandler>(this);
        timer.Tick += (_, _) =>
        {
            if (self.TryGetTarget(out var handler))
                handler.OnJumpTimeout();
        };
        return timer;
    }

    private void OnJumpTimeout()
    {
        if (pendingJumpX is null)
            return;

        CompleteJump();

        // Given up on, the jump may still have landed elsewhere (see OnViewChanged): the control's page
        // is the target, so the viewer is put back on it rather than left showing another page
        if (!userScrolling && !animatingToTarget && !AtTarget)
            ApplyTarget(animated: false);
    }

    /// <summary>Times a jump that landed on the wrong offset has been asked for again.</summary>
    private int jumpRetries;

    /// <summary>
    /// How many times a jump that landed elsewhere is asked for again. One is what a resize needs; the
    /// limit only keeps a viewer that never complies from being asked forever.
    /// </summary>
    private const int MaxJumpRetries = 3;

    private void CancelJumpTimeout() => jumpTimeout?.Stop();

    /// <summary>
    /// Moves the viewer to <see cref="targetOffsetX"/>, unless the content is not yet wide enough to
    /// take it; <see cref="OnLayoutChanged"/> tries again once it is.
    /// </summary>
    /// <remarks>
    /// The first recentre is asked for before the viewer has been laid out, and an offset set then is
    /// clamped against a scroll range that is still zero. Same trap as on iOS and Android, same answer.
    /// </remarks>
    private void ApplyTarget(bool animated)
    {
        if (!PagingOffset.Fits(targetOffsetX, PlatformView.ViewportWidth, PlatformView.ExtentWidth))
            return;

        ChangeOffset(targetOffsetX, animated);
    }

    /// <summary>
    /// ChangeView, clamped to the scroll range: the last page's offset, computed as twice the page width,
    /// can land a rounding error past the viewer's maximum (see also <see cref="MauiPagingContentPanel"/>'s
    /// trailing slack).
    /// </summary>
    private void ChangeOffset(double x, bool animated) =>
        PlatformView.ChangeView(Math.Clamp(x, 0, Math.Max(0, PlatformView.ScrollableWidth)), null, null, disableAnimation: !animated);

    private bool AtTarget => Math.Abs(PlatformView.HorizontalOffset - targetOffsetX) < 0.5;

    private void OnLayoutChanged(object sender, SizeChangedEventArgs e)
    {
        lastRelayoutTicks = Environment.TickCount64;

        if (pendingJumpX is { } jump)
        {
            // The jump may have been clamped against the old extent; ask again now there is room.
            if (Math.Abs(PlatformView.HorizontalOffset - jump) >= 0.5
                && PagingOffset.Fits(jump, PlatformView.ViewportWidth, PlatformView.ExtentWidth))
            {
                ChangeOffset(jump, animated: false);
            }

            return;
        }

        if (!userScrolling && !animatingToTarget && !AtTarget)
            ApplyTarget(animated: false);
    }

    private void OnDirectManipulationStarted(object? sender, object e)
    {
        userScrolling = true;
        animatingToTarget = false;
        pendingJumpX = null;
        CancelJumpTimeout();
    }

    private void OnDirectManipulationCompleted(object? sender, object e)
    {
        // Completed arrives around the last ViewChanged of the scroll, in no promised order; settling
        // on the next turn reads the offset the scroll really came to rest at.
        PlatformView.DispatcherQueue.TryEnqueue(SettleUserScroll);
    }

    /// <summary>
    /// Reports the page a user's scroll came to rest on, snapping it first if it stopped between two.
    /// </summary>
    private void SettleUserScroll()
    {
        if (!userScrolling)
            return;

        userScrolling = false;

        var offset = PlatformView.HorizontalOffset;
        var pageWidth = VirtualView?.PageWidth ?? 0;
        var page = pageWidth > 0 ? Math.Round(offset / pageWidth) * pageWidth : offset;
        page = Math.Clamp(page, 0, Math.Max(0, PlatformView.ScrollableWidth));


        targetOffsetX = page;

        if (Math.Abs(offset - page) >= 0.5)
        {
            // The snap points should have put it on a page; finish the job, and report on arrival.
            animatingToTarget = true;
            ApplyTarget(animated: true);
            return;
        }

        VirtualView?.SetScrolledPosition(page);
        VirtualView?.SendScrollFinished();
        VirtualView?.SendPageSettled();
    }

    private void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        var offset = PlatformView.HorizontalOffset;

        // A jump in flight: the control already counts it as done, and an animation may be waiting
        // for it to land.
        if (pendingJumpX is { } jump)
        {
            VirtualView?.SetScrolledPosition(jump);

            if (Math.Abs(offset - jump) < 0.5)
            {
                CompleteJump();
            }
            else if (!e.IsIntermediate
                && jumpRetries < MaxJumpRetries
                && PagingOffset.Fits(jump, PlatformView.ViewportWidth, PlatformView.ExtentWidth))
            {
                // Landed elsewhere: restoring a maximized window shrinks the content before the viewport,
                // the offset is clamped, and the jump asked for again once the viewport has shrunk came to
                // rest a page further on (snap points), with nothing to put it back. Asked for again.
                jumpRetries++;
                ChangeOffset(jump, animated: false);
            }

            return;
        }

        // While something is moving the viewer on purpose — the user, or an animated request — the
        // live offset is what the header and the drag have to follow.
        if (userScrolling || animatingToTarget)
        {
            VirtualView?.SetScrolledPosition(offset);

            // The end of an animated request. Finished even if it fell short (a clamp, a rounding):
            // the control's page is the target, and waiting for an offset that never comes would
            // leave the request pending for good.
            if (!e.IsIntermediate && animatingToTarget)
            {
                animatingToTarget = false;

                if (!AtTarget)
                    ApplyTarget(animated: false);

                VirtualView?.SetScrolledPosition(targetOffsetX);
                VirtualView?.SendScrollFinished();
                VirtualView?.SendPageSettled();
            }

            return;
        }

        if (AtTarget)
        {
            VirtualView?.SetScrolledPosition(targetOffsetX);
            return;
        }

        // Nothing asked for this move, and a relayout just before explains it (a new page width, the
        // gutter appearing with a view mode): put back rather than reported, so the control never
        // mistakes it for a page turn.
        if (Environment.TickCount64 - lastRelayoutTicks < RelayoutSettleMs)
        {
            VirtualView?.SetScrolledPosition(targetOffsetX);

            if (!e.IsIntermediate)
                ApplyTarget(animated: false);

            return;
        }

        // Otherwise it is the user's: a touchpad or a horizontal wheel, which scroll the viewer without
        // the DirectManipulation events a touch raises. Followed live, settled when it comes to rest.
        VirtualView?.SetScrolledPosition(offset);

        if (!e.IsIntermediate)
        {
            userScrolling = true;
            SettleUserScroll();
        }
    }

    /// <summary>When the viewer or its content last changed size.</summary>
    private long lastRelayoutTicks;

    /// <summary>How long after a relayout a move nobody asked for is put down to it rather than to the user.</summary>
    private const long RelayoutSettleMs = 300;

    public static void MapIsScrollEnabled(PagingScrollViewHandler handler, PagingScrollView view) =>
        handler.PlatformView.HorizontalScrollMode = view.IsScrollEnabled ? WScrollMode.Enabled : WScrollMode.Disabled;

    public static void MapPageWidth(PagingScrollViewHandler handler, PagingScrollView view)
    {

        if (handler.contentHost is not null)
            handler.contentHost.PageWidth = view.PageWidth;
    }

    public static void MapContent(PagingScrollViewHandler handler, PagingScrollView view)
    {
        if (handler.MauiContext is null || handler.contentHost is null)
            return;

        handler.contentHost.Children.Clear();

        if (view.Content is { } content)
            handler.contentHost.Children.Add(content.ToPlatform(handler.MauiContext));

        handler.contentHost.InvalidateMeasure();
    }
}

/// <summary>
/// Lays the content out through the cross-platform view, at whatever width it asks for, and gives the
/// <c>ScrollViewer</c> one snap point per page.
/// </summary>
internal partial class MauiPagingContentPanel : Panel, IScrollSnapPointsInfo
{
    private double pageWidth;

    public IContentView? CrossPlatformLayout { get; set; }

    /// <summary>The page width; the snap points are its multiples.</summary>
    public double PageWidth
    {
        get => pageWidth;
        set
        {
            if (pageWidth.Equals(value))
                return;

            pageWidth = value;
            HorizontalSnapPointsChanged?.Invoke(this, this);
        }
    }

    /// <summary>
    /// A pixel of blank past the last page. Without it the last page's snap point sits exactly at the
    /// end of the scroll range, which device-pixel rounding can put a hair out of reach; the viewer then
    /// snaps a request for it back to the page before, and a slide to the previous period never jumps.
    /// </summary>
    private const double TrailingSlack = 1;

    protected override WSize MeasureOverride(WSize availableSize)
    {
        if (CrossPlatformLayout is null)
            return new WSize(0, 0);

        var height = availableSize.Height;

        // Unconstrained across: the content is deliberately wider than the viewport, and that width is
        // what there is to page through.
        var measured = CrossPlatformLayout.CrossPlatformMeasure(double.PositiveInfinity, height);

        return new WSize(
            measured.Width + TrailingSlack,
            double.IsInfinity(height) ? measured.Height : Math.Max(measured.Height, height));
    }

    protected override WSize ArrangeOverride(WSize finalSize)
    {
        CrossPlatformLayout?.CrossPlatformArrange(new Rect(0, 0, Math.Max(0, finalSize.Width - TrailingSlack), finalSize.Height));
        return finalSize;
    }

    public bool AreHorizontalSnapPointsRegular => true;

    public bool AreVerticalSnapPointsRegular => false;

    public event EventHandler<object>? HorizontalSnapPointsChanged;

    public event EventHandler<object>? VerticalSnapPointsChanged
    {
        add { }
        remove { }
    }

    public IReadOnlyList<float> GetIrregularSnapPoints(WOrientation orientation, WSnapPointsAlignment alignment) => [];

    public float GetRegularSnapPoints(WOrientation orientation, WSnapPointsAlignment alignment, out float offset)
    {
        offset = 0;
        return orientation == WOrientation.Horizontal && pageWidth > 0 ? (float)pageWidth : 0;
    }
}
#endif
