using BeBoosted.Application.Calendar;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.ViewModels;

// The entries for every change the owner's ruling 6 makes undoable (H3c), one kind per reverse
// the service has. Each keeps what the service handed back at the change and nothing else, and
// its words, written at the change with the title as it was then (ruling 4). Each undo goes
// through the service, which re-reads first and refuses with the owner's stale sentence when the
// thing has changed since, changing nothing.

/// <summary>
/// How a session's place changed, for its entry: a move or a resize, in one gesture (a drag, a
/// drop's choice, a form) or by an arrow key. Presses of one key in a row on one session make one
/// entry (ruling 5).
/// </summary>
internal enum PlaceChange
{
    Move,
    Resize,
    MoveKey,
    ResizeKey,
}

/// <summary>A session one schedule created (an Inbox drop, Keep the overlap, Today's Schedule): undoing it removes it.</summary>
internal sealed class ScheduleUndoEntry(CalendarService calendar, ScheduledSession scheduled, string description)
    : IUndoEntry
{
    public ScheduledSession Scheduled { get; } = scheduled;

    /// <summary><c>Scheduled “Essay” · Mon 9:00 AM</c>.</summary>
    public string Description { get; } = description;

    public void Undo() => calendar.UndoSchedule(Scheduled);
}

/// <summary>
/// A one-off session or a whole series moved or resized (the Week's drag and keys, Today's Change
/// time): undoing it puts every field back as it was. A run of key presses is one entry, from
/// where the first press found the session to where the last left it.
/// </summary>
internal sealed class MoveUndoEntry(CalendarService calendar, RescheduledSession moved, string description)
    : IUndoEntry
{
    public RescheduledSession Moved { get; } = moved;

    /// <summary><c>Moved “Essay” to Thu 4:00 PM</c> or <c>Resized “Essay” to 1 h 30</c>.</summary>
    public string Description { get; } = description;

    public void Undo() => calendar.UndoMove(Moved);
}

/// <summary>
/// One occurrence skipped, restored, moved or resized on its own: undoing it puts back the
/// exception the occurrence had before (or none).
/// </summary>
internal sealed class OccurrenceUndoEntry(CalendarService calendar, OccurrenceChange change, string description)
    : IUndoEntry
{
    public OccurrenceChange Change { get; } = change;

    /// <summary><c>Skipped “Gym” on Tue, Nov 11</c>, <c>Moved “Gym” on Tue, Nov 11 to Wed 7:00 AM</c> and the like.</summary>
    public string Description { get; } = description;

    public void Undo() => calendar.UndoOccurrenceChange(Change);
}

/// <summary>
/// An outcome recorded for a one-off session or one occurrence: undoing it clears the outcome and
/// the note typed with it, and for Needs more time restores the estimate and discards the
/// re-slot draft it made, while that draft is still the active one and untouched.
/// </summary>
internal sealed class OutcomeUndoEntry(
    CalendarService calendar, RecordedOutcome recorded, PlanningProposalId? remainderDraft, string description)
    : IUndoEntry
{
    public RecordedOutcome Recorded { get; } = recorded;

    /// <summary>The re-slot draft Needs more time made, if it made one.</summary>
    public PlanningProposalId? RemainderDraft { get; } = remainderDraft;

    /// <summary><c>Marked “Essay” done</c>, <c>Marked “Essay” needs more time · 40 min left</c> and the like.</summary>
    public string Description { get; } = description;

    public void Undo() => calendar.UndoOutcome(Recorded, RemainderDraft);
}

/// <summary>
/// Sessions taken off a task's calendar (Unschedule, the editors' three removals): undoing it puts
/// them back with everything that was keyed to them.
/// </summary>
internal sealed class RemovalUndoEntry(CalendarService calendar, RemovedSessions removed, string description)
    : IUndoEntry
{
    public RemovedSessions Removed { get; } = removed;

    /// <summary><c>Unscheduled “Essay” · Thu 4:00 PM</c>, <c>Removed a session of “Essay” · Thu 4:00 PM</c> and the like.</summary>
    public string Description { get; } = description;

    public void Undo() => calendar.RestoreSessions(Removed);
}

/// <summary>A deleted task: undoing it puts the task back with its sessions and everything keyed to them.</summary>
internal sealed class DeleteTaskUndoEntry(CalendarService calendar, DeletedTask deleted, string description)
    : IUndoEntry
{
    public DeletedTask Deleted { get; } = deleted;

    /// <summary><c>Deleted “Essay” and 2 sessions</c>, <c>… and 1 session</c> or <c>Deleted “Essay”</c>.</summary>
    public string Description { get; } = description;

    public void Undo() => calendar.RestoreDeletedTask(Deleted);
}
