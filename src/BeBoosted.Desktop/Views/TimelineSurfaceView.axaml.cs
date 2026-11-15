using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Calendar;
using BeBoosted.Desktop.Controls;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// Shared timeline surface for Today (one lane) and Week (seven lanes): owns geometry
/// constants, drop-from-Inbox handling, the flyout a drop opens when it would displace another
/// session (with the displaced ghost), initial scroll, and focus restoration after keyboard
/// moves rebuild the block collections.
/// </summary>
public partial class TimelineSurfaceView : UserControl
{
    // The timeline is one continuous 00:00–24:00 day (BB-QA-001); the initial scroll
    // picks a useful hour, but every minute stays reachable by scrolling.
    public const int VisibleStartHour = 0;
    public const int VisibleEndHour = 24;
    public const double DefaultHourHeight = 56;

    private (CalendarBlockId Id, DateOnly? OriginalDate)? _refocusBlock;
    private bool _initialScrollDone;
    private CalendarBlockView? _dragPreview;

    public TimelineSurfaceView()
    {
        InitializeComponent();
        Gutter.StartHour = VisibleStartHour;
        Gutter.EndHour = VisibleEndHour;
        Gutter.HourHeight = DefaultHourHeight;

        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ClearPreviews());

        // Empty-slot clicks create a scheduled task. Bubble handlers on the days area
        // fire only for presses no block handled, and never for the header, gutter,
        // or scrollbar (they live outside the days area).
        DaysArea.AddHandler(PointerPressedEvent, OnSlotPointerPressed, RoutingStrategies.Bubble);
        DaysArea.AddHandler(PointerMovedEvent, OnSlotPointerMoved, RoutingStrategies.Bubble);
        DaysArea.AddHandler(PointerReleasedEvent, OnSlotPointerReleased, RoutingStrategies.Bubble);

