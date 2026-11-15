using BeBoosted.Application.Abstractions;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>One change on the ledger: the entry that takes it back, and when it was recorded.</summary>
internal sealed record RecordedEntry(IUndoEntry Entry, DateTimeOffset RecordedAt);

/// <summary>
/// The session's one list of undoable changes, newest first (H3). The Calendar records every entry
/// here: its toast offers the newest, Ctrl+Z undoes the newest, and an entry can be undone directly
/// wherever it stands. Each entry is stamped with the app's clock when it is recorded. The list
/// keeps the fifty newest; recording a fifty-first lets the oldest fall off. It lives as long as
/// the session and is never stored.
/// </summary>
internal sealed class MutationLedger(IClock clock)
{
    /// <summary>How many entries the ledger keeps.</summary>
    public const int Capacity = 50;

    private readonly List<RecordedEntry> _entries = [];

    /// <summary>Every entry still on the ledger, newest first.</summary>
    public IReadOnlyList<RecordedEntry> Entries => _entries;

    /// <summary>The entry the toast offers and Ctrl+Z undoes; null when the ledger is empty.</summary>
    public IUndoEntry? Newest => _entries.Count == 0 ? null : _entries[0].Entry;

    /// <summary>
    /// Raised once after every change to the list (H3d: the drawer's rows follow it live): an entry
    /// recorded, with the oldest trimmed past fifty; the newest replaced by a run of key presses; an
    /// entry removed, or several at once. A call that changes nothing raises nothing.
    /// </summary>
    public event Action? Changed;

    /// <summary>Puts the entry first, stamped with the clock's time, and drops the oldest past fifty.</summary>
    public void Record(IUndoEntry entry)
    {
        _entries.Insert(0, new RecordedEntry(entry, clock.Now));
        if (_entries.Count > Capacity)
        {
            _entries.RemoveAt(_entries.Count - 1);
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// Puts <paramref name="replacement"/> in the place of <paramref name="newest"/>, stamped with the
    /// clock's time, while <paramref name="newest"/> is still the newest entry (H3c, ruling 5: a run
    /// of key presses on one session is one entry, its time the latest press's). False, changing
    /// nothing, when another entry was recorded since, or <paramref name="newest"/> left the ledger.
    /// </summary>
    public bool TryReplaceNewest(IUndoEntry newest, IUndoEntry replacement)
    {
        if (_entries.Count == 0 || !ReferenceEquals(_entries[0].Entry, newest))
        {
            return false;
        }

        _entries[0] = new RecordedEntry(replacement, clock.Now);
        Changed?.Invoke();
        return true;
    }

    public bool Contains(IUndoEntry entry) => _entries.Exists(recorded => ReferenceEquals(recorded.Entry, entry));

    /// <summary>Takes the entry off the ledger; false when it was not on it.</summary>
    public bool Remove(IUndoEntry entry) => Take(recorded => ReferenceEquals(recorded.Entry, entry)) > 0;

    /// <summary>Takes off every entry that matches, keeping the others in order.</summary>
    public void RemoveAll(Func<IUndoEntry, bool> match) => Take(recorded => match(recorded.Entry));

    private int Take(Predicate<RecordedEntry> match)
    {
        var removed = _entries.RemoveAll(match);
        if (removed > 0)
        {
            Changed?.Invoke();
        }

        return removed;
    }
}
