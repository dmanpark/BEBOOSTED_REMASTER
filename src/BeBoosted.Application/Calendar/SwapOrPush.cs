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
/// What one swap or push did, which is everything its undo needs. <paramref name="Moved"/>
/// starts with the dragged session when it was already on the calendar, then the others in
/// the order they moved; <paramref name="Created"/> is the session an Inbox drop created.
/// </summary>
public sealed record SwapOrPushRecord(IReadOnlyList<MovedSession> Moved, CreatedSession? Created);
