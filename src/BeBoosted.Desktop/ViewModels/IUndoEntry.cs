namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// One action the session can take back. The Calendar keeps these on one stack, newest last, and
/// the toast's Undo and Ctrl+Z both undo the newest, whichever kind it is. Slice H's session
/// ledger grows from this stack (more kinds, a drawer and a capacity), not beside it.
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
