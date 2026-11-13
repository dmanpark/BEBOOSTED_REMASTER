using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Controls;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Views;

public partial class HorizonDrawerView : UserControl
{
    private Point _linePressPoint;
    private HorizonDeadlineViewModel? _pressedDeadline;
    private PointerPressedEventArgs? _linePressArgs;

    public HorizonDrawerView()
    {
        InitializeComponent();

        // Each week row accepts a drop (DragDrop.AllowDrop in its template). Enter and over share
        // one handler: the drag device raises Enter, not Over, on each new element under the pointer.
        AddHandler(DragDrop.DragEnterEvent, OnDragOver);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ClearGhosts());
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    /// <summary>
    /// Runs the platform's drag loop and returns the effect the drop applied. The headless test
    /// platform has no drag source, so its tests replace this to take the payload, then play the
    /// drag over the window through the window's own drag events.
    /// </summary>
    internal Func<PointerPressedEventArgs, IDataTransfer, DragDropEffects, Task<DragDropEffects>> StartDrag { get; set; }
        = DragDrop.DoDragDropAsync;

    private HorizonViewModel? Horizon => DataContext as HorizonViewModel;

    /// <summary>Focuses the first deadline's title; false while none is on screen yet.</summary>
    public bool FocusFirstTitle()
        => this.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => button.Name == "DeadlineTitle" && button.IsEffectivelyVisible)
            ?.Focus() == true;

    // ---- Drag a deadline to another week ----

    /// <summary>
    /// As on an Inbox row: a press that begins on a button (the title) is a click, and a press
    /// anywhere else on the line starts a drag once the pointer has moved 5px. Only while the
    /// Horizon allows moves (the Calendar section shows); otherwise a press arms nothing.
    /// </summary>
    private void OnLinePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: HorizonDeadlineViewModel deadline } line
            && Horizon is { MovesAllowed: true }
            && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            && e.Source is Visual source
            && source.FindAncestorOfType<Button>(includeSelf: true) is null)
        {
            _pressedDeadline = deadline;
            _linePressPoint = e.GetPosition(this);
            _linePressArgs = e;

            // The line holds the press's capture, so it is the one told when the capture goes: a
            // reload that takes the line out of the tree, or the platform taking the pointer away.
            e.Pointer.Capture(line);
        }
    }

    private async void OnLinePointerMoved(object? sender, PointerEventArgs e)
    {
        // With the left button up, the press's release went somewhere else: nothing stays armed.
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            Disarm();
            return;
        }

        if (_pressedDeadline is not { } deadline || _linePressArgs is not { } pressArgs)
        {
            return;
        }

        var delta = e.GetPosition(this) - _linePressPoint;
        if (Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5)
        {
            return;
        }

        Disarm();
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(DeadlineDragData.Format, DeadlineDragData.Serialize(deadline.TaskId)));
        try
        {
            await StartDrag(pressArgs, transfer, DragDropEffects.Move);
        }
        finally
        {
            // However the drag ended (a drop, a cancel, a release outside the window), no ghost stays.
            ClearGhosts();
        }
    }

    private void OnLinePointerReleased(object? sender, PointerReleasedEventArgs e) => Disarm();

    private void OnLinePointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) => Disarm();

    private void Disarm()
    {
        _pressedDeadline = null;
        _linePressArgs = null;
    }

    // ---- Drop it on a week ----

    /// <summary>
    /// Over a week that would take the drop, that week shows the ghost and the drop effect is a
    /// move. Anywhere else in the Horizon (its own week, a week where the same weekday is before
    /// today, or any other payload) nothing shows and the effect is none.
    /// </summary>
    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var target = DropTarget(e);
        ShowGhost(target);
        e.DragEffects = target is null ? DragDropEffects.None : DragDropEffects.Move;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var target = DropTarget(e);
        ClearGhosts();
        e.DragEffects = target is { } drop && Horizon is { } horizon && horizon.Move(drop.Deadline, drop.Week)
            ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>The deadline a drag carries and the week row under it, when a drop there would move it.</summary>
    private (HorizonDeadlineViewModel Deadline, HorizonWeekViewModel Week, Control Row)? DropTarget(DragEventArgs e)
    {
        if (Horizon is not { } horizon
            || !DeadlineDragData.TryParse(e.DataTransfer.TryGetValue(DeadlineDragData.Format), out var taskId)
            || horizon.FindDeadline(taskId) is not { } deadline
            || WeekRowOf(e.Source) is not { DataContext: HorizonWeekViewModel week } row
            || !horizon.CanMove(deadline, week))
        {
            return null;
        }

        return (deadline, week, row);
    }

    private static Control? WeekRowOf(object? source)
        => (source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>()
            .FirstOrDefault(control => control.Name == "WeekRow");

    /// <summary>Shows the dragged deadline's ghost in the target's row only; hides every other.</summary>
    private void ShowGhost((HorizonDeadlineViewModel Deadline, HorizonWeekViewModel Week, Control Row)? target)
    {
        var shown = target is { } drop
            ? drop.Row.GetVisualDescendants().OfType<HorizonGhostPanel>().FirstOrDefault()
            : null;
        foreach (var ghost in Ghosts().Where(ghost => !ReferenceEquals(ghost, shown)))
        {
            Hide(ghost);
        }

        if (shown is not null && target is { } over)
        {
            shown.DataContext = over.Deadline;
            shown.IsVisible = true;
        }
    }

    private void ClearGhosts()
    {
        foreach (var ghost in Ghosts())
        {
            Hide(ghost);
        }
    }

    private List<HorizonGhostPanel> Ghosts() => [.. this.GetVisualDescendants().OfType<HorizonGhostPanel>()];

    private static void Hide(HorizonGhostPanel ghost)
    {
        ghost.IsVisible = false;
        ghost.DataContext = null;
    }
}
