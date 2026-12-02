using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Controls;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// A Tracker's items. A press on a row away from its buttons starts a drag once the pointer has
/// moved 5px, as a Horizon line does; dropping the row on another moves it to that row's place.
/// </summary>
public partial class TrackerSectionView : UserControl
{
    private Point _pressPoint;
    private TrackerRowViewModel? _pressedRow;
    private PointerPressedEventArgs? _pressArgs;

    public TrackerSectionView()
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

    private TrackerSectionViewModel? Tracker => DataContext as TrackerSectionViewModel;

    // ---- Add item -------------------------------------------------------------------------

    /// <summary>Enter adds the typed item; the field stays focused for the next one.</summary>
    private void OnAddItemKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Tracker?.TryAddItem();
        }
        else if (e.Key == Key.Escape && Tracker is { } tracker)
        {
            e.Handled = true;
            tracker.NewItemTitle = string.Empty;
        }
    }

    // ---- drag a row -----------------------------------------------------------------------

    private void OnRowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: TrackerRowViewModel row } control
            && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            && e.Source is Visual source
            && source.FindAncestorOfType<Button>(includeSelf: true) is null)
        {
            _pressedRow = row;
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

        if (_pressedRow is not { } row || _pressArgs is not { } pressArgs)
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
        transfer.Add(DataTransferItem.Create(SectionDragData.ItemFormat, SectionDragData.Serialize(row.Id.Value)));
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
        _pressedRow = null;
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
        e.DragEffects = target is { } drop && Tracker is { } tracker && tracker.MoveItem(drop.Moved, drop.Target)
            ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>The dragged row and the row under the pointer, when a drop there would move it.</summary>
    private (TrackerRowViewModel Moved, TrackerRowViewModel Target, Control Row)? DropTarget(DragEventArgs e)
    {
        if (Tracker is not { } tracker
            || !SectionDragData.TryParse(e.DataTransfer.TryGetValue(SectionDragData.ItemFormat), out var id)
            || tracker.FindRow(new SectionItemId(id)) is not { } moved
            || RowOf(e.Source) is not { DataContext: TrackerRowViewModel target } row
            || !tracker.CanMoveItem(moved, target))
        {
            return null;
        }

        return (moved, target, row);
    }

    private static Control? RowOf(object? source)
        => (source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>()
            .FirstOrDefault(control => control.Name == "TrackerRow");

    private void ShowDropTarget(Control? row)
    {
        foreach (var each in Rows())
        {
            each.Classes.Set("dropTarget", ReferenceEquals(each, row));
        }
    }

    private void ClearDropTarget() => ShowDropTarget(null);

    private List<Control> Rows()
        => [.. this.GetVisualDescendants().OfType<Control>().Where(control => control.Name == "TrackerRow")];
}
