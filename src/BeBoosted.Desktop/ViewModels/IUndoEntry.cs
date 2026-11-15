namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// One action the session can take back. The Calendar keeps these on one ledger
/// (<see cref="MutationLedger"/>), newest first, each with when it was recorded; the toast's Undo
/// and Ctrl+Z both undo the newest, whichever kind it is, and any entry can be undone directly.
/// </summary>
public interface IUndoEntry
{
    /// <summary>What the action did, in the words its toast used.</summary>
    string Description { get; }

    /// <summary>
    /// Takes the action back. When it cannot, it changes nothing and throws a
    /// <see cref="Domain.DomainException"/> whose message is the sentence the user reads.
    /// </summary>
    void Undo();
}
