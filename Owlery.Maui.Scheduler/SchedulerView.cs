using System.Collections.Specialized;
using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using Owlery.Maui.Scheduler.Internal;

namespace Owlery.Maui.Scheduler;

/// <summary>
/// A scheduler built from plain .NET MAUI primitives, with timeline, month and agenda surfaces.
/// </summary>
/// <remarks>
/// Timeline and month views rotate three pages as a ring buffer; the agenda is one virtualized
/// vertical list. See docs/design/ for the reasoning behind each decision.
/// </remarks>
public partial class SchedulerView : ContentView
{
    private static readonly IReadOnlyCollection<DayOfWeek> DefaultWorkingDays = Array.AsReadOnly(
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday
    ]);

    /// <summary>The slot the pager rests on, and the only one an agenda uses.</summary>
    private const int CentreSlot = 1;

    /// <summary>
    /// How many times a populate pass may re-run itself after rows corrected their height.
    /// </summary>
    /// <remarks>
    /// A correction can shorten rows and so reveal more of them, which measure in turn. Two extra
    /// passes settle every realistic case; a cap is what stops an unlucky template oscillating
    /// between two heights and hanging the frame rather than merely looking wrong.
    /// </remarks>
    private const int MaxAgendaMeasurePasses = 2;

    private const int LongPressDelayMs = 350;
    private const double DragMovementToleranceDp = 12;
    private const double TapMovementToleranceDp = 8;
    // Not shorter: the repeat has to leave time to see the new period and let go, otherwise a hold
    // walks through several periods before the finger can stop it.
    private const int EdgePagingDwellMs = 600;
    private const double EdgeScrollStepDp = 14;
    private const int EdgeScrollIntervalMs = 60;
    private const int DayCountAnimationMs = 220;
    private const string AllDayFoldAnimationName = "SchedulerAllDayFold";
    private const int AllDayFoldAnimationMs = 220;
    internal const string AllDayGutterAutomationId = "scheduler-all-day-gutter";
    private const double AllDayChevronHeight = SchedulerGeometry.AllDayLineHeight + SchedulerGeometry.AllDayLineGap * 2;
    private const string DayCountAnimationName = "SchedulerDayCount";
    private const double GhostOpacity = 0.5;
    private const double LiftedOpacity = 0.85;

    /// <summary>How often a vertical offset the platform would not take is asked for again.</summary>
    private const int VerticalScrollRetryIntervalMs = 50;

    /// <summary>How many times it is asked for again before the control lets it go.</summary>
    private const int VerticalScrollRetries = 6;

    // AbsoluteLayout paints by ZIndex first, so the stacking order is stated explicitly rather than
    // being an accident of the order children happen to be added in.
    /// <summary>Height of one hour label, and of the drag-time chip that may cover it.</summary>
    private const double GutterLabelHeight = 15;

    /// <summary>
    /// Space between an hour label and the grid.
    /// </summary>
    /// <remarks>
    /// Narrow on purpose: a twelve-hour locale renders "10:00 AM" where a twenty-four-hour one needs
    /// only "10:00", and the default <see cref="TimeGutterWidth"/> has little to spare. A host whose
    /// users read twelve-hour time may want to widen the gutter.
    /// </remarks>
    private const double GutterLabelInset = 4;
    private const double DragIndicatorHeight = 18;

    private const int GridZIndex = 0;
    private const int SelectionZIndex = 1;
    private const int AppointmentZIndex = 2;
    private const int DraggedAppointmentZIndex = 100;

    private readonly SchedulerGeometry geometry = new();
    private readonly MonthGeometry monthGeometry = new();
    private readonly AgendaGeometry agendaGeometry = new();
    private readonly TimelineSurface timelineSurface;
    private readonly ISchedulerSurface monthSurface;
    private readonly AgendaSurface agendaSurface;
    private ISchedulerSurface pageSurface;
    private readonly SchedulerGridDrawable gridDrawable;
    private readonly MonthGridDrawable monthDrawable;
    private readonly AgendaGridDrawable agendaDrawable;

    private readonly AppointmentViewPool pool;

    /// <summary>
    /// Headings and day markers, pooled apart from the appointments they sit among.
    /// </summary>
    /// <remarks>
    /// A second pool rather than a second template on the first: a spare built as a month banner is
    /// no use to a row and vice versa, so one pool would mostly hand back the wrong shape.
    /// </remarks>
    private readonly AppointmentViewPool sectionPool;

    /// <summary>
    /// Views for the timeline's all-day strip, which sit on the header strip rather than the scrolling
    /// surface.
    /// </summary>
    /// <remarks>
    /// Filled from <see cref="AppointmentTemplate"/>, like the hour grid's views — one template, so a
    /// host varies an all-day bar inside it by binding to <see cref="ISchedulerAppointment.IsAllDay"/>.
    /// A pool of its own only because a pool's views stay parented on one layout, and these live on a
    /// different one: renting across the two would reparent a view on every rotation.
    /// </remarks>
    private readonly AppointmentViewPool allDayPool;
    private readonly AllDayStripDrawable allDayDrawable;
    private readonly GraphicsView allDayView;

    private readonly ContentView allDayGutter;

    /// <summary>Folds and unfolds the strip at its lower edge, above the hour gutter.</summary>
    private readonly GraphicsView allDayChevron;
    private readonly AllDayChevronDrawable allDayChevronDrawable;

    /// <summary>
    /// The strip height shown when an unfold or fold began, while it animates to the new one; null at
    /// rest. See <see cref="UpdateAllDayStrip"/>.
    /// </summary>
    private double? allDayFoldFrom;
    private double allDayFoldProgress;

    /// <summary>The rule closing the strip off from the hours, moved by translation alone.</summary>
    private readonly BoxView allDayRule;

    /// <summary>
    /// How tall the all-day strip beneath the day headers is laid out, and so where the body starts;
    /// zero when it is empty. Mid-swipe, the smaller of the two pages' strips. See
    /// <see cref="UpdateAllDayStrip"/>.
    /// </summary>
    private double allDayStripHeight;

    /// <summary>How tall the header lays the strip out: mid-swipe, the larger of the two pages'.</summary>
    private double allDayStripReach;

    /// <summary>How much of the strip is uncovered: mid-swipe, the two pages' blended by progress.</summary>
    private double allDayStripShown;

    /// <summary>
    /// The strip height the body has actually been laid out against, which trails
    /// <see cref="allDayStripHeight"/> by a layout pass.
    /// </summary>
    private double bodyStripHeight;

    /// <summary>
    /// How far the strip has grown since the body last took its height, and so how far the timeline
    /// is to scroll when it does. See <see cref="HoldHoursAcrossStripChange"/>.
    /// </summary>
    private double pendingStripShift;
    private readonly CellSelectionOverlay cellSelection;
    private readonly PageSlot[] slots = new PageSlot[SchedulerGeometry.SlotCount];
    private readonly Dictionary<View, ISchedulerAppointment> appointmentsByView = [];

    /// <summary>Scratch for <c>PopulateSlot</c>, reused because its passes cannot overlap.</summary>
    private readonly Dictionary<object, View> reusableByKey = [];
    private readonly List<View> reusableArrangedViews = [];

    /// <summary>Views this page kept that no position claimed, ready to be rebound where they stand.</summary>
    /// <remarks>An entry is nulled once a position takes it, so the list keeps its indexes.</remarks>
    private readonly List<View?> reusableSurplus = [];

    /// <summary>Where in <see cref="reusableSurplus"/> the view standing at each bounds is.</summary>
    private readonly Dictionary<Rect, int> reusableSurplusByBounds = [];

    private readonly Dictionary<(DateTime Date, SchedulerAgendaSectionKind Kind), View> reusableSections = [];
    private readonly Dictionary<View, PageSlot> slotsByView = [];

    /// <summary>Identifies the corner holding <see cref="HeaderCorner"/>, for the tests.</summary>
    internal const string HeaderCornerAutomationId = "scheduler-header-corner";

    private readonly Grid root;
    private readonly Grid headerGrid;
    private readonly Grid headerClip;
    private readonly AbsoluteLayout headerSurface;
    private readonly ContentView headerCorner;
    private readonly ScrollView verticalScroll;
    private readonly PagingScrollView pagerScroll;
    private readonly AbsoluteLayout surface;

    /// <summary>
    /// The vertical scroll view's content, and the only thing above it that a transform moves.
    /// </summary>
    /// <remarks>
    /// Not <see cref="surface"/>: that is the content view of <c>PagingScrollView</c>, whose handler
    /// owns its frame, so a translation written there is silently discarded. Verified on the
    /// simulator — a forced offset on the surface moved nothing, the same offset here moved the list.
    /// </remarks>
    private readonly Grid bodyGrid;
    private readonly GraphicsView gridView;
    private readonly TimeGutter gutter;
    private readonly ActivityIndicator busyIndicator;
    private readonly AbsoluteLayout dragOverlay;
    private View? dragOverlayView;

    private IDispatcherTimer? longPressTimer;
    private IDispatcherTimer? currentTimeTimer;

    private bool recentring;

    /// <summary>Counts navigation slides, so only the latest one puts the neighbouring pages back.</summary>
    private int navigationSlide;

    /// <summary>
    /// Set while a navigation slide is in flight and the pages either side of the centre may not yet
    /// be its neighbours. The pager takes no swipe until they are.
    /// </summary>
    private bool navigationSliding;

    private bool suppressDisplayDateSync;
    private bool agendaNavigationInProgress;
    private double? pendingAgendaScrollTarget;

    /// <summary>The timeline offset asked for and not yet seen applied, or null when none is owed.</summary>
    private double? pendingTimelineScrollTarget;
    private bool compensatingStripScroll;

    /// <summary>Re-asks for an offset the platform clamped away, for a bounded number of frames.</summary>
    /// <remarks>
    /// A surface swapped in is taller than the one the platform still holds a content size for — a
    /// month's is exactly one viewport — and an offset written against the old size is clamped
    /// rather than queued. Nothing reports that: the platform stops short and says nothing further,
    /// so the request is repeated until an offset it reports is the one asked for. The budget is
    /// short and finite deliberately. Where the offset is genuinely out of reach, giving up leaves
    /// the reader where the platform put them, which is better than a surface that keeps pulling
    /// itself back for the rest of the session.
    /// <para>
    /// Shared by both surfaces that anchor the vertical scroll, because the clamp is the scroll
    /// view's rather than either surface's: an agenda entered from a month asks for an offset a
    /// month of rows down and is clamped to the top, and the rows it then realizes sit a screenful
    /// below what the reader is looking at — an agenda that is simply blank.
    /// </para>
    /// </remarks>
    private IDispatcherTimer? verticalScrollRetryTimer;

    private int verticalScrollRetriesLeft;

    /// <summary>The surface that asked, so a mode change abandons the offset rather than applying it.</summary>
    private SchedulerViewMode verticalScrollRetryMode;

    private VisibleDatesReportKey? lastVisibleDatesReport;
    private bool initialised;
    private bool repopulateQueued;
    private bool constructed;

    /// <summary>The day-count change currently easing into place, or null while none is.</summary>
    private DayCountTransition? dayCountTransition;

    /// <summary>Whether the day count has changed in this tick and the date may still be following it.</summary>
    private bool dayCountChangePending;

    /// <summary>Which appointment each view's accessibility description was built from.</summary>
    /// <remarks>
    /// Compared by instance, which the contract makes sufficient: an appointment is read rather than
    /// observed, so a changed one reaches the control as a new instance. What an instance comparison
    /// cannot see is that a description is resolved into <see cref="TimeZone"/> and formatted with
    /// <see cref="TimeFormat"/> — so <see cref="OnGeometryChanged"/>, which both of those arrive
    /// through, clears this.
    /// <para>
    /// It held the resolved values instead, so that a zone change was visible in the comparison. That
    /// made every realization pass resolve two times and read a subject for every row in the window
    /// in order to discover that nothing had changed, which measured as half the pass — and the pass
    /// runs on the agenda's scroll path.
    /// </para>
    /// </remarks>
    private readonly Dictionary<View, ISchedulerAppointment> describedByView = [];

    /// <summary>Whatever <see cref="ItemsSource"/> we currently hold a subscription to, if any.</summary>
    private INotifyCollectionChanged? subscribedItems;
    private bool unloaded;

    /// <summary>How deep the current populate pass has re-run itself after a height correction.</summary>
    private int agendaMeasurePasses;
    private double lastAgendaObservedTop;
    private double allocatedWidth;
    private double allocatedHeight;

    /// <summary>
    /// Defers backward range growth until the vertical scroll is quiet.
    /// </summary>
    /// <remarks>
    /// Growing backward prepends content above the viewport, which changes the anchor and so the
    /// offset — and <c>ScrollToAsync</c> writes the offset by cancelling the platform's in-flight
    /// fling, which is precisely the interruption the reader feels as scrolling up and getting
    /// stopped. Forward growth is different: it adds content below, the offset does not move, and the
    /// fling is untouched. So backward growth waits for the scroll to go quiet (it naturally does so
    /// at the loaded top) and completes then.
    /// </remarks>
    private IDispatcherTimer? agendaBackwardGrowTimer;
    private bool backwardGrowPending;

    /// <summary>
    /// Bounds how long the agenda treats its scroll events as its own after asking for an offset.
    /// </summary>
    /// <remarks>
    /// <c>ScrollToAsync</c> is applied by the handler on a later pass, and iOS reports every offset it
    /// passes through on the way. Those are the platform settling, not the reader scrolling, and
    /// nothing in the event distinguishes them — so recognising only the exact offset that was asked
    /// for leaves each intermediate one looking like a gesture. Entering an agenda from a scrolled
    /// timeline settles <em>upward</em>, which reads as a fling into the top and grows the range
    /// backwards before the reader has touched anything.
    /// <para>
    /// The window is timed rather than held open until the offset arrives, because it may never:
    /// the platform clamps the request against a content size it has not resized yet, stops short,
    /// and reports nothing further. An open-ended window would leave the agenda ignoring the reader
    /// for the rest of the session, which is a far worse failure than the one it fixes.
    /// </para>
    /// </remarks>
    private IDispatcherTimer? agendaNavigationSettleTimer;

    /// <summary>
    /// The offset a compensating shift asked for, while the platform still owes it.
    /// </summary>
    /// <remarks>
    /// Rows are reflowed and the surface regrown synchronously; the offset that pays for them is
    /// applied by the handler on a later pass. Between the two the reader is looking at content that
    /// has moved without the scroll having moved with it — a month of appointments arriving above the
    /// viewport is five thousand units of that, which reads as the list jumping and snapping back.
    /// While this is set, the difference between it and the offset the platform reports is held in
    /// <see cref="bodyGrid"/>'s translation, so the content stays exactly where the reader left it.
    /// The transform and the scroll are both applied to the platform view, so they compose in one
    /// frame rather than fighting across two.
    /// </remarks>
    private double? agendaCompensationTarget;

    /// <summary>
    /// Whether a month has been added ahead of the reader that the host has not answered yet.
    /// </summary>
    /// <remarks>
    /// Growing forward is really a request: it widens the range and asks the host, through
    /// <c>VisibleDatesChanged</c>, to fetch it. The answer arrives on a later tick, so without a gate
    /// every frame of a fling into the end asks again — and a month the host has nothing for adds
    /// only its own heading, so the position keeps asking and the range runs away, rebuilding the
    /// whole row table each time. One request at a time. Leaving the end clears it, so coming back
    /// grows again even for a host that had nothing to send.
    /// </remarks>
    private bool forwardGrowAwaitingData;

    /// <summary>The width rows were last measured at, which is the only thing that invalidates one.</summary>
    private double lastAgendaRowWidth = double.NaN;

    private View? dragView;
    private View? pressedView;
    private View? floatingView;
    private ISchedulerAppointment? floatingAppointment;
    private IDispatcherTimer? edgePagingTimer;
    private int edgePagingDirection;
    // Whether the current hold has already turned a page: from then on the tolerance is gone
    private bool edgePagingTurned;
    private IDispatcherTimer? edgeScrollTimer;
    private int edgeScrollDirection;
    private bool pagingDuringDrag;
    private bool dropAfterSlide;
    private Point lastDragPoint;
    private bool dragArmed;
    private Rect dragOriginalBounds;
    private Point dragGrabOffset;

    // Where the dragged appointment sat across its day column when it was picked up, as a fraction of
    // the column's width, so it keeps that place in whichever column it is dragged to.
    private double dragColumnFraction;
    private Point interactionStart;
    private bool interactionMoved;
    private DateTime dragDropStart;

    /// <summary>The boundary the drag last came to rest on, or null before the first is resolved.</summary>
    private DateTime? lastDropTarget;