        DaysArea.LayoutUpdated += OnDaysAreaLayoutUpdated;
    }

    // ---- New task from an empty Week slot ----

    private Point? _slotPressPoint;

    private void OnSlotPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _slotPressPoint = null;
        if (!e.GetCurrentPoint(DaysArea).Properties.IsLeftButtonPressed
            || e.Source is not Visual source
            || source.FindAncestorOfType<CalendarBlockView>(includeSelf: true) is not null)
        {
            return; // blocks (and their controls) keep their own click semantics
        }

        _slotPressPoint = e.GetPosition(DaysArea);
    }

    private void OnSlotPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_slotPressPoint is { } press)
        {
            var delta = e.GetPosition(DaysArea) - press;
            if (Math.Abs(delta.X) >= 4 || Math.Abs(delta.Y) >= 4)
            {
                _slotPressPoint = null; // past the click threshold — a drag, not a click
            }
        }
    }

    private void OnSlotPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_slotPressPoint is not { } press || Vm is not { } vm)
        {
            _slotPressPoint = null;
            return;
        }

        _slotPressPoint = null;
        var date = DateForColumn(ColumnFromX(press.X));
        var geometry = new CalendarEngine.TimelineGeometry(
            VisibleStartHour * 60, VisibleEndHour * 60, DefaultHourHeight);
        var snapped = geometry
            .TimeFromY(press.Y, CalendarViewModel.SnapMinutes)
            .ToTimeSpan().TotalMinutes;
        // One hour from the snapped slot, kept inside 00:00–23:59 near midnight.
        var startMinutes = Math.Min(snapped, (24 * 60.0) - CalendarViewModel.SnapMinutes);
        var endMinutes = Math.Min(startMinutes + 60, (24 * 60.0) - 1);
        vm.OpenNewTaskEditorAt(
            date,
            TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(startMinutes)),
            TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(endMinutes)));
    }

    public double HourHeight => DefaultHourHeight;

    public int StartHour => VisibleStartHour;

    public int EndHour => VisibleEndHour;

    internal Control DaysHost => DaysArea;

    public double ColumnWidth
        => Days.Count == 0 ? DaysArea.Bounds.Width : DaysArea.Bounds.Width / Days.Count;

    private CalendarViewModel? Vm => DataContext as CalendarViewModel;

    private IReadOnlyList<DayColumnViewModel> Days
        => Vm?.Days is { } days ? days : [];

    public int ColumnFromX(double x)
        => Days.Count == 0 ? 0 : Math.Clamp((int)(x / ColumnWidth), 0, Days.Count - 1);

    public DateOnly DateForColumn(int column)
        => Days.Count == 0 ? default : Days[Math.Clamp(column, 0, Days.Count - 1)].Date;

    /// <summary>
    /// Restores focus to the block after the reload triggered by a keyboard move: the same
    /// occurrence. Every occurrence of a repeating session has the session's id, so one is
    /// named by its original date too, which no move changes. A one-off session, an external
    /// event and a proposal are named by their id alone.
    /// </summary>
    public void RememberFocus(CalendarBlockViewModel block)
        => _refocusBlock = (block.Id, block.IsRecurring ? block.OriginalDate : null);

    private void OnDaysAreaLayoutUpdated(object? sender, EventArgs e)
    {
        ApplyGeometry();
        PerformInitialScroll();
        RestoreFocus();
    }

    private void ApplyGeometry()
    {
        foreach (var decorations in DaysArea.GetVisualDescendants().OfType<TimelineDecorations>())
        {
            decorations.StartHour = VisibleStartHour;
            decorations.EndHour = VisibleEndHour;
            decorations.HourHeight = DefaultHourHeight;
        }

        // Block panels must share the exact same geometry as the chrome behind them.
        foreach (var panel in DaysArea.GetVisualDescendants().OfType<TimelinePanel>())
        {
            panel.StartHour = VisibleStartHour;
            panel.EndHour = VisibleEndHour;
            panel.HourHeight = DefaultHourHeight;
        }
    }

    private void PerformInitialScroll()
    {
        if (_initialScrollDone || DaysArea.Bounds.Height <= 0)
        {
            return;
        }

        _initialScrollDone = true;
        var today = Days.FirstOrDefault(d => d.IsToday);
        var targetMinutes = today is { NowMinutes: >= 0 }
            ? Math.Max(today.NowMinutes - 90, VisibleStartHour * 60)
            : 7 * 60;
        var y = (targetMinutes - (VisibleStartHour * 60)) / 60.0 * DefaultHourHeight;
        Dispatcher.UIThread.Post(() => Scroller.Offset = new Vector(0, Math.Max(y, 0)));
    }

    private void RestoreFocus()
    {
        if (_refocusBlock is not { } remembered)
        {
            return;
        }

        var target = DaysArea.GetVisualDescendants()
            .OfType<CalendarBlockView>()
            .FirstOrDefault(view => view.DataContext is CalendarBlockViewModel block
                && block.Id == remembered.Id
                && (remembered.OriginalDate is null || block.OriginalDate == remembered.OriginalDate));
        if (target is not null)
        {
            _refocusBlock = null;
            Dispatcher.UIThread.Post(() => target.Focus());
        }
    }

    // ---- Cross-day drag preview (BB-QA-003) ----
    // The per-column block subtrees clip to their own bounds, so a block dragged across a
    // day boundary is rendered here instead: a non-interactive clone of the dragged block
    // on the DragPreviewCanvas overlay spanning every day column.

    /// <summary>
    /// Shows (or repositions) the drag preview for <paramref name="vm"/> in the given
    /// column at the snapped <paramref name="startMinutes"/> — exactly the day and time
    /// a release would persist.
    /// </summary>
    internal void ShowDragPreview(
        CalendarBlockViewModel vm, int column, double startMinutes, double durationMinutes)
    {
        var panels = DaysArea.GetVisualDescendants()
            .OfType<TimelinePanel>()
            .OrderBy(p => p.TranslatePoint(default, DaysArea)?.X ?? 0)
            .ToList();
        if (column < 0 || column >= panels.Count)
        {
            ClearDragPreview();
            return;
        }

        if (_dragPreview is null || !ReferenceEquals(_dragPreview.DataContext, vm))
        {
            ClearDragPreview();
            _dragPreview = new CalendarBlockView { DataContext = vm, IsHitTestVisible = false };
            DragPreviewCanvas.Children.Add(_dragPreview);
        }

        var panel = panels[column];
        var geometry = panel.Geometry;
        var origin = panel.TranslatePoint(default, DragPreviewCanvas) ?? default;
        var start = Math.Max(startMinutes, StartHour * 60.0);
        // Mirror TimelinePanel's single-slot arrangement: 4 px horizontal inset per side.
        _dragPreview.Width = Math.Max(panel.Bounds.Width - 8, 10);
        _dragPreview.Height = Math.Max(
            geometry.HeightForDuration(TimeSpan.FromMinutes(durationMinutes)), 18);
        Canvas.SetLeft(_dragPreview, origin.X + 4);
        Canvas.SetTop(_dragPreview, origin.Y + geometry.YFromMinutes(start));
    }

    /// <summary>Removes the drag preview; safe to call when none is shown.</summary>
    internal void ClearDragPreview()
    {
        if (_dragPreview is not null)
        {
            DragPreviewCanvas.Children.Remove(_dragPreview);
            _dragPreview = null;
        }
    }

    // ---- Swap or push on drop (H2): the displaced ghost and the drop's flyout ----

    /// <summary>What the last hover asked, and the ghost it got: asked again only when it changes.</summary>
    private (object Dragged, DateOnly Date, TimeOnly Start)? _hoverAsked;
    private SessionPlace? _hoverGhost;

    /// <summary>The open drop flyout, if any.</summary>
    private Flyout? _dropFlyout;

    /// <summary>
    /// While a session is moved over the grid: the second ghost, where a push would put the
    /// session the drop displaces, on the lane of the day it hovers over (a push keeps the date).
    /// A move that stays in the slot last asked about changes nothing, so the lanes are not walked
    /// again for it (N7).
    /// </summary>
    internal void HoverDrop(CalendarBlockViewModel block, int column, TimeOnly start)
    {
        var date = DateForColumn(column);
        if (!WasAsked(block, date, start))
        {
            ShowDisplacedGhost(date, HoverGhost(block, date, start));
        }
    }

    /// <summary>Removes the displaced ghost from every lane and forgets the last hover.</summary>
    internal void ClearDisplacedGhost()
    {
        _hoverAsked = null;
        _hoverGhost = null;
        ShowDisplacedGhost(default, null);
    }

    /// <summary>
    /// The flyout for a session released at <paramref name="date"/> and <paramref name="start"/>
    /// (the pointer at <paramref name="pointer"/>, on this surface), when the drop would displace
    /// another session; false when it takes today's path instead. While it is open nothing is
    /// written, the dropped block stays where it was dropped and the tooltips stay off; when it
    /// closes, <paramref name="closed"/> puts the block back (after a choice the reload has
    /// rebuilt it).
    /// </summary>
    internal bool OfferDropResolution(
        CalendarBlockViewModel block, DateOnly date, TimeOnly start, Point pointer, Action closed)
        => Vm?.ResolveDrop(block, date, start) is { } resolution
            && OpenDropResolution(resolution, pointer, closed);

    /// <summary>
    /// Opens <paramref name="resolution"/>'s flyout at the drop point, with focus on its first
    /// item and the displaced ghost drawn. However it closes (a choice, Cancel, Escape, a click
    /// away, a reload of the grid, or this surface leaving the window), the previews go, the
    /// tooltips come back once, <paramref name="closed"/> runs once, and focus goes back (see
    /// <see cref="ReturnFocus"/>). False, with nothing changed, when it could not open.
    /// </summary>
    private bool OpenDropResolution(DropResolutionViewModel resolution, Point pointer, Action? closed)
    {
        _dropFlyout?.Hide();
        var date = resolution.Date;
        var content = new DropResolutionFlyout { DataContext = resolution };
        var flyout = new Flyout
        {
            Content = content,
            ShowMode = FlyoutShowMode.Standard,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
        };
        flyout.FlyoutPresenterClasses.Add("dropChoices");

        // A one-pixel anchor the flyout hangs from: see DropAnchor.
        flyout.Popup.PlacementRect = new Rect(DropAnchor(date, resolution.Start, pointer), new Size(1, 1));

        // The grid reloading while the flyout is open (a change announced from elsewhere, or a
        // navigation) closes it as Cancel does (the controller's ruling on N4), so no choice acts
        // on a grid that changed under it. A choice's own reload is not one: it has been chosen.
        var days = Vm?.Days;
        void CancelOnReload(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (!resolution.IsChosen)
            {
                flyout.Hide();
            }
        }

        // Read now: a reload while it is open rebuilds the block that had focus.
        var focusedBefore = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        var returnTo = resolution.Block ?? BlockHolding(focusedBefore);
        flyout.Opened += (_, _) => Dispatcher.UIThread.Post(content.FocusFirst);
        flyout.Closed += (_, _) =>
        {
            if (days is not null)
            {
                days.CollectionChanged -= CancelOnReload;
            }

            if (ReferenceEquals(_dropFlyout, flyout))
            {
                _dropFlyout = null;
            }

            ClearDragPreview();
            ClearPreviews();
            ClearValue(ToolTip.ServiceEnabledProperty);
            closed?.Invoke();
            if (content.HeldKey is { } held)
            {
                ReturnFocusOnRelease(held, content, returnTo, focusedBefore);
            }
            else
            {
                ReturnFocus(returnTo, focusedBefore);
            }
        };

        try
        {
            flyout.ShowAt(this);
        }
        catch (Exception error)
        {
            Log.Error(error, "The drop's flyout could not open; the drop takes today's path");
            return false;
        }

        if (days is not null)
        {
            days.CollectionChanged += CancelOnReload;
        }

        _dropFlyout = flyout;
        ToolTip.SetServiceEnabled(this, false);
        ShowDisplacedGhost(date, resolution.DisplacedGhost);
        return true;
    }

    /// <summary>
    /// Where focus goes once the drop's flyout has closed (N2): <paramref name="block"/>, the
    /// dragged session's or, for an Inbox drop, the block on this grid that had focus before it
    /// opened; else what had focus before. A block is found by its id (an occurrence also by its
    /// original date), as it is after a keyboard move, so the block a choice's reload rebuilt is
    /// found too. Posted, so the close and any reload have finished.
    /// </summary>
    private void ReturnFocus(CalendarBlockViewModel? block, IInputElement? before)
    {
        if (block is not null)
        {
            RememberFocus(block);
            Dispatcher.UIThread.Post(RestoreFocus);
        }
        else if (before is InputElement element)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (TopLevel.GetTopLevel(element) is not null)
                {
                    element.Focus();
                }
            });
        }
    }

    /// <summary>
    /// After a close made with a key that is still down, whatever closed it (Enter presses an item
    /// on its key-down, a choice or Cancel; Escape closes the flyout on its own), focus goes back
    /// only once that key is released, and until then the key's repeats reach nothing: not the
    /// block, which may have focus already, nor the window's own bindings (the controller's ruling
    /// with N2, and H2b fix round 2). Focus is never left nowhere: if that release does not come
    /// (let go while another window had focus, or kept by the popup's own window), focus goes back
    /// at the first other key-down, the first pointer press in the window, or the window's next
    /// activation, unless that input put focus somewhere itself. Keys are listened for on the
    /// closed flyout's content, where they go while focus is left on its item (overlay popups),
    /// and on the window, where they go once a popup window of its own has closed.
    /// </summary>
    private void ReturnFocusOnRelease(
        Key key, DropResolutionFlyout content, CalendarBlockViewModel? block, IInputElement? before)
    {
        var top = TopLevel.GetTopLevel(this);
        var window = top as WindowBase;
        var waiting = true;

        // Key bindings are matched from the focused element up before any key event is raised,
        // so marking a repeat handled in OnKey would come after the window's own bindings (a held
        // Escape would close the Horizon or the Inbox). While the wait lasts, this one comes first
        // among them and takes the key's repeats itself.
        var repeats = new KeyBinding { Gesture = new KeyGesture(key), Command = new RelayCommand(() => { }) };

        void Stop()
        {
            if (!waiting)
            {
                return;
            }

            waiting = false;
            top?.KeyBindings.Remove(repeats);
            content.RemoveHandler(KeyDownEvent, OnKey);
            content.RemoveHandler(KeyUpEvent, OnKey);
            top?.RemoveHandler(KeyDownEvent, OnKey);
            top?.RemoveHandler(KeyUpEvent, OnKey);
            top?.RemoveHandler(PointerPressedEvent, OnPress);
            if (window is not null)
            {
                window.Activated -= OnActivated;
            }

            // Once the input that ended the wait has done its own work.
            Dispatcher.UIThread.Post(() =>
            {
                if (FocusIsNowhere())
                {
                    ReturnFocus(block, before);
                }
            });
        }

        void OnKey(object? sender, KeyEventArgs e)
        {
            if (e.RoutedEvent == KeyUpEvent ? e.Key == key : e.Key != key)
            {
                Stop();
            }
            else if (e.RoutedEvent == KeyDownEvent)
            {
                // A repeat of the held key: handled here, in the tunnel, so it reaches nothing.
                e.Handled = true;
            }
        }

        void OnPress(object? sender, PointerPressedEventArgs e) => Stop();

        void OnActivated(object? sender, EventArgs e) => Stop();

        top?.KeyBindings.Insert(0, repeats);
        content.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel, handledEventsToo: true);
        content.AddHandler(KeyUpEvent, OnKey, RoutingStrategies.Tunnel, handledEventsToo: true);
        top?.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel, handledEventsToo: true);
        top?.AddHandler(KeyUpEvent, OnKey, RoutingStrategies.Tunnel, handledEventsToo: true);
        top?.AddHandler(PointerPressedEvent, OnPress, RoutingStrategies.Tunnel, handledEventsToo: true);
        if (window is not null)
        {
            window.Activated += OnActivated;
        }
    }

    /// <summary>Whether focus is on nothing a person can use: nothing, the window itself, or an element no longer shown.</summary>
    private bool FocusIsNowhere()
        => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not Visual focused
            || focused is TopLevel
            || TopLevel.GetTopLevel(focused) is null;

    /// <summary>The block on this grid that <paramref name="focused"/> is, or is inside; null for anything else.</summary>
    private CalendarBlockViewModel? BlockHolding(IInputElement? focused)
        => focused is Visual visual
            && visual.FindAncestorOfType<CalendarBlockView>(includeSelf: true) is { DataContext: CalendarBlockViewModel block } view
            && DaysArea.IsVisualAncestorOf(view)
                ? block
                : null;

    /// <summary>
    /// Whether the last hover asked about exactly this: what is dragged (a block by reference, an
    /// Inbox task by its id's value), the date and the start.
    /// </summary>
    private bool WasAsked(object dragged, DateOnly date, TimeOnly start)
        => _hoverAsked is { } asked && Equals(asked.Dragged, dragged) && asked.Date == date && asked.Start == start;

    /// <summary>The ghost a hover gets, read only when what is dragged, the date or the start changed.</summary>
    private SessionPlace? HoverGhost(object dragged, DateOnly date, TimeOnly start)
    {
        if (WasAsked(dragged, date, start))
        {
            return _hoverGhost;
        }

        _hoverAsked = (dragged, date, start);
        _hoverGhost = dragged switch
        {
            // Over its own place a drag moves nothing, so it displaces nothing, as its release
            // there asks nothing (the controller's ruling with N1).
            CalendarBlockViewModel block when date == block.Date && start == block.StartTime => null,
            CalendarBlockViewModel block => Vm?.DisplacedGhostFor(block, date, start),
            TaskId taskId => Vm?.DisplacedGhostFor(taskId, date, start),
            _ => null,
        };
        return _hoverGhost;
    }

    /// <summary>
    /// Where the drop's flyout hangs: beside the dropped session, at the right edge of its day's
    /// lane and level with its start, so it covers neither the session nor the displaced ghost
    /// under it (and it flips to the left where the window ends). The pointer when the lane is not
    /// laid out. Kept on the surface.
    /// </summary>
    private Point DropAnchor(DateOnly date, TimeOnly start, Point pointer)
    {
        var lanes = Lanes();
        var index = IndexOfDay(date);
        var point = index >= 0 && index < lanes.Count
            && lanes[index].TranslatePoint(
                new Point(lanes[index].Bounds.Width, lanes[index].Geometry.YFromTime(start)), this) is { } edge
            ? edge
            : pointer;
        return new Point(
            Math.Clamp(point.X, 0, Math.Max(Bounds.Width - 1, 0)),
            Math.Clamp(point.Y, 0, Math.Max(Bounds.Height - 1, 0)));
    }

    /// <summary>The day lanes of timeline chrome, left to right.</summary>
    private List<TimelineDecorations> Lanes()
        => DaysArea.GetVisualDescendants()
            .OfType<TimelineDecorations>()
            .OrderBy(p => p.TranslatePoint(default, DaysArea)?.X ?? 0)
            .ToList();

    /// <summary>Draws <paramref name="ghost"/> on <paramref name="date"/>'s lane and clears it from every other lane.</summary>
    private void ShowDisplacedGhost(DateOnly date, SessionPlace? ghost)
    {
        var column = ghost is { } shown && shown.Date == date ? IndexOfDay(date) : -1;
        var lanes = Lanes();
        for (var index = 0; index < lanes.Count; index++)
        {
            var lane = lanes[index];
            if (index == column && ghost is { } place)
            {
                lane.DisplacedStartMinutes = place.StartTime.ToTimeSpan().TotalMinutes;
                lane.DisplacedDurationMinutes = place.Duration.TotalMinutes;
            }
            else
            {
                lane.DisplacedStartMinutes = -1;
                lane.DisplacedDurationMinutes = 0;
            }
        }
    }

    private int IndexOfDay(DateOnly date)
    {
        for (var index = 0; index < Days.Count; index++)
        {
            if (Days[index].Date == date)
            {
                return index;
            }
        }

        return -1;
    }

    // ---- Drop-from-Inbox ----

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (!TryGetDropTarget(e, out var panel, out var date, out var start, out var minutes))
        {
            e.DragEffects = DragDropEffects.None;
            ClearPreviews();
            return;
        }

        e.DragEffects = DragDropEffects.Move;
        ClearPreviews(except: panel);
        panel.PreviewStartMinutes = start.ToTimeSpan().TotalMinutes;
        panel.PreviewDurationMinutes = minutes;
        if (TaskDragData.TryParse(e.DataTransfer.TryGetValue(TaskDragData.Format), out var taskId, out _))
        {
            ShowDisplacedGhost(date, HoverGhost(taskId, date, start));
        }

        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (TryGetDropTarget(e, out var panel, out var date, out var start, out var minutes)
            && TaskDragData.TryParse(e.DataTransfer.TryGetValue(TaskDragData.Format), out var taskId, out _))
        {
            e.Handled = true;
            if (Vm?.ResolveDrop(taskId, date, start) is { } resolution)
            {
                // The flyout opens once the drop has finished. Until a choice is made, the drop's
                // preview stays where the task would land, and nothing is scheduled.
                var point = e.GetPosition(this);
                Dispatcher.UIThread.Post(() =>
                {
                    panel.PreviewStartMinutes = start.ToTimeSpan().TotalMinutes;
                    panel.PreviewDurationMinutes = minutes;
                    if (!OpenDropResolution(resolution, point, closed: null))
                    {
                        ClearPreviews();
                        Vm?.ScheduleTask(taskId, date, start);
                    }
                });
                return;
            }

            Vm?.ScheduleTask(taskId, date, start);
        }

        ClearPreviews();
    }

    private bool TryGetDropTarget(
        DragEventArgs e,
        out TimelineDecorations panel,
        out DateOnly date,
        out TimeOnly start,
        out int durationMinutes)
    {
        panel = null!;
        date = default;
        start = default;
        durationMinutes = 0;
        if (!TaskDragData.TryParse(e.DataTransfer.TryGetValue(TaskDragData.Format), out _, out durationMinutes)
            || Days.Count == 0)
        {
            return false;
        }

        var position = e.GetPosition(DaysArea);
        var column = ColumnFromX(position.X);
        var panels = DaysArea.GetVisualDescendants()
            .OfType<TimelineDecorations>()
            .OrderBy(p => p.TranslatePoint(default, DaysArea)?.X ?? 0)
            .ToList();
        if (column >= panels.Count)
        {
            return false;
        }

        panel = panels[column];
        date = DateForColumn(column);
        var y = e.GetPosition(panel).Y;
        var snap = e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            ? CalendarViewModel.FineSnapMinutes
            : CalendarViewModel.SnapMinutes;
        start = panel.Geometry.TimeFromY(y, snap);

        // Keep the block inside the day.
        var latestStart = (VisibleEndHour * 60) - Math.Max(durationMinutes, 5);
        if (start.ToTimeSpan().TotalMinutes > latestStart)
        {
            start = TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(latestStart));
        }

        return true;
    }

    /// <summary>Clears the drop previews, the displaced ghost with them, from every lane but <paramref name="except"/>.</summary>
    private void ClearPreviews(TimelineDecorations? except = null)
    {
        foreach (var panel in DaysArea.GetVisualDescendants().OfType<TimelineDecorations>())
        {
            if (!ReferenceEquals(panel, except))
            {
                panel.PreviewStartMinutes = -1;
                panel.PreviewDurationMinutes = 0;
                panel.DisplacedStartMinutes = -1;
                panel.DisplacedDurationMinutes = 0;
            }
        }

        if (except is null)
        {
            _hoverAsked = null;
            _hoverGhost = null;
        }
    }
}
