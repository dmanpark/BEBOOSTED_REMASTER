using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Controls;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// A Sequence's steps. Dragging works as a Tracker's rows do: a press on a row away from its
/// buttons starts a drag once the pointer has moved 5px, and dropping the row on another moves
/// it to that row's place. The payload is the Tracker's item format, read against this section's steps.
/// </summary>
public partial class SequenceSectionView : UserControl
{
    private Point _pressPoint;
    private SequenceStepViewModel? _pressedStep;
    private PointerPressedEventArgs? _pressArgs;

    public SequenceSectionView()
    {
        InitializeComponent();

        // Enter and over share one handler: the drag device raises Enter, not Over, on each new
        // element under the pointer.
        AddHandler(DragDrop.DragEnterEvent, OnDragOver);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ClearDropTarget());
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    /// <summary>
    /// Runs the platform's drag loop. The headless test platform has no drag source, so its tests
    /// replace this to take the payload and play the drag over the window themselves.
    /// </summary>
    internal Func<PointerPressedEventArgs, IDataTransfer, DragDropEffects, Task<DragDropEffects>> StartDrag { get; set; }
        = DragDrop.DoDragDropAsync;

    private SequenceSectionViewModel? Sequence => DataContext as SequenceSectionViewModel;

    // ---- Add step -------------------------------------------------------------------------

    /// <summary>Enter adds the typed step; the field stays focused for the next one. Escape clears it.</summary>
    private void OnAddStepKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Sequence?.TryAddStep();
        }
        else if (e.Key == Key.Escape && Sequence is { } sequence)
        {
            e.Handled = true;
            sequence.NewStepTitle = string.Empty;
        }
    }

    // ---- drag a row -----------------------------------------------------------------------

    private void OnRowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: SequenceStepViewModel step } control
            && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            && e.Source is Visual source
            && source.FindAncestorOfType<Button>(includeSelf: true) is null)
        {
            _pressedStep = step;
            _pressPoint = e.GetPosition(this);
            _pressArgs = e;
            e.Pointer.Capture(control);
        }
    }

    private async void OnRowPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            Disarm();
            return;
        }

        if (_pressedStep is not { } step || _pressArgs is not { } pressArgs)
        {
            return;
        }

        var delta = e.GetPosition(this) - _pressPoint;
        if (Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5)
        {
            return;
        }

        Disarm();
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(SectionDragData.ItemFormat, SectionDragData.Serialize(step.Id.Value)));
        try
        {
            await StartDrag(pressArgs, transfer, DragDropEffects.Move);
        }
        finally
        {
            ClearDropTarget();
        }
    }

    private void OnRowPointerReleased(object? sender, PointerReleasedEventArgs e) => Disarm();

    private void OnRowPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) => Disarm();

    private void Disarm()
    {
        _pressedStep = null;
        _pressArgs = null;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var target = DropTarget(e);
        ShowDropTarget(target?.Row);
        e.DragEffects = target is null ? DragDropEffects.None : DragDropEffects.Move;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var target = DropTarget(e);
        ClearDropTarget();
        e.DragEffects = target is { } drop && Sequence is { } sequence && sequence.MoveStep(drop.Moved, drop.Target)
            ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>The dragged step and the step under the pointer, when a drop there would move it.</summary>
    private (SequenceStepViewModel Moved, SequenceStepViewModel Target, Control Row)? DropTarget(DragEventArgs e)
    {
        if (Sequence is not { } sequence
            || !SectionDragData.TryParse(e.DataTransfer.TryGetValue(SectionDragData.ItemFormat), out var id)
            || sequence.FindStep(new SectionItemId(id)) is not { } moved
            || RowOf(e.Source) is not { DataContext: SequenceStepViewModel target } row
            || !sequence.CanMoveStep(moved, target))
        {
            return null;
        }

        return (moved, target, row);
    }

    private static Control? RowOf(object? source)
        => (source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>()
            .FirstOrDefault(control => control.Name == "SequenceRow");

    private void ShowDropTarget(Control? row)
    {
        foreach (var each in Rows())
        {
            each.Classes.Set("dropTarget", ReferenceEquals(each, row));
        }
    }

    private void ClearDropTarget() => ShowDropTarget(null);

    private List<Control> Rows()
        => [.. this.GetVisualDescendants().OfType<Control>().Where(control => control.Name == "SequenceRow")];
}
