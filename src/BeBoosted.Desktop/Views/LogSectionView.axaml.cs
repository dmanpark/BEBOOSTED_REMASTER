using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// A Log's summary, its Add entry row and its entries. The row's date opens the app's date picker.
/// A row in edit mode saves each field on Enter or when it loses focus; the shell's Escape saves it and returns it to display.
/// </summary>
public partial class LogSectionView : UserControl
{
    private LogSectionViewModel? _subscribed;

    public LogSectionView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_subscribed is { } old)
            {
                old.EditBegun -= OnEditBegun;
                old.EditKept -= OnEditKept;
            }

            _subscribed = DataContext as LogSectionViewModel;
            if (_subscribed is { } log)
            {
                log.EditBegun += OnEditBegun;
                log.EditKept += OnEditKept;
            }
        };
    }

    /// <summary>The menu's Edit puts keyboard focus in the row's title, once the row has its fields laid out.</summary>
    private void OnEditBegun(LogEntryRowViewModel row) => FocusEditField("EditEntryTitle", row);

    /// <summary>
    /// A refresh from outside the Log rebuilds the rows while a field is being typed in: focus goes
    /// back to the same field of the rebuilt row, which holds what was typed. Raised before the old
    /// rows go, so the field that has focus now is the one to put it back in.
    /// </summary>
    private void OnEditKept(LogEntryRowViewModel row)
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox
            {
                Name: "EditEntryTitle" or "EditEntryResult" or "EditEntryNote",
                DataContext: LogEntryRowViewModel { } focusedRow,
            } focused
            && focusedRow.Id == row.Id
            && focused.Name is { } field)
        {
            FocusEditField(field, row);
        }
    }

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

    // ---- a row in edit mode (F4) ---------------------------------------------------------------

    /// <summary>The field of the row in edit mode that raised the event, or null for any other.</summary>
    private TextBox? EditField(object? sender)
        => sender is TextBox { DataContext: LogEntryRowViewModel row } box && ReferenceEquals(row, Log?.EditingRow)
            ? box
            : null;

    private static bool CommitField(LogSectionViewModel log, string? field) => field switch
    {
        "EditEntryTitle" => log.CommitEditTitle(),
        "EditEntryResult" => log.CommitEditResult(),
        "EditEntryNote" => log.CommitEditNote(),
        _ => true,
    };

    /// <summary>
    /// Enter saves the field and keeps the row in edit mode. Escape is the shell's: it saves what
    /// was typed and returns the row to display (<see cref="ShellViewModel"/>'s Escape step).
    /// </summary>
    private void OnEditKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Log is { } log && EditField(sender) is { } box)
        {
            e.Handled = true;
            CommitKeepingFocus(log, () => CommitField(log, box.Name), box.Name);
        }
    }

    /// <summary>
    /// Leaving a field saves it. The save waits until focus has landed, so a save that rebuilds the
    /// rows can put focus back on the field of the edited row that took it.
    /// </summary>
    private void OnEditLostFocus(object? sender, RoutedEventArgs e)
    {
        if (Log is not { } log || EditField(sender) is not { } box)
        {
            return;
        }

        var field = box.Name;
        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(Log, log) && log.EditingRow is { } row && ReferenceEquals(row, box.DataContext))
            {
                var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as TextBox;
                CommitKeepingFocus(log, () => CommitField(log, field), EditField(focused)?.Name);
            }
        });
    }

    /// <summary>
    /// Runs a save; when it rebuilt the rows and the row is still in edit mode, focus goes back to
    /// <paramref name="field"/> of the rebuilt row once it is laid out.
    /// </summary>
    private void CommitKeepingFocus(LogSectionViewModel log, Func<bool> commit, string? field)
    {
        var before = log.EditingRow;
        commit();
        if (field is null || log.EditingRow is not { } after || ReferenceEquals(before, after))
        {
            return;
        }

        FocusEditField(field, after);
    }

    /// <summary>Focuses <paramref name="field"/> of <paramref name="row"/>'s edit grid once it is laid out, caret at the end.</summary>
    private void FocusEditField(string field, LogEntryRowViewModel row)
        => Dispatcher.UIThread.Post(
            () =>
            {
                var box = this.GetVisualDescendants().OfType<TextBox>()
                    .FirstOrDefault(t => t.Name == field && ReferenceEquals(t.DataContext, row));
                if (box is not null)
                {
                    box.Focus();
                    box.CaretIndex = box.Text?.Length ?? 0;
                }
            },
            DispatcherPriority.Background);

    /// <summary>The edited row's picker opens on the entry's date.</summary>
    private void OnEditDateFlyoutOpening(object? sender, EventArgs e)
    {
        if (Log?.EditingRow is { } row && sender is Flyout { Content: Control content })
        {
            var picker = content as DatePickerPresenter
                ?? content.GetLogicalDescendants().OfType<DatePickerPresenter>().FirstOrDefault();
            if (picker is not null)
            {
                picker.Date = row.PickerDate;
            }
        }
    }

    /// <summary>A picked date saves at once.</summary>
    private void OnEditDateConfirmed(object? sender, EventArgs e)
    {
        if (Log is { } log && sender is DatePickerPresenter picker)
        {
            ProjectsView.CloseFlyout(sender);
            log.SetEditDate(DateOnly.FromDateTime(picker.Date.Date));
        }
    }
}
