using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Controls;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// Block interactions: pointer drag to move (snap 15 min, Alt for 5), bottom-grip resize,
/// and keyboard movement (↑/↓ move, Alt for fine, Shift+↑/↓ resize, ←/→ change day,
/// Enter/Space done, outcome menu or editor, Delete by kind). A click below the drag threshold
/// opens the Task editor for local sessions. External synced events stay locked.
/// </summary>
public partial class CalendarBlockView : UserControl
{
    /// <summary>
    /// The narrowest block that holds the checkbox and the overflow at once, summed
    /// straight off this view's own AXAML rather than guessed: 1px of border a side (2),
    /// the project-accent edge (3), the inner grid's 8+8 margin (16), the checkbox's
    /// 20 wide plus its 8 right margin (28) and the overflow's 20 plus its 6 left margin
    /// (26) — 75px, with nothing left over for the title.
    ///
    /// The accent edge is counted unconditionally although it renders only on a local
    /// task session (<c>IsVisible="{Binding IsSession}"</c>), so for a proposal or an
    /// external event this over-estimates by 3px. Left that way deliberately: the number
    /// is a threshold below which controls are hidden, so over-estimating hides them very
    /// slightly early rather than laying one outside the block it belongs to, and one
    /// constant summed straight off the AXAML stays auditable where a per-kind sum would
    /// not. It is also moot in practice — the two controls this measures are a task
    /// session's own, and neither a proposal nor an external event draws either of them.
    /// </summary>
    internal const double BothControlsFitWidth = 2 + 3 + 16 + 28 + 26;

    /// <summary>
    /// The narrowest title the overflow is willing to share a block with. Measured, not
    /// picked: the word "Practice" at the title's own 12px SemiBold is 48px exactly, so
    /// this is about eight characters — enough to tell two sessions apart at a glance.
    /// </summary>
    internal const double MinimumSharedTitleWidth = 48;

    /// <summary>
    /// What the overflow actually costs a block: room for both controls AND for a title
    /// worth reading beside them. <see cref="BothControlsFitWidth"/> alone answers the
    /// narrower question "what fits both controls", and using it as the threshold kept
    /// both controls on an 89px block (1440x960, two overlapping) beside a 9px title that
    /// was an ellipsis and nothing else — which is the option that was weighed against
    /// this one and turned down. Two derived constants, not one tuned number.
    ///
    /// How many sessions share an hour decides whether a block clears 123, not the
    /// window: two overlapping give 65px at 1100x720, 89px at 1440x960 and 123px at
    /// 1920x1080; three give 43, 59 and 82. The checkbox alone needs 33px, so it survives
    /// all of them; the title is what gets cut. Below 123 the overflow hides — see the
    /// styles in the AXAML for exactly what that costs and why it is acceptable.
    ///
    /// This reads the arranged width, which is the true one only because
    /// <see cref="Controls.TimelinePanel"/> now measures each block at the width it will
    /// be arranged into. While those disagreed, no width predicate could have worked: the
    /// inner grid was laid out for a width the block never got.
    /// </summary>
    internal const double OverflowFitWidth = BothControlsFitWidth + MinimumSharedTitleWidth;

    /// <summary>
    /// The shortest block that shows the NOTE tab, summed off the AXAML the way
    /// <see cref="BothControlsFitWidth"/> is: the tab's 18 (its top on the block's border),
    /// the 2px step down to the title, the title's line (12px Instrument Sans SemiBold,
    /// 14.6px, laid out at 15), the time's 1px margin and its line (11px IBM Plex Mono,
    /// 14.3px, so 15), the 2px bottom margin the tab layout keeps and the 1px bottom
    /// border — 54. The rule is that the tab never costs a block its title or its time: a
    /// one-hour block (56px at the timeline's 56px hour) shows all three, and a 45-minute
    /// one (42px) keeps its title and time and drops the tab. The block's accessible name
    /// carries the note either way.
    /// </summary>
    internal const double NoteTabFitHeight = 18 + 2 + 15 + 1 + 15 + 2 + 1;