#if WINDOWS
    /// <summary>The pointer behind the latest press on the surface, captured when that press arms a drag.</summary>
    private Microsoft.UI.Xaml.Input.Pointer? surfacePointer;

    /// <summary>The native surface the pointer handlers below are added to, so they can be removed on unload.</summary>
    private Microsoft.UI.Xaml.UIElement? pointerSurface;

    /// <summary>Whether an armed drag holds the pointer captured.</summary>
    private bool surfacePointerCaptured;

    private Microsoft.UI.Xaml.Input.PointerEventHandler? surfacePointerPressedHandler;
    private Microsoft.UI.Xaml.Input.PointerEventHandler? surfacePointerMovedHandler;
    private Microsoft.UI.Xaml.Input.PointerEventHandler? surfacePointerReleasedHandler;
    private Microsoft.UI.Xaml.Input.PointerEventHandler? surfacePointerCaptureLostHandler;
#endif

    public SchedulerView()
    {
        gridDrawable = new SchedulerGridDrawable(geometry);

        // Read through a delegate rather than copied in: the snap has no property-changed handler,
        // so a snapshot taken here would go stale the moment the host changed it.
        timelineSurface = new TimelineSurface(geometry, () => SlotMinutes);
        monthSurface = new MonthSurface(monthGeometry);
        agendaSurface = new AgendaSurface(agendaGeometry);
        pageSurface = timelineSurface;

        monthDrawable = new MonthGridDrawable(monthGeometry, slots);
        agendaDrawable = new AgendaGridDrawable(agendaGeometry, agendaSurface);

        gutter = new TimeGutter(geometry);
        gutter.Tapped += OnGutterTapped;

        gridView = new GraphicsView { Drawable = gridDrawable, ZIndex = GridZIndex };
        gridView.StartInteraction += OnSurfaceStartInteraction;
        gridView.DragInteraction += OnSurfaceDragInteraction;
        gridView.EndInteraction += OnSurfaceEndInteraction;
        gridView.CancelInteraction += OnSurfaceCancelInteraction;

        surface = new AbsoluteLayout();
        surface.Add(gridView);


        // Appointments never handle their own input: every touch on the surface is resolved by
        // OnSurfaceStartInteraction, which hit-tests them arithmetically.
        pool = new AppointmentViewPool(surface) { ViewCreated = view => view.InputTransparent = true };

        // Headings are chrome, not content: they never take a touch, and hit-testing must not find
        // them among the appointments it walks.
        sectionPool = new AppointmentViewPool(surface) { ViewCreated = view => view.InputTransparent = true };
        cellSelection = new CellSelectionOverlay(
            surface,
            SelectionZIndex,
            CellSelectionBackgroundColor,
            CellSelectionBorderColor,
            CellSelectionTextColor);

        pagerScroll = new PagingScrollView { Content = surface };
        pagerScroll.Scrolled += OnPagerScrolled;
        pagerScroll.PageSettled += OnPageSettled;

        // Clipped on purpose. MAUI leaves ClipChildren off on its Android layout views so shadows can
        // spill, which also means the pager is drawn without being clipped to its own bounds — and the
        // pager's content is three pages wide with an opaque background, so the page parked to the
        // left of the viewport painted straight over the hour gutter beside it.
        bodyGrid = new Grid
        {
            IsClippedToBounds = true,
            ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            ]
        };
        // Both explicitly Top, and they must agree. Whenever the hours are shorter than the screen
        // the scroll view leaves the row taller than the content, and the two platforms distribute
        // that slack differently: Android stretches the pager and centres the gutter, iOS centres the
        // pager. Either way the hour labels drifted away from the lines they name — by half the slack
        // in one direction or the other. Pinning both to the top removes the disagreement instead of
        // matching one platform's guess.
        gutter.View.VerticalOptions = LayoutOptions.Start;
        pagerScroll.VerticalOptions = LayoutOptions.Start;

        bodyGrid.Add(gutter.View, 0);
        bodyGrid.Add(pagerScroll, 1);

        verticalScroll = new ScrollView
        {
            Orientation = ScrollOrientation.Vertical,
            VerticalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = bodyGrid
        };

        verticalScroll.Scrolled += OnVerticalScrolled;
        // The body's arrange is the only moment its size — the content's — becomes knowable.
        verticalScroll.SizeChanged += OnBodySizeChanged;

        // Held to the day headers' own height at the top, so it keeps sitting beside them rather than
        // sinking beside the all-day strip whenever one opens beneath them.
        headerCorner = new ContentView
        {
            AutomationId = HeaderCornerAutomationId,
            VerticalOptions = LayoutOptions.Start
        };

        // Start alignment matters: the strip is three viewports wide inside a one-viewport cell, and
        // Fill would arrange it to the cell instead of its requested width.
        headerSurface = new AbsoluteLayout
        {
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start
        };
        // The strip is the one piece of chrome that resolves a tap by arithmetic without a drawing
        // surface underneath it. Its labels are real views, so a recognizer per column would work —
        // but there are three pages of them, rebuilt whenever the day count changes, and the column
        // boundaries are already known from the geometry.
        var headerTap = new TapGestureRecognizer();
        headerTap.Tapped += OnHeaderTapped;
        headerSurface.GestureRecognizers.Add(headerTap);

        // Painted behind the all-day bars, on the same strip as the headers so it moves with them.
        // Input-transparent so a tap on it reaches the strip's own recognizer.
        allDayDrawable = new AllDayStripDrawable(geometry, slots);
        allDayView = new GraphicsView { Drawable = allDayDrawable, InputTransparent = true, ZIndex = GridZIndex };
        headerSurface.Add(allDayView);

        // Laid out once at the top of the strip and translated to wherever its bottom is shown.
        allDayRule = new BoxView { HeightRequest = 1, InputTransparent = true, Opacity = 0 };
        headerSurface.Add(allDayRule);

        // A tap on a bar is resolved by OnHeaderTapped, by arithmetic, like the rest of the strip.
        allDayPool = new AppointmentViewPool(headerSurface) { ViewCreated = view => view.InputTransparent = true };

        // A transparent ContentView, not a BoxView: on Android a BoxView paints black when its colour is
        // transparent or unset.
        allDayGutter = new ContentView
        {
            AutomationId = AllDayGutterAutomationId,
            BackgroundColor = Colors.Transparent,
            IsVisible = false,
            VerticalOptions = LayoutOptions.Start,
            HeightRequest = 0
        };
        // The chevron remains the accessible action for the larger touch area.
        AutomationProperties.SetIsInAccessibleTree(allDayGutter, false);
        var allDayGutterTap = new TapGestureRecognizer();
        allDayGutterTap.Tapped += OnAllDayGutterTapped;
        allDayGutter.GestureRecognizers.Add(allDayGutterTap);

        allDayChevronDrawable = new AllDayChevronDrawable();
        allDayChevron = new GraphicsView
        {
            Drawable = allDayChevronDrawable,
            IsVisible = false,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            HeightRequest = AllDayChevronHeight
        };
        var chevronTap = new TapGestureRecognizer();
        chevronTap.Tapped += (_, _) => IsAllDayExpanded = !IsAllDayExpanded;
        allDayChevron.GestureRecognizers.Add(chevronTap);

        headerClip = new Grid { IsClippedToBounds = true };
        headerClip.Add(headerSurface);

        // Spans the body's row too, and sized by its own content rather than by a row: mid-swipe its
        // strip reaches further down than the body starts, under the body, which covers whatever of
        // it is not to be shown yet. See UpdateAllDayStrip.
        headerGrid = new Grid
        {
            VerticalOptions = LayoutOptions.Start,
            ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            ]
        };
        headerGrid.Add(headerCorner, 0);
        headerGrid.Add(headerClip, 1);
        headerGrid.Add(allDayGutter, 0);
        headerGrid.Add(allDayChevron);
        Grid.SetColumnSpan(allDayChevron, 2);

        for (var i = 0; i < slots.Length; i++)
            slots[i] = CreateSlot();

        busyIndicator = new ActivityIndicator
        {
            IsVisible = false,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Start,
            InputTransparent = true,
            Margin = new Thickness(0, 12, 0, 0)
        };

        // The header row is sized explicitly (ApplyHeaderRowHeight) since the header itself spans
        // both rows. Clipped because a swipe translates the body down by up to the strip's height,
        // which would otherwise draw its bottom edge over whatever the host has below the control.
        root = new Grid
        {
            IsClippedToBounds = true,
            RowDefinitions =
            [
                new RowDefinition(new GridLength(0)),
                new RowDefinition(GridLength.Star)
            ]
        };
        // A dragged appointment is drawn here rather than on the scrolling surface. Anything inside
        // the pager moves when the pager moves, so an appointment held still by a finger would have to
        // be pushed back by every scroll delta — a correction that can only be applied after the fact,
        // which is what made edge paging jitter. Out here nothing scrolls, so there is nothing to
        // correct: the view simply stays where it was last put.
        dragOverlay = new AbsoluteLayout { InputTransparent = true };

        root.Add(headerGrid, 0, 0);
        Grid.SetRowSpan(headerGrid, 2);
        root.Add(verticalScroll, 0, 1);
        root.Add(busyIndicator, 0, 1);
        root.Add(dragOverlay, 0, 0);
        Grid.SetRowSpan(dragOverlay, 2);
        root.SizeChanged += OnContentSizeChanged;

        Content = root;

        constructed = true;
        ApplyAppearance();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }


    /// <summary>The geometry of whichever surface is showing. Shared measurements only.</summary>
    private PageGeometry ActiveGeometry => ViewMode switch
    {
        SchedulerViewMode.Month => monthGeometry,
        SchedulerViewMode.Timeline => geometry,
        SchedulerViewMode.Agenda => agendaGeometry,
        _ => throw new NotSupportedException($"{ViewMode} has no geometry."),
    };

    /// <summary>
    /// The template the pool is filled from. A month falls back to the timeline's when the host has
    /// not supplied one, which renders badly but renders.
    /// </summary>
    private DataTemplate? ActiveTemplate => ViewMode switch
    {
        SchedulerViewMode.Month => MonthAppointmentTemplate ?? AppointmentTemplate,
        SchedulerViewMode.Timeline => AppointmentTemplate,
        SchedulerViewMode.Agenda => AgendaAppointmentTemplate ?? AppointmentTemplate,
        _ => throw new NotSupportedException($"{ViewMode} has no appointment template."),
    };

    /// <summary>What the built-in agenda headings paint from, read when one is bound or repainted.</summary>
    private AgendaSectionAppearance AgendaSectionAppearance => new(
        PrimaryTextColor,
        SecondaryTextColor,
        CurrentDayCircleColor,
        CurrentDayTextColor,
        ShowCurrentDayCircle,
        DateOnly.FromDateTime(ActiveGeometry.Now));

    private bool DraggingEnabled => AllowDragAndDrop && ViewMode is SchedulerViewMode.Timeline;

    /// <summary>
    /// Scrolls the timeline so that <paramref name="time"/> is near the top of the viewport.
    /// Timeline only: no other surface lays its content out against a time axis.
    /// </summary>
    public void ScrollToTime(TimeSpan time)
    {
        if (ViewMode is not SchedulerViewMode.Timeline)
            return;

        // Clamped here rather than left to the platform: hours shorter than the screen put the later
        // ones out of reach, and a request that can never be satisfied would be re-asked for until
        // the retries ran out before settling where the platform had put it anyway.
        var furthest = Math.Max(0, geometry.ContentHeight - geometry.ViewportHeight);

        RequestTimelineScroll(Math.Clamp(geometry.YFromMinutes(time.TotalMinutes), 0, furthest));
    }

    /// <summary>Asks for a vertical offset, and keeps asking while the platform cannot take it.</summary>
    private void RequestTimelineScroll(double target, bool preserveStripPosition = false)
    {
        pendingTimelineScrollTarget = target;
        var updateStripOverlay = compensatingStripScroll || preserveStripPosition;
        compensatingStripScroll = preserveStripPosition;

        if (updateStripOverlay)
            ApplyStripOverlay();

        AskForVerticalOffset(target);

        // Where the request was applied outright there is nothing to wait for. The scroll event the
        // platform raises on its way may already have ended this one, which is why the offset is
        // read back rather than the pending target.
        if (Math.Abs(verticalScroll.ScrollY - target) < 0.5)
            EndTimelineScroll();
    }

    /// <summary>
    /// Writes an offset to the shared vertical scroll and arms the retry that sees it through.
    /// </summary>
    /// <remarks>
    /// Called by whichever surface is anchoring itself, never by the corrections that run on the
    /// scroll path: a compensating shift that re-asked would write an offset per frame into a fling
    /// the reader is still in the middle of, and <c>ScrollToAsync</c> cancels one.
    /// </remarks>
    private void AskForVerticalOffset(double target)
    {
        verticalScrollRetryMode = ViewMode;
        verticalScrollRetriesLeft = VerticalScrollRetries;
        verticalScrollRetryTimer?.Stop();

        _ = verticalScroll.ScrollToAsync(0, target, false);

        if (Math.Abs(verticalScroll.ScrollY - target) < 0.5)
            return;

        verticalScrollRetryTimer?.Start();
    }

    /// <summary>
    /// The offset the surface on screen has asked for and has not seen applied, if any.
    /// </summary>
    /// <remarks>
    /// Read afresh on every attempt rather than captured when the first one was made. An agenda's
    /// entry navigation reflows while it lands — its rows measure against the estimate they were
    /// laid out at, and each correction lowers the offset that answers the same date — so the
    /// offset first asked for is stale by the time the platform can take one at all.
    /// </remarks>
    private double? OwedVerticalOffset => ViewMode is SchedulerViewMode.Agenda
        ? pendingAgendaScrollTarget
        : pendingTimelineScrollTarget;

    private void OnVerticalScrollRetryTicked(object? sender, EventArgs e)
    {
        // The surface that asked for it is gone, so the offset is abandoned rather than given up on:
        // whatever is showing now has its own anchor, and ending its navigation is not this timer's
        // business.
        if (ViewMode != verticalScrollRetryMode)
        {
            verticalScrollRetryTimer?.Stop();
            return;
        }

        if (OwedVerticalOffset is not { } target
            || Math.Abs(verticalScroll.ScrollY - target) < 0.5
            || --verticalScrollRetriesLeft <= 0)
        {
            GiveUpVerticalOffset();
            return;
        }

        _ = verticalScroll.ScrollToAsync(0, target, false);

        // Asking again is the control still moving the surface on purpose, so the window in which
        // the agenda reads an offset as its own rather than the reader's is reopened with it. Left
        // to close on the deadline the first attempt set, it would expire with a retry still in
        // flight and the offset that finally arrived would be read as a fling into the top.
        if (ViewMode is SchedulerViewMode.Agenda)
        {
            agendaNavigationSettleTimer?.Stop();
            agendaNavigationSettleTimer?.Start();
        }
    }

    /// <summary>
    /// Stops re-asking, the offset having arrived or the budget having run out.
    /// </summary>
    /// <remarks>
    /// The agenda has a settle window of its own that ends its navigation, releases the translation
    /// holding its content and resynchronises where the reader is; the timeline has only the offset
    /// it was owed, so that is cleared here.
    /// </remarks>
    private void GiveUpVerticalOffset()
    {
        verticalScrollRetryTimer?.Stop();

        if (ViewMode is not SchedulerViewMode.Agenda)
            EndTimelineScroll();
    }

    /// <summary>Stops owing an offset, whether it arrived or was given up on.</summary>
    private void EndTimelineScroll()
    {
        pendingTimelineScrollTarget = null;
        verticalScrollRetryTimer?.Stop();

        if (compensatingStripScroll)
        {
            compensatingStripScroll = false;
            ApplyStripOverlay();
        }
    }

    /// <summary>Puts the timeline's opening time at the top of the viewport, as far as it reaches.</summary>
    /// <remarks>
    /// Runs whenever the timeline appears rather than only on load. The three surfaces share one
    /// vertical scroll, and a month's content is exactly one viewport tall, so the offset a reader
    /// left the timeline at does not survive the visit — it is clamped away while the other surface
    /// is showing, and coming back to the top of the day window is not where anybody was.
    /// </remarks>
    private void ScrollToOpeningAnchor()
    {
        if (ViewMode is not SchedulerViewMode.Timeline)
            return;

        if (InitialScrollTime is { } opening)
        {
            ScrollToTime(opening.ToTimeSpan());
            return;
        }

        // Open on the current time rather than at StartHour, like most calendars do.
        var now = NowInZone();

        if (now.TimeOfDay.TotalMinutes > geometry.WindowStartMinutes)
            ScrollToTime(now.TimeOfDay - TimeSpan.FromHours(1));
    }

    /// <summary>Brings a date into view on the active surface.</summary>
    /// <remarks>
    /// On a timeline or month this is the programmatic counterpart to changing
    /// <see cref="DisplayDate"/>. In an agenda it additionally places the first appointment on or
    /// after that date at the top of the viewport; an empty day therefore advances to the next
    /// meaningful row rather than manufacturing an empty one.
    /// </remarks>
    public void ScrollToDate(DateTime date)
    {
        DisplayDate = date;

        if (ViewMode is SchedulerViewMode.Agenda && initialised)
            ScrollAgendaToDate(DateOnly.FromDateTime(date));
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        unloaded = false;
        SyncItemsSubscription();

        // The collection may have been changed while we were detached from it.
        QueueRepopulate();

        ConfigurePlatformScrolling();

        currentTimeTimer = Dispatcher.CreateTimer();
        currentTimeTimer.Interval = TimeSpan.FromMinutes(1);
        currentTimeTimer.Tick += OnCurrentTimeTick;
        currentTimeTimer.Start();

        agendaBackwardGrowTimer = Dispatcher.CreateTimer();
        agendaBackwardGrowTimer.Interval = TimeSpan.FromMilliseconds(200);
        agendaBackwardGrowTimer.Tick += OnAgendaBackwardGrowTicked;

        agendaNavigationSettleTimer = Dispatcher.CreateTimer();
        agendaNavigationSettleTimer.Interval = TimeSpan.FromMilliseconds(250);
        agendaNavigationSettleTimer.Tick += OnAgendaNavigationSettled;

        verticalScrollRetryTimer = Dispatcher.CreateTimer();
        verticalScrollRetryTimer.Interval = TimeSpan.FromMilliseconds(VerticalScrollRetryIntervalMs);
        verticalScrollRetryTimer.IsRepeating = true;
        verticalScrollRetryTimer.Tick += OnVerticalScrollRetryTicked;

        ScrollToOpeningAnchor();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        unloaded = true;
        SyncItemsSubscription();
        ReleasePlatformScrolling();

        currentTimeTimer?.Stop();
        currentTimeTimer = null;
        longPressTimer?.Stop();
        longPressTimer = null;
        agendaBackwardGrowTimer?.Stop();
        agendaNavigationSettleTimer?.Stop();
        EndTimelineScroll();

        if (navigationSliding)
            FinishNavigationSlide();
        verticalScrollRetryTimer = null;
    }

    private void OnCurrentTimeTick(object? sender, EventArgs e)
    {
        var previousDate = ActiveGeometry.Now.Date;
        ActiveGeometry.Now = NowInZone();
        gridView.Invalidate();

        // The drawable re-evaluates "today" every time it repaints, but the day headers and the
        // agenda's day markers are real labels that are only rewritten when a slot is rebuilt. Left
        // alone they would keep marking yesterday until the next swipe. A month's day numbers are
        // painted, so it needs nothing beyond the invalidate above.
        if (previousDate == ActiveGeometry.Now.Date)
            return;

        // The timeline check is load-bearing — UpdateSlotHeader indexes day-number labels a month
        // header never builds. The agenda's is not: a surface that is not the agenda has no section
        // views, so the refresh walks nothing, and ApplyAppearance calls it unguarded for that reason.
        if (ViewMode is SchedulerViewMode.Timeline)
        {
            for (var i = 0; i < slots.Length; i++)
                UpdateSlotHeader(slots[i], i);
        }

        RefreshAgendaSectionAppearance();
    }

    /// <summary>Repaints the agenda headings that are already on screen, after "today" moved.</summary>
    private void RefreshAgendaSectionAppearance()
    {
        var appearance = AgendaSectionAppearance;

        foreach (var slot in slots)
        {
            foreach (var view in slot.SectionViews)
            {
                if (view is AgendaSectionView section)
                    section.UpdateAppearance(appearance);
            }
        }
    }

    private DateTime NowInZone() => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZone);

    /// <summary>Wraps a grid position for reporting, so a host can read it either way it needs to.</summary>
    private SchedulerMoment Moment(DateTime wallClock) => new(wallClock, TimeZone);

    /// <summary>
    /// The width the content was arranged into, which is not the width the control was allocated:
    /// padding and a platform inset both narrow the content without narrowing the control
    /// (<c>docs/design/grid-and-scrolling.md</c> §8).
    /// </summary>
    /// <remarks>
    /// Read off the body, which is what the columns must fit inside. It reports -1 until a platform
    /// has arranged it, so the headless tests fall back to the padding — the half of this the
    /// control can work out for itself.
    /// </remarks>
    private double ContentWidth => verticalScroll.Width > 0
        ? verticalScroll.Width
        : Math.Max(0, allocatedWidth - Padding.HorizontalThickness);

    /// <summary>Height available to the day headers, all-day strip and hours together.</summary>
    private double ContentHeight => root.Height >= 0
        ? root.Height
        : Math.Max(0, allocatedHeight - Padding.VerticalThickness);

    /// <summary>
    /// How much of a page is on screen. The body is exactly that — the content less the header row —
    /// so it is read rather than derived from the control's height, which the same two things
    /// overstate. See <see cref="ContentWidth"/>.
    /// </summary>
    /// <remarks>The fallback subtracts the nominal header height; the body reflects the measured one.</remarks>
    private double BodyHeight => verticalScroll.Height >= 0
        ? verticalScroll.Height
        : Math.Max(0, ContentHeight - ActiveHeaderHeight);

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);

        if (width <= 0)
            return;

        allocatedWidth = width;
        allocatedHeight = height;

        if (root.Height < 0)
            OnContentSizeChanged(root, EventArgs.Empty);

        UpdateViewport();
    }

    private void OnContentSizeChanged(object? sender, EventArgs e)
    {
        if (initialised && ViewMode is SchedulerViewMode.Timeline)
            UpdateAllDayStrip();
    }

    private void OnBodySizeChanged(object? sender, EventArgs e) => UpdateViewport();

    /// <summary>Settles the geometry against the content's size, and applies it if either axis moved.</summary>
    private void UpdateViewport()
    {
        if (allocatedWidth <= 0)
            return;

        var viewport = Math.Max(0, ContentWidth - ActiveGutterWidth);
        var viewportHeight = BodyHeight;

        // Both axes, not just the width. A month is exactly one viewport tall, so its content height
        // is a function of this value — and a height-only reallocation used to update the geometry
        // and then return without applying it, leaving the surface sized for whatever the control was
        // allocated first. It only ever surfaced by a dozen pixels or so, as a month that could still
        // be scrolled a little, because a timeline measures its height in hours and does not care
        // what the viewport is.
        var widthUnchanged = Math.Abs(viewport - ActiveGeometry.ViewportWidth) < 0.5;
        var unchanged = initialised
            && widthUnchanged
            && Math.Abs(viewportHeight - ActiveGeometry.ViewportHeight) < 0.5;

        ActiveGeometry.ViewportWidth = viewport;
        ActiveGeometry.ViewportHeight = viewportHeight;

        if (unchanged)
            return;

        // A timeline lays nothing out against the body's height — its content is measured in hours,
        // and what reads the viewport reads it live. Its body changes height whenever the all-day
        // strip above it gains or loses a line, which happens on the very swipe or slide that brought
        // a busier week in: re-laying out all three pages for that would rebuild the pages mid-swipe
        // and cut a navigation slide short.
        if (initialised && widthUnchanged && ViewMode is SchedulerViewMode.Timeline)
        {
            HoldHoursAcrossStripChange();
            return;
        }

        ApplyGeometry();
    }

    /// <summary>
    /// Scrolls the timeline by however much the all-day strip grew, so the hours stay where they
    /// were on screen and the strip covers the top of them rather than pushing them down.
    /// </summary>
    /// <remarks>
    /// Run from the body's own resize rather than from where the strip changed. The header's new
    /// height lands on the next layout pass, while a scroll lands at once; scrolling when the strip
    /// changed would show the hours one frame out of place, and the resize is that same pass.
    /// <para>
    /// A shrinking strip near the top of the day has less above it to scroll back than it gave up,
    /// so the hours move by the shortfall. A drag is told of exactly that residue: touch points
    /// arrive in the timeline's own coordinates, so a finger that has not moved is over a time that
    /// much earlier or later, the same correction edge scrolling makes. An offset still being asked
    /// for wins outright — it is where the timeline is about to be anyway.
    /// </para>
    /// </remarks>
    private void HoldHoursAcrossStripChange()
    {
        var grownBy = pendingStripShift;
        pendingStripShift = 0;

        if (Math.Abs(grownBy) < 0.5)
            return;

        bodyStripHeight += grownBy;
        ApplyStripOverlay();

        if (pendingTimelineScrollTarget is not null && !compensatingStripScroll)
            return;

        var from = pendingTimelineScrollTarget ?? verticalScroll.ScrollY;
        var furthest = Math.Max(0, geometry.ContentHeight - geometry.ViewportHeight);
        var target = Math.Clamp(from + grownBy, 0, furthest);

        if (Math.Abs(target - from) >= 0.5)
        {
            // The native scroll view may still have its old bounds during SizeChanged. A large
            // expansion can need an offset that only fits after those bounds catch up.
            var oldFurthest = Math.Max(0, geometry.ContentHeight - geometry.ViewportHeight - grownBy);

            if (compensatingStripScroll || (target > oldFurthest && PagerAtRest && !dragArmed))
                RequestTimelineScroll(target, preserveStripPosition: true);
            else
                _ = verticalScroll.ScrollToAsync(0, target, false);
        }

        var residue = target - from - grownBy;

        if (dragArmed && Math.Abs(residue) >= 0.5)
        {
            lastDragPoint = new Point(lastDragPoint.X, lastDragPoint.Y + residue);
            UpdateDragPosition(lastDragPoint);
        }
    }

    private static void OnGeometryChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var view = (SchedulerView)bindable;

        // TimeZone and TimeFormat arrive here, and both change what a description says without
        // changing the appointment it was built from. Deliberately not in ApplyGeometry: that also
        // runs for every size reallocation, and a resize leaves every description still correct.
        view.describedByView.Clear();
        view.ApplyGeometry();
    }

    private static void OnAllDayFoldChanged(BindableObject bindable, object oldValue, object newValue)
        => ((SchedulerView)bindable).ChangeAllDayFold();

    /// <summary>
    /// Lays the all-day strips out again folded or unfolded, and animates the strip to its new height.
    /// </summary>
    /// <remarks>
    /// Only the strips: the hour grid does not change. Off the timeline, or before the first layout,
    /// there is nothing to change — <see cref="ApplyTimelineChrome"/> reads both properties on the way
    /// back. Not animated without a platform, like the day-count change, nor mid-swipe, where the
    /// strip is already following the pager.
    /// </remarks>
    private void ChangeAllDayFold()
    {
        if (ViewMode is not SchedulerViewMode.Timeline || !initialised)
            return;

        var from = allDayStripShown;
        var animate = Handler is not null && IsLoaded && PagerAtRest;

        this.AbortAnimation(AllDayFoldAnimationName);

        geometry.AllDayMaxLines = AllDayMaxLines;
        geometry.AllDayExpanded = IsAllDayExpanded;

        if (animate)
        {
            allDayFoldFrom = from;
            allDayFoldProgress = 0;
        }

        for (var i = 0; i < slots.Length; i++)
            PopulateAllDay(slots[i], i);

        if (!animate)
            return;

        new Animation(
            progress =>
            {
                allDayFoldProgress = progress;
                UpdateAllDayStrip();
            },
            0,
            1,
            Easing.CubicInOut)
            .Commit(this, AllDayFoldAnimationName, length: AllDayFoldAnimationMs, finished: (_, _) =>
            {
                allDayFoldFrom = null;
                UpdateAllDayStrip();
            });
    }

    private static void OnVisibleDaysChanged(BindableObject bindable, object oldValue, object newValue)
        => ((SchedulerView)bindable).ChangeVisibleDays((int)oldValue, (int)newValue);

    /// <summary>
    /// Applies a new day count, growing or shrinking the columns into place rather than cutting.
    /// </summary>
    /// <remarks>
    /// The page is laid out for the new count first, then the column width is animated from the old
    /// one to the new. Everything measures through <see cref="SchedulerGeometry.DayWidth"/>, so the
    /// grid, the appointments and the day headers move together for free.
    /// </remarks>
    private void ChangeVisibleDays(int oldDays, int newDays)
    {
        // Only a timeline is made of a number of days the host chose. The new count is picked up by
        // ApplyTimelineChrome whenever the timeline comes back.
        if (ViewMode is not SchedulerViewMode.Timeline)
            return;

        // A host opening a day writes the date too, and the two land one after the other in some
        // order. Marked before the guards below rather than left to the presence of an animation:
        // the transition is skipped on a control with no handler or not yet loaded, and what a host
        // sees must not depend on that. Cleared on the next tick, so only writes belonging to the
        // same batch are taken as part of the same intent.
        if (!dayCountChangePending)
        {
            dayCountChangePending = true;
            Dispatcher.Dispatch(() => dayCountChangePending = false);
        }

        var previousDayCount = Math.Clamp(oldDays, 1, 7);
        var previousDayWidth = geometry.ViewportWidth / previousDayCount;
        var previousPageStart = slots[1].PageStart;

        ApplyGeometry();

        var newDayWidth = geometry.ViewportWidth / Math.Clamp(newDays, 1, 7);

        // Nothing to animate before there is a platform to animate on. Without a handler there is no
        // animation ticker either, and a transition that starts but never advances would leave the
        // column width pinned at its first frame — which is the old width, so the new day count would
        // be laid out at the old size and stay there.
        if (Handler is null || !IsLoaded || geometry.ViewportWidth <= 0
            || Math.Abs(previousDayWidth - newDayWidth) < 0.5)
        {
            return;
        }

        // Aborting runs the previous transition's finished handler, which clears the field — so the
        // one being started here is put in place afterwards.
        this.AbortAnimation(DayCountAnimationName);

        var transition = new DayCountTransition(
            previousDayWidth, newDayWidth, previousPageStart, previousDayCount);

        transition.AimAt(slots[CentreSlot].PageStart, geometry.VisibleDays);
        dayCountTransition = transition;

        new Animation(
            progress =>
            {
                transition.Progress = progress;
                geometry.DayWidthOverride = transition.DayWidth;
                geometry.AnimationOffsetX = transition.OffsetX;
                ApplyDayWidth();
            },
            0,
            1,
            Easing.CubicInOut)
            .Commit(this, DayCountAnimationName, length: DayCountAnimationMs, finished: (_, _) =>
            {
                dayCountTransition = null;
                geometry.DayWidthOverride = null;
                geometry.AnimationOffsetX = 0;
                ApplyDayWidth();
            });
    }

    /// <summary>Re-places what is already laid out at the current column width, without re-laying it out.</summary>
    private void ApplyDayWidth()
    {
        for (var i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];

            for (var v = 0; v < slot.Views.Count && v < slot.Positions.Count; v++)
                PositionAppointmentView(slot.Views[v], slot.Positions[v], i);

            for (var v = 0; v < slot.AllDayViews.Count && v < slot.AllDayPositions.Count; v++)
                PositionAppointmentView(slot.AllDayViews[v], slot.AllDayPositions[v], i);

            AbsoluteLayout.SetLayoutBounds(slot.Header, new Rect(0, 0, geometry.PageSpan, HeaderHeight));
            slot.Header.TranslationX = i * geometry.PageSpan + geometry.AnimationOffsetX;
        }

        // The selected-cell affordance is anchored to a column like everything else, so it widens and
        // travels with the day it marks rather than sitting still while the grid moves under it.
        UpdateSelectionView();

        gridView.Invalidate();
        allDayView.Invalidate();
    }


    /// <summary>
    /// The height the day-header strip takes, which is not a given: a surface may have no strip, and a
    /// timeline's grows by its all-day strip.
    /// </summary>
    private double ActiveHeaderHeight => ViewMode switch
    {
        SchedulerViewMode.Agenda => 0,
        SchedulerViewMode.Timeline => HeaderHeight + allDayStripHeight,
        _ => HeaderHeight,
    };

    /// <summary>Only the timeline sets its hours aside a gutter; every other surface reaches the edge.</summary>
    private double ActiveGutterWidth => ViewMode is SchedulerViewMode.Timeline ? TimeGutterWidth : 0;

    private void ApplyGeometry()
    {
        var active = ActiveGeometry;

        active.FirstDayOfWeek = FirstDayOfWeek;
        active.TimeZone = TimeZone;
        active.Now = NowInZone();
        active.ViewportHeight = BodyHeight;

        switch (ViewMode)
        {
            case SchedulerViewMode.Month: ApplyMonthChrome(); break;
            case SchedulerViewMode.Timeline: ApplyTimelineChrome(); break;
            case SchedulerViewMode.Agenda: ApplyAgendaChrome(); break;
            default: throw new NotSupportedException($"{ViewMode} has no chrome.");
        }

        // The row table is derived from geometry, so any application makes it stale. Its measurements
        // are not: they are cached by appointment key, and only the width a row was measured at can
        // make one wrong. Clearing them for every application — an hour height, a size reallocation —
        // would have every pass re-measure the screen, which is the cost the cache exists to avoid.
        // Read after the chrome, which is what settles the gutter the column is inset past.
        var rowWidth = agendaGeometry.RowWidth;

        agendaSurface.Invalidate(
            clearMeasurements: ViewMode is SchedulerViewMode.Agenda
                && !(Math.Abs(rowWidth - lastAgendaRowWidth) < 0.5));

        if (ViewMode is SchedulerViewMode.Agenda)
            lastAgendaRowWidth = rowWidth;

        if (active.ViewportWidth <= 0)
            return;

        pagerScroll.PageWidth = active.ViewportWidth;

        surface.WidthRequest = active.SurfaceWidth;
        surface.HeightRequest = active.ContentHeight;
        AbsoluteLayout.SetLayoutBounds(gridView, new Rect(0, 0, active.SurfaceWidth, active.ContentHeight));

        headerSurface.WidthRequest = active.SurfaceWidth;

        for (var i = 0; i < slots.Length; i++)
        {
            if (!SlotHeaderMatchesMode(slots[i]))
                BuildSlotHeader(slots[i]);

            AbsoluteLayout.SetLayoutBounds(slots[i].Header, new Rect(0, 0, active.ViewportWidth, HeaderHeight));
        }

        var firstLayout = !initialised;

        // For the agenda, re-derive the page from DisplayDate only once, on first layout. After that
        // the page is wherever navigation put it; re-anchoring it to DisplayDate here would reset the
        // loaded range under a live scroll — DisplayDate tracks the viewport as the reader scrolls, so
        // every size change would collapse the range the reader just grew, shifting headings. The
        // other surfaces derive their page from DisplayDate on every application.
        var page = ViewMode is SchedulerViewMode.Agenda && initialised
            ? slots[1].PageStart
            : pageSurface.StartOfPage(DateOnly.FromDateTime(DisplayDate));
        RebuildAll(page);
        initialised = true;

        // A full application settles its own scroll; nothing the rebuild did to the strip is owed.
        pendingStripShift = 0;
        bodyStripHeight = allDayStripHeight;
        ApplyStripOverlay();

        if (firstLayout && ViewMode is SchedulerViewMode.Agenda)
            ScrollAgendaToDate(DateOnly.FromDateTime(DisplayDate));
    }

    private void ApplyTimelineChrome()
    {
        headerGrid.IsVisible = true;
        pagerScroll.IsScrollEnabled = AllowSwipePaging;

        geometry.HourHeight = HourHeight;
        geometry.VisibleDays = Math.Clamp(VisibleDays, 1, 7);
        geometry.StartHour = StartHour;
        geometry.EndHour = EndHour;

        gridView.Drawable = gridDrawable;

        gutter.Update(TimeGutterWidth, TimeFormat, GridBackgroundColor, SecondaryTextColor);

        headerCorner.WidthRequest = TimeGutterWidth;
        headerCorner.HeightRequest = HeaderHeight;
        headerCorner.Content = HeaderCorner;

        geometry.AllDayTop = HeaderHeight;
        geometry.AllDayMaxLines = AllDayMaxLines;
        geometry.AllDayExpanded = IsAllDayExpanded;
        allDayGutter.WidthRequest = TimeGutterWidth;
        allDayGutter.Margin = new Thickness(0, HeaderHeight, 0, 0);
        allDayChevron.WidthRequest = Math.Max(TimeGutterWidth, AllDayChevronHeight);
        ApplyHeaderStripHeight();
        ApplyStripOverlay();
        allDayView.Invalidate();
    }

    /// <summary>
    /// Sizes the header strip to the day headers plus whatever the all-day strip currently reaches,
    /// and the header row to where the body starts.
    /// </summary>
    /// <remarks>
    /// Guarded: it runs after every page is populated and on every frame of a swipe, and an unchanged
    /// write still costs a layout pass of the whole header.
    /// </remarks>
    private void ApplyHeaderStripHeight()
    {
        var reach = ViewMode is SchedulerViewMode.Timeline ? allDayStripReach : 0;
        var height = HeaderHeight + reach;

        if (Math.Abs(headerClip.HeightRequest - height) >= 0.5)
            headerClip.HeightRequest = height;

        if (Math.Abs(headerSurface.HeightRequest - height) >= 0.5)
            headerSurface.HeightRequest = height;

        if (Math.Abs(allDayGutter.HeightRequest - reach) >= 0.5)
            allDayGutter.HeightRequest = reach;

        var bounds = new Rect(0, HeaderHeight, ActiveGeometry.SurfaceWidth, reach);

        if (AbsoluteLayout.GetLayoutBounds(allDayView) != bounds)
            AbsoluteLayout.SetLayoutBounds(allDayView, bounds);

        var rule = new Rect(0, HeaderHeight - 1, ActiveGeometry.SurfaceWidth, 1);

        if (AbsoluteLayout.GetLayoutBounds(allDayRule) != rule)
            AbsoluteLayout.SetLayoutBounds(allDayRule, rule);

        allDayView.IsVisible = reach > 0;

        if (Math.Abs(allDayDrawable.Height - reach) >= 0.5)
        {
            allDayDrawable.Height = reach;
            allDayView.Invalidate();
        }

        ApplyHeaderRowHeight();
    }

    /// <summary>Starts the body where the active surface's header ends.</summary>
    private void ApplyHeaderRowHeight()
    {
        var height = new GridLength(ActiveHeaderHeight);

        if (root.RowDefinitions[0].Height != height)
            root.RowDefinitions[0].Height = height;
    }

    /// <summary>
    /// Uncovers as much of the strip as is to be shown, by translating the body down from where it
    /// is laid out and its content back up by as much, so the hours stay where they are.
    /// </summary>
    /// <remarks>
    /// The per-frame half of <see cref="UpdateAllDayStrip"/>: translation is the one way to move the
    /// body's edge that costs no layout. Measured against the body as it is actually laid out, not as
    /// requested, so a frame between the two reads correctly; <see cref="HoldHoursAcrossStripChange"/>
    /// re-applies it in the pass that lays the body out afresh. The gutter and the pager are moved
    /// rather than the grid holding them, whose translation belongs to the agenda.
    /// </remarks>
    private void ApplyStripOverlay()
    {
        var timeline = ViewMode is SchedulerViewMode.Timeline;
        var shown = timeline ? allDayStripShown : 0;
        var offset = timeline ? shown - bodyStripHeight : 0;

        if (Math.Abs(verticalScroll.TranslationY - offset) >= 0.01)
            verticalScroll.TranslationY = offset;

        // The body covers the header below the moving edge, including where grid content is sparse.
        var bodyBackground = timeline && allDayStripReach - shown >= 0.5 ? GridBackgroundColor : Colors.Transparent;

        if (verticalScroll.BackgroundColor != bodyBackground)
            verticalScroll.BackgroundColor = bodyBackground;

        // Keep the hours in place until the resized native scroll view takes the full offset.
        var contentOffset = -offset;

        if (timeline && compensatingStripScroll && pendingTimelineScrollTarget is { } target)
            contentOffset += verticalScroll.ScrollY - target;

        if (Math.Abs(pagerScroll.TranslationY - contentOffset) >= 0.01)
        {
            gutter.View.TranslationY = contentOffset;
            pagerScroll.TranslationY = contentOffset;
        }

        if (Math.Abs(allDayRule.TranslationY - shown) >= 0.01)
            allDayRule.TranslationY = shown;

        // Opacity rather than visibility, which would cost a layout pass to toggle.
        var ruleOpacity = shown > 0 ? 1 : 0;

        if (allDayRule.Opacity != ruleOpacity)
            allDayRule.Opacity = ruleOpacity;
    }

    /// <summary>
    /// Moves the agenda's window of realized rows to follow the scroll.
    /// </summary>
    /// <remarks>
    /// Not routed through <c>QueueRepopulate</c>. Data-driven rebuilds are coalesced onto the next
    /// tick because a burst of them should cost one pass; this is gesture-driven, and a pass arriving
    /// a tick late is a screen of blank rows during a fling.
    /// <para>
    /// The gate is distance rather than time. A pass costs what is on screen, so running it every
    /// frame is waste — but running it only every half-overscan means the rows are realized well
    /// before they are reached.
    /// </para>
    /// </remarks>
    internal void OnVerticalScrolled(object? sender, ScrolledEventArgs e)
    {
        // The offset asked for has arrived, so there is nothing left to re-ask for. Read before the
        // agenda's gate: the timeline scrolls too, and this is the only report either of them gets.
        if (pendingTimelineScrollTarget is { } requestedTop && Math.Abs(e.ScrollY - requestedTop) < 0.5)
            EndTimelineScroll();
        else if (compensatingStripScroll)
            ApplyStripOverlay();

        if (ViewMode is not SchedulerViewMode.Agenda || !initialised)
            return;

        var direction = e.ScrollY - lastAgendaObservedTop;
        lastAgendaObservedTop = e.ScrollY;
        var reachedRequestedOffset = pendingAgendaScrollTarget is { } requested
            && Math.Abs(e.ScrollY - requested) < 0.5;
        var programmatic = agendaNavigationInProgress || reachedRequestedOffset;

        if (reachedRequestedOffset)
            EndAgendaNavigation();

        // The platform has moved, so what it still owes a compensating shift has changed with it.
        UpdateAgendaCompensation(e.ScrollY);

        // DisplayDate is public viewport state, not realization state. Keep it current even when
        // this scroll delta is too small to justify rebuilding the overscanned view window.
        if (!programmatic)
            SyncAgendaDisplayDate(e.ScrollY);

        // Where the viewport is, separately from whether this event may act on it: the position is
        // what arms and disarms both gates, and it does so whoever moved the scroll.
        var nearEnd = e.ScrollY + agendaGeometry.ViewportHeight + agendaGeometry.Overscan
            >= agendaGeometry.ContentHeight - agendaGeometry.Overscan;
        var nearStart = e.ScrollY <= agendaGeometry.Overscan;

        if (!nearEnd)
            forwardGrowAwaitingData = false;

        var growForward = nearEnd && !programmatic && direction > 0 && !forwardGrowAwaitingData;
        var growBackward = nearStart && !programmatic && direction < 0;

        // Only a viewport that has actually left the top cancels a deferred backward growth. A fling
        // into the top settles by springing back, which arrives as a positive delta at an offset still
        // within the overscan — the platform settling, not the reader moving away — and cancelling on
        // it would drop the growth the fling had just asked for.
        if (!nearStart)
        {
            backwardGrowPending = false;
            agendaBackwardGrowTimer?.Stop();
        }

        if (!growForward && !growBackward
            && Math.Abs(e.ScrollY - agendaGeometry.VisibleTop) < Math.Max(1, agendaGeometry.Overscan / 2))
        {
            return;
        }

        agendaGeometry.VisibleTop = e.ScrollY;

        if (growForward)
        {
            forwardGrowAwaitingData = true;
            agendaSurface.GrowForward(slots[CentreSlot].PageStart);

            PopulateSlot(slots[CentreSlot], CentreSlot);
            RaiseVisibleDatesChanged();
            gridView.Invalidate();
            return;
        }

        if (growBackward)
        {
            // Deferred: growing backward changes the offset, and writing it mid-fling is what stops
            // the reader. Wait for the scroll to go quiet, then grow.
            backwardGrowPending = true;
            agendaBackwardGrowTimer?.Stop();
            agendaBackwardGrowTimer?.Start();
        }

        // Realize the current window over the table as it stands (backward growth has not rebuilt it
        // yet), so the scroll keeps rows under the reader without stalling on the deferred rebuild.
        PopulateSlot(slots[CentreSlot], CentreSlot);
        gridView.Invalidate();
    }

    /// <summary>Completes a deferred backward growth once the vertical scroll has been quiet.</summary>
    private void OnAgendaBackwardGrowTicked(object? sender, EventArgs e)
    {
        agendaBackwardGrowTimer?.Stop();

        if (!backwardGrowPending)
            return;

        backwardGrowPending = false;

        // The reader may have moved away from the top while the timer was running, or left the mode.
        if (ViewMode is not SchedulerViewMode.Agenda || !initialised)
            return;

        if (agendaGeometry.VisibleTop > agendaGeometry.Overscan)
            return;

        agendaSurface.GrowBackward(slots[CentreSlot].PageStart);

        PopulateSlot(slots[CentreSlot], CentreSlot);
        RaiseVisibleDatesChanged();
        gridView.Invalidate();
    }

    /// <summary>Publishes the date at the agenda's viewport anchor without navigating back to it.</summary>
    private void SyncAgendaDisplayDate(double visibleTop)
    {
        var date = agendaSurface.DateAt(visibleTop);

        if (date is null || DateOnly.FromDateTime(DisplayDate) == date)
            return;

        suppressDisplayDateSync = true;

        try
        {
            DisplayDate = date.Value.ToDateTime(TimeOnly.MinValue);
        }
        finally
        {
            suppressDisplayDateSync = false;
        }
    }

    /// <summary>
    /// Writes the surface's height through, once the rows have said what it is.
    /// </summary>
    /// <remarks>
    /// ApplyGeometry sets this before laying anything out, which is all a timeline or a month needs —
    /// their heights are formulas. An agenda's is not known until its rows exist, and changes again
    /// as they measure, so it is written again here. Guarded: an unchanged write still costs a
    /// layout pass, and this runs on the scroll path.
    /// </remarks>
    private void ApplyContentExtent()
    {
        var height = ActiveGeometry.ContentHeight;

        if (Math.Abs(surface.HeightRequest - height) < 0.5)
            return;

        surface.HeightRequest = height;
        AbsoluteLayout.SetLayoutBounds(gridView, new Rect(0, 0, ActiveGeometry.SurfaceWidth, height));
    }

    /// <summary>
    /// Absorbs a change in the height of content above the viewport into the scroll offset.
    /// </summary>
    /// <remarks>
    /// Without this, a row above the fold measuring taller than its estimate pushes everything the
    /// reader is looking at downwards. The same operation is what growing the range backwards will
    /// need, which is why it is a method rather than two lines inline.
    /// <para>
    /// The write goes through <c>ScrollToAsync</c>, which MAUI applies on a later pass — so this
    /// corrects a visible jump rather than preventing one outright. It is deliberately not attempted
    /// mid-gesture; settling at rest reads better than fighting the platform for the same frame.
    /// </para>
    /// </remarks>
    private void ShiftContentAbove(double delta)
    {
        if (Math.Abs(delta) < 0.5)
            return;

        // Geometry is the source of truth during a correction. A programmatic navigation updates it
        // before the platform has necessarily applied the requested offset, while an ordinary
        // gesture keeps it equal to ScrollY through OnVerticalScrolled.
        var target = Math.Max(0, agendaGeometry.VisibleTop + delta);
        agendaGeometry.VisibleTop = target;
        lastAgendaObservedTop = target;
        pendingAgendaScrollTarget = target;

        // Hold the content where it is until the platform has caught up, and give the settle timer
        // the job of letting go if it never does — a translation left behind would be a permanent
        // visual offset, which is worse than the jump it prevents.
        agendaCompensationTarget = target;
        UpdateAgendaCompensation(verticalScroll.ScrollY);

        agendaNavigationSettleTimer?.Stop();
        agendaNavigationSettleTimer?.Start();

        _ = verticalScroll.ScrollToAsync(0, target, false);
    }

    /// <summary>
    /// Translates the surface by whatever the platform still owes a compensating shift.
    /// </summary>
    /// <remarks>
    /// Set from the scroll event, so the translation is released in the same frame the platform
    /// reports the offset it was standing in for.
    /// </remarks>
    private void UpdateAgendaCompensation(double scrollY)
    {
        var owed = agendaCompensationTarget is { } target ? target - scrollY : 0;

        if (Math.Abs(owed) < 0.5)
        {
            agendaCompensationTarget = null;
            owed = 0;
        }

        if (Math.Abs(bodyGrid.TranslationY + owed) >= 0.5)
            bodyGrid.TranslationY = -owed;
    }

    /// <summary>Drops any held translation, for a deliberate move or a change of surface.</summary>
    private void ReleaseAgendaCompensation()
    {
        agendaCompensationTarget = null;

        if (Math.Abs(bodyGrid.TranslationY) >= 0.5)
            bodyGrid.TranslationY = 0;
    }

    /// <summary>Places the agenda's first meaningful row on or after a date at the top.</summary>
    private void ScrollAgendaToDate(DateOnly date)
    {
        agendaNavigationInProgress = true;

        // A navigation moves the reader on purpose; there is nothing to hold still for it.
        ReleaseAgendaCompensation();

        // ItemsSource can change synchronously while VisibleDatesChanged is being delivered. Refresh
        // a dirty table before resolving the offset so navigation uses the data the host just sent.
        PopulateSlot(slots[CentreSlot], CentreSlot);

        var maximum = Math.Max(0, agendaGeometry.ContentHeight - agendaGeometry.ViewportHeight);
        var target = Math.Clamp(agendaSurface.OffsetFor(date), 0, maximum);

        agendaGeometry.VisibleTop = target;
        lastAgendaObservedTop = target;
        pendingAgendaScrollTarget = target;

        // Through the retry, not straight to the scroll view: an agenda entered from a month asks
        // for an offset against a content size the platform still measures as one viewport, which
        // clamps the request to the top and reports nothing further. The rows are realized around
        // the offset that was asked for, so unanswered it is a blank screen rather than a jump.
        AskForVerticalOffset(target);

        PopulateSlot(slots[CentreSlot], CentreSlot);

        // The offset is not the platform's yet. Where it applied the request outright there is
        // nothing left to wait for; otherwise stay in navigation until one of the offsets it reports
        // is the one asked for, or the settle window closes. Read against what is owed rather than
        // the target above, because measuring the rows just placed may have corrected it.
        if (pendingAgendaScrollTarget is { } owed && Math.Abs(verticalScroll.ScrollY - owed) < 0.5)
        {
            EndAgendaNavigation();
        }
        else
        {
            agendaNavigationSettleTimer?.Stop();
            agendaNavigationSettleTimer?.Start();
        }

        gridView.Invalidate();
    }

    /// <summary>Hands scroll events back to the reader, the requested offset having arrived or not.</summary>
    private void EndAgendaNavigation()
    {
        agendaNavigationInProgress = false;
        pendingAgendaScrollTarget = null;
        agendaNavigationSettleTimer?.Stop();
        verticalScrollRetryTimer?.Stop();
    }

    /// <summary>Closes the settle window when the platform never reported the offset asked for.</summary>
    private void OnAgendaNavigationSettled(object? sender, EventArgs e)
    {
        EndAgendaNavigation();
        ReleaseAgendaCompensation();

        // Wherever it actually stopped is where the reader is now. Left at the offset that was asked
        // for, the next event's direction would be measured against somewhere the list never went —
        // which is the same misreading, one gesture later.
        lastAgendaObservedTop = verticalScroll.ScrollY;
    }

    private DataTemplate ActiveSectionTemplate =>
        AgendaSectionTemplate ?? new DataTemplate(() => new AgendaSectionView());

    /// <summary>
    /// An agenda has no strip of day columns and no gutter of hours, and does not page sideways.
    /// </summary>
    /// <remarks>
    /// The header grid is collapsed whole rather than zeroed piecemeal: an empty label in an
    /// auto-sized row is not reliably nothing on both platforms. The pager is left in place but told
    /// not to scroll, since the surface is now exactly one page wide and there is nowhere to go.
    /// </remarks>
    private void ApplyAgendaChrome()
    {
        agendaGeometry.EstimatedRowHeight = AgendaEstimatedRowHeight;
        agendaGeometry.DayGutterWidth = AgendaDayGutterWidth;

        gridView.Drawable = agendaDrawable;

        gutter.Hide();
        headerCorner.WidthRequest = 0;
        headerCorner.Content = null;
        headerGrid.IsVisible = false;
        UpdateAllDayChevron(0, false);
        ApplyHeaderRowHeight();
        ApplyStripOverlay();

        pagerScroll.IsScrollEnabled = false;
    }

    private void ApplyMonthChrome()
    {
        headerGrid.IsVisible = true;
        pagerScroll.IsScrollEnabled = AllowSwipePaging;

        monthDrawable.OverflowFormat = MonthOverflowFormat;

        gridView.Drawable = monthDrawable;

        // Collapsed rather than merely blank: both live in Auto-sized cells, so a width of zero is
        // what actually gives the month the full width of the control.
        gutter.Hide();
        headerCorner.WidthRequest = 0;
        headerCorner.Content = null;
        UpdateAllDayChevron(0, false);

        ApplyHeaderStripHeight();
        ApplyStripOverlay();
    }

    /// <summary>Applies paint-only state without touching appointment layout or binding.</summary>
    private void ApplyAppearance()
    {
        if (!constructed)
            return;

        gridView.BackgroundColor = GridBackgroundColor;
        gridDrawable.BackgroundColor = GridBackgroundColor;
        monthDrawable.BackgroundColor = GridBackgroundColor;
        agendaDrawable.BackgroundColor = GridBackgroundColor;

        gridDrawable.GridLineColor = GridLineColor;
        gridDrawable.MinorGridLineColor = MinorGridLineColor;
        gridDrawable.MinorGridLineMinutes = MinorGridLineMinutes;
        gridDrawable.NonWorkingDaysBackgroundColor = NonWorkingDaysBackgroundColor;
        gridDrawable.NonWorkingHoursBackgroundColor = NonWorkingHoursBackgroundColor;
        gridDrawable.CurrentDayBackgroundColor = CurrentDayBackgroundColor;
        gridDrawable.CurrentTimeIndicatorColor = CurrentTimeIndicatorColor;
        gridDrawable.ShowNonWorkingDaysShading = ShowNonWorkingDaysShading;
        gridDrawable.ShowCurrentDayBackground = ShowCurrentDayBackground;
        gridDrawable.ShowNonWorkingHoursShading = ShowNonWorkingHoursShading;
        var workingTime = WeeklyWorkingHours is { } weekly
            ? SchedulerWorkingTime.FromWeeklyHours(weekly)
            : SchedulerWorkingTime.FromSharedInterval(WorkingDays, WorkingHoursStart, WorkingHoursEnd);
        gridDrawable.WorkingTime = workingTime;

        allDayRule.Color = GridLineColor;
        allDayChevronDrawable.Color = SecondaryTextColor;
        allDayChevron.Invalidate();
        allDayDrawable.OverflowTextColor = SecondaryTextColor;
        allDayView.Invalidate();

        monthDrawable.GridLineColor = GridLineColor;
        monthDrawable.NonWorkingDaysBackgroundColor = NonWorkingDaysBackgroundColor;
        monthDrawable.AdjacentMonthBackgroundColor = AdjacentMonthBackgroundColor;
        monthDrawable.CurrentDayBackgroundColor = CurrentDayBackgroundColor;
        monthDrawable.DayNumberColor = PrimaryTextColor;
        monthDrawable.AdjacentMonthDayNumberColor = AdjacentMonthTextColor;
        monthDrawable.CurrentDayTextColor = CurrentDayTextColor;
        monthDrawable.CurrentDayCircleColor = CurrentDayCircleColor;
        monthDrawable.OverflowTextColor = SecondaryTextColor;
        monthDrawable.ShowNonWorkingDaysShading = ShowNonWorkingDaysShading;
        monthDrawable.ShowCurrentDayBackground = ShowCurrentDayBackground;
        monthDrawable.ShowCurrentDayCircle = ShowCurrentDayCircle;
        monthDrawable.WorkingTime = workingTime;
        monthDrawable.OverflowFormat = MonthOverflowFormat;

        gutter.UpdateAppearance(
            GridBackgroundColor,
            SecondaryTextColor,
            DragTimeIndicatorBackgroundColor,
            DragTimeIndicatorTextColor);

        agendaDrawable.CurrentDayBackgroundColor = CurrentDayBackgroundColor;
        agendaDrawable.ShowCurrentDayBackground = ShowCurrentDayBackground;

        RefreshAgendaSectionAppearance();

        cellSelection.UpdateAppearance(
            CellSelectionBackgroundColor,
            CellSelectionBorderColor,
            CellSelectionTextColor);

        busyIndicator.Color = BusyIndicatorColor;

        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i].DayNameLabels.Length > 0)
                UpdateSlotHeader(slots[i], i);
        }

        gridView.Invalidate();
    }

    /// <summary>
    /// Swaps the surface, and everything that belongs to the one being left behind.
    /// </summary>
    /// <remarks>
    /// The modes do not share a template or a geometry, so every placed view goes back to the pool
    /// and the pool itself is emptied — a chip, an appointment box and an agenda row are different
    /// templates, and a spare built from one is no use to another.
    /// </remarks>
    private void ChangeViewMode(SchedulerViewMode mode)
    {
        CancelDragCandidate();

        foreach (var slot in slots)
            ReleaseSlot(slot);

        pool.Clear();

        foreach (var slot in slots)
            ReleaseSectionViews(slot);

        sectionPool.Clear();
        sectionPool.Template = ActiveSectionTemplate;
        agendaSurface.Invalidate(clearMeasurements: true);
        lastAgendaRowWidth = double.NaN;
        forwardGrowAwaitingData = false;
        backwardGrowPending = false;
        agendaBackwardGrowTimer?.Stop();
        EndAgendaNavigation();
        ReleaseAgendaCompensation();
        EndTimelineScroll();

        if (dragOverlayView is not null)
        {
            dragOverlay.Remove(dragOverlayView);
            dragOverlayView = null;
        }

        pageSurface = mode switch
        {
            SchedulerViewMode.Month => monthSurface,
            SchedulerViewMode.Timeline => timelineSurface,
            SchedulerViewMode.Agenda => agendaSurface,
            _ => throw new NotSupportedException($"{mode} has no surface."),
        };
        pool.Template = ActiveTemplate;
        cellSelection.Reset();

        // The gutter appears or disappears with the mode, so the viewport is a different width now.
        // Nothing re-allocates the control's size, so this is the only place that would notice.
        ActiveGeometry.ViewportWidth = Math.Max(0, ContentWidth - ActiveGutterWidth);

        ApplyGeometry();

        if (mode is SchedulerViewMode.Agenda && initialised)
            ScrollAgendaToDate(DateOnly.FromDateTime(DisplayDate));
        else if (mode is SchedulerViewMode.Timeline && initialised)
            ScrollToOpeningAnchor();
    }

    private readonly record struct VisibleDatesReportKey(
        SchedulerViewMode Mode,
        DateOnly VisibleFirst,
        DateOnly VisibleLast,
        int VisibleCount,
        DateOnly PrefetchFirst,
        DateOnly PrefetchLast);
}
