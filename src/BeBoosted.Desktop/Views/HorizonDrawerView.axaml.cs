using Avalonia.Controls;
using Avalonia.VisualTree;

namespace BeBoosted.Desktop.Views;

public partial class HorizonDrawerView : UserControl
{
    public HorizonDrawerView()
    {
        InitializeComponent();
    }

    /// <summary>Focuses the first deadline's title; false while none is on screen yet.</summary>
    public bool FocusFirstTitle()
        => this.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => button.Name == "DeadlineTitle" && button.IsEffectivelyVisible)
            ?.Focus() == true;
}
