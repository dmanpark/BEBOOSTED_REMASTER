using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// One row of the session ledger's drawer: when the change was recorded (the app's clock, as
/// <c>10:42 AM</c>), the entry's own words, and an Undo that undoes that entry, the newest or an
/// older one, by the ledger's one path. The Undo is gated as Ctrl+Z is: off under an editor and
/// the sorts. A row that a run of key presses replaced shows the replacement in place.
/// </summary>
public sealed partial class LedgerRowViewModel : ViewModelBase
{
    private readonly CalendarViewModel _calendar;
    private readonly Func<bool> _canUndo;

    internal LedgerRowViewModel(RecordedEntry recorded, CalendarViewModel calendar, Func<bool> canUndo)
    {
        _calendar = calendar;
        _canUndo = canUndo;
        Entry = recorded.Entry;
        Show(recorded);
    }

    /// <summary>The entry this row shows and undoes.</summary>
    internal IUndoEntry Entry { get; private set; }

    /// <summary>When the change was recorded, in the app's time format.</summary>
    [ObservableProperty]
    public partial string TimeText { get; private set; } = string.Empty;

    /// <summary>The entry's own words, frozen when the change was made; never rebuilt here.</summary>
    [ObservableProperty]
    public partial string Description { get; private set; } = string.Empty;

    /// <summary>Shows <paramref name="recorded"/>: this row's entry, or the one that took its place.</summary>
    internal void Show(RecordedEntry recorded)
    {
        Entry = recorded.Entry;
        TimeText = DailyRowViewModel.FormatTime(TimeOnly.FromDateTime(recorded.RecordedAt.LocalDateTime));
        Description = recorded.Entry.Description;
    }

    private bool CanUndo => _canUndo();

    /// <summary>
    /// Undoes this row's entry. Its row then leaves with the entry (a success, or a refusal that
    /// can never succeed), or stays (a refusal that can clear, or a storage failure), as the ledger
    /// decides. Checked here too, since a command can be run without asking first.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (CanUndo)
        {
            _calendar.UndoEntry(Entry);
        }
    }
}
