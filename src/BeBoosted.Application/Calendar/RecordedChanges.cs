using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;

namespace BeBoosted.Application.Calendar;

/// <summary>
/// A session one schedule created (an Inbox drop, Today's Schedule flyout, Keep the overlap, the
/// session editor's new session), exactly as it was created. <paramref name="Title"/> is the
/// task's title at the change.
/// </summary>
public sealed record ScheduledSession(string Title, SessionSnapshot Session);

/// <summary>
/// A session one move or resize changed (a one-off, a whole series' time, Today's Change time):
/// as the change found it and as it left it. <paramref name="Title"/> is the task's title at the
/// change.
/// </summary>
public sealed record RescheduledSession(string Title, SessionSnapshot Before, SessionSnapshot After);

/// <summary>
/// One occurrence's skip, move or restore: the exception the occurrence had before and the one
/// the change left, null for none. The occurrence is named by its original date.
/// <paramref name="Title"/> is the task's title at the change.
/// </summary>
public sealed record OccurrenceChange(
    string Title,
    CalendarBlockId BlockId,
    DateOnly OccurrenceDate,
    OccurrenceException? Before,
    OccurrenceException? After);

/// <summary>
/// The rows an outcome writes for one one-off session or one occurrence, at one moment: the
/// one-off's own fields (null for an occurrence), the occurrence's completion (null for a
/// one-off, or none), its ledger row and its handoff note (null for none).
/// </summary>
public sealed record OutcomeRows(
    SessionSnapshot? Session,
    OccurrenceCompletion? Completion,
    SessionOutcomeRecord? LedgerRow,
    SessionNote? Note);

/// <summary>
/// One outcome recorded for a one-off session (Marked done, Didn't happen, Needs more time) or
/// one occurrence marked done: its rows as the outcome found them and as it left them, and for
/// Needs more time the task before and after its estimate changed. <paramref name="Title"/> is
/// the task's title at the change.
/// </summary>
public sealed record RecordedOutcome(
    string Title,
    TaskId TaskId,
    CalendarBlockId BlockId,
    DateOnly OccurrenceDate,
    BlockOutcome Outcome,
    OutcomeRows Before,
    OutcomeRows After,
    TaskSnapshot? TaskBefore,
    TaskSnapshot? TaskAfter);
