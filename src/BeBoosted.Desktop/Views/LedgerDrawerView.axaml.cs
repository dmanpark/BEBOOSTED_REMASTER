using Avalonia.Controls;
using Avalonia.VisualTree;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Views;

public partial class LedgerDrawerView : UserControl
{
    public LedgerDrawerView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Focuses the Undo of the row at <paramref name="index"/>, or of the last row when the list is
    /// now shorter; false while the list is empty or that row is not on screen yet.
    /// </summary>
    public bool FocusUndoAt(int index)
    {
        if (DataContext is not LedgerViewModel { Rows: { Count: > 0 } rows })
        {
            return false;
        }

        var row = rows[Math.Clamp(index, 0, rows.Count - 1)];
        return this.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => button.Name == "LedgerRowUndo"
                && ReferenceEquals(button.DataContext, row)
                && button.IsEffectivelyVisible)
            ?.Focus() == true;
    }
}
