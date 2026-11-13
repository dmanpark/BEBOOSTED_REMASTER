using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Application.Calendar;

/// <summary>
/// A session's schedule. <paramref name="Title"/> names this one sitting
/// ("Jane Eyre 1-10"); null or blank falls back to the Task's title.
/// </summary>
public sealed record TaskScheduleRequest(
    DateOnly Date, TimeOnly StartTime, TimeOnly EndTime, RecurrenceRule? Recurrence,
    string? Title = null);

/// <summary>
/// The editor's requested completion state, applied atomically with the other fields.
/// <paramref name="OpenedOccurrence"/> is the occurrence the editor was opened for —
/// a repeating schedule completes per occurrence; everything else completes the Task.
/// </summary>
public sealed record TaskCompletionRequest(DateOnly OpenedOccurrence, bool Completed);

/// <summary>
/// The session editor's staged change to the opened occurrence's exception, applied in the
/// same save after everything else. <paramref name="OpenedOccurrence"/> is the occurrence's
/// original date. <paramref name="MoveTo"/> moves it to that date, start and end; null
/// restores it to the schedule. Leaving the exception as it is means sending no request.
/// </summary>
public sealed record OccurrenceExceptionRequest(
    DateOnly OpenedOccurrence, (DateOnly Date, TimeOnly StartTime, TimeOnly EndTime)? MoveTo)
{
    /// <summary>Puts the opened occurrence back where the series puts it.</summary>
    public static OccurrenceExceptionRequest Restore(DateOnly openedOccurrence) => new(openedOccurrence, null);

    /// <summary>Moves the opened occurrence to <paramref name="date"/>, <paramref name="startTime"/> to <paramref name="endTime"/>.</summary>
    public static OccurrenceExceptionRequest Move(
        DateOnly openedOccurrence, DateOnly date, TimeOnly startTime, TimeOnly endTime)
        => new(openedOccurrence, (date, startTime, endTime));
}

/// <summary>The details half of the Task editor: everything except the schedule.</summary>
public sealed record TaskDetailsRequest(
    string Title, ProjectId? ProjectId, DateOnly? Deadline, TimeSpan? EstimatedDuration);

