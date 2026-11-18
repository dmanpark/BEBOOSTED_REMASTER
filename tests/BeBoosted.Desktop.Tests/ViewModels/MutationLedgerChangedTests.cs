using BeBoosted.Application.Abstractions;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// The ledger's change notification (H3d: the drawer's rows follow it live). It is raised once
/// after every change to the list: an entry recorded (the oldest trimmed with it past fifty), the
/// newest replaced by a run of key presses, an entry removed, or several removed at once. A call
/// that changes nothing raises nothing.
/// </summary>
public sealed class MutationLedgerChangedTests
{
    /// <summary>A clock that stands still.</summary>
    private sealed class StillClock : IClock
    {
        public DateTimeOffset Now { get; } = new(2026, 11, 12, 9, 0, 0, TimeSpan.FromHours(-5));

        public DateOnly Today => new(2026, 11, 12);
    }

    /// <summary>An entry that only has its words; nothing here undoes it.</summary>
    private sealed class Words(string description) : IUndoEntry
    {
        public string Description { get; } = description;

        public void Undo()
        {
        }
    }

    [Fact]
    public void EachChange_RaisesChangedOnce_AfterTheListHasChanged()
    {
        var ledger = new MutationLedger(new StillClock());
        var seen = new List<string>();
        ledger.Changed += () => seen.Add(string.Join(",", ledger.Entries.Select(recorded => recorded.Entry.Description)));
        var first = new Words("first");
        var second = new Words("second");
        var joined = new Words("second, joined");

        ledger.Record(first);
        ledger.Record(second);
        Assert.True(ledger.TryReplaceNewest(second, joined));
        Assert.True(ledger.Remove(first));
        ledger.RemoveAll(entry => ReferenceEquals(entry, joined));

        Assert.Equal(["first", "second,first", "second, joined,first", "second, joined", ""], seen);
    }

    [Fact]
    public void TheFiftyFirstRecord_RaisesChangedOnce_WithTheOldestAlreadyGone()
    {
        var ledger = new MutationLedger(new StillClock());
        var entries = Enumerable.Range(0, MutationLedger.Capacity + 1).Select(index => new Words($"#{index}")).ToList();
        foreach (var entry in entries.Take(MutationLedger.Capacity))
        {
            ledger.Record(entry);
        }

        var counts = new List<int>();
        ledger.Changed += () => counts.Add(ledger.Entries.Count);

        ledger.Record(entries[^1]);

        Assert.Equal([MutationLedger.Capacity], counts);
        Assert.False(ledger.Contains(entries[0]));
    }

    [Fact]
    public void ACallThatChangesNothing_RaisesNothing()
    {
        var ledger = new MutationLedger(new StillClock());
        var kept = new Words("kept");
        var stranger = new Words("never recorded");
        ledger.Record(kept);
        var raised = 0;
        ledger.Changed += () => raised++;

        Assert.False(ledger.TryReplaceNewest(stranger, new Words("replacement")));
        Assert.False(ledger.Remove(stranger));
        ledger.RemoveAll(entry => ReferenceEquals(entry, stranger));

        Assert.Equal(0, raised);
    }
}
