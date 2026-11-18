using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The session ledger's drawer (H3d): the Calendar's one ledger as rows, newest first, each the time
/// its change was recorded and the change's own words, with an Undo. The rows follow the ledger
/// live, whether or not the drawer is open: a change recorded adds a row at the top; a run of key
/// presses that replaces the newest entry updates that row in place; an entry undone, refused as
/// stale, pruned or trimmed past fifty takes its row away. Every other row stays the same row, so
/// what the drawer shows never outlives its entry and focus on a row survives a change to another.
/// </summary>
public sealed partial class LedgerViewModel : ViewModelBase
{
    private readonly CalendarViewModel _calendar;
    private readonly Func<bool> _canUndo;

    /// <param name="calendar">The Calendar whose ledger the rows follow, and whose undo they run.</param>
    /// <param name="shortcutText">The keymap's display form of the ledger's gesture, for the footer.</param>
    /// <param name="canUndo">Ctrl+Z's gate: a row's Undo runs only when Ctrl+Z would.</param>
    internal LedgerViewModel(CalendarViewModel calendar, string shortcutText, Func<bool> canUndo)
    {
        _calendar = calendar;
        _canUndo = canUndo;
        FooterText = $"{shortcutText} toggles this list.";
        calendar.Ledger.Changed += Follow;
        Follow();
    }

    /// <summary>One row per entry on the ledger, newest first.</summary>
    public ObservableCollection<LedgerRowViewModel> Rows { get; } = [];

    /// <summary>Nothing on the ledger: the drawer says so in place of rows.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; } = true;

    /// <summary><c>Ctrl+Shift+L toggles this list.</c>, with the keymap's own key text.</summary>
    public string FooterText { get; }

    /// <summary>Ctrl+Z's gate changed (an editor or a sort opened or closed): every row's Undo re-asks it.</summary>
    internal void RefreshCanUndo()
    {
        foreach (var row in Rows)
        {
            row.UndoCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// Brings the rows in line with the ledger. A row whose entry is still there keeps showing it.
    /// An entry that has no row takes the row of an entry that left from the same place, which is
    /// how a replacement of the newest entry shows: the same row, with the new words and time.
    /// Any other new entry gets a new row.
    /// </summary>
    private void Follow()
    {
        var entries = _calendar.Ledger.Entries;
        var shown = new Dictionary<IUndoEntry, LedgerRowViewModel>(ReferenceEqualityComparer.Instance);
        var left = new Dictionary<int, LedgerRowViewModel>();
        for (var index = 0; index < Rows.Count; index++)
        {
            var row = Rows[index];
            if (_calendar.Ledger.Contains(row.Entry))
            {
                shown[row.Entry] = row;
            }
            else
            {
                left[index] = row;
            }
        }

        var wanted = new List<LedgerRowViewModel>(entries.Count);
        for (var index = 0; index < entries.Count; index++)
        {
            var recorded = entries[index];
            if (shown.TryGetValue(recorded.Entry, out var kept))
            {
                wanted.Add(kept);
            }
            else if (left.Remove(index, out var reused))
            {
                reused.Show(recorded);
                wanted.Add(reused);
            }
            else
            {
                wanted.Add(new LedgerRowViewModel(recorded, _calendar, _canUndo));
            }
        }

        Arrange(wanted);
        IsEmpty = Rows.Count == 0;
    }

    /// <summary>Puts <see cref="Rows"/> in the order of <paramref name="wanted"/>, moving no row that need not move.</summary>
    private void Arrange(List<LedgerRowViewModel> wanted)
    {
        var keep = new HashSet<LedgerRowViewModel>(wanted, ReferenceEqualityComparer.Instance);
        for (var index = Rows.Count - 1; index >= 0; index--)
        {
            if (!keep.Contains(Rows[index]))
            {
                Rows.RemoveAt(index);
            }
        }

        for (var index = 0; index < wanted.Count; index++)
        {
            if (index < Rows.Count && ReferenceEquals(Rows[index], wanted[index]))
            {
                continue;
            }

            var at = Rows.IndexOf(wanted[index]);
            if (at >= 0)
            {
                Rows.Move(at, index);
            }
            else
            {
                Rows.Insert(index, wanted[index]);
            }
        }
    }
}
