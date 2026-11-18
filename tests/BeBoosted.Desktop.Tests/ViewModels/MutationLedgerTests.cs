using BeBoosted.Application.Abstractions;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// The session's one list of undoable changes (H3a), on its own: newest first, fifty at most, and
/// each entry stamped with the clock's time when it was recorded.
/// </summary>
public sealed class MutationLedgerTests
{
    /// <summary>A clock the test moves by hand.</summary>
    private sealed class HandClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;

        public DateOnly Today => DateOnly.FromDateTime(Now.Date);
    }

    /// <summary>An entry that only has its words; nothing here undoes it.</summary>
    private sealed class Words(string description) : IUndoEntry
    {
        public string Description { get; } = description;

        public void Undo()
        {
        }
    }

    private static readonly DateTimeOffset NineAm = new(2026, 11, 12, 9, 0, 0, TimeSpan.FromHours(-5));

    [Fact]
    public void TheFiftyFirstEntry_TrimsTheOldest_AndTheNewestIsFirst()
    {
        var ledger = new MutationLedger(new HandClock(NineAm));
        var entries = Enumerable.Range(1, 51).Select(n => new Words($"Change {n}")).ToList();

        foreach (var entry in entries)
        {
            ledger.Record(entry);
        }

        Assert.Equal(50, ledger.Entries.Count);
        Assert.Same(entries[50], ledger.Entries[0].Entry);
        Assert.Same(entries[50], ledger.Newest);
        Assert.Same(entries[1], ledger.Entries[49].Entry);
        Assert.False(ledger.Contains(entries[0]), "the oldest is still on the ledger");
        Assert.Equal(
            Enumerable.Range(2, 50).Reverse().Select(n => $"Change {n}"),
            ledger.Entries.Select(recorded => recorded.Entry.Description));
    }

    [Fact]
    public void EachRecordedEntry_CarriesTheClocksTime()
    {
        var clock = new HandClock(NineAm);
        var ledger = new MutationLedger(clock);
        var first = new Words("First");
        var second = new Words("Second");

        ledger.Record(first);
        clock.Now = NineAm.AddMinutes(42);
        ledger.Record(second);

        Assert.Equal(
            [new RecordedEntry(second, NineAm.AddMinutes(42)), new RecordedEntry(first, NineAm)],
            ledger.Entries);
    }

    [Fact]
    public void RemovingAnEntry_LeavesTheOthersInOrder_AndTheNextOneBecomesTheNewest()
    {
        var ledger = new MutationLedger(new HandClock(NineAm));
        var older = new Words("Older");
        var middle = new Words("Middle");
        var newest = new Words("Newest");
        ledger.Record(older);
        ledger.Record(middle);
        ledger.Record(newest);

        Assert.True(ledger.Remove(newest));
        Assert.False(ledger.Remove(newest));

        Assert.Same(middle, ledger.Newest);
        Assert.Equal([middle, older], ledger.Entries.Select(recorded => recorded.Entry));
        Assert.False(ledger.Contains(newest));
    }

    [Fact]
    public void AnEmptyLedger_HasNoNewestEntry()
    {
        var ledger = new MutationLedger(new HandClock(NineAm));

        Assert.Null(ledger.Newest);
        Assert.Empty(ledger.Entries);
    }
}
