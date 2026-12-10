using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Application.Calendar;

/// <summary>
/// One session's stored fields at one moment: a copy, so nothing done to the live session
/// afterwards changes it. Only <see cref="CalendarService"/> takes one, inside the change it
/// describes, and only it reads it back.
/// </summary>
public sealed class SessionSnapshot
{
    private readonly CalendarBlock _block;

    private SessionSnapshot(CalendarBlock block) => _block = block;

    public CalendarBlockId Id => _block.Id;

    public TaskId? TaskId => _block.TaskId;

    public DateOnly Date => _block.Date;

    public TimeOnly StartTime => _block.StartTime;

    public TimeOnly EndTime => _block.EndTime;

    public bool IsRepeating => _block.Recurrence is not null;

    /// <summary>
    /// Whether the session is work still to do: a repeating schedule, or a one-off with no
    /// outcome. A completed task may hold none.
    /// </summary>
    internal bool IsOpenWork => _block.Recurrence is not null || _block.Outcome == BlockOutcome.None;

    internal static SessionSnapshot Of(CalendarBlock block) => new(Copy(block));

    /// <summary>A live session with these fields, to write back.</summary>
    internal CalendarBlock ToBlock() => Copy(_block);

    /// <summary>Whether <paramref name="block"/> has exactly these fields, every one of them.</summary>
    internal bool Matches(CalendarBlock block)
        => block.Id == _block.Id
            && block.TaskId == _block.TaskId
            && block.Title == _block.Title
            && block.Date == _block.Date
            && block.StartTime == _block.StartTime
            && block.EndTime == _block.EndTime
            && block.Kind == _block.Kind
            && SameRecurrence(block.Recurrence, _block.Recurrence)
            && block.Provider == _block.Provider
            && block.ExternalId == _block.ExternalId
            && block.SyncState == _block.SyncState
            && block.Outcome == _block.Outcome
            && block.OutcomeRecordedAt == _block.OutcomeRecordedAt
            && block.CreatedAt == _block.CreatedAt
            && block.ModifiedAt == _block.ModifiedAt;

    internal static bool SameRecurrence(RecurrenceRule? left, RecurrenceRule? right)
        => (left, right) switch
        {
            (null, null) => true,
            ({ } a, { } b) => a.Frequency == b.Frequency
                && a.Interval == b.Interval
                && a.DaysOfWeek.ToHashSet().SetEquals(b.DaysOfWeek),
            _ => false,
        };

    private static CalendarBlock Copy(CalendarBlock block)
        => CalendarBlock.Rehydrate(
            block.Id, block.TaskId, block.Title, block.Date, block.StartTime, block.EndTime, block.Kind,
            block.Recurrence, block.Provider, block.ExternalId, block.SyncState, block.Outcome,
            block.OutcomeRecordedAt, block.CreatedAt, block.ModifiedAt);
}

/// <summary>
/// One task's stored fields at one moment: a copy, as <see cref="SessionSnapshot"/> is of a
/// session. Only <see cref="CalendarService"/> takes one and reads it back.
/// </summary>
public sealed class TaskSnapshot
{
    private readonly TaskItem _task;

    private TaskSnapshot(TaskItem task) => _task = task;

    public TaskId Id => _task.Id;

    public string Title => _task.Title;

    public ProjectId? ProjectId => _task.ProjectId;

    public SectionItemId? SectionItemId => _task.SectionItemId;

    internal static TaskSnapshot Of(TaskItem task) => new(Copy(task, task.ProjectId));

    /// <summary>
    /// A live task with these fields, to write back, its project replaced by <paramref name="projectId"/>.
    /// A different project drops the item, as the task's own move to it would; so does an item
    /// deleted since (<paramref name="itemGone"/>), whose foreign key would otherwise refuse the write.
    /// </summary>
    internal TaskItem ToTask(ProjectId? projectId, bool itemGone = false) => Copy(_task, projectId, itemGone);

    /// <summary>
    /// Whether <paramref name="task"/> has exactly these fields, or has them all but its project
    /// and last-modified time because its project, one in <paramref name="gone"/>, was deleted
    /// since: the app's delete of a project clears it from its tasks and stamps them, which is
    /// no other change to the task.
    /// </summary>
    internal bool MatchesUnlessUnlinkedFrom(TaskItem task, IReadOnlySet<ProjectId> gone)
        => Matches(task, unlinked: false)
            || (_task.ProjectId is { } projectId
                && gone.Contains(projectId)
                && task.ProjectId is null
                && Matches(task, unlinked: true));

    private bool Matches(TaskItem task, bool unlinked)
        => task.Id == _task.Id
            && task.Title == _task.Title
            && task.EstimatedDuration == _task.EstimatedDuration
            && task.OriginalEstimate == _task.OriginalEstimate
            && task.Deadline == _task.Deadline
            && (unlinked || task.ProjectId == _task.ProjectId)
            && task.Constraints == _task.Constraints
            && SessionSnapshot.SameRecurrence(task.Recurrence, _task.Recurrence)
            && task.Origin == _task.Origin
            && task.ProvenanceId == _task.ProvenanceId
            && task.IsCompleted == _task.IsCompleted
            && task.CompletedAt == _task.CompletedAt
            && task.CreatedAt == _task.CreatedAt
            && (unlinked || task.SectionItemId == _task.SectionItemId)
            && (unlinked || task.ModifiedAt == _task.ModifiedAt);

    private static TaskItem Copy(TaskItem task, ProjectId? projectId, bool itemGone = false)
        => TaskItem.Rehydrate(
            task.Id, task.Title, task.EstimatedDuration, task.OriginalEstimate, task.Deadline, projectId,
            task.Constraints, task.Recurrence, task.Origin, task.ProvenanceId, task.IsCompleted, task.CompletedAt,
            task.CreatedAt, task.ModifiedAt, projectId == task.ProjectId && !itemGone ? task.SectionItemId : null);
}

/// <summary>
/// A session removed from the calendar, with every row that was keyed to it when it went:
/// its occurrence completions, occurrence exceptions, ledger rows and handoff notes.
/// </summary>
public sealed record RemovedSession(
    SessionSnapshot Session,
    IReadOnlyList<OccurrenceCompletion> Completions,
    IReadOnlyList<OccurrenceException> Exceptions,
    IReadOnlyList<SessionOutcomeRecord> LedgerRows,
    IReadOnlyList<SessionNote> Notes);

/// <summary>
/// The sessions one removal took off a task's calendar (one session, a repeating schedule, or
/// all of them), which is everything restoring them needs. <paramref name="Title"/> is the
/// task's title at the removal.
/// </summary>
public sealed record RemovedSessions(string Title, IReadOnlyList<RemovedSession> Sessions);

/// <summary>
/// A deleted task with everything the delete removed from the calendar: the task, and each of
/// its sessions with every row keyed to it. Its ranks and comparisons are not here (a delete
/// leaves them in place), and neither are its plan-draft blocks (they are not restored).
/// </summary>
public sealed record DeletedTask(TaskSnapshot Task, IReadOnlyList<RemovedSession> Sessions)
{
    /// <summary>The task's title at the delete.</summary>
    public string Title => Task.Title;
}
