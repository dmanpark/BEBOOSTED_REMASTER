using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Projects.Sections;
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

/// <summary>
/// The details half of the Task editor: everything except the schedule. <paramref name="SectionItemId"/>
/// is the item the task links to, or null for none. It has no default: every path that rebuilds
/// a task's details says what becomes of its link, so none drops it by leaving it out.
/// </summary>
public sealed record TaskDetailsRequest(
    string Title, ProjectId? ProjectId, DateOnly? Deadline, TimeSpan? EstimatedDuration, SectionItemId? SectionItemId);

/// <summary>
/// Calendar and task-schedule use cases: the unified Task editor's persistence path,
/// direct scheduling, movement, outcomes, and per-occurrence completion.
/// <paramref name="projects"/> is read only by a restore, to tell a project deleted since; a
/// service without it knows of no project that is gone. <paramref name="sectionItems"/> likewise
/// tells a restore of a task that its linked item was deleted since, so the task comes back
/// unlinked (the link is a foreign key); the DI container always supplies it. With
/// <paramref name="sections"/> it also checks the item a task's details link to: that it still
/// exists, sits in the task's own project, and in a Tracker or a Sequence. A service without
/// either cannot check, so it refuses any save that carries an item; the DI container supplies both.
/// </summary>
public sealed class CalendarService(
    ICalendarBlockRepository blocks,
    IOccurrenceCompletionRepository completions,
    ICalendarMutations mutations,
    ITaskRepository tasks,
    IClock clock,
    ISessionNoteRepository notes,
    IOccurrenceExceptionRepository exceptions,
    IProjectRepository? projects = null,
    ISectionItemRepository? sectionItems = null,
    IProjectSectionRepository? sections = null)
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
        EnsureItemFits(details);
        if (details.SectionItemId is { } itemId)
        {
            task.LinkItem(itemId, clock.Now);
        }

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
        => UpdateTaskDetails(taskId, details, completion, out _);

    /// <summary>
    /// <see cref="UpdateTaskDetails(TaskId, TaskDetailsRequest, TaskCompletionRequest)"/>, also
    /// saying whether it wrote anything. A save that would leave every value as it is stored (the
    /// title as the task stores it, the project, the deadline, the estimate, the item, and the
    /// Completed box as the task already is) writes nothing (H3e): a write would stamp the task, and the entry
    /// before it that matches the task exactly (Needs more time) would turn stale though nothing
    /// changed. It is still checked first, as any save is.
    /// </summary>
    public TaskItem UpdateTaskDetails(
        TaskId taskId, TaskDetailsRequest details, TaskCompletionRequest? completion, out bool changed)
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

        EnsureItemFits(details);

        var transition = completion is { } request && request.Completed != wasCompleted
            ? request
            : null;
        changed = transition is not null || !HasDetails(task, details);
        if (!changed)
        {
            return task;
        }

        var now = clock.Now;
        task.Rename(details.Title, now);
        task.SetEstimatedDuration(details.EstimatedDuration, now);
        task.SetDeadline(details.Deadline, now);
        task.AssignToProject(details.ProjectId, now);
        if (details.SectionItemId is { } linked)
        {
            task.LinkItem(linked, now);
        }
        else
        {
            task.UnlinkItem(now);
        }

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
    /// Whether <paramref name="task"/> already has the details the whole-task editor saves: the
    /// title as the task would store it, the project, the deadline, the estimate and the item. Its first
    /// estimate is not one of them: an estimate the task already holds is not one the user
    /// supplies by saving it again. Worked out on a copy, since a repository may hand back its
    /// live task.
    /// </summary>
    private static bool HasDetails(TaskItem task, TaskDetailsRequest details)
    {
        var renamed = TaskSnapshot.Of(task).ToTask(task.ProjectId);
        renamed.Rename(details.Title, task.ModifiedAt);
        return renamed.Title == task.Title
            && details.ProjectId == task.ProjectId
            && details.Deadline == task.Deadline
            && details.EstimatedDuration == task.EstimatedDuration
            && details.SectionItemId == task.SectionItemId;
    }

    /// <summary>
    /// The item <paramref name="details"/> link to, if any, must still exist, sit in a section of the
    /// task's own project, and that section be a Tracker or a Sequence. Checked after every other
    /// check a save makes, and before it writes, so a refused link leaves the task as it was. A
    /// service without the item and section readers cannot check, so it fails closed: a save that
    /// carries an item is a wiring fault, never written unchecked. (A restore stays lenient.)
    /// </summary>
    private void EnsureItemFits(TaskDetailsRequest details)
    {
        if (details.SectionItemId is not { } itemId)
        {
            return;
        }

        if (sectionItems is null || sections is null)
        {
            throw new InvalidOperationException(
                "This CalendarService was built without the item and section lookups, so it cannot save a task's item.");
        }

        var item = sectionItems.GetById(itemId)
            ?? throw new DomainException("That item no longer exists.");
        var section = sections.GetById(item.SectionId)
            ?? throw new DomainException("That item no longer exists.");
        if (section.ProjectId != details.ProjectId)
        {
            throw new DomainException("A task can link only to an item in its own project.");
        }

        if (section.Kind is not (SectionKind.Tracker or SectionKind.Sequence))
        {
            throw new DomainException("Only a Tracker or a Sequence holds items.");
        }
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
        => UpdateSessionSchedule(taskId, sessionId, schedule, occurrenceCompletion, occurrenceException, out _);

    /// <summary>
    /// <see cref="UpdateSessionSchedule(TaskId, CalendarBlockId, TaskScheduleRequest, TaskCompletionRequest, OccurrenceExceptionRequest)"/>,
    /// also saying whether it wrote anything. A save that would leave every stored value as it is
    /// writes nothing (H3e, <see cref="SavesAsStored"/>): a write would stamp the session, and the
    /// entry before it that matches the session exactly (a schedule, a move, a resize, an outcome)
    /// would turn stale though nothing changed. It is still checked first, as any save is.
    /// </summary>
    public CalendarBlock UpdateSessionSchedule(
        TaskId taskId,
        CalendarBlockId sessionId,
        TaskScheduleRequest schedule,
        TaskCompletionRequest? occurrenceCompletion,
        OccurrenceExceptionRequest? occurrenceException,
        out bool changed)
    {
        var task = RequireTask(taskId);
        var session = Require(sessionId);
        if (session.TaskId != taskId)
        {
            throw new DomainException("That session belongs to a different task.");
        }

        if (schedule.EndTime <= schedule.StartTime)
        {
            throw new DomainException("A session must end after it starts.");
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

        changed = !SavesAsStored(task, session, schedule, occurrenceCompletion, occurrenceException);
        if (!changed)
        {
            return session;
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
    /// Whether the session editor's save would leave every stored value as it is: the session's
    /// fields as the domain would write them; the task and the session as a repeating schedule's
    /// reconciliation would leave them; no completion or exception on a date the schedule does
    /// not have; and the opened occurrence's completion and exception as the save would leave
    /// them. The session's own writes are tried on a copy, stamped with the time it already has,
    /// since a repository may hand back its live session.
    /// </summary>
    private bool SavesAsStored(
        TaskItem task,
        CalendarBlock session,
        TaskScheduleRequest schedule,
        TaskCompletionRequest? occurrenceCompletion,
        OccurrenceExceptionRequest? occurrenceException)
    {
        var stored = SessionSnapshot.Of(session);
        var saved = stored.ToBlock();
        saved.Reschedule(schedule.Date, schedule.StartTime, schedule.EndTime, session.ModifiedAt);
        saved.SetRecurrence(schedule.Recurrence, session.ModifiedAt);
        saved.Retitle(schedule.Title, session.ModifiedAt);
        if (!stored.Matches(saved))
        {
            return false;
        }

        // From here the stored session has the schedule being saved.
        if (session.Recurrence is not null && (task.IsCompleted || session.Outcome != BlockOutcome.None))
        {
            return false;
        }

        if (completions.GetForBlock(session.Id).Any(row => Outlived(session, row.OccurrenceDate))
            || _exceptions.GetForBlock(session.Id).Any(row => Outlived(session, row.OccurrenceDate)))
        {
            return false;
        }

        if (occurrenceCompletion is { } request
            && session.Recurrence is not null
            && session.OccursOn(request.OpenedOccurrence))
        {
            var completed = completions.Get(session.Id, request.OpenedOccurrence) is not null;
            if (completed != request.Completed)
            {
                return false;
            }
        }

        return occurrenceException is not { } staged
            || ExceptionAfterSave(session, staged) == _exceptions.Get(session.Id, staged.OpenedOccurrence);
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
            throw new DomainException("A session must end after it starts.");
        }
    }

    /// <summary>
    /// The write a staged change makes once the session holds its saved schedule: a restore
    /// removes the opened occurrence's exception; a move stores one, unless it puts the
    /// occurrence exactly where the saved series does, which is a restore.
    /// </summary>
    private static Action<IOccurrenceExceptionRepository> PlanExceptionChange(
        CalendarBlock session, OccurrenceExceptionRequest request)
        => ExceptionAfterSave(session, request) is { } move
            ? exceptionRepo => exceptionRepo.Upsert(move)
            : exceptionRepo => exceptionRepo.Remove(session.Id, request.OpenedOccurrence);

    /// <summary>
    /// The opened occurrence's exception once a staged change is saved with the session as it
    /// will be: none for a restore, or for a move to where the series puts it; else the move.
    /// </summary>
    private static OccurrenceException? ExceptionAfterSave(CalendarBlock session, OccurrenceExceptionRequest request)
    {
        if (request.MoveTo is not { } target)
        {
            return null;
        }

        var move = OccurrenceException.Move(
            session, request.OpenedOccurrence, target.Date, target.StartTime, target.EndTime);
        return IsWhereTheSeriesPutsIt(session, move) ? null : move;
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
        => AddSession(taskId, schedule, out _);

    /// <summary>
    /// <see cref="AddSession(TaskId, TaskScheduleRequest)"/>, also handing back the session as it
    /// created it, for <see cref="UndoSchedule"/>.
    /// </summary>
    public CalendarBlock AddSession(TaskId taskId, TaskScheduleRequest schedule, out ScheduledSession scheduled)
    {
        var task = RequireTask(taskId);
        if (task.IsCompleted)
        {
            throw new DomainException(
                "That task is already complete — reopen it before scheduling more work.");
        }

        if (schedule.EndTime <= schedule.StartTime)
        {
            throw new DomainException("A session must end after it starts.");
        }

        var block = CalendarBlock.CreateTaskSession(
            taskId, schedule.Date, schedule.StartTime, schedule.EndTime, clock.Now,
            schedule.Recurrence, schedule.Title);
        blocks.Add(block);
        scheduled = new ScheduledSession(task.Title, SessionSnapshot.Of(block));
        return block;
    }

    /// <summary>
    /// Removes every session of a task (with completion rows) in one transaction; the task
    /// survives. Returns what it removed, read in that transaction, for <see cref="RestoreSessions"/>.
    /// </summary>
    public RemovedSessions UnscheduleAllSessions(TaskId taskId)
    {
        _ = RequireTask(taskId);
        RemovedSessions? removed = null;
        mutations.Execute((blockRepo, completionRepo, taskRepo, _, ledger, noteRepo, exceptionRepo) =>
        {
            var title = taskRepo.GetById(taskId)?.Title ?? string.Empty;
            removed = new RemovedSessions(
                title,
                RemoveWithEverythingKeyedToThem(
                    blockRepo.GetForTask(taskId), blockRepo, completionRepo, ledger, noteRepo, exceptionRepo));
        });
        return removed ?? throw new InvalidOperationException("The removal finished without its record.");
    }

    /// <summary>
    /// Deletes a Task with its schedule sessions, their completion records, and every
    /// planning-proposal block that references it — one transaction, so a failure
    /// leaves the whole aggregate (proposals included) exactly as it was. Drafts left
    /// with nothing pending are normalized rather than surviving as empty drafts.
    /// Returns everything it removed from the calendar, read in that transaction, for
    /// <see cref="RestoreDeletedTask"/>.
    /// </summary>
    public DeletedTask DeleteTask(TaskId taskId)
    {
        _ = RequireTask(taskId);
        var now = clock.Now;
        DeletedTask? deleted = null;
        mutations.Execute((blockRepo, completionRepo, taskRepo, proposalRepo, ledger, noteRepo, exceptionRepo) =>
        {
            var task = taskRepo.GetById(taskId) ?? throw new DomainException($"Task {taskId} no longer exists.");
            var sessions = RemoveWithEverythingKeyedToThem(
                blockRepo.GetForTask(taskId), blockRepo, completionRepo, ledger, noteRepo, exceptionRepo);

            foreach (var proposal in proposalRepo.GetAll())
            {
                if (proposal.PruneBlocksForTask(taskId, now))
                {
                    proposalRepo.Save(proposal);
                }
            }

            taskRepo.Delete(taskId);
            deleted = new DeletedTask(TaskSnapshot.Of(task), sessions);
        });
        return deleted ?? throw new InvalidOperationException("The delete finished without its record.");
    }

    /// <summary>
    /// Puts a deleted task back with the same ids, in one transaction, in foreign-key order:
    /// the task, its sessions, then their completions, exceptions, ledger rows and notes. Its
    /// ranks and comparisons were never removed, so they are not written: a sort of a period
    /// since then that dropped the task leaves it unranked there. Its plan-draft blocks are not
    /// restored. A project deleted since leaves the task and its ledger rows with no project,
    /// as ON DELETE SET NULL would have. Refused, changing nothing, when the task's id or any of
    /// its sessions' ids is taken (a second restore, for one).
    /// </summary>
    public void RestoreDeletedTask(DeletedTask deleted)
    {
        var gone = GoneProjects(
            [deleted.Task.ProjectId, .. deleted.Sessions.SelectMany(session => session.LedgerRows).Select(row => row.ProjectId)]);
        mutations.Execute((blockRepo, completionRepo, taskRepo, _, ledger, noteRepo, exceptionRepo) =>
        {
            if (taskRepo.GetById(deleted.Task.Id) is not null || AnyIdTaken(deleted.Sessions, blockRepo))
            {
                throw Stale(deleted.Title);
            }

            taskRepo.Add(deleted.Task.ToTask(Kept(deleted.Task.ProjectId, gone), ItemGone(deleted.Task.SectionItemId)));
            PutBack(deleted.Sessions, gone, blockRepo, completionRepo, ledger, noteRepo, exceptionRepo);
        });
    }

    /// <summary>
    /// Puts back sessions a removal took off the calendar, with the same ids, in one
    /// transaction: each session, then every completion, exception, ledger row and note it had.
    /// A project deleted since leaves its ledger rows with no project. Refused, changing
    /// nothing, when a session's task is gone or any session's id is taken.
    /// </summary>
    public void RestoreSessions(RemovedSessions removed)
    {
        var gone = GoneProjects(removed.Sessions.SelectMany(session => session.LedgerRows).Select(row => row.ProjectId));
        mutations.Execute((blockRepo, completionRepo, taskRepo, _, ledger, noteRepo, exceptionRepo) =>
        {
            var taskGone = removed.Sessions.Any(
                session => session.Session.TaskId is { } taskId && taskRepo.GetById(taskId) is null);
            if (taskGone || AnyIdTaken(removed.Sessions, blockRepo))
            {
                throw Stale(removed.Title);
            }

            // Open work never goes back on a task completed since: the task was open when the
            // sessions went. The refusal clears once the task is reopened, as it says.
            var opensACompletedTask = removed.Sessions.Any(session => session.Session.IsOpenWork
                && session.Session.TaskId is { } taskId
                && taskRepo.GetById(taskId) is { IsCompleted: true });
            if (opensACompletedTask)
            {
                throw new UndoBlockedException(TaskAlreadyComplete);
            }

            PutBack(removed.Sessions, gone, blockRepo, completionRepo, ledger, noteRepo, exceptionRepo);
        });
    }

    /// <summary>The refusal of new work on a completed task, as scheduling words it.</summary>
    private const string TaskAlreadyComplete = "That task is already complete — reopen it before scheduling more work.";

    /// <summary>
    /// The refusal every restore and reverse makes when what it would put back has changed since;
    /// one session's approval refused for good says it too (<see cref="Planning.PlanningService.UndoApproval"/>).
    /// </summary>
    internal static DomainException Stale(string title)
        => new($"“{title}” has changed since, so this can't be undone.");

    private static bool AnyIdTaken(IEnumerable<RemovedSession> sessions, ICalendarBlockRepository blockRepo)
        => sessions.Any(removed => blockRepo.GetById(removed.Session.Id) is not null);

    /// <summary>
    /// Writes removed sessions back inside a restore's transaction, in foreign-key order: every
    /// session first, then each one's completions, exceptions, ledger rows and notes. A ledger
    /// row whose project is in <paramref name="gone"/> comes back with no project.
    /// </summary>
    private static void PutBack(
        IReadOnlyList<RemovedSession> sessions,
        HashSet<ProjectId> gone,
        ICalendarBlockRepository blockRepo,
        IOccurrenceCompletionRepository completionRepo,
        ISessionOutcomeLedger ledger,
        ISessionNoteRepository noteRepo,
        IOccurrenceExceptionRepository exceptionRepo)
    {
        foreach (var removed in sessions)
        {
            blockRepo.Add(removed.Session.ToBlock());
        }

        foreach (var removed in sessions)
        {
            foreach (var completion in removed.Completions)
            {
                completionRepo.Add(completion);
            }

            foreach (var exception in removed.Exceptions)
            {
                exceptionRepo.Upsert(exception);
            }

            foreach (var row in removed.LedgerRows)
            {
                ledger.Upsert(row with { ProjectId = Kept(row.ProjectId, gone) });
            }

            foreach (var note in removed.Notes)
            {
                noteRepo.Upsert(note);
            }
        }
    }

    /// <summary>The project a restored row names: none when that project is gone.</summary>
    private static ProjectId? Kept(ProjectId? projectId, HashSet<ProjectId> gone)
        => projectId is { } id && gone.Contains(id) ? null : projectId;

    /// <summary>
    /// The projects among <paramref name="ids"/> that no longer exist, so a restore writes no
    /// project there, as ON DELETE SET NULL would have left it. Read just before the restore's
    /// transaction, because the transaction's unit of work has no project repository; every
    /// write in the app comes from its one UI thread, so no project is deleted in between.
    /// </summary>
    /// <summary>
    /// Whether a task's linked item was deleted since the snapshot. Read before the transaction,
    /// for the reason <see cref="GoneProjects"/> is: the unit of work has no item repository.
    /// </summary>
    private bool ItemGone(SectionItemId? itemId)
        => itemId is { } id && sectionItems is not null && sectionItems.GetById(id) is null;

    private HashSet<ProjectId> GoneProjects(IEnumerable<ProjectId?> ids)
    {
        var gone = new HashSet<ProjectId>();
        if (projects is null)
        {
            return gone;
        }

        foreach (var id in ids)
        {
            if (id is { } projectId && !gone.Contains(projectId) && projects.GetById(projectId) is null)
            {
                gone.Add(projectId);
            }
        }

        return gone;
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
    /// Removes each session as <see cref="RemoveSession"/> does, after reading, through the same
    /// transaction, everything keyed to it: its completions, exceptions, ledger rows and notes.
    /// </summary>
    private static List<RemovedSession> RemoveWithEverythingKeyedToThem(
        IReadOnlyList<CalendarBlock> sessions,
        ICalendarBlockRepository blockRepo,
        IOccurrenceCompletionRepository completionRepo,
        ISessionOutcomeLedger ledger,
        ISessionNoteRepository noteRepo,
        IOccurrenceExceptionRepository exceptionRepo)
    {
        var rowsByTask = new Dictionary<TaskId, IReadOnlyList<SessionOutcomeRecord>>();
        var removed = new List<RemovedSession>();
        foreach (var session in sessions)
        {
            IReadOnlyList<SessionOutcomeRecord> rows = [];
            if (session.TaskId is { } taskId)
            {
                if (!rowsByTask.TryGetValue(taskId, out var taskRows))
                {
                    taskRows = ledger.GetForTask(taskId);
                    rowsByTask[taskId] = taskRows;
                }

                rows = [.. taskRows.Where(row => row.BlockId == session.Id)];
            }

            removed.Add(new RemovedSession(
                SessionSnapshot.Of(session),
                completionRepo.GetForBlock(session.Id),
                exceptionRepo.GetForBlock(session.Id),
                rows,
                noteRepo.GetForBlock(session.Id)));
            RemoveSession(blockRepo, completionRepo, session);
        }

        return removed;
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
            if (Outlived(session, completion.OccurrenceDate))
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
            if (Outlived(session, exception.OccurrenceDate))
            {
                exceptionRepo.Remove(session.Id, exception.OccurrenceDate);
            }
        }
    }

    /// <summary>Whether a row keyed to <paramref name="occurrenceDate"/> has outlived its occurrence after a schedule edit.</summary>
    private static bool Outlived(CalendarBlock session, DateOnly occurrenceDate)
        => session.Recurrence is null || !session.OccursOn(occurrenceDate);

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
        => CompleteOccurrenceWithNote(id, occurrenceDate, handoffNote: null, out _);

    /// <summary>
    /// Checks off one occurrence with its handoff note, as <see cref="SetOccurrenceCompletion"/>
    /// does, and hands back its rows as the completion found and left them, for
    /// <see cref="UndoOutcome"/>; null when the occurrence was already complete.
    /// </summary>
    public bool CompleteOccurrence(
        CalendarBlockId id, DateOnly occurrenceDate, string? handoffNote, out RecordedOutcome? recorded)
        => CompleteOccurrenceWithNote(id, occurrenceDate, handoffNote, out recorded);

    /// <summary>
    /// Checks off one occurrence and writes its handoff note in the same transaction.
    /// An occurrence that is already complete stays a quiet no-op: nothing is written,
    /// the note included.
    /// </summary>
    private bool CompleteOccurrenceWithNote(
        CalendarBlockId id, DateOnly occurrenceDate, string? handoffNote, out RecordedOutcome? recorded)
    {
        recorded = null;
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
        SessionOutcomeRecord? priorRow = null;
        SessionNote? priorNote = null;
        mutations.Execute((_, completionRepo, _, _, ledger, noteRepo) =>
        {
            priorRow = LedgerRowOf(ledger, task.Id, id, occurrenceDate);
            priorNote = noteRepo.Get(id, occurrenceDate);
            completionRepo.Add(completion);
            ledger.Upsert(outcome);
            if (note is not null)
            {
                noteRepo.Upsert(note);
            }
        });
        recorded = new RecordedOutcome(
            task.Title, task.Id, id, occurrenceDate, BlockOutcome.Done,
            new OutcomeRows(null, null, priorRow, priorNote),
            new OutcomeRows(null, completion, outcome, note ?? priorNote),
            TaskBefore: null,
            TaskAfter: null);
        return true;
    }

    /// <summary>The ledger row of one session or occurrence, read through the given ledger; null when it has none.</summary>
    private static SessionOutcomeRecord? LedgerRowOf(
        ISessionOutcomeLedger ledger, TaskId taskId, CalendarBlockId blockId, DateOnly occurrenceDate)
        => ledger.GetForTask(taskId)
            .FirstOrDefault(row => row.BlockId == blockId && row.OccurrenceDate == occurrenceDate);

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
            ? CompleteOccurrenceWithNote(id, occurrenceDate, handoffNote, out _)
            : ReopenOccurrence(id, occurrenceDate);

    public bool IsOccurrenceCompleted(CalendarBlockId id, DateOnly occurrenceDate)
        => completions.Get(id, occurrenceDate) is not null;

    // ---- One occurrence skipped, moved, or restored (repeating sessions) ----
    // An occurrence is always named by its original date. The series itself never changes,
    // and the occurrence's completion, ledger row, and note stay keyed where they are.

    /// <summary>Skips one occurrence. Returns false when it was skipped already.</summary>
    public bool SkipOccurrence(CalendarBlockId id, DateOnly occurrenceDate)
        => SkipOccurrence(id, occurrenceDate, out _);

    /// <summary>
    /// <see cref="SkipOccurrence(CalendarBlockId, DateOnly)"/>, also handing back the exception the
    /// occurrence had before and the one it left, for <see cref="UndoOccurrenceChange"/>; null
    /// when nothing changed.
    /// </summary>
    public bool SkipOccurrence(CalendarBlockId id, DateOnly occurrenceDate, out OccurrenceChange? change)
    {
        change = null;
        var block = Require(id);
        var skip = OccurrenceException.Skip(block, occurrenceDate);
        if (_exceptions.Get(id, occurrenceDate) == skip)
        {
            return false;
        }

        OccurrenceException? before = null;
        mutations.Execute((_, _, _, _, _, _, exceptionRepo) =>
        {
            before = exceptionRepo.Get(id, occurrenceDate);
            exceptionRepo.Upsert(skip);
        });
        change = new OccurrenceChange(TitleOf(block), id, occurrenceDate, before, skip);
        return true;
    }

    /// <summary>
    /// Moves one occurrence to <paramref name="newDate"/>, <paramref name="start"/> to
    /// <paramref name="end"/>. A move to where the series puts it is a restore. Returns false
    /// when the occurrence is already there.
    /// </summary>
    public bool MoveOccurrence(
        CalendarBlockId id, DateOnly occurrenceDate, DateOnly newDate, TimeOnly start, TimeOnly end)
        => MoveOccurrence(id, occurrenceDate, newDate, start, end, out _);

    /// <summary>
    /// <see cref="MoveOccurrence(CalendarBlockId, DateOnly, DateOnly, TimeOnly, TimeOnly)"/>, also
    /// handing back the exception the occurrence had before and the one it left (none, for a
    /// move to where the series puts it), for <see cref="UndoOccurrenceChange"/>; null when
    /// nothing changed.
    /// </summary>
    public bool MoveOccurrence(
        CalendarBlockId id,
        DateOnly occurrenceDate,
        DateOnly newDate,
        TimeOnly start,
        TimeOnly end,
        out OccurrenceChange? change)
    {
        change = null;
        var block = Require(id);
        var move = OccurrenceException.Move(block, occurrenceDate, newDate, start, end);
        var existing = _exceptions.Get(id, occurrenceDate);
        var restores = IsWhereTheSeriesPutsIt(block, move);
        if (restores ? existing is null : existing == move)
        {
            return false;
        }

        OccurrenceException? before = null;
        mutations.Execute((_, _, _, _, _, _, exceptionRepo) =>
        {
            before = exceptionRepo.Get(id, occurrenceDate);
            WriteOccurrenceMove(exceptionRepo, block, move);
        });
        change = new OccurrenceChange(TitleOf(block), id, occurrenceDate, before, restores ? null : move);
        return true;
    }

    /// <summary>
    /// Writes one occurrence's move inside a transaction, through that transaction's own
    /// repository: a move to where the series puts it is a restore and removes the exception;
    /// any other move stores it. <see cref="MoveOccurrence"/>, a swap and a push share it.
    /// </summary>
    private static void WriteOccurrenceMove(
        IOccurrenceExceptionRepository exceptionRepo, CalendarBlock block, OccurrenceException move)
    {
        if (IsWhereTheSeriesPutsIt(block, move))
        {
            exceptionRepo.Remove(block.Id, move.OccurrenceDate);
        }
        else
        {
            exceptionRepo.Upsert(move);
        }
    }

    /// <summary>Puts one occurrence back where the series puts it. Returns false when it was there already.</summary>
    public bool RestoreOccurrence(CalendarBlockId id, DateOnly occurrenceDate)
        => RestoreOccurrence(id, occurrenceDate, out _);

    /// <summary>
    /// <see cref="RestoreOccurrence(CalendarBlockId, DateOnly)"/>, also handing back the exception
    /// the occurrence had before (and none after), for <see cref="UndoOccurrenceChange"/>; null
    /// when nothing changed.
    /// </summary>
    public bool RestoreOccurrence(CalendarBlockId id, DateOnly occurrenceDate, out OccurrenceChange? change)
    {
        change = null;
        var block = Require(id);
        OccurrenceException.EnsureOccurrence(block, occurrenceDate);
        if (_exceptions.Get(id, occurrenceDate) is null)
        {
            return false;
        }

        OccurrenceException? before = null;
        mutations.Execute((_, _, _, _, _, _, exceptionRepo) =>
        {
            before = exceptionRepo.Get(id, occurrenceDate);
            exceptionRepo.Remove(id, occurrenceDate);
        });
        change = new OccurrenceChange(TitleOf(block), id, occurrenceDate, before, null);
        return true;
    }

    /// <summary>
    /// Puts back the exception one occurrence had before its skip, move or restore (a skip, a
    /// move with its times, or none), in one transaction. Re-read first, and refused, changing
    /// nothing, unless the occurrence is still one its local repeating session has and its
    /// exception is exactly the one the change left.
    /// </summary>
    public void UndoOccurrenceChange(OccurrenceChange change)
        => mutations.Execute((blockRepo, _, _, _, _, _, exceptionRepo) =>
        {
            var (id, date) = (change.BlockId, change.OccurrenceDate);
            var stillAnOccurrence =
                blockRepo.GetById(id) is { IsExternal: false, Kind: BlockKind.TaskSession, Recurrence: not null } block
                && block.OccursOn(date);
            if (!stillAnOccurrence || exceptionRepo.Get(id, date) != change.After)
            {
                throw Stale(change.Title);
            }

            if (change.Before is { } before)
            {
                exceptionRepo.Upsert(before);
            }
            else
            {
                exceptionRepo.Remove(id, date);
            }
        });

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

    /// <summary>
    /// Removes a session from the calendar (its task stays open): a one-off, or a whole
    /// repeating schedule. Returns what it removed, read in its transaction, for
    /// <see cref="RestoreSessions"/>.
    /// </summary>
    public RemovedSessions UnscheduleSession(CalendarBlockId id)
    {
        var block = Require(id);
        if (block.Kind != BlockKind.TaskSession || block.IsExternal)
        {
            throw new DomainException("External events are never edited by BeBoosted.");
        }

        RemovedSessions? removed = null;
        mutations.Execute((blockRepo, completionRepo, taskRepo, _, ledger, noteRepo, exceptionRepo) =>
        {
            var session = blockRepo.GetById(id) ?? throw new DomainException("That session no longer exists.");
            var title = (session.TaskId is { } taskId ? taskRepo.GetById(taskId)?.Title : null)
                ?? session.Title
                ?? string.Empty;
            removed = new RemovedSessions(
                title,
                RemoveWithEverythingKeyedToThem([session], blockRepo, completionRepo, ledger, noteRepo, exceptionRepo));
        });
        return removed ?? throw new InvalidOperationException("The removal finished without its record.");
    }

    /// <summary>Directly schedules a task (drag from the Inbox onto the calendar).</summary>
    public CalendarBlock ScheduleTask(TaskId taskId, DateOnly date, TimeOnly startTime)
        => ScheduleTask(taskId, date, startTime, out _);

    /// <summary>
    /// <see cref="ScheduleTask(TaskId, DateOnly, TimeOnly)"/>, also handing back the session as it
    /// created it, for <see cref="UndoSchedule"/>.
    /// </summary>
    public CalendarBlock ScheduleTask(TaskId taskId, DateOnly date, TimeOnly startTime, out ScheduledSession scheduled)
    {
        var task = RequireTask(taskId);
        return ScheduleTask(taskId, date, startTime, task.EstimatedDuration ?? DefaultTaskBlockDuration, out scheduled);
    }

    /// <summary>Schedules a task with an explicit duration (manual Schedule flyout).</summary>
    public CalendarBlock ScheduleTask(TaskId taskId, DateOnly date, TimeOnly startTime, TimeSpan duration)
        => ScheduleTask(taskId, date, startTime, duration, out _);

    /// <summary>
    /// <see cref="ScheduleTask(TaskId, DateOnly, TimeOnly, TimeSpan)"/>, also handing back the
    /// session as it created it, for <see cref="UndoSchedule"/>.
    /// </summary>
    public CalendarBlock ScheduleTask(
        TaskId taskId, DateOnly date, TimeOnly startTime, TimeSpan duration, out ScheduledSession scheduled)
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
            throw new DomainException("A session needs a positive duration.");
        }

        var endTime = ClampEnd(startTime, duration);
        var block = CalendarBlock.CreateTaskSession(taskId, date, startTime, endTime, clock.Now);
        blocks.Add(block);
        scheduled = new ScheduledSession(task.Title, SessionSnapshot.Of(block));
        return block;
    }

    /// <summary>
    /// Removes the session a schedule created, in one transaction. It is re-read first, and
    /// refused, changing nothing, when it is gone, when any of its fields differs from how the
    /// schedule created it, or when anything is keyed to it now (a completion, an exception, a
    /// ledger row, a note).
    /// </summary>
    public void UndoSchedule(ScheduledSession scheduled)
        => mutations.Execute((blockRepo, completionRepo, _, _, ledger, noteRepo, exceptionRepo) =>
        {
            if (blockRepo.GetById(scheduled.Session.Id) is not { } block
                || !scheduled.Session.Matches(block)
                || completionRepo.GetForBlock(block.Id).Count > 0
                || exceptionRepo.GetForBlock(block.Id).Count > 0
                || noteRepo.GetForBlock(block.Id).Count > 0
                || (block.TaskId is { } taskId && ledger.GetForTask(taskId).Any(row => row.BlockId == block.Id)))
            {
                throw Stale(scheduled.Title);
            }

            RemoveSession(blockRepo, completionRepo, block);
        });

    public CalendarBlock MoveBlock(CalendarBlockId id, DateOnly date, TimeOnly startTime)
        => MoveBlock(id, date, startTime, out _);

    /// <summary>
    /// <see cref="MoveBlock(CalendarBlockId, DateOnly, TimeOnly)"/>, also handing back the session
    /// as it found it and as it left it, for <see cref="UndoMove"/>.
    /// </summary>
    public CalendarBlock MoveBlock(CalendarBlockId id, DateOnly date, TimeOnly startTime, out RescheduledSession moved)
    {
        var block = Require(id);
        var before = SessionSnapshot.Of(block);
        var previousDate = block.Date;
        var endTime = ClampEnd(startTime, block.Duration);
        block.Reschedule(date, startTime, endTime, clock.Now);
        PersistMove(block, previousDate);
        moved = new RescheduledSession(TitleOf(block), before, SessionSnapshot.Of(block));
        return block;
    }

    /// <summary>
    /// Puts a moved or resized session back at its prior date, start and end, through the path a
    /// move takes (<see cref="WriteMove"/>), so a resolved one-off's ledger row and note follow it
    /// back; every field returns to what it was, its last-modified time included. It is re-read
    /// first, and refused, changing nothing, unless it is exactly as the change left it.
    /// </summary>
    public void UndoMove(RescheduledSession moved)
        => mutations.Execute((blockRepo, _, _, _, ledger, noteRepo) =>
        {
            if (blockRepo.GetById(moved.After.Id) is not { } block || !moved.After.Matches(block))
            {
                throw Stale(moved.Title);
            }

            WriteMove(blockRepo, ledger, noteRepo, moved.Before.ToBlock(), previousDate: block.Date);
        });

    /// <summary>
    /// Reschedules a session's date, start, and duration together — one validated
    /// unit of work with the session's ledger row, so a failure can never leave a
    /// torn half-reschedule.
    /// </summary>
    public CalendarBlock RescheduleSession(
        CalendarBlockId id, DateOnly date, TimeOnly startTime, TimeSpan duration)
        => RescheduleSession(id, date, startTime, duration, out _);

    /// <summary>
    /// <see cref="RescheduleSession(CalendarBlockId, DateOnly, TimeOnly, TimeSpan)"/>, also handing
    /// back the session as it found it and as it left it, for <see cref="UndoMove"/>.
    /// </summary>
    public CalendarBlock RescheduleSession(
        CalendarBlockId id, DateOnly date, TimeOnly startTime, TimeSpan duration, out RescheduledSession moved)
    {
        var block = Require(id);
        if (duration <= TimeSpan.Zero)
        {
            throw new DomainException("A session needs a positive duration.");
        }

        var before = SessionSnapshot.Of(block);
        var previousDate = block.Date;
        var endTime = ClampEnd(startTime, duration);
        block.Reschedule(date, startTime, endTime, clock.Now);
        PersistMove(block, previousDate);
        moved = new RescheduledSession(TitleOf(block), before, SessionSnapshot.Of(block));
        return block;
    }

    public CalendarBlock ResizeBlock(CalendarBlockId id, TimeOnly endTime)
        => ResizeBlock(id, endTime, out _);

    /// <summary>
    /// <see cref="ResizeBlock(CalendarBlockId, TimeOnly)"/>, also handing back the session as it
    /// found it and as it left it, for <see cref="UndoMove"/>.
    /// </summary>
    public CalendarBlock ResizeBlock(CalendarBlockId id, TimeOnly endTime, out RescheduledSession resized)
    {
        var block = Require(id);
        var before = SessionSnapshot.Of(block);
        block.Reschedule(block.Date, block.StartTime, endTime, clock.Now);
        blocks.Update(block);
        resized = new RescheduledSession(TitleOf(block), before, SessionSnapshot.Of(block));
        return block;
    }

    /// <summary>Writes a moved block, its ledger row, and its handoff note in one transaction.</summary>
    private void PersistMove(CalendarBlock block, DateOnly previousDate)
        => mutations.Execute((blockRepo, _, _, _, ledger, noteRepo) =>
            WriteMove(blockRepo, ledger, noteRepo, block, previousDate));

    /// <summary>A move's write inside its transaction: the block, then its ledger row and note re-keyed to its date.</summary>
    private static void WriteMove(
        ICalendarBlockRepository blockRepo,
        ISessionOutcomeLedger ledger,
        ISessionNoteRepository noteRepo,
        CalendarBlock block,
        DateOnly previousDate)
    {
        blockRepo.Update(block);
        MoveOutcomeRowWithBlock(ledger, noteRepo, block, previousDate);
    }

    /// <summary>The title a refusal names for a change to this session: its task's, else its own.</summary>
    private string TitleOf(CalendarBlock block)
        => (block.TaskId is { } taskId ? tasks.GetById(taskId)?.Title : null) ?? block.Title ?? string.Empty;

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

    // ---- Swap or push on drop ----
    // A session is named by a SessionRef: an occurrence of a repeating session by its original
    // date, a one-off by its own date. Each choice, and each undo, is one transaction. A one-off
    // moves as MoveBlock moves it; an occurrence moves through its exception, so the series
    // never changes. External events, pending proposals and sessions that already have an
    // outcome never move.

    /// <summary>The last minute a session may end on: sessions never cross midnight.</summary>
    private static readonly TimeSpan LastMinuteOfTheDay = new(23, 59, 0);

    /// <summary>
    /// The sessions a session already on the calendar would overlap, dropped on
    /// <paramref name="date"/> at <paramref name="start"/> with its own length, that a swap or a
    /// push may move (<see cref="IsDisplaceable"/>), in start order, ties by id. The dragged
    /// session is never among them; another occurrence of its series can be. Empty when the
    /// dragged session no longer exists.
    /// </summary>
    public IReadOnlyList<DisplaceableSession> GetDisplaceableSessions(SessionRef dragged, DateOnly date, TimeOnly start)
    {
        if (blocks.GetById(dragged.Id) is not { } block)
        {
            return [];
        }

        var length = block.Recurrence is null ? block.Duration : OccurrenceLength(block, dragged.OccurrenceDate);
        return Overlapping(DisplaceableOn(date, Named(block, dragged)), start, ClampEnd(start, length));
    }

    /// <summary>
    /// The same for an Inbox task dropped on the calendar, measured as scheduling it measures
    /// it: its estimate, else <see cref="DefaultTaskBlockDuration"/>. Empty when the task no
    /// longer exists.
    /// </summary>
    public IReadOnlyList<DisplaceableSession> GetDisplaceableSessions(TaskId taskId, DateOnly date, TimeOnly start)
        => tasks.GetById(taskId) is { } task
            ? Overlapping(
                DisplaceableOn(date, self: null),
                start,
                ClampEnd(start, task.EstimatedDuration ?? DefaultTaskBlockDuration))
            : [];

    /// <summary>
    /// Whether <see cref="SwapSessions"/> would accept these two, so the Week grid offers Swap
    /// only when it would: both are on the calendar, the target is one a drop may displace,
    /// neither would end after 23:59, and they are not the same session. It runs the swap's own
    /// check (<see cref="PlanSwap"/>), so the two cannot disagree, reads only what the swap reads
    /// before it writes, and writes nothing. A refusal is false; a storage failure still throws.
    /// </summary>
    public bool CanSwap(SessionRef dragged, SessionRef target)
    {
        try
        {
            PlanSwap(dragged, target);
            return true;
        }
        catch (Exception refusal) when (refusal is DomainException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Swaps two sessions in one transaction: each takes the other's date and start and keeps
    /// its own length, so the dragged session lands at the target's start. A one-off that has an
    /// outcome and changes date takes its ledger row and note with it; an occurrence that lands
    /// exactly on its series' place loses its exception. The target must be one a drop may
    /// displace. Refused, with nothing written, when either would end after 23:59.
    /// </summary>
    public SwapOrPushRecord SwapSessions(SessionRef dragged, SessionRef target)
    {
        var (from, fromTo, other, otherTo) = PlanSwap(dragged, target);
        var now = clock.Now;
        return Rearrange([PlanMove(from, fromTo, now), PlanMove(other, otherTo, now)], created: null);
    }

    /// <summary>
    /// The check a swap makes before it writes, which <see cref="CanSwap"/> shares: both sessions
    /// as they stand now and where each would go. Refused, in this order, when either is not on
    /// the calendar (<see cref="Locate"/>), when the target may not be displaced, when the two are
    /// one session (a one-off by whatever date it was named), and when either would end after
    /// 23:59. It changes nothing.
    /// </summary>
    private (Located Dragged, SessionPlace DraggedTo, Located Target, SessionPlace TargetTo) PlanSwap(
        SessionRef dragged, SessionRef target)
    {
        var from = Locate(dragged);
        var other = Locate(target);
        if (!IsDisplaceable(other.Block, other.HasOutcome, TaskOf(other.Block)))
        {
            throw new InvalidOperationException("A swap only moves a session that a drop may displace.");
        }

        if (from.Session == other.Session)
        {
            throw new InvalidOperationException("A session cannot be swapped with itself.");
        }

        var draggedEnd = other.Place.StartTime.ToTimeSpan() + from.Place.Duration;
        var targetEnd = from.Place.StartTime.ToTimeSpan() + other.Place.Duration;
        if (draggedEnd > LastMinuteOfTheDay || targetEnd > LastMinuteOfTheDay)
        {
            throw new DomainException("Not enough room before midnight to swap these sessions.");
        }

        return (
            from, new(other.Place.Date, other.Place.StartTime, TimeOnly.FromTimeSpan(draggedEnd)),
            other, new(from.Place.Date, from.Place.StartTime, TimeOnly.FromTimeSpan(targetEnd)));
    }

    /// <summary>
    /// Puts a session already on the calendar at <paramref name="date"/> and
    /// <paramref name="start"/>, keeping its length as a move does, and pushes the sessions it
    /// runs into later (<see cref="PlanPushChain"/>), in one transaction. Refused, with nothing
    /// written, when a pushed session would end after 23:59.
    /// </summary>
    public SwapOrPushRecord PushLater(SessionRef dragged, DateOnly date, TimeOnly start)
    {
        var from = Locate(dragged);
        var plan = PlanPush(from, date, start);
        var chain = LocateChain(plan);
        var now = clock.Now;
        return Rearrange(
            [PlanMove(from, plan.Dragged, now), .. chain.Select(link => PlanMove(link.Session, link.To, now))],
            created: null);
    }

    /// <summary>
    /// What <see cref="PushLater(SessionRef, DateOnly, TimeOnly)"/> would do, writing nothing:
    /// where the dragged session would sit, every session the push would move with where it would
    /// go, and whether the chain fits before midnight. It plans with the push's own planning, so
    /// the push then does exactly this, and it refuses what the push refuses before it plans
    /// (a dragged session that is gone or not on the calendar), the same way.
    /// </summary>
    public PushPreview PreviewPush(SessionRef dragged, DateOnly date, TimeOnly start)
        => PlanPush(Locate(dragged), date, start);

    /// <summary>
    /// An Inbox drop's push: schedules the task at <paramref name="date"/> and
    /// <paramref name="start"/> as dropping it there does (its estimate, else
    /// <see cref="DefaultTaskBlockDuration"/>) and pushes the sessions it runs into later, creating
    /// the session in the same transaction. Refused, creating nothing, as scheduling it is (a task
    /// that is complete, or whose estimate is not positive), and when a pushed session would end
    /// after 23:59.
    /// </summary>
    public SwapOrPushRecord PushLater(TaskId taskId, DateOnly date, TimeOnly start)
    {
        var plan = PlanPush(taskId, date, start);
        var chain = LocateChain(plan);
        var now = clock.Now;
        var session = CalendarBlock.CreateTaskSession(
            taskId, date, plan.Dragged.StartTime, plan.Dragged.EndTime, now);
        return Rearrange([.. chain.Select(link => PlanMove(link.Session, link.To, now))], session);
    }

    /// <summary>
    /// What <see cref="PushLater(TaskId, DateOnly, TimeOnly)"/> would do, writing nothing: where
    /// the session it would create would sit, every session the push would move with where it
    /// would go, and whether the chain fits before midnight. It plans with the push's own
    /// planning, and refuses what the push refuses before it plans (a task that is gone or
    /// complete, or whose estimate is not positive), the same way.
    /// </summary>
    public PushPreview PreviewPush(TaskId taskId, DateOnly date, TimeOnly start)
        => PlanPush(taskId, date, start);

    /// <summary>
    /// A push of a session already on the calendar: the dragged session at the drop point,
    /// keeping its own length as a move does, and the chain.
    /// </summary>
    private PushPreview PlanPush(Located dragged, DateOnly date, TimeOnly start)
        => PlanPushChain(new SessionPlace(date, start, ClampEnd(start, dragged.Place.Duration)), dragged.Session);

    /// <summary>
    /// An Inbox drop's push, checked as scheduling the task checks it: the session it would
    /// create, measured as scheduling it measures it, and the chain.
    /// </summary>
    private PushPreview PlanPush(TaskId taskId, DateOnly date, TimeOnly start)
    {
        var task = RequireTask(taskId);
        if (task.IsCompleted)
        {
            throw new DomainException(
                "That task is already complete — reopen it before scheduling more work.");
        }

        var duration = task.EstimatedDuration ?? DefaultTaskBlockDuration;
        if (duration <= TimeSpan.Zero)
        {
            throw new DomainException("A session needs a positive duration.");
        }

        return PlanPushChain(new SessionPlace(date, start, ClampEnd(start, duration)), self: null);
    }

    /// <summary>
    /// The sessions a push moves, as they stand now, and where each goes. Refused, before any is
    /// located and before anything is written, when the chain does not fit before midnight.
    /// </summary>
    private List<(Located Session, SessionPlace To)> LocateChain(PushPreview plan)
        => plan.Fits
            ? plan.Pushed.Select(pushed => (Locate(pushed.Session), pushed.To)).ToList()
            : throw new DomainException("Not enough room before midnight to push these sessions.");

    /// <summary>
    /// Undoes a swap or a push in one transaction: every session it moved goes back where it was
    /// (a one-off with its ledger row and note, as a move takes them; an occurrence to exactly the
    /// exception it had before, or to none), and a session it created for an Inbox drop is
    /// removed. Every session is re-read first: when any is gone, has an outcome it did not have,
    /// or is no longer where the choice left it, nothing changes and the refusal says so.
    /// </summary>
    public void UndoSwapOrPush(SwapOrPushRecord record)
    {
        var refusal = new DomainException("Those sessions have changed since, so the move can't be undone.");
        var restores = new List<(MovedSession Entry, CalendarBlock Block)>();
        foreach (var entry in record.Moved)
        {
            restores.Add((entry, StillWhereLeft(entry) ?? throw refusal));
        }

        var created = record.Created is { } made ? StillWhereLeft(made) ?? throw refusal : null;
        var now = clock.Now;
        var writes = restores.Select(restore => PlanUndo(restore.Entry, restore.Block, now)).ToList();
        mutations.Execute((blockRepo, completionRepo, _, _, ledger, noteRepo, exceptionRepo) =>
        {
            foreach (var write in writes)
            {
                write(blockRepo, ledger, noteRepo, exceptionRepo);
            }

            if (created is not null)
            {
                RemoveSession(blockRepo, completionRepo, created);
            }
        });
    }

    /// <summary>
    /// Whether a swap or a push may move a session: a local one-off session with no outcome
    /// whose task is open, or an uncompleted occurrence of a local repeating session.
    /// <paramref name="completed"/> is the occurrence's completion. A pending proposal is never
    /// one, because proposals are not on the calendar until they are approved.
    /// </summary>
    private static bool IsDisplaceable(CalendarBlock block, bool completed, TaskItem? task)
        => block is { IsExternal: false, Kind: BlockKind.TaskSession }
            && task is not null
            && (block.Recurrence is null
                ? block.Outcome == BlockOutcome.None && !task.IsCompleted
                : !completed);

    /// <summary>
    /// The sessions on <paramref name="date"/> a swap or a push may move, other than
    /// <paramref name="self"/>, where they sit now: in start order, ties by id (then by original
    /// date, for two occurrences of one series).
    /// </summary>
    private List<DisplaceableSession> DisplaceableOn(DateOnly date, SessionRef? self)
    {
        var tasksById = new Dictionary<TaskId, TaskItem?>();
        var displaceable = new List<DisplaceableSession>();
        foreach (var occurrence in GetOccurrences(date, date))
        {
            var session = SessionRef.Of(occurrence);
            if (session == self || occurrence.Block.TaskId is not { } taskId)
            {
                continue;
            }

            if (!tasksById.TryGetValue(taskId, out var task))
            {
                task = tasks.GetById(taskId);
                tasksById[taskId] = task;
            }

            if (task is not null && IsDisplaceable(occurrence.Block, occurrence.IsCompleted, task))
            {
                displaceable.Add(new DisplaceableSession(
                    session,
                    occurrence.Block.Title ?? task.Title,
                    new SessionPlace(occurrence.Date, occurrence.StartTime, occurrence.EndTime)));
            }
        }

        return displaceable
            .OrderBy(candidate => candidate.Place.StartTime)
            .ThenBy(candidate => candidate.Session.Id.ToString(), StringComparer.Ordinal)
            .ThenBy(candidate => candidate.Session.OccurrenceDate)
            .ToList();
    }

    /// <summary>Those of <paramref name="candidates"/> that overlap [start, end); touching is not overlapping.</summary>
    private static List<DisplaceableSession> Overlapping(
        IEnumerable<DisplaceableSession> candidates, TimeOnly start, TimeOnly end)
        => candidates
            .Where(candidate => candidate.Place.StartTime < end && start < candidate.Place.EndTime)
            .ToList();

    /// <summary>
    /// Where a push puts each session it moves once <paramref name="placed"/> sits where it was
    /// dropped: the one planning <see cref="PushLater(SessionRef, DateOnly, TimeOnly)"/>, its Inbox
    /// form and both forms of <see cref="PreviewPush(SessionRef, DateOnly, TimeOnly)"/> share. The
    /// sessions on that date a push may move are taken in start order, ties by id: each that runs
    /// into the placed session, or into the one pushed before it, starts where that one ends,
    /// keeping its length and its date; the chain stops at the first that starts at or after that
    /// end. Everything that never moves stays where it is, left overlapping, and is never stepped
    /// past. When one would end after 23:59, the plan stops before it and says it does not fit.
    /// It writes nothing.
    /// </summary>
    private PushPreview PlanPushChain(SessionPlace placed, SessionRef? self)
    {
        var pushed = new List<PushedSession>();
        var end = placed.EndTime.ToTimeSpan();
        foreach (var candidate in DisplaceableOn(placed.Date, self))
        {
            if (candidate.Place.EndTime <= placed.StartTime)
            {
                continue;
            }

            if (candidate.Place.StartTime.ToTimeSpan() >= end)
            {
                break;
            }

            var pushedEnd = end + candidate.Place.Duration;
            if (pushedEnd > LastMinuteOfTheDay)
            {
                return new PushPreview(placed, pushed, Fits: false);
            }

            pushed.Add(new PushedSession(
                candidate.Session,
                candidate.Title,
                candidate.Place,
                new SessionPlace(placed.Date, TimeOnly.FromTimeSpan(end), TimeOnly.FromTimeSpan(pushedEnd))));
            end = pushedEnd;
        }

        return new PushPreview(placed, pushed, Fits: true);
    }

    /// <summary>
    /// A session, or one occurrence, as it stands now: checked as one a swap or a push can move.
    /// It must exist and be local, and an occurrence must be one its series has and not skipped
    /// (a skipped occurrence is not on the calendar). A one-off is named by its own date.
    /// </summary>
    private Located Locate(SessionRef session)
    {
        var block = Require(session.Id);
        if (block.IsExternal || block.Kind != BlockKind.TaskSession)
        {
            throw new DomainException("External events are never edited by BeBoosted.");
        }

        if (block.Recurrence is null)
        {
            return new(block, Named(block, session), PlaceNow(block), null, block.Outcome != BlockOutcome.None);
        }

        OccurrenceException.EnsureOccurrence(block, session.OccurrenceDate);
        var exception = _exceptions.Get(block.Id, session.OccurrenceDate);
        if (exception is { Kind: OccurrenceExceptionKind.Skip })
        {
            throw new InvalidOperationException("A skipped occurrence is not on the calendar to swap or push.");
        }

        return new(
            block, session, PlaceNow(block, session.OccurrenceDate, exception), exception,
            completions.Get(block.Id, session.OccurrenceDate) is not null);
    }

    /// <summary>
    /// One session's move to <paramref name="to"/>, checked and prepared before the transaction
    /// and written inside it: a one-off is rescheduled as <see cref="MoveBlock"/> reschedules it
    /// and written with its ledger row and note; an occurrence gets its exception.
    /// </summary>
    private PlannedMove PlanMove(Located session, SessionPlace to, DateTimeOffset now)
    {
        var record = new MovedSession(
            session.Session, session.IsOccurrence, session.Place, to, session.HasOutcome, session.Exception);
        if (session.IsOccurrence)
        {
            var move = OccurrenceException.Move(
                session.Block, session.Session.OccurrenceDate, to.Date, to.StartTime, to.EndTime);
            return new(record, (_, _, _, exceptionRepo) => WriteOccurrenceMove(exceptionRepo, session.Block, move));
        }

        var block = session.Block;
        var previousDate = block.Date;
        block.Reschedule(to.Date, to.StartTime, to.EndTime, now);
        return new(record, (blockRepo, ledger, noteRepo, _) =>
        {
            blockRepo.Update(block);
            MoveOutcomeRowWithBlock(ledger, noteRepo, block, previousDate);
        });
    }

    /// <summary>Writes a swap's or a push's moves, and the session an Inbox drop creates, in one transaction.</summary>
    private SwapOrPushRecord Rearrange(IReadOnlyList<PlannedMove> moves, CalendarBlock? created)
    {
        mutations.Execute((blockRepo, _, _, _, ledger, noteRepo, exceptionRepo) =>
        {
            if (created is not null)
            {
                blockRepo.Add(created);
            }

            foreach (var move in moves)
            {
                move.Write(blockRepo, ledger, noteRepo, exceptionRepo);
            }
        });
        return new SwapOrPushRecord(
            [.. moves.Select(move => move.Record)],
            created is null ? null : new CreatedSession(created.Id, PlaceNow(created)));
    }

    /// <summary>
    /// The session an undo would move back, re-read: null when it is gone, is no longer the kind
    /// of session it was, has an outcome it did not have, or is not where the choice left it.
    /// </summary>
    private CalendarBlock? StillWhereLeft(MovedSession entry)
    {
        if (blocks.GetById(entry.Session.Id) is not { IsExternal: false, Kind: BlockKind.TaskSession } block)
        {
            return null;
        }

        if (!entry.IsOccurrence)
        {
            return block.Recurrence is null
                && (block.Outcome == BlockOutcome.None || entry.HadOutcome)
                && PlaceNow(block) == entry.To
                    ? block
                    : null;
        }

        var occurrenceDate = entry.Session.OccurrenceDate;
        if (block.Recurrence is null || !block.OccursOn(occurrenceDate))
        {
            return null;
        }

        var exception = _exceptions.Get(block.Id, occurrenceDate);
        var completed = completions.Get(block.Id, occurrenceDate) is not null;
        return exception is not { Kind: OccurrenceExceptionKind.Skip }
            && (!completed || entry.HadOutcome)
            && PlaceNow(block, occurrenceDate, exception) == entry.To
                ? block
                : null;
    }

    /// <summary>The session a push created, re-read: null unless it is still that one-off, unresolved, where it was put.</summary>
    private CalendarBlock? StillWhereLeft(CreatedSession created)
        => blocks.GetById(created.Id) is { IsExternal: false, Kind: BlockKind.TaskSession, Recurrence: null } block
            && block.Outcome == BlockOutcome.None
            && PlaceNow(block) == created.Place
                ? block
                : null;

    /// <summary>
    /// The write that puts one moved session back: a one-off where it came from, with its ledger
    /// row and note; an occurrence to the exception it had before, or to none.
    /// </summary>
    private static SessionWrite PlanUndo(MovedSession entry, CalendarBlock block, DateTimeOffset now)
    {
        if (entry.IsOccurrence)
        {
            var before = entry.ExceptionBefore;
            return (_, _, _, exceptionRepo) =>
            {
                if (before is null)
                {
                    exceptionRepo.Remove(entry.Session.Id, entry.Session.OccurrenceDate);
                }
                else
                {
                    exceptionRepo.Upsert(before);
                }
            };
        }

        var previousDate = block.Date;
        block.Reschedule(entry.From.Date, entry.From.StartTime, entry.From.EndTime, now);
        return (blockRepo, ledger, noteRepo, _) =>
        {
            blockRepo.Update(block);
            MoveOutcomeRowWithBlock(ledger, noteRepo, block, previousDate);
        };
    }

    /// <summary>A one-off session is named by its own date, whatever date it was named by.</summary>
    private static SessionRef Named(CalendarBlock block, SessionRef session)
        => block.Recurrence is null ? new(block.Id, block.Date) : session;

    private static SessionPlace PlaceNow(CalendarBlock oneOff) => new(oneOff.Date, oneOff.StartTime, oneOff.EndTime);

    /// <summary>Where one occurrence sits now, with its exception (if any) applied.</summary>
    private static SessionPlace PlaceNow(CalendarBlock block, DateOnly occurrenceDate, OccurrenceException? exception)
    {
        var occurrence = OccurrenceExpansion.At(block, exception is null ? [] : [exception], occurrenceDate);
        return new(occurrence.Date, occurrence.StartTime, occurrence.EndTime);
    }

    private TaskItem? TaskOf(CalendarBlock block) => block.TaskId is { } taskId ? tasks.GetById(taskId) : null;

    /// <summary>One session's write inside a swap's, a push's or an undo's transaction, through its repositories.</summary>
    private delegate void SessionWrite(
        ICalendarBlockRepository blockRepo,
        ISessionOutcomeLedger ledger,
        ISessionNoteRepository noteRepo,
        IOccurrenceExceptionRepository exceptionRepo);

    /// <summary>One move of a swap or a push: what it records for undo, and its write.</summary>
    private readonly record struct PlannedMove(MovedSession Record, SessionWrite Write);

    /// <summary>A session, or one occurrence, as a swap, a push or an undo reads it before writing.</summary>
    private sealed record Located(
        CalendarBlock Block, SessionRef Session, SessionPlace Place, OccurrenceException? Exception, bool HasOutcome)
    {
        public bool IsOccurrence => Block.Recurrence is not null;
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
    /// anything persists. Returns the session's rows as the outcome found and left them (and
    /// for Needs more time the task before and after), for <see cref="UndoOutcome"/>.
    /// </summary>
    public RecordedOutcome RecordOutcome(
        CalendarBlockId id, BlockOutcome outcome, TimeSpan? remaining = null, string? handoffNote = null)
    {
        var block = Require(id);
        var sessionBefore = SessionSnapshot.Of(block);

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
        var taskBefore = outcome == BlockOutcome.NeedsMoreTime ? TaskSnapshot.Of(outcomeTask) : null;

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
        SessionOutcomeRecord? priorRow = null;
        SessionNote? priorNote = null;
        mutations.Execute((blockRepo, _, taskRepo, _, ledger, noteRepo) =>
        {
            priorRow = LedgerRowOf(ledger, outcomeTask.Id, block.Id, block.Date);
            priorNote = noteRepo.Get(block.Id, block.Date);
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
        return new RecordedOutcome(
            outcomeTask.Title, outcomeTask.Id, block.Id, block.Date, outcome,
            new OutcomeRows(sessionBefore, null, priorRow, priorNote),
            new OutcomeRows(SessionSnapshot.Of(block), null, record, note ?? priorNote),
            taskBefore,
            taskBefore is null ? null : TaskSnapshot.Of(outcomeTask));
    }

    /// <summary>
    /// Takes back one recorded outcome in one transaction, putting back exactly what it
    /// replaced: a one-off's outcome fields (or an occurrence's completion, removed), the ledger
    /// row and the note it had (a note a blank note left untouched stays; one it overwrote comes
    /// back), and for Needs more time the task's estimate and last-modified time. A ledger row
    /// whose project is gone since comes back with no project. <paramref name="remainderDraft"/>
    /// is the re-slot draft Needs more time made, if it made one: it is deleted with the rest,
    /// and only while it is still the active draft and untouched. Re-read first, and refused,
    /// changing nothing, unless everything the outcome wrote is still exactly there and the
    /// draft, if any, is still the active, untouched one.
    /// </summary>
    public void UndoOutcome(RecordedOutcome recorded, PlanningProposalId? remainderDraft = null)
    {
        var gone = GoneProjects([recorded.Before.LedgerRow?.ProjectId, recorded.TaskAfter?.ProjectId]);
        mutations.Execute((blockRepo, completionRepo, taskRepo, proposalRepo, ledger, noteRepo) =>
        {
            var (id, date) = (recorded.BlockId, recorded.OccurrenceDate);
            var (before, after) = (recorded.Before, recorded.After);
            var unchanged =
                (after.Session is { } session
                    ? blockRepo.GetById(id) is { } block && session.Matches(block)
                    : completionRepo.Get(id, date) == after.Completion)
                && SameRow(after.LedgerRow, LedgerRowOf(ledger, recorded.TaskId, id, date))
                && noteRepo.Get(id, date) == after.Note
                && (recorded.TaskAfter is not { } taskAfter
                    || (taskRepo.GetById(recorded.TaskId) is { } task && taskAfter.MatchesUnlessUnlinkedFrom(task, gone)))
                && (remainderDraft is not { } draftId || IsUntouchedActiveDraft(proposalRepo, draftId));
            if (!unchanged)
            {
                throw Stale(recorded.Title);
            }

            // Taking back the outcome that resolved a one-off reopens it: never on a task
            // completed since. Reopening the task lets Didn't happen's undo go ahead, as the
            // refusal says; it takes back a Done itself, so Done's undo is stale for good.
            if (before.Session is { IsOpenWork: true } && taskRepo.GetById(recorded.TaskId) is { IsCompleted: true })
            {
                throw recorded.Outcome == BlockOutcome.Done
                    ? Stale(recorded.Title)
                    : new UndoBlockedException(TaskAlreadyComplete);
            }

            if (before.Session is { } sessionBefore)
            {
                blockRepo.Update(sessionBefore.ToBlock());
            }

            if (before.Completion is { } completionBefore)
            {
                completionRepo.Add(completionBefore);
            }
            else if (after.Completion is not null)
            {
                completionRepo.Remove(id, date);
            }

            ledger.Remove(id, date);
            if (before.LedgerRow is { } rowBefore)
            {
                ledger.Upsert(rowBefore with { ProjectId = Kept(rowBefore.ProjectId, gone) });
            }

            noteRepo.Remove(id, date);
            if (before.Note is { } noteBefore)
            {
                noteRepo.Upsert(noteBefore);
            }

            if (recorded.TaskBefore is { } taskBefore)
            {
                taskRepo.Update(taskBefore.ToTask(Kept(taskBefore.ProjectId, gone), ItemGone(taskBefore.SectionItemId)));
            }

            if (remainderDraft is { } draft)
            {
                proposalRepo.Delete(draft);
            }
        });
    }

    /// <summary>
    /// Whether a ledger row is still the one a change wrote: the same row, or the same row with
    /// its project cleared, as deleting that project since (ON DELETE SET NULL) leaves it.
    /// </summary>
    private static bool SameRow(SessionOutcomeRecord? written, SessionOutcomeRecord? current)
        => current == written
            || (current is { ProjectId: null } && written is not null && current == written with { ProjectId = null });

    /// <summary>
    /// Whether Needs more time's re-slot draft is still the active draft and untouched: in Draft,
    /// every block still pending, and never modified since it was made.
    /// </summary>
    private static bool IsUntouchedActiveDraft(IPlanningProposalRepository proposalRepo, PlanningProposalId id)
        => proposalRepo.GetById(id) is { State: ProposalState.Draft } draft
            && proposalRepo.GetActiveDraft()?.Id == id
            && draft.ModifiedAt == draft.CreatedAt
            && draft.Blocks.All(block => block.Status == ProposedBlockStatus.Pending);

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
        => blocks.GetById(id) ?? throw new DomainException("That session no longer exists.");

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