/// <summary>
/// Calendar and task-schedule use cases: the unified Task editor's persistence path,
/// direct scheduling, movement, outcomes, and per-occurrence completion.
/// </summary>
public sealed class CalendarService(
    ICalendarBlockRepository blocks,
    IOccurrenceCompletionRepository completions,
    ICalendarMutations mutations,
    ITaskRepository tasks,
    IClock clock,
    ISessionNoteRepository notes,
    IOccurrenceExceptionRepository exceptions)
{
    // Read only through this field; inside a mutation, exceptions are written through the
    // transaction's own repository, never through this one.
    private readonly IOccurrenceExceptionRepository _exceptions = exceptions;

    /// <summary>Default length for scheduling a task without an estimate.</summary>
    public static readonly TimeSpan DefaultTaskBlockDuration = TimeSpan.FromMinutes(30);

    // ---- The unified Task editor's one persistence path ----

    /// <summary>Creates a Task (optionally scheduled) in one atomic save.</summary>
    public TaskItem CreateTask(TaskDetailsRequest details, TaskScheduleRequest? schedule = null)
    {
        var task = TaskItem.Create(
            details.Title, clock.Now,
            estimatedDuration: details.EstimatedDuration,
            deadline: details.Deadline,
            projectId: details.ProjectId);
        var session = schedule is null ? null : BuildSession(task.Id, schedule);
        mutations.Execute((blockRepo, _, taskRepo) =>
        {
            taskRepo.Add(task);
            if (session is not null)
            {
                blockRepo.Add(session);
            }
        });
        return task;
    }

    /// <summary>
    /// The whole-task editor's save: task fields plus the aggregate completion
    /// transition. Never changes any session's date, time, or recurrence —
    /// aggregate completion may still resolve or reopen one-off siblings'
    /// outcomes, exactly like the task-row checkbox. The editor sends its Completed
    /// box on every save, so the transition applies only when the requested state
    /// differs from the task's state before the save: saving an open task leaves
    /// its Done sessions, their ledger rows, and their handoff notes alone.
    /// </summary>
    public TaskItem UpdateTaskDetails(
        TaskId taskId, TaskDetailsRequest details, TaskCompletionRequest? completion = null)
    {
        var task = RequireTask(taskId);
        var wasCompleted = task.IsCompleted;
        var sessions = blocks.GetForTask(taskId);

        if (string.IsNullOrWhiteSpace(details.Title))
        {
            throw new DomainException("A task needs a title.");
        }

        if (details.EstimatedDuration is { } estimate && estimate <= TimeSpan.Zero)
        {
            throw new DomainException("An estimated duration must be positive.");
        }

        if (completion is { Completed: true } && sessions.Any(s => s.Recurrence is not null))
        {
            throw new DomainException("A repeating task completes per occurrence, not as a whole.");
        }

        var now = clock.Now;
        task.Rename(details.Title, now);
        task.SetEstimatedDuration(details.EstimatedDuration, now);
        task.SetDeadline(details.Deadline, now);
        task.AssignToProject(details.ProjectId, now);

        var transition = completion is { } request && request.Completed != wasCompleted
            ? request
            : null;
        List<CalendarBlock> touched = transition is not null
            ? ApplyAggregateCompletion(task, sessions, transition.Completed, now, out _)
            : [];

        mutations.Execute((blockRepo, _, taskRepo, _, ledger, noteRepo) =>
        {
            taskRepo.Update(task);
            foreach (var session in touched)
            {
                blockRepo.Update(session);
            }

            if (transition is not null)
            {
                PersistAggregateOutcomes(ledger, noteRepo, task, touched, transition.Completed, now);
            }
        });
        return task;
    }

    /// <summary>
    /// The session editor's save: one block's schedule plus the staged occurrence
    /// completion and the staged change to that occurrence's exception, atomically. Task
    /// detail fields are never touched here; the only task effect is conversion
    /// reconciliation (a completed one-off converted to repeating reopens the Task — a
    /// repeating task is never globally complete). A series edit never touches a moved
    /// occurrence, and removes the exceptions of every occurrence it takes away.
    /// </summary>
    public CalendarBlock UpdateSessionSchedule(
        TaskId taskId,
        CalendarBlockId sessionId,
        TaskScheduleRequest schedule,
        TaskCompletionRequest? occurrenceCompletion = null,
        OccurrenceExceptionRequest? occurrenceException = null)
    {
        var task = RequireTask(taskId);
        var session = Require(sessionId);
        if (session.TaskId != taskId)
        {
            throw new DomainException("That session belongs to a different task.");
        }

        if (schedule.EndTime <= schedule.StartTime)
        {
            throw new DomainException("A block must end after it starts.");
        }

        if (occurrenceCompletion is { Completed: true } && schedule.Recurrence is { } recurrence
            && !recurrence.OccursOn(occurrenceCompletion.OpenedOccurrence, schedule.Date))
        {
            throw new DomainException(
                "That occurrence no longer exists after this change — untick Completed or keep its weekday.");
        }

        // A staged move is checked against the schedule being saved, before anything changes.
        if (occurrenceException is { MoveTo: { } target })
        {
            EnsureMoveFits(schedule, occurrenceException.OpenedOccurrence, target.StartTime, target.EndTime);
        }

        var now = clock.Now;
        var previousDate = session.Date;
        var clearedOneOffOutcome = false;
        session.Reschedule(schedule.Date, schedule.StartTime, schedule.EndTime, now);
        session.SetRecurrence(schedule.Recurrence, now);
        session.Retitle(schedule.Title, now);
        var exceptionChange = occurrenceException is null ? null : PlanExceptionChange(session, occurrenceException);
        var completedLength = occurrenceCompletion is { } completion
            ? LengthAfterSave(session, completion.OpenedOccurrence, occurrenceException)
            : session.Duration;

        // Conversion reconciliation: a repeating schedule forbids global completion,
        // and a conversion never completes anything.
        var taskTouched = false;
        if (schedule.Recurrence is not null)
        {
            if (task.IsCompleted)
            {
                task.Reopen(now);
                taskTouched = true;
            }

            if (session.Outcome != BlockOutcome.None)
            {
                session.ClearOutcome(now);
                clearedOneOffOutcome = true;
            }
        }

        mutations.Execute((blockRepo, completionRepo, taskRepo, _, ledger, noteRepo, exceptionRepo) =>
        {
            if (taskTouched)
            {
                taskRepo.Update(task);
            }

            blockRepo.Update(session);
            if (clearedOneOffOutcome)
            {
                ledger.Remove(session.Id, previousDate);
                noteRepo.Remove(session.Id, previousDate);
            }
            else
            {
                MoveOutcomeRowWithBlock(ledger, noteRepo, session, previousDate);
            }

            RemoveObsoleteCompletions(completionRepo, ledger, noteRepo, session);
            RemoveObsoleteExceptions(exceptionRepo, session);
            if (occurrenceCompletion is { } request && session.Recurrence is not null
                && session.OccursOn(request.OpenedOccurrence))
            {
                ApplyOccurrenceCompletion(
                    completionRepo, ledger, noteRepo, task, session,
                    request.OpenedOccurrence, request.Completed, completedLength);
            }

            if (exceptionChange is { } change)
            {
                change(exceptionRepo);
            }
        });
        return session;
    }

    /// <summary>
    /// A staged move needs the saved schedule to repeat and to occur on the opened date, and
    /// it must end after it starts on its one date: ruling 2's checks, in its order, against
    /// the schedule as it will be. The session is local here, or the task check refused it.
    /// </summary>
    private static void EnsureMoveFits(
        TaskScheduleRequest schedule, DateOnly openedOccurrence, TimeOnly start, TimeOnly end)
    {
        if (schedule.Recurrence is not { } recurrence || !recurrence.OccursOn(openedOccurrence, schedule.Date))
        {
            throw new DomainException("That repeating task has no occurrence on that date.");
        }

        if (end <= start)
        {
            throw new DomainException("A block must end after it starts.");
        }
    }

    /// <summary>
    /// The write a staged change makes once the session holds its saved schedule: a restore
    /// removes the opened occurrence's exception; a move stores one, unless it puts the
    /// occurrence exactly where the saved series does, which is a restore.
    /// </summary>
    private static Action<IOccurrenceExceptionRepository> PlanExceptionChange(
        CalendarBlock session, OccurrenceExceptionRequest request)
    {
        if (request.MoveTo is not { } target)
        {
            return exceptionRepo => exceptionRepo.Remove(session.Id, request.OpenedOccurrence);
        }

        var move = OccurrenceException.Move(
            session, request.OpenedOccurrence, target.Date, target.StartTime, target.EndTime);
        return IsWhereTheSeriesPutsIt(session, move)
            ? exceptionRepo => exceptionRepo.Remove(session.Id, request.OpenedOccurrence)
            : exceptionRepo => exceptionRepo.Upsert(move);
    }

    /// <summary>
    /// The length of the opened occurrence once the save is in: a staged move's own length,
    /// the series' for a staged restore, and otherwise whatever the occurrence already has.
    /// </summary>
    private TimeSpan LengthAfterSave(
        CalendarBlock session, DateOnly occurrenceDate, OccurrenceExceptionRequest? change)
    {
        if (change is null || change.OpenedOccurrence != occurrenceDate)
        {
            return OccurrenceLength(session, occurrenceDate);
        }

        return change.MoveTo is { } target ? target.EndTime - target.StartTime : session.Duration;
    }

    /// <summary>A new session for an existing task; the only entry that may create a second repeating schedule.</summary>
    public CalendarBlock AddSession(TaskId taskId, TaskScheduleRequest schedule)
    {
        var task = RequireTask(taskId);
        if (task.IsCompleted)
        {
            throw new DomainException(
                "That task is already complete — reopen it before scheduling more work.");
        }

        if (schedule.EndTime <= schedule.StartTime)
        {
            throw new DomainException("A block must end after it starts.");
        }

        var block = CalendarBlock.CreateTaskSession(
            taskId, schedule.Date, schedule.StartTime, schedule.EndTime, clock.Now,
            schedule.Recurrence, schedule.Title);
        blocks.Add(block);
        return block;
    }

    /// <summary>Removes every session of a task (with completion rows) in one transaction; the task survives.</summary>
    public void UnscheduleAllSessions(TaskId taskId)
    {
        _ = RequireTask(taskId);
        mutations.Execute((blockRepo, completionRepo, _) =>
        {
            foreach (var session in blockRepo.GetForTask(taskId))
            {
                RemoveSession(blockRepo, completionRepo, session);
            }
        });
    }

    /// <summary>
    /// Deletes a Task with its schedule sessions, their completion records, and every
    /// planning-proposal block that references it — one transaction, so a failure
    /// leaves the whole aggregate (proposals included) exactly as it was. Drafts left
    /// with nothing pending are normalized rather than surviving as empty drafts.
    /// </summary>
    public void DeleteTask(TaskId taskId)
    {
        _ = RequireTask(taskId);
        var now = clock.Now;
        mutations.Execute((blockRepo, completionRepo, taskRepo, proposalRepo) =>
        {
            foreach (var session in blockRepo.GetForTask(taskId))
            {
                RemoveSession(blockRepo, completionRepo, session);
            }

            foreach (var proposal in proposalRepo.GetAll())
            {
                if (proposal.PruneBlocksForTask(taskId, now))
                {
                    proposalRepo.Save(proposal);
                }
            }

            taskRepo.Delete(taskId);
        });
    }

    private CalendarBlock BuildSession(TaskId taskId, TaskScheduleRequest schedule)
        => CalendarBlock.CreateTaskSession(
            taskId, schedule.Date, schedule.StartTime, schedule.EndTime, clock.Now,
            schedule.Recurrence, schedule.Title);

    private static void RemoveSession(
        ICalendarBlockRepository blockRepo,
        IOccurrenceCompletionRepository completionRepo,
        CalendarBlock session)
    {
        foreach (var completion in completionRepo.GetForBlock(session.Id))
        {
            completionRepo.Remove(session.Id, completion.OccurrenceDate);
        }

        blockRepo.Delete(session.Id);
    }

    /// <summary>
    /// No completion row may outlive its occurrence after a schedule edit, and neither
    /// may that occurrence's ledger row or handoff note.
    /// </summary>
    private static void RemoveObsoleteCompletions(
        IOccurrenceCompletionRepository completionRepo,
        ISessionOutcomeLedger ledger,
        ISessionNoteRepository noteRepo,
        CalendarBlock session)
    {
        foreach (var completion in completionRepo.GetForBlock(session.Id))
        {
            if (session.Recurrence is null || !session.OccursOn(completion.OccurrenceDate))
            {
                completionRepo.Remove(session.Id, completion.OccurrenceDate);
                ledger.Remove(session.Id, completion.OccurrenceDate);
                noteRepo.Remove(session.Id, completion.OccurrenceDate);
            }
        }
    }

    /// <summary>
    /// Nor may a skipped or moved occurrence's exception: a series edit that takes away the
    /// weekday of an exception's original date, or turns Repeats off, deletes it.
    /// </summary>
    private static void RemoveObsoleteExceptions(
        IOccurrenceExceptionRepository exceptionRepo, CalendarBlock session)
    {
        foreach (var exception in exceptionRepo.GetForBlock(session.Id))
        {
            if (session.Recurrence is null || !session.OccursOn(exception.OccurrenceDate))
            {
                exceptionRepo.Remove(session.Id, exception.OccurrenceDate);
            }
        }
    }

    private void ApplyOccurrenceCompletion(
        IOccurrenceCompletionRepository completionRepo,
        ISessionOutcomeLedger ledger,
        ISessionNoteRepository noteRepo,
        TaskItem task,
        CalendarBlock session,
        DateOnly occurrenceDate,
        bool completed,
        TimeSpan plannedLength)
    {
        var existing = completionRepo.Get(session.Id, occurrenceDate);
        if (completed && existing is null)
        {
            completionRepo.Add(OccurrenceCompletion.Create(session, occurrenceDate, clock.Now));
            ledger.Upsert(BuildOutcomeRecord(
                session, task, occurrenceDate, BlockOutcome.Done, null, clock.Now, plannedLength));
        }
        else if (!completed && existing is not null)
        {
            completionRepo.Remove(session.Id, occurrenceDate);
            ledger.Remove(session.Id, occurrenceDate);
            noteRepo.Remove(session.Id, occurrenceDate);
        }
    }

    // ---- Task-level completion (the product's one authoritative path) ----

    /// <summary>
    /// The product's one authoritative task-completion path (Inbox, Daily, and
    /// Project rows): completes the Task and resolves every still-pending one-off
    /// session as Done in the same transaction, ledgering only the sessions that have
    /// already ended. Sessions resolved another way keep their history; repeating
    /// tasks complete per occurrence, never here. Returns false when the task was
    /// already complete (a quiet no-op).
    /// </summary>
    public bool CompleteTask(TaskId taskId) => SetTaskCompletion(taskId, completed: true);

    /// <summary>Reopens a Task, clearing every matching Done session outcome atomically.</summary>
    public bool ReopenTask(TaskId taskId) => SetTaskCompletion(taskId, completed: false);

    private bool SetTaskCompletion(TaskId taskId, bool completed)
    {
        var task = RequireTask(taskId);
        var sessions = blocks.GetForTask(taskId);

        // Completing while any series repeats is forbidden; reopening is always
        // allowed so a corrupted globally-completed repeating Task can recover.
        if (completed && sessions.Any(s => s.Recurrence is not null))
        {
            throw new DomainException("A repeating task completes per occurrence, not as a whole.");
        }

        var now = clock.Now;
        var touched = ApplyAggregateCompletion(task, sessions, completed, now, out var taskChanged);

        // "Already there" is an aggregate statement: only when neither the Task nor
        // any one-off session needs a change is the request a quiet no-op.
        if (!taskChanged && touched.Count == 0)
        {
            return false;
        }

        mutations.Execute((blockRepo, _, taskRepo, _, ledger, noteRepo) =>
        {
            taskRepo.Update(task);
            foreach (var session in touched)
            {
                blockRepo.Update(session);
            }

            PersistAggregateOutcomes(ledger, noteRepo, task, touched, completed, now);
        });
        return true;
    }

    /// <summary>
    /// The one aggregate completion transition: completing resolves every pending
    /// one-off session as Done; reopening clears every Done outcome. Sessions
    /// resolved another way — and repeating series — keep their state. Callers
    /// enforce the repeating-forbids-completion rule and persist the returned
    /// sessions inside their own single transaction.
    /// </summary>
    private static List<CalendarBlock> ApplyAggregateCompletion(
        TaskItem task,
        IEnumerable<CalendarBlock> sessions,
        bool completed,
        DateTimeOffset now,
        out bool taskChanged)
    {
        taskChanged = task.IsCompleted != completed;
        var touched = new List<CalendarBlock>();
        if (completed)
        {
            task.Complete(now);
            foreach (var session in sessions)
            {
                if (session is { Recurrence: null, Outcome: BlockOutcome.None })
                {
                    session.RecordOutcome(BlockOutcome.Done, now);
                    touched.Add(session);
                }
            }
        }
        else
        {
            task.Reopen(now);
            foreach (var session in sessions)
            {
                if (session is { Recurrence: null, Outcome: BlockOutcome.Done })
                {
                    session.ClearOutcome(now);
                    touched.Add(session);
                }
            }
        }

        return touched;
    }

    /// <summary>
    /// The ledger half of the aggregate transition. Completing ledgers only the sessions
    /// that have already ended: one still ahead is resolved Done on the block, but it has
    /// not run, so it is no evidence of how long work takes. Reopening removes whatever
    /// rows exist, and the handoff notes of the sessions it reopens with them.
    /// </summary>
    private static void PersistAggregateOutcomes(
        ISessionOutcomeLedger ledger,
        ISessionNoteRepository noteRepo,
        TaskItem task,
        IEnumerable<CalendarBlock> sessions,
        bool completed,
        DateTimeOffset now)
    {
        foreach (var session in sessions)
        {
            if (!completed)
            {
                ledger.Remove(session.Id, session.Date);
                noteRepo.Remove(session.Id, session.Date);
            }
            else if (HasEnded(session, now))
            {
                ledger.Upsert(BuildOutcomeRecord(
                    session, task, session.Date, BlockOutcome.Done, null, now));
            }
        }
    }

    /// <summary>
    /// Whether a session's date and end time, in local wall-clock time, are at or before
    /// <paramref name="now"/> — the comparison <see cref="GetBlocksNeedingOutcome"/> makes.
    /// </summary>
    private static bool HasEnded(CalendarBlock session, DateTimeOffset now)
    {
        var local = now.LocalDateTime;
        var today = DateOnly.FromDateTime(local);
        return session.Date < today
            || (session.Date == today && session.EndTime <= TimeOnly.FromDateTime(local));
    }

    /// <summary>
    /// One ledger row. Its planned minutes are <paramref name="plannedLength"/> when given (a
    /// repeating occurrence's own length, so a moved one counts what it was moved to) and the
    /// block's length otherwise.
    /// </summary>
    private static SessionOutcomeRecord BuildOutcomeRecord(
        CalendarBlock block,
        TaskItem task,
        DateOnly occurrenceDate,
        BlockOutcome outcome,
        int? remainingMinutes,
        DateTimeOffset recordedAt,
        TimeSpan? plannedLength = null)
        => new(
            block.Id,
            occurrenceDate,
            task.Id,
            task.ProjectId,
            outcome,
            checked((int)(plannedLength ?? block.Duration).TotalMinutes),
            remainingMinutes,
            recordedAt);

    // ---- Per-occurrence completion (repeating sessions) ----

    /// <summary>
    /// Checks off one occurrence of a repeating task session. Returns false when the
    /// occurrence was already complete (a quiet no-op, so callers announce no change).
    /// </summary>
    public bool CompleteOccurrence(CalendarBlockId id, DateOnly occurrenceDate)
        => CompleteOccurrenceWithNote(id, occurrenceDate, handoffNote: null);

    /// <summary>
    /// Checks off one occurrence and writes its handoff note in the same transaction.
    /// An occurrence that is already complete stays a quiet no-op: nothing is written,
    /// the note included.
    /// </summary>
    private bool CompleteOccurrenceWithNote(
        CalendarBlockId id, DateOnly occurrenceDate, string? handoffNote)
    {
        var block = Require(id);
        block.EnsureOccurrenceCompletable(occurrenceDate);
        if (completions.Get(id, occurrenceDate) is not null)
        {
            return false;
        }

        var task = RequireTask(
            block.TaskId ?? throw new DomainException("That session's task no longer exists."));
        var now = clock.Now;
        var completion = OccurrenceCompletion.Create(block, occurrenceDate, now);
        var outcome = BuildOutcomeRecord(
            block, task, occurrenceDate, BlockOutcome.Done, null, now,
            OccurrenceLength(block, occurrenceDate));
        var note = BuildHandoffNote(id, occurrenceDate, handoffNote, now);
        mutations.Execute((_, completionRepo, _, _, ledger, noteRepo) =>
        {
            completionRepo.Add(completion);
            ledger.Upsert(outcome);
            if (note is not null)
            {
                noteRepo.Upsert(note);
            }
        });
        return true;
    }

    /// <summary>Reopens a checked-off occurrence. Returns false when it was not complete.</summary>
    public bool ReopenOccurrence(CalendarBlockId id, DateOnly occurrenceDate)
    {
        var block = Require(id);
        block.EnsureOccurrenceCompletable(occurrenceDate);
        if (completions.Get(id, occurrenceDate) is null)
        {
            return false;
        }

        mutations.Execute((_, completionRepo, _, _, ledger, noteRepo) =>
        {
            completionRepo.Remove(id, occurrenceDate);
            ledger.Remove(id, occurrenceDate);
            noteRepo.Remove(id, occurrenceDate);
        });
        return true;
    }

    /// <summary>
    /// Applies a requested completion state; returns whether anything changed. Completing
    /// writes <paramref name="handoffNote"/> with the completion (blank writes nothing);
    /// reopening ignores it.
    /// </summary>
    public bool SetOccurrenceCompletion(
        CalendarBlockId id, DateOnly occurrenceDate, bool completed, string? handoffNote = null)
        => completed
            ? CompleteOccurrenceWithNote(id, occurrenceDate, handoffNote)
            : ReopenOccurrence(id, occurrenceDate);

    public bool IsOccurrenceCompleted(CalendarBlockId id, DateOnly occurrenceDate)
        => completions.Get(id, occurrenceDate) is not null;

    // ---- One occurrence skipped, moved, or restored (repeating sessions) ----
    // An occurrence is always named by its original date. The series itself never changes,
    // and the occurrence's completion, ledger row, and note stay keyed where they are.

    /// <summary>Skips one occurrence. Returns false when it was skipped already.</summary>
    public bool SkipOccurrence(CalendarBlockId id, DateOnly occurrenceDate)
    {
        var block = Require(id);
        var skip = OccurrenceException.Skip(block, occurrenceDate);
        if (_exceptions.Get(id, occurrenceDate) == skip)
        {
            return false;
        }

        mutations.Execute((_, _, _, _, _, _, exceptionRepo) => exceptionRepo.Upsert(skip));
        return true;
    }

    /// <summary>
    /// Moves one occurrence to <paramref name="newDate"/>, <paramref name="start"/> to
    /// <paramref name="end"/>. A move to where the series puts it is a restore. Returns false
    /// when the occurrence is already there.
    /// </summary>
    public bool MoveOccurrence(
        CalendarBlockId id, DateOnly occurrenceDate, DateOnly newDate, TimeOnly start, TimeOnly end)
    {
        var block = Require(id);
        var move = OccurrenceException.Move(block, occurrenceDate, newDate, start, end);
        var existing = _exceptions.Get(id, occurrenceDate);
        if (IsWhereTheSeriesPutsIt(block, move))
        {
            return RemoveException(id, occurrenceDate, existing);
        }

        if (existing == move)
        {
            return false;
        }

        mutations.Execute((_, _, _, _, _, _, exceptionRepo) => exceptionRepo.Upsert(move));
        return true;
    }

    /// <summary>Puts one occurrence back where the series puts it. Returns false when it was there already.</summary>
    public bool RestoreOccurrence(CalendarBlockId id, DateOnly occurrenceDate)
    {
        var block = Require(id);
        OccurrenceException.EnsureOccurrence(block, occurrenceDate);
        return RemoveException(id, occurrenceDate, _exceptions.Get(id, occurrenceDate));
    }

    /// <summary>
    /// The exception of one occurrence, named by its original date, while it still applies
    /// to its session; null when there is none.
    /// </summary>
    public OccurrenceException? GetOccurrenceException(CalendarBlockId id, DateOnly occurrenceDate)
        => _exceptions.Get(id, occurrenceDate) is { } exception
            && blocks.GetById(id) is { } block
            && exception.AppliesTo(block)
                ? exception
                : null;

    /// <summary>
    /// The occurrences in [from, to] that <see cref="GetOccurrences"/> leaves out because they
    /// are skipped, at their series date and times; a skip that no longer applies is not one.
    /// </summary>
    public IReadOnlyList<BlockOccurrence> GetSkippedOccurrences(DateOnly from, DateOnly to)
    {
        var completed = CompletedBetween(from, to);
        var sessions = new Dictionary<CalendarBlockId, CalendarBlock?>();
        var skipped = new List<BlockOccurrence>();
        foreach (var exception in _exceptions.GetBetween(from, to))
        {
            if (exception.Kind != OccurrenceExceptionKind.Skip
                || exception.OccurrenceDate < from || exception.OccurrenceDate > to)
            {
                continue;
            }

            if (!sessions.TryGetValue(exception.BlockId, out var block))
            {
                block = blocks.GetById(exception.BlockId);
                sessions[exception.BlockId] = block;
            }

            if (block is not null && exception.AppliesTo(block))
            {
                skipped.Add(new BlockOccurrence(
                    block, exception.OccurrenceDate,
                    completed.Contains((block.Id, exception.OccurrenceDate))));
            }
        }

        return skipped
            .OrderBy(o => o.Date)
            .ThenBy(o => o.StartTime)
            .ToList();
    }

    /// <summary>Removes the occurrence's stored exception; false, writing nothing, when it has none.</summary>
    private bool RemoveException(CalendarBlockId id, DateOnly occurrenceDate, OccurrenceException? existing)
    {
        if (existing is null)
        {
            return false;
        }

        mutations.Execute((_, _, _, _, _, _, exceptionRepo) => exceptionRepo.Remove(id, occurrenceDate));
        return true;
    }

    /// <summary>Whether a move puts the occurrence on its own original date at the series' own times.</summary>
    private static bool IsWhereTheSeriesPutsIt(CalendarBlock block, OccurrenceException move)
        => move.MovedDate == move.OccurrenceDate
            && move.MovedStart == block.StartTime
            && move.MovedEnd == block.EndTime;

    /// <summary>One occurrence's own length: a moved occurrence's, else the series'.</summary>
    private TimeSpan OccurrenceLength(CalendarBlock block, DateOnly occurrenceDate)
        => _exceptions.Get(block.Id, occurrenceDate) is { Kind: OccurrenceExceptionKind.Moved } exception
            && exception.AppliesTo(block)
            && exception.MovedEnd - exception.MovedStart is { } length
                ? length
                : block.Duration;

    /// <summary>
    /// Where one occurrence sits: a moved one at its own date and start, any other at its
    /// original date and the series' start.
    /// </summary>
    private static (DateOnly Date, TimeOnly StartTime) PlaceOf(
        CalendarBlock block, DateOnly occurrenceDate, OccurrenceException? exception)
        => exception is { Kind: OccurrenceExceptionKind.Moved, MovedDate: { } date, MovedStart: { } start }
            && exception.AppliesTo(block)
                ? (date, start)
                : (occurrenceDate, block.StartTime);

    private HashSet<(CalendarBlockId BlockId, DateOnly OccurrenceDate)> CompletedBetween(DateOnly from, DateOnly to)
        => completions.GetBetween(from, to)
            .Select(c => (c.BlockId, c.OccurrenceDate))
            .ToHashSet();

    // ---- Direct scheduling and movement ----

    /// <summary>Removes a session from the calendar (its task stays open).</summary>
    public void UnscheduleSession(CalendarBlockId id)
    {
        var block = Require(id);
        if (block.Kind != BlockKind.TaskSession || block.IsExternal)
        {
            throw new DomainException("External events are never edited by BeBoosted.");
        }

        mutations.Execute((blockRepo, completionRepo, _) =>
            RemoveSession(blockRepo, completionRepo, block));
    }

    /// <summary>Directly schedules a task (drag from the Inbox onto the calendar).</summary>
    public CalendarBlock ScheduleTask(TaskId taskId, DateOnly date, TimeOnly startTime)
    {
        var task = RequireTask(taskId);
        return ScheduleTask(taskId, date, startTime, task.EstimatedDuration ?? DefaultTaskBlockDuration);
    }

    /// <summary>Schedules a task with an explicit duration (manual Schedule flyout).</summary>
    public CalendarBlock ScheduleTask(TaskId taskId, DateOnly date, TimeOnly startTime, TimeSpan duration)
    {
        var task = RequireTask(taskId);

        // Direct scheduling schedules active work; a Done session for a completed
        // Task is only ever added deliberately through the editor's atomic
        // UpdateTask path — never as a silent pending session.
        if (task.IsCompleted)
        {
            throw new DomainException(
                "That task is already complete — reopen it before scheduling more work.");
        }

        if (duration <= TimeSpan.Zero)
        {
            throw new DomainException("A block needs a positive duration.");
        }

        var endTime = ClampEnd(startTime, duration);
        var block = CalendarBlock.CreateTaskSession(taskId, date, startTime, endTime, clock.Now);
        blocks.Add(block);
        return block;
    }

    public CalendarBlock MoveBlock(CalendarBlockId id, DateOnly date, TimeOnly startTime)
    {
        var block = Require(id);
        var previousDate = block.Date;
        var endTime = ClampEnd(startTime, block.Duration);
        block.Reschedule(date, startTime, endTime, clock.Now);
        PersistMove(block, previousDate);
        return block;
    }

    /// <summary>
    /// Reschedules a session's date, start, and duration together — one validated
    /// unit of work with the session's ledger row, so a failure can never leave a
    /// torn half-reschedule.
    /// </summary>
    public CalendarBlock RescheduleSession(
        CalendarBlockId id, DateOnly date, TimeOnly startTime, TimeSpan duration)
    {
        var block = Require(id);
        if (duration <= TimeSpan.Zero)
        {
            throw new DomainException("A block needs a positive duration.");
        }

        var previousDate = block.Date;
        var endTime = ClampEnd(startTime, duration);
        block.Reschedule(date, startTime, endTime, clock.Now);
        PersistMove(block, previousDate);
        return block;
    }

    public CalendarBlock ResizeBlock(CalendarBlockId id, TimeOnly endTime)
    {
        var block = Require(id);
        block.Reschedule(block.Date, block.StartTime, endTime, clock.Now);
        blocks.Update(block);
        return block;
    }

    /// <summary>Writes a moved block, its ledger row, and its handoff note in one transaction.</summary>
    private void PersistMove(CalendarBlock block, DateOnly previousDate)
        => mutations.Execute((blockRepo, _, _, _, ledger, noteRepo) =>
        {
            blockRepo.Update(block);
            MoveOutcomeRowWithBlock(ledger, noteRepo, block, previousDate);
        });

    /// <summary>
    /// A resolved one-off session's ledger row is keyed by the session's date, so it
    /// follows the session to a new date: every row the block has is replaced by one on
    /// its current date. Everything else stays exactly as recorded, planned minutes
    /// included — a resize after the outcome edits history, not the plan, and clearing
    /// and recording again is what re-measures it. The latest recording wins over an
    /// older duplicate. A move never creates a row (a resolved session may have none),
    /// and unresolved or repeating sessions own no such row. The session's handoff note
    /// is keyed the same way and moves with it, as written.
    /// </summary>
    private static void MoveOutcomeRowWithBlock(
        ISessionOutcomeLedger ledger,
        ISessionNoteRepository noteRepo,
        CalendarBlock block,
        DateOnly previousDate)
    {
        if (block.Date == previousDate
            || block is not
            {
                Recurrence: null,
                Outcome: not BlockOutcome.None,
                IsExternal: false,
                TaskId: { } taskId,
            })
        {
            return;
        }

        MoveNoteWithBlock(noteRepo, block);

        var recorded = ledger.GetForTask(taskId)
            .Where(record => record.BlockId == block.Id)
            .OrderByDescending(record => record.RecordedAt)
            .ToList();
        if (recorded.Count == 0)
        {
            return;
        }

        foreach (var record in recorded)
        {
            ledger.Remove(record.BlockId, record.OccurrenceDate);
        }

        ledger.Upsert(recorded[0] with { OccurrenceDate = block.Date });
    }

    /// <summary>
    /// Re-keys a moved one-off session's handoff note to its current date, keeping the
    /// text and when it was written. The latest-written note wins over an older duplicate;
    /// a move never creates a note.
    /// </summary>
    private static void MoveNoteWithBlock(ISessionNoteRepository noteRepo, CalendarBlock block)
    {
        var written = noteRepo.GetForBlock(block.Id)
            .OrderByDescending(note => note.WrittenAt)
            .ToList();
        if (written.Count == 0)
        {
            return;
        }

        foreach (var note in written)
        {
            noteRepo.Remove(note.BlockId, note.OccurrenceDate);
        }

        noteRepo.Upsert(new SessionNote(block.Id, block.Date, written[0].Note, written[0].WrittenAt));
    }

    public CalendarBlock? GetBlock(CalendarBlockId id) => blocks.GetById(id);

    /// <summary>The task's schedule sessions, earliest first.</summary>
    public IReadOnlyList<CalendarBlock> GetSessionsForTask(TaskId taskId)
        => blocks.GetForTask(taskId);

    public TaskItem? GetTask(TaskId taskId) => tasks.GetById(taskId);

    /// <summary>
    /// Records a one-off session outcome and applies its task effect as one atomic
    /// mutation. Done resolves that session alone — the Task stays open and its
    /// sibling sessions stay pending, so a Task with several sessions is finished
    /// one sitting at a time. Needs more time updates the remaining estimate and
    /// sends the task back to the Inbox; Didn't happen leaves the task open for
    /// replanning. A non-blank <paramref name="handoffNote"/> is written for this session
    /// in the same transaction, replacing any it had. Everything validates before
    /// anything persists.
    /// </summary>
    public void RecordOutcome(
        CalendarBlockId id, BlockOutcome outcome, TimeSpan? remaining = null, string? handoffNote = null)
    {
        var block = Require(id);

        // An orphaned local session must fail without changing the block.
        TaskItem? task = null;
        if (block is { IsExternal: false, Kind: BlockKind.TaskSession })
        {
            task = block.TaskId is { } taskId ? tasks.GetById(taskId) : null;
            if (task is null)
            {
                throw new DomainException("That session's task no longer exists.");
            }
        }

        var now = clock.Now;
        block.RecordOutcome(outcome, now); // local one-off validation in the domain
        var outcomeTask = task
            ?? throw new DomainException("That session's task no longer exists.");

        int? remainingMinutes = null;

        switch (outcome)
        {
            case BlockOutcome.Done:
                // A session's Done is local to that session. Whole-task completion
                // stays with CompleteTask / UpdateTaskDetails.
                break;
            case BlockOutcome.NeedsMoreTime:
                var remainingDuration = remaining
                    ?? outcomeTask.EstimatedDuration
                    ?? DefaultTaskBlockDuration;
                outcomeTask.RecordNeedsMoreTime(remainingDuration, now);
                remainingMinutes = checked((int)remainingDuration.TotalMinutes);
                break;
            case BlockOutcome.DidntHappen:
                break;
        }

        var record = BuildOutcomeRecord(
            block, outcomeTask, block.Date, outcome, remainingMinutes, now);
        var note = BuildHandoffNote(block.Id, block.Date, handoffNote, now);
        mutations.Execute((blockRepo, _, taskRepo, _, ledger, noteRepo) =>
        {
            blockRepo.Update(block);
            if (outcome == BlockOutcome.NeedsMoreTime)
            {
                taskRepo.Update(outcomeTask);
            }

            ledger.Upsert(record);
            if (note is not null)
            {
                noteRepo.Upsert(note);
            }
        });
    }

    /// <summary>
    /// The handoff note a resolution writes: none for a blank note (null, empty, or
    /// whitespace), which leaves any stored note untouched; otherwise a validated note,
    /// so an over-length one throws before anything persists.
    /// </summary>
    private static SessionNote? BuildHandoffNote(
        CalendarBlockId blockId, DateOnly occurrenceDate, string? handoffNote, DateTimeOffset writtenAt)
        => string.IsNullOrWhiteSpace(handoffNote)
            ? null
            : new SessionNote(blockId, occurrenceDate, handoffNote, writtenAt);

    /// <summary>
    /// Takes back one session's outcome, leaving its siblings and its Task alone —
    /// the per-session inverse of RecordOutcome. Returns false when the session
    /// carried no outcome, so callers announce nothing.
    /// </summary>
    public bool ClearSessionOutcome(CalendarBlockId id)
    {
        var block = Require(id);
        if (block.Outcome == BlockOutcome.None)
        {
            return false;
        }

        block.ClearOutcome(clock.Now); // rejects external events in the domain
        mutations.Execute((blockRepo, _, _, _, ledger, noteRepo) =>
        {
            blockRepo.Update(block);
            ledger.Remove(block.Id, block.Date);
            noteRepo.Remove(block.Id, block.Date);
        });
        return true;
    }

    /// <summary>
    /// Expands recurring blocks into concrete occurrences for the visible range, with each
    /// occurrence's exception applied: a skipped one is absent, and a moved one sits at its
    /// shown date and its own times whenever that date is in the range, wherever its original
    /// date is. Completion is read by the original date. Sorted by shown date, then start.
    /// </summary>
    public IReadOnlyList<BlockOccurrence> GetOccurrences(DateOnly from, DateOnly to)
    {
        var completed = CompletedBetween(from, to);
        var exceptionsByBlock = _exceptions.GetBetween(from, to).ToLookup(e => e.BlockId);
        var sessions = blocks.GetCandidatesBetween(from, to).ToList();

        // A moved occurrence can sit in the range while its whole series lies outside it.
        var candidates = sessions.Select(block => block.Id).ToHashSet();
        foreach (var moved in exceptionsByBlock)
        {
            if (!candidates.Contains(moved.Key) && blocks.GetById(moved.Key) is { } block)
            {
                sessions.Add(block);
            }
        }

        var occurrences = new List<BlockOccurrence>();
        foreach (var block in sessions)
        {
            foreach (var occurrence in OccurrenceExpansion.Expand(block, exceptionsByBlock[block.Id], from, to))
            {
                var isCompleted = occurrence.OriginalDate >= from && occurrence.OriginalDate <= to
                    ? completed.Contains((block.Id, occurrence.OriginalDate))
                    : completions.Get(block.Id, occurrence.OriginalDate) is not null;
                occurrences.Add(new BlockOccurrence(block, occurrence.Date, isCompleted)
                {
                    OriginalDate = occurrence.OriginalDate,
                    StartTime = occurrence.StartTime,
                    EndTime = occurrence.EndTime,
                    IsMoved = occurrence.IsMoved,
                });
            }
        }

        return occurrences
            .OrderBy(o => o.Date)
            .ThenBy(o => o.StartTime)
            .ToList();
    }

    // ---- Handoff notes ----

    /// <summary>
    /// The handoff waiting for one session or occurrence: the note of the latest earlier
    /// session or occurrence of the same Task. Earlier is calendar time — (date, then start
    /// time) strictly before this one's, where a moved occurrence counts at its shown date and
    /// its own start — never when a note was written, so the asked-for session's own note is
    /// never returned. Only an exact tie on date and start time between two earlier sessions
    /// goes to the note written last. <paramref name="occurrenceDate"/> is the original date.
    /// Null when the block is gone, has no Task, or nothing earlier left a note.
    /// </summary>
    public SessionNote? GetHandoffFor(CalendarBlockId blockId, DateOnly occurrenceDate)
    {
        if (blocks.GetById(blockId) is not { TaskId: { } taskId } block)
        {
            return null;
        }

        // A one-off session has no occurrence of its own to skip or move.
        var exception = block.Recurrence is null ? null : _exceptions.Get(blockId, occurrenceDate);
        var (date, start) = PlaceOf(block, occurrenceDate, exception);
        return LatestEarlierNote(LoadTaskNotes(taskId), date, start);
    }

    /// <summary>
    /// Tasks with a handoff waiting in [from, to]: a task is in the set when any of its
    /// pending occurrences in the range (no outcome, not completed — as
    /// <see cref="GetOccurrences"/> reports them) has a handoff by
    /// <see cref="GetHandoffFor"/>'s rule. Each task's notes are read once per call.
    /// </summary>
    public IReadOnlySet<TaskId> GetTaskIdsWithHandoff(DateOnly from, DateOnly to)
    {
        var withHandoff = new HashSet<TaskId>();
        var notesByTask = new Dictionary<TaskId, IReadOnlyList<TaskNote>>();
        foreach (var occurrence in GetOccurrences(from, to))
        {
            if (occurrence.IsCompleted
                || occurrence.Block is not
                {
                    IsExternal: false,
                    Outcome: BlockOutcome.None,
                    TaskId: { } taskId,
                }
                || withHandoff.Contains(taskId))
            {
                continue;
            }

            if (!notesByTask.TryGetValue(taskId, out var taskNotes))
            {
                taskNotes = LoadTaskNotes(taskId);
                notesByTask[taskId] = taskNotes;
            }

            if (LatestEarlierNote(taskNotes, occurrence.Date, occurrence.StartTime) is not null)
            {
                withHandoff.Add(taskId);
            }
        }

        return withHandoff;
    }

    /// <summary>
    /// A handoff note with where its session or occurrence sits now: the current date and
    /// start time of the session it was written on, or a moved occurrence's own.
    /// </summary>
    private readonly record struct TaskNote(SessionNote Note, DateOnly Date, TimeOnly StartTime);

    /// <summary>
    /// Every note on the task's sessions; the sessions are read only when there is one, and a
    /// repeating session's exceptions only when it has a note.
    /// </summary>
    private IReadOnlyList<TaskNote> LoadTaskNotes(TaskId taskId)
    {
        var taskNotes = notes.GetForTask(taskId);
        if (taskNotes.Count == 0)
        {
            return [];
        }

        var sessions = blocks.GetForTask(taskId).ToDictionary(session => session.Id);
        var exceptionsByOccurrence = taskNotes
            .Select(note => note.BlockId)
            .Distinct()
            .Where(id => sessions.TryGetValue(id, out var session) && session.Recurrence is not null)
            .SelectMany(_exceptions.GetForBlock)
            .ToDictionary(exception => (exception.BlockId, exception.OccurrenceDate));
        var placed = new List<TaskNote>();
        foreach (var note in taskNotes)
        {
            if (sessions.TryGetValue(note.BlockId, out var session))
            {
                var (date, start) = PlaceOf(
                    session, note.OccurrenceDate,
                    exceptionsByOccurrence.GetValueOrDefault((note.BlockId, note.OccurrenceDate)));
                placed.Add(new TaskNote(note, date, start));
            }
        }

        return placed;
    }

    private static SessionNote? LatestEarlierNote(
        IReadOnlyList<TaskNote> taskNotes, DateOnly date, TimeOnly startTime)
        => taskNotes
            .Where(candidate => candidate.Date < date
                || (candidate.Date == date && candidate.StartTime < startTime))
            .OrderByDescending(candidate => candidate.Date)
            .ThenByDescending(candidate => candidate.StartTime)
            .ThenByDescending(candidate => candidate.Note.WrittenAt)
            .Select(candidate => candidate.Note)
            .FirstOrDefault();

    /// <summary>Elapsed one-off sessions that still need an outcome (the quiet review notice).</summary>
    public IReadOnlyList<CalendarBlock> GetBlocksNeedingOutcome()
    {
        var now = clock.Now;
        return blocks.GetElapsedWithoutOutcome(
            DateOnly.FromDateTime(now.LocalDateTime), TimeOnly.FromDateTime(now.LocalDateTime));
    }

    private CalendarBlock Require(CalendarBlockId id)
        => blocks.GetById(id) ?? throw new DomainException($"Calendar block {id} no longer exists.");

    private TaskItem RequireTask(TaskId id)
        => tasks.GetById(id) ?? throw new DomainException($"Task {id} no longer exists.");

    private static TimeOnly ClampEnd(TimeOnly startTime, TimeSpan duration)
    {
        // Blocks never cross midnight; clamp the end to 23:59.
        var minutesToMidnight = (24 * 60) - (int)startTime.ToTimeSpan().TotalMinutes - 1;
        var minutes = Math.Min((int)duration.TotalMinutes, minutesToMidnight);
        if (minutes < 5)
        {
            minutes = Math.Min(5, minutesToMidnight);
        }

        return startTime.AddMinutes(minutes);
    }
}