    /// <summary>
    /// A block under this height is short (the plan's 44px, about 47 minutes at the timeline's
    /// 56px hour): it cannot hold the title line and the time line together, so it becomes one
    /// line, the title and its right-hand group centred, and the time moves to the tooltip.
    /// </summary>
    internal const double ShortBlockHeight = 44;

    /// <summary>
    /// A block whose overlap cluster is laid out in this many columns or more is crowded, and is
    /// the title alone. It is the cluster's column count, which sets the block's width, not a
    /// count of the blocks this one overlaps: a block that overlaps two others can sit in a
    /// two-column cluster, and one that overlaps a single other can sit in a three-column one.
    /// The panel hands the column count down (<see cref="TimelinePanel.OverlapColumnCountProperty"/>).
    /// </summary>
    internal const int CrowdedColumnCount = 3;

    /// <summary>
    /// The owner's ruling on a squeezed block (H4c, option A), as arithmetic: which items of the
    /// right-hand group drop for room. <paramref name="items"/> are the widths the droppable items
    /// take on the line, in the order they give way (the session label, Needs outcome, moved), 0
    /// for one the block does not offer. The title keeps <paramref name="titleMinimum"/> and what
    /// never gives way in the group (the lock) keeps <paramref name="keptWidth"/>; then items drop,
    /// first to last, until the rest fit the row's <paramref name="room"/>. An item shows whole or
    /// not at all, so when even the title's minimum and the lock fill the row every item drops and
    /// the title has what is left. The controls either side are not in the row and never give way.
    /// </summary>
    internal static bool[] GiveWay(double room, double titleMinimum, double keptWidth, IReadOnlyList<double> items)
    {
        var dropped = new bool[items.Count];
        var wanted = titleMinimum + keptWidth + items.Sum();
        for (var i = 0; i < items.Count && wanted > room; i++)
        {
            if (items[i] > 0)
            {
                dropped[i] = true;
                wanted -= items[i];
            }
        }

        return dropped;
    }

    private TimelineSurfaceView? _surface;

    /// <summary>
    /// The surface whose tooltips this block switched off for its press, or null. While a block
    /// is pressed, moved or resized, no block's tooltip may open. Avalonia's tooltip service puts
    /// a tip away on the press, but it reads what lies under the pointer again on every move and
    /// every repaint, and knows nothing of a held button: so a tip could open in the middle of
    /// the gesture, reading the time from before it, on this block (made compact by a resize, or
    /// crowded by a drag) or on any compact card the pointer rests on. The service's switch
    /// (<see cref="ToolTip.ServiceEnabledProperty"/>) inherits, so turning it off on the surface
    /// covers every block on it. It comes back on at the release, and when the capture is lost;
    /// a release that opens the swap-or-push flyout leaves it off, and the surface turns it back
    /// on when the flyout closes (the dropped block sits under the pointer until then).
    /// </summary>
    private TimelineSurfaceView? _tipsPausedOn;

    private double _laidOutHeight = double.NaN;
    private Avalonia.Point _pressPoint;
    private double _originStartMinutes;
    private double _originDurationMinutes;
    private int _originColumn;
    private int _currentColumn;
    private bool _moving;
    private bool _resizing;
    private bool _dragConfirmed;

