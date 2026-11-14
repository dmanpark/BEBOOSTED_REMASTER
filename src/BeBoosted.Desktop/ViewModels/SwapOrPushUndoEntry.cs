using BeBoosted.Application.Calendar;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// A swap or a push chosen on a drop (H2). It keeps what the service did and nothing else: the
/// service's undo re-reads every session first and, when any is gone, resolved since or no longer
/// where the choice left it, changes nothing and refuses with its own sentence.
/// </summary>
internal sealed class SwapOrPushUndoEntry(CalendarService calendar, SwapOrPushRecord record, string description)
    : IUndoEntry
{
    public SwapOrPushRecord Record { get; } = record;

    /// <summary><c>Swapped “a” with “b”</c>, <c>Pushed “title” later</c> or <c>Pushed n sessions later</c>.</summary>
    public string Description { get; } = description;

    public void Undo() => calendar.UndoSwapOrPush(Record);
}
