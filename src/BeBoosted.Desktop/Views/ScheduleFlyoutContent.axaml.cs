using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Views;

public partial class ScheduleFlyoutContent : UserControl
{
    public ScheduleFlyoutContent()
    {
        InitializeComponent();
        // Escape in the date or start field's open picker closes only the picker and puts
        // focus back on the field; the flyout stays open. The fields and the Escape binding
        // keep the helper alive as long as this content.
        _ = new PickerFields(
            this, this.GetLogicalDescendants().OfType<TemplatedControl>().Where(c => c is DatePicker or TimePicker));
    }

    /// <summary>Success closes the flyout; a domain error keeps it open with the message inline.</summary>
    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ScheduleFlyoutViewModel editor && editor.Confirm())
        {
            CloseHostingFlyout(sender);
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => CloseHostingFlyout(sender);

    private static void CloseHostingFlyout(object? sender)
    {
        if (sender is Control control
            && control.FindAncestorOfType<FlyoutPresenter>() is { Parent: Avalonia.Controls.Primitives.Popup popup })
        {
            popup.IsOpen = false;
        }
    }
}
