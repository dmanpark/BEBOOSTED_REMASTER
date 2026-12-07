using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Views;

/// <summary>A Log's summary, its Add entry row and its entries. The row's date opens the app's date picker.</summary>
public partial class LogSectionView : UserControl
{
    public LogSectionView() => InitializeComponent();

    private LogSectionViewModel? Log => DataContext as LogSectionViewModel;

    /// <summary>Enter in the title, the result or the note adds the entry; the field keeps focus for the next one. Escape clears the text.</summary>
    private void OnAddEntryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Log?.TryAddEntry();
        }
        else if (e.Key == Key.Escape && Log is { } log)
        {
            e.Handled = true;
            log.NewEntryTitle = string.Empty;
            log.NewEntryResult = string.Empty;
            log.NewEntryNote = string.Empty;
        }
    }

    private void OnAddEntryClick(object? sender, RoutedEventArgs e) => Log?.TryAddEntry();

    /// <summary>The picker opens on the row's date.</summary>
    private void OnEntryDateFlyoutOpening(object? sender, EventArgs e)
    {
        if (Log is { } log && sender is Flyout { Content: Control content })
        {
            var picker = content as DatePickerPresenter
                ?? content.GetLogicalDescendants().OfType<DatePickerPresenter>().FirstOrDefault();
            if (picker is not null)
            {
                picker.Date = log.PickerDate;
            }
        }
    }

    private void OnEntryDateConfirmed(object? sender, EventArgs e)
    {
        if (Log is { } log && sender is DatePickerPresenter picker)
        {
            ProjectsView.CloseFlyout(sender);
            log.SetNewEntryDate(DateOnly.FromDateTime(picker.Date.Date));
        }
    }

    private void OnEntryDateDismissed(object? sender, EventArgs e) => ProjectsView.CloseFlyout(sender);
}
