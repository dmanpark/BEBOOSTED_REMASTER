using BeBoosted.Application.Abstractions;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// The ledger's replace of its newest entry (H3c, ruling 5): repeated key presses on one session
/// update one entry instead of adding one per press. The replacement takes the newest entry's
/// place, carries the latest press's time, and happens only while the entry it replaces is still
/// the newest: any other entry recorded in between, or an empty ledger, refuses it.
/// </summary>
public sealed class MutationLedgerReplaceTests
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
    public void ReplacingTheNewest_PutsTheReplacementInItsPlace_WithTheLatestTime()
    {
        var clock = new HandClock(NineAm);
        var ledger = new MutationLedger(clock);
        var older = new Words("Older");
        var first = new Words("First press");
        var latest = new Words("Third press");
        ledger.Record(older);
        ledger.Record(first);
        clock.Now = NineAm.AddMinutes(3);

        Assert.True(ledger.TryReplaceNewest(first, latest));

        Assert.Equal(
            [new RecordedEntry(latest, NineAm.AddMinutes(3)), new RecordedEntry(older, NineAm)],
            ledger.Entries);
        Assert.Same(latest, ledger.Newest);
        Assert.False(ledger.Contains(first), "the replaced entry is still on the ledger");
    }

    [Fact]
    public void AReplace_IsRefused_WhenAnotherEntryWasRecordedSince_AndChangesNothing()
    {
        var ledger = new MutationLedger(new HandClock(NineAm));
        var first = new Words("First press");
        var other = new Words("Another change");
        ledger.Record(first);
        ledger.Record(other);

        Assert.False(ledger.TryReplaceNewest(first, new Words("Second press")));

        Assert.Equal([other, first], ledger.Entries.Select(recorded => recorded.Entry));
    }

    [Fact]
    public void AReplace_IsRefused_OnAnEmptyLedger_AndOnceTheEntryLeftIt()
    {
        var ledger = new MutationLedger(new HandClock(NineAm));
        var first = new Words("First press");

        Assert.False(ledger.TryReplaceNewest(first, new Words("Second press")));
        Assert.Empty(ledger.Entries);

        ledger.Record(first);
        ledger.Remove(first);
        Assert.False(ledger.TryReplaceNewest(first, new Words("Second press")));
        Assert.Empty(ledger.Entries);
    }
}
