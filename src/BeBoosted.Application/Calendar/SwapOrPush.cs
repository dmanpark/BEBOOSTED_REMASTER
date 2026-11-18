using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;

namespace BeBoosted.Application.Calendar;

/// <summary>
/// Names one session on the calendar, which may be one occurrence of a repeating session.
/// <paramref name="OccurrenceDate"/> is that occurrence's original date (where the series puts
/// it, moved or not), or a one-off session's own date.
/// </summary>
public readonly record struct SessionRef(CalendarBlockId Id, DateOnly OccurrenceDate)
{
    /// <summary>The session, or the one occurrence, that <paramref name="occurrence"/> shows.</summary>
    public static SessionRef Of(BlockOccurrence occurrence) => new(occurrence.Block.Id, occurrence.OriginalDate);
}

/// <summary>Where a session, or one occurrence, sits: its date, start and end.</summary>
public readonly record struct SessionPlace(DateOnly Date, TimeOnly StartTime, TimeOnly EndTime)
{
    /// <summary>Its length.</summary>
    public TimeSpan Duration => EndTime - StartTime;
}

/// <summary>
/// A session a drop would overlap that a swap or a push may move: what it is called (the
/// session's own title, else its task's) and where it sits now.
/// </summary>
public sealed record DisplaceableSession(SessionRef Session, string Title, SessionPlace Place);

/// <summary>
/// One session a swap or a push moved, from where to where. <paramref name="IsOccurrence"/>
/// tells an occurrence of a repeating session, which moved through its exception, from a one-off
/// session. <paramref name="HadOutcome"/> is whether it had an outcome (a one-off) or was
/// completed (an occurrence) when it moved. <paramref name="ExceptionBefore"/> is the exception
/// an occurrence had before the move, null when it had none (always null for a one-off): undo
/// puts exactly that back, because a move that lands an occurrence on its series' place removes
/// its exception rather than storing one.
/// </summary>
public sealed record MovedSession(
    SessionRef Session,
    bool IsOccurrence,
    SessionPlace From,
    SessionPlace To,
    bool HadOutcome,
    OccurrenceException? ExceptionBefore);

/// <summary>The session a push created for an Inbox drop, and where it put it.</summary>
public sealed record CreatedSession(CalendarBlockId Id, SessionPlace Place);

/// <summary>
/// One session a push would move: named and called as the overlap query names and calls it
/// (<see cref="DisplaceableSession"/>), where it sits now, and where the push would put it.
/// </summary>
public sealed record PushedSession(SessionRef Session, string Title, SessionPlace From, SessionPlace To);

/// <summary>
/// What a push would do, read without writing anything. <paramref name="Dragged"/> is where
/// the dragged session would sit (for an Inbox drop, the session the push would create), with
/// its own length, its end clamped at 23:59 as a move clamps it.
/// <paramref name="Pushed"/> is every session the push would move, in chain order.
/// <paramref name="Fits"/> is whether every one of them would end by 23:59; when one would
/// not, <paramref name="Pushed"/> stops before it, and the push itself is refused.
/// </summary>
public sealed record PushPreview(SessionPlace Dragged, IReadOnlyList<PushedSession> Pushed, bool Fits);

/// <summary>
/// What one swap or push did, which is everything its undo needs. <paramref name="Moved"/>
/// starts with the dragged session when it was already on the calendar, then the others in
/// the order they moved; <paramref name="Created"/> is the session an Inbox drop created.
/// A one-off's <see cref="MovedSession.Session"/> carries the date it had before the move (the
/// date that names it in <see cref="DisplaceableSession"/>), not the date it has now: after a
/// swap or a push to another day, its own date is <see cref="MovedSession.To"/>'s, so look the
/// session up by its id.
/// </summary>
public sealed record SwapOrPushRecord(IReadOnlyList<MovedSession> Moved, CreatedSession? Created);