    public CalendarBlockView()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, OnPointerPressedHandler, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnPointerMovedHandler, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnPointerReleasedHandler, RoutingStrategies.Tunnel);
        AddHandler(PointerCaptureLostEvent, OnPointerCaptureLostHandler);
        AddHandler(KeyDownEvent, OnKeyDownHandler);
        SizeChanged += OnSizeChangedHandler;
        TitleRow.SizeChanged += (_, _) => SetGivingWay();
        DataContextChanged += (_, _) =>
        {
            BlockBorder.ContextFlyout =
                Vm is { CanOpenDesk: true } && Resources["DeskFlyout"] is FlyoutBase desk ? desk : null;
            SetGivingWay();
        };
    }

    /// <summary>
    /// A block learns how narrow it is only when it is laid out, because its width comes
    /// from how many sessions share its hour rather than from anything it knows about
    /// itself. The class does the rest — see <see cref="OverflowFitWidth"/>.
    /// </summary>
    private void OnSizeChangedHandler(object? sender, SizeChangedEventArgs e)
    {
        BlockBorder.Classes.Set("narrow", e.NewSize.Width < OverflowFitWidth);
        BlockBorder.Classes.Set("noTabRoom", e.NewSize.Height < NoteTabFitHeight);
        _laidOutHeight = e.NewSize.Height;
        SetCompactClasses();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TimelinePanel.OverlapColumnCountProperty)
        {
            SetCompactClasses();
        }
    }

    /// <summary>
    /// The two kinds of compact card. <c>compact</c> is either: one line, no time line, the time
    /// in the tooltip. <c>crowded</c> is the second kind on top of it: the title alone, the
    /// right-hand group hidden. A block not yet laid out has no height to judge and is not short.
    /// </summary>
    private void SetCompactClasses()
    {
        var crowded = TimelinePanel.GetOverlapColumnCount(this) >= CrowdedColumnCount;
        BlockBorder.Classes.Set("crowded", crowded);
        BlockBorder.Classes.Set("compact", crowded || _laidOutHeight < ShortBlockHeight);
        SetGivingWay();
    }

    /// <summary>
    /// Applies <see cref="GiveWay"/> to this block: sets <c>dropped</c> on each item of the right-hand
    /// group that has no room on the title row, and sets the block's tooltip (<see cref="SetTip"/>).
    /// Run when the row is laid out at a new width, when the block becomes compact or crowded or
    /// stops, and when its view model changes. What the block offers, and the words, come from the
    /// view model, current as soon as the data context changes; each item's width is worked out from
    /// its words (<see cref="WidthOnTheLine"/>), so it is known while the item is hidden too. A crowded
    /// card hides the whole group by its own rule and drops nothing here, a row not yet laid out has
    /// no width to judge, and a block that offers nothing that could drop measures nothing.
    /// </summary>
    private void SetGivingWay()
    {
        // The order they give way in: the session label, then Needs outcome, then moved.
        Control[] items = [SessionLabel, NeedsOutcomeChip, MovedChip];
        var vm = Vm;
        string?[] words = vm is null
            ? [null, null, null]
            : [
                vm.HasSessionLabel ? vm.SessionLabel : null,
                vm.NeedsOutcome ? NeedsOutcomeText.Text : null,
                vm.IsMoved ? vm.MovedChipText : null,
            ];

        var room = TitleRow.Bounds.Width;
        var dropped = vm is not null && room > 0 && !BlockBorder.Classes.Contains("crowded")
            && words.Any(word => word is not null)
            ? GiveWay(
                room,
                Math.Min(MinimumSharedTitleWidth, TextWidth(TitleText, vm.Title)),
                vm.IsLocked ? LockIcon.Width + LockIcon.Margin.Left + LockIcon.Margin.Right : 0,
                items.Select((item, i) => words[i] is { } text ? WidthOnTheLine(item, text) : 0).ToArray())
            : new bool[items.Length];

        for (var i = 0; i < items.Length; i++)
        {
            items[i].Classes.Set("dropped", dropped[i]);
        }

        // The tooltip names them in the group's own order, as the card would: the label, moved,
        // Needs outcome.
        SetTip(vm, new[] { 0, 2, 1 }.Where(i => dropped[i]).Select(i => words[i]).OfType<string>().ToList());
    }

    /// <summary>
    /// The width an item of the group takes on the line when it shows these words: the words' own
    /// width in the item's face, then the chip's padding and border, if it is a chip, and the item's
    /// margin. These are the numbers its layout sums, so an item kept beside the title fits whole.
    /// </summary>
    private static double WidthOnTheLine(Control item, string words)
    {
        var face = item as TextBlock ?? (item as Border)?.Child as TextBlock;
        var width = face is null ? 0 : TextWidth(face, words) + face.Padding.Left + face.Padding.Right;
        if (item is Border chip)
        {
            width += chip.Padding.Left + chip.Padding.Right + chip.BorderThickness.Left + chip.BorderThickness.Right;
        }

        return width + item.Margin.Left + item.Margin.Right;
    }

    /// <summary>
    /// The width of these words on one untrimmed line in this text block's face, rounded up to a whole
    /// pixel. At 100%, 150% and 200% that is never under what a text block takes, since it rounds
    /// its size up to device pixels; at other scales the layout's rounding (of the text, a chip's
    /// border, the margin) can take a fraction of a pixel more (up to about 0.4 at 125% and 175%),
    /// and the worked-out width is that much under. The chip still shows whole, because the group is
    /// laid out at its full width first: only the title gives up the fraction, a hair under its 48px
    /// minimum.
    /// </summary>
    private static double TextWidth(TextBlock face, string? words)
    {
        using var layout = new TextLayout(
            words,
            new Typeface(face.FontFamily, face.FontStyle, face.FontWeight, face.FontStretch),
            face.FontSize,
            foreground: null,
            letterSpacing: face.LetterSpacing,
            fontFeatures: face.FontFeatures);
        return Math.Ceiling(layout.WidthIncludingTrailingWhitespace);
    }

    /// <summary>
    /// The block's tooltip: its one tip control, <c>BlockTip</c>, set while the block is compact or
    /// has dropped something, with the time text, " · ", the title, then " · " and each dropped
    /// item's words. A block that is neither has no tooltip. Never a second control: Avalonia keeps
    /// the last tooltip it built for the block with that tooltip's content still attached, so a tip
    /// that alternated between two controls threw when the first one was shown again (H4c fix round,
    /// I1).
    /// </summary>
    private void SetTip(CalendarBlockViewModel? vm, IReadOnlyList<string> dropped)
    {
        var wanted = BlockBorder.Classes.Contains("compact") || dropped.Count > 0;
        if (vm is null || !wanted || Resources["BlockTip"] is not TextBlock tip)
        {
            BlockBorder.ClearValue(ToolTip.TipProperty);
            return;
        }

        tip.Text = string.Join(" · ", new[] { vm.TimeText, vm.Title }.Concat(dropped));
        ToolTip.SetTip(BlockBorder, tip);
    }

    private CalendarBlockViewModel? Vm => DataContext as CalendarBlockViewModel;

    private ContentPresenter? HostPresenter => Parent as ContentPresenter;

    private static int Snap(KeyModifiers modifiers)
        => modifiers.HasFlag(KeyModifiers.Alt) ? CalendarViewModel.FineSnapMinutes : CalendarViewModel.SnapMinutes;

    /// <summary>
    /// Layout minutes run 0–1440 with an exclusive 24:00 day end, which
    /// <see cref="TimeOnly"/> cannot express — clamp to the domain's 23:59 maximum.
    /// </summary>
    private static TimeOnly TimeFromMinutes(double minutes)
        => TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(Math.Min(minutes, (24 * 60) - 1)));

    private void OnPointerPressedHandler(object? sender, PointerPressedEventArgs e)
    {
        if (Vm is not { } vm || HostPresenter is null
            || (!vm.CanMove && !vm.CanResize && !vm.CanEdit))
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                Focus();
            }

            return;
        }

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        // Presses on the outcome button (or inside its flyout) never start a drag.
        if (e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) is not null)
        {
            return;
        }

        _surface = this.FindAncestorOfType<TimelineSurfaceView>();
        if (_surface is null)
        {
            return;
        }

        _pressPoint = e.GetPosition(_surface.DaysHost);
        _originStartMinutes = TimelinePanel.GetStartMinutes(HostPresenter);
        _originDurationMinutes = TimelinePanel.GetDurationMinutes(HostPresenter);
        _originColumn = _surface.ColumnFromX(_pressPoint.X);
        _currentColumn = _originColumn;
        _resizing = vm.CanResize && e.Source is Visual gripSource
            && gripSource.FindAncestorOfType<Border>(includeSelf: true) is { Name: "ResizeGrip" };
        _moving = !_resizing && vm.CanMove;
        _dragConfirmed = false;
        PauseToolTips(_surface);
        e.Pointer.Capture(this);
        Focus();
        e.Handled = true;
    }

    private void OnPointerMovedHandler(object? sender, PointerEventArgs e)
    {
        if (_surface is null || HostPresenter is null || (!_moving && !_resizing)
            || !ReferenceEquals(e.Pointer.Captured, this))
        {
            return;
        }

        var position = e.GetPosition(_surface.DaysHost);
        var delta = position - _pressPoint;
        if (!_dragConfirmed && Math.Abs(delta.Y) < 4 && Math.Abs(delta.X) < 4)
        {
            return;
        }

        _dragConfirmed = true;
        var snap = Snap(e.KeyModifiers);
        var minutesDelta = delta.Y / _surface.HourHeight * 60.0;

        if (_resizing)
        {
            var duration = Math.Round((_originDurationMinutes + minutesDelta) / snap) * snap;
            duration = Math.Clamp(duration, snap, (_surface.EndHour * 60.0) - _originStartMinutes);
            TimelinePanel.SetDurationMinutes(HostPresenter, duration);
            return;
        }

        var start = Math.Round((_originStartMinutes + minutesDelta) / snap) * snap;
        start = Math.Clamp(
            start,
            _surface.StartHour * 60.0,
            (_surface.EndHour * 60.0) - _originDurationMinutes);
        TimelinePanel.SetStartMinutes(HostPresenter, start);

        if (Vm is not { } vm)
        {
            return;
        }

        // Repeating tasks move as a whole series — a day change would be rejected
        // on release, so their preview never leaves the origin column. An occurrence
        // already moved off its series moves on its own, across days as a one-off does.
        _currentColumn = vm.MovesAsSeries ? _originColumn : _surface.ColumnFromX(position.X);
        if (_currentColumn != _originColumn)
        {
            // The block's own subtree clips to its day column, so the cross-day preview
            // renders on the surface overlay instead; hide the source meanwhile.
            Opacity = 0;
            _surface.ShowDragPreview(vm, _currentColumn, start, _originDurationMinutes);
        }
        else
        {
            Opacity = 1;
            _surface.ClearDragPreview();
        }

        // Where a push would put the session this drop would displace (H2), if any.
        _surface.HoverDrop(vm, _currentColumn, TimeFromMinutes(start));
    }

    private void OnPointerReleasedHandler(object? sender, PointerReleasedEventArgs e)
    {
        if (!ReferenceEquals(e.Pointer.Captured, this))
        {
            return;
        }

        // Snapshot and reset the drag state before releasing capture: Capture(null)
        // raises PointerCaptureLost synchronously, and its abort cleanup must see an
        // already-idle gesture instead of reverting the values this release persists.
        var resizing = _resizing;
        var confirmed = _dragConfirmed;
        var column = _currentColumn;
        _moving = _resizing = false;
        _dragConfirmed = false;

        // The tooltips stay off until this release is done with them. A drop that opens the
        // swap-or-push flyout hands them to the surface, which turns them back on when its
        // flyout closes; every other release turns them back on here, once.
        var tipsPausedOn = _tipsPausedOn;
        _tipsPausedOn = null;
        var handedOver = false;
        try
        {
            e.Pointer.Capture(null);
            handedOver = Release(confirmed, resizing, column, e.GetPosition(_surface));
        }
        finally
        {
            if (!handedOver)
            {
                tipsPausedOn?.ClearValue(ToolTip.ServiceEnabledProperty);
            }
        }
    }

    /// <summary>
    /// What a release does, once the gesture is over: a click edits, a resize resizes, and a move
    /// persists exactly the day and time the preview showed last, unless the drop would displace
    /// another session, when the surface's flyout opens instead and the block stays where it was
    /// dropped until it closes. True when that flyout opened.
    /// </summary>
    private bool Release(bool confirmed, bool resizing, int column, Avalonia.Point point)
    {
        if (_surface is null || HostPresenter is null || Vm is null)
        {
            return false;
        }

        if (!confirmed)
        {
            // A press that never crossed the drag threshold is a click:
            // local sessions open the Task editor, everything else just keeps focus.
            Vm.Edit();
            return false;
        }

        if (resizing)
        {
            var duration = TimelinePanel.GetDurationMinutes(HostPresenter);
            var start = TimelinePanel.GetStartMinutes(HostPresenter);
            Vm.ResizeTo(TimeFromMinutes(start + duration));
            return false;
        }

        var date = _surface.DateForColumn(column);
        var time = TimeFromMinutes(TimelinePanel.GetStartMinutes(HostPresenter));

        // Released where the session already is (its date and its snapped start), the drag moved
        // nothing, so it asks nothing: today's path, even when the session already overlapped
        // another (the controller's ruling on N1).
        var movedSomewhere = date != Vm.Date || time != Vm.StartTime;
        if (movedSomewhere && _surface.OfferDropResolution(Vm, date, time, point, PutBack))
        {
            return true;
        }

        // Persist exactly the day and time the preview showed last.
        Opacity = 1;
        _surface.ClearDragPreview();
        _surface.ClearDisplacedGhost();
        Vm.MoveTo(date, time);
        return false;
    }

    /// <summary>
    /// The drop's flyout closed: the block goes back where it is stored. After Cancel nothing was
    /// written; after a choice the reload has already rebuilt the grid without this view.
    /// </summary>
    private void PutBack()
    {
        if (HostPresenter is { } presenter)
        {
            presenter.ClearValue(TimelinePanel.StartMinutesProperty);
            presenter.ClearValue(TimelinePanel.DurationMinutesProperty);
        }

        Opacity = 1;
    }

    /// <summary>
    /// Losing pointer capture mid-drag (window deactivation, capture theft) aborts the
    /// gesture: every temporary preview value reverts and nothing is persisted.
    /// </summary>
    private void OnPointerCaptureLostHandler(object? sender, PointerCaptureLostEventArgs e)
    {
        ResumeToolTips();
        if (!_moving && !_resizing)
        {
            return;
        }

        if (_dragConfirmed && HostPresenter is not null)
        {
            // Clearing the local values restores the style-bound view-model position.
            HostPresenter.ClearValue(TimelinePanel.StartMinutesProperty);
            HostPresenter.ClearValue(TimelinePanel.DurationMinutesProperty);
        }

        Opacity = 1;
        _surface?.ClearDragPreview();
        _surface?.ClearDisplacedGhost();
        _moving = _resizing = false;
        _dragConfirmed = false;
    }

    /// <summary>Switches every block's tooltip off on this surface until the gesture ends (see <see cref="_tipsPausedOn"/>).</summary>
    private void PauseToolTips(TimelineSurfaceView surface)
    {
        ToolTip.SetServiceEnabled(surface, false);
        _tipsPausedOn = surface;
    }

    /// <summary>Gives the surface its tooltips back; does nothing if this block did not take them.</summary>
    private void ResumeToolTips()
    {
        _tipsPausedOn?.ClearValue(ToolTip.ServiceEnabledProperty);
        _tipsPausedOn = null;
    }

    private void OnKeyDownHandler(object? sender, KeyEventArgs e)
    {
        // A view a reload discarded acts on nothing. In the app a key can still be raised on the
        // dragged block's old view once the drop's popup window has closed (H2b N1), but the reload
        // has cleared that view's view model by then, so the Vm check alone already silences it.
        // The attachment check is hardening for a detached view that keeps its own view model,
        // which in the app is only the drag preview's clone, and that takes no input.
        if (Vm is null || this.IsAttachedToVisualTree() is false)
        {
            return;
        }

        var step = Snap(e.KeyModifiers);
        var surface = _surface ?? this.FindAncestorOfType<TimelineSurfaceView>();
        switch (e.Key)
        {
            case Key.Up when Vm.CanMove && !e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                surface?.RememberFocus(Vm);
                Vm.Nudge(-step);
                e.Handled = true;
                return;
            case Key.Down when Vm.CanMove && !e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                surface?.RememberFocus(Vm);
                Vm.Nudge(step);
                e.Handled = true;
                return;
            case Key.Up when Vm.CanResize && e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                surface?.RememberFocus(Vm);
                Vm.ResizeBy(-step);
                e.Handled = true;
                return;
            case Key.Down when Vm.CanResize && e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                surface?.RememberFocus(Vm);
                Vm.ResizeBy(step);
                e.Handled = true;
                return;
            case Key.Left when Vm.CanMove:
                surface?.RememberFocus(Vm);
                Vm.NudgeDays(-1);
                e.Handled = true;
                return;
            case Key.Right when Vm.CanMove:
                surface?.RememberFocus(Vm);
                Vm.NudgeDays(1);
                e.Handled = true;
                return;
            case Key.Delete when Vm.CanDelete:
                // Dispatches by kind; external synced events never reach here.
                Vm.UnscheduleCommand.Execute(null);
                e.Handled = true;
                return;
            case Key.Enter or Key.Space:
                // Done belongs to the checkbox, so the keyboard presses the checkbox:
                // pointing Enter at the outcome flyout instead led with "Needs more
                // time", and Enter-Enter on a session recorded that rather than
                // finishing it. Keyboard and mouse now do the same thing.
                //
                // An already-done session is the exception the comment below has always
                // described: its checkbox would UNDO, which is not what a stray Enter on
                // a finished block should mean, so it keeps falling through to the
                // editor - reopening stays a deliberate click or a Tab into the block.
                if (Vm.ShowCompletionControl && !Vm.IsDone)
                {
                    surface?.RememberFocus(Vm);
                    Vm.ToggleSessionDoneCommand.Execute(null);
                    e.Handled = true;
                }

                // A repeating occurrence carries its own circle instead of a checkbox,
                // so ShowCompletionControl is false for it and the branch above never
                // fires - Enter used to open the editor while the equivalent one-off
                // finished. The keyboard presses whichever control the block offers, and
                // the already-done exception above applies here word for word.
                else if (Vm.ShowOccurrenceCompletionControl && !Vm.IsDone)
                {
                    surface?.RememberFocus(Vm);
                    Vm.ToggleOccurrenceDoneCommand.Execute(null);
                    e.Handled = true;
                }

                // The overflow, for a session that has no checkbox to press. As the
                // predicates stand ShowOutcomeAction implies ShowCompletionControl, so
                // while a block offers its overflow the checkbox branch above matches
                // first and this one is never reached; it is here for the day those two
                // come apart. Where the overflow shows, Tab reaches it, which is how
                // Today reaches its own; a narrow or a crowded card hides it, and its
                // outcomes are then on the session's Desk (D, or the context menu's Open
                // desk), as the AXAML's note on the overflow sets out. A done session
                // has no flyout left and falls through to the editor.
                else if (OutcomeButton.IsVisible && OutcomeButton.Flyout is { } outcomeFlyout)
                {
                    outcomeFlyout.ShowAt(OutcomeButton);
                    e.Handled = true;
                }
                else if (ProposalButton.IsVisible && ProposalButton.Flyout is { } proposalFlyout)
                {
                    proposalFlyout.ShowAt(ProposalButton);
                    e.Handled = true;
                }
                else if (Vm.CanEdit)
                {
                    Vm.Edit();
                    e.Handled = true;
                }

                return;
        }
    }

    /// <summary>Closes the hosting flyout after an action.</summary>
    private void OnFlyoutActionClick(object? sender, RoutedEventArgs e)
    {
        // Posted: Button raises Click before it runs its Command, and closing the popup here
        // would detach this content and null the command first. The close lands after it.
        if (sender is Control control
            && control.FindAncestorOfType<FlyoutPresenter>() is { Parent: Popup popup })
        {
            Dispatcher.UIThread.Post(() => popup.IsOpen = false);
        }
    }
}
