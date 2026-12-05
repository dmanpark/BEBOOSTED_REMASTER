using System.Collections.ObjectModel;
using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Serilog;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The Today view's priority-first Daily list: what cannot move, what is most important,
/// what is scheduled, what remains unscheduled, and what has been completed. Rebuilt by
/// <see cref="CalendarViewModel.Reload"/>; every mutation refreshes dependents exactly once
/// through the owner.
/// </summary>
public sealed partial class DailyListViewModel : GuardedViewModelBase
{
    private readonly CalendarViewModel _owner;
    private readonly InboxQueryService _inboxQuery;
    private readonly PrioritySortService _prioritySort;
    private readonly AiService _ai;
    private readonly CalendarService _calendar;
    private readonly CoverageService _coverage;
    private readonly ITaskRepository _tasks;
    private readonly IProjectRepository _projects;
    private readonly IClock _clock;

    private DateOnly _date;
    private Dictionary<ProjectId, string> _projectNames = [];

    internal DailyListViewModel(
        CalendarViewModel owner,
        InboxQueryService inboxQuery,
        PrioritySortService prioritySort,
        AiService ai,
        CalendarService calendar,
        CoverageService coverage,
        ITaskRepository tasks,
        IProjectRepository projects,
        IClock clock,
        INoticeSink notices)
        : base(notices)
    {
        _owner = owner;
        _inboxQuery = inboxQuery;
        _prioritySort = prioritySort;
        _ai = ai;
        _calendar = calendar;
        _coverage = coverage;
        _tasks = tasks;
        _projects = projects;
        _clock = clock;
        _date = clock.Today;
    }

    /// <summary>The draft banner and its actions bind through the owner.</summary>
    public CalendarViewModel Owner => _owner;

    /// <summary>Raised after a manual schedule so the view can move focus to the new row.</summary>
    public event Action<TaskId>? RowFocusRequested;

    /// <summary>
    /// Raised after an occurrence's Restore or Change time rebuilds the list: the row to focus —
    /// the occurrence's own row, or the nearest one when it left the day shown — or null when
    /// the list has no row left.
    /// </summary>
    public event Action<DailyRowViewModel?>? OccurrenceRowFocusRequested;

    [ObservableProperty]
    public partial bool IsActive { get; internal set; }

    public ObservableCollection<DailyRowViewModel> ScheduledRows { get; } = [];

    public ObservableCollection<DailyRowViewModel> UnscheduledRows { get; } = [];

    public ObservableCollection<DailyRowViewModel> CompletedRows { get; } = [];

    // ---- Heading, progress, counts, empty states ----

    public string HeadingText => _date == _clock.Today
        ? "Today's tasks"
        : $"Tasks for {_date.ToString("dddd", CultureInfo.CurrentCulture)}";

    [ObservableProperty]
    public partial string ProgressText { get; private set; } = string.Empty;

    /// <summary>A skipped occurrence is listed among the scheduled rows, but counted in nothing.</summary>
    public int ScheduledCount => ScheduledRows.Count(row => !row.IsSkipped);

    public int UnscheduledCount => UnscheduledRows.Count;

    public int CompletedCount => CompletedRows.Count;

    public bool HasCompleted => CompletedRows.Count > 0;

    public bool IsScheduledEmpty => ScheduledCount == 0;

    /// <summary>
    /// "Nothing scheduled for this day." shows only when nothing is listed under the heading: a
    /// skipped row is listed, though it counts toward nothing (the owner's ruling of 2026-11-13).
    /// </summary>
    public bool ShowNothingScheduled => ScheduledRows.Count == 0;

    public bool IsUnscheduledEmpty => UnscheduledRows.Count == 0;

    public bool IsAllComplete
        => ScheduledCount == 0 && UnscheduledRows.Count == 0 && CompletedRows.Count > 0;

    [ObservableProperty]
    public partial bool IsCompletedExpanded { get; set; }

    // ---- Draft banner (compact inline summary above Scheduled) ----

    public bool ShowDraftBanner => _owner.HasDraft;

    public string DraftTitle => _owner.DraftTitle;

    public string DraftSummaryText => _owner.DraftSummaryText;

    public string? DraftRealityNote => _owner.DraftRealityNote;

    public bool HasDraftRealityNote => _owner.HasDraftRealityNote;

    // ---- Rebuild ----

    /// <summary>
    /// Rebuilds every section for the visible date. <paramref name="proposals"/> carries the
    /// active draft's pending blocks for ALL dates: same-date ones render in Scheduled and
    /// every proposal's task id is subtracted from Unscheduled, so no task shows twice.
    /// <paramref name="handoffs"/> names the one session per task that wears the NOTE tab
    /// (<see cref="CalendarViewModel.FindWaitingHandoffs"/>); every other row has none.
    /// </summary>
    internal void Rebuild(
        DateOnly date,
        IReadOnlyList<BlockOccurrence> occurrences,
        IReadOnlyList<ProposedBlock> proposals,
        IReadOnlySet<CalendarBlockId> conflicts,
        IReadOnlyDictionary<(CalendarBlockId, DateOnly), WaitingHandoff> handoffs)
    {
        if (date != _date)
        {
            _date = date;
            IsCompletedExpanded = false;
        }

        _projectNames = _projects.GetAll().ToDictionary(p => p.Id, p => p.Name);

        var ranks = _prioritySort.GetRankLookup(PlanningPeriod.ForToday(date));
        var today = _clock.Today;
        var now = TimeOnly.FromDateTime(_clock.Now.LocalDateTime);

        // One coverage read per rebuild, for every task a rule can appear under: the
        // Inbox tasks (Unscheduled) and the tasks behind today's one-off sessions.
        var inboxTasks = _inboxQuery.GetInboxTasks();
        var coverage = CoverageFor(inboxTasks, occurrences.Where(o => o.Date == date));

        var scheduled = new List<DailyRowViewModel>();
        var completed = new List<DailyRowViewModel>();
        // Suppresses the later completed-task sweep from adding a second row for a
        // task already represented today by one of its own session rows — display
        // dedup only. Populated whenever a one-off session's row renders done,
        // whatever the reason (its own Outcome, or the parent Task being completed
        // as a whole) — two rows for the same task on the same day would be a
        // display bug even when only one of them is a counted unit.
        var doneTaskIds = new HashSet<TaskId>();
        // Suppresses the later completed-task sweep's *count* for a task whose own
        // Done session already contributed its unit — separate from doneTaskIds
        // above, because a session can render done (task?.IsCompleted fallback in
        // BuildOccurrenceRow) without its own Outcome ever having become Done; only
        // an actual Done session should stop the sweep from counting the task.
        var doneCountedTaskIds = new HashSet<TaskId>();
        var openOccurrenceCount = 0;
        var doneOccurrenceCount = 0;
        var openSessionCount = 0;
        var doneSessionCount = 0;

        foreach (var occurrence in occurrences.Where(o => o.Date == date))
        {
            var block = occurrence.Block;
            var task = block.TaskId is { } taskId ? _tasks.GetById(taskId) : null;
            var row = BuildOccurrenceRow(occurrence, task, ranks, conflicts, today, now, coverage);
            // The map is keyed by original date (CalendarViewModel.FindWaitingHandoffs).
            if (handoffs.TryGetValue((block.Id, occurrence.OriginalDate), out var handoff))
            {
                row.AttachHandoff(handoff);
            }

            if (row.IsDone)
            {
                completed.Add(row);
                if (block.Recurrence is not null && !block.IsExternal)
                {
                    doneOccurrenceCount++;
                }
                else if (!block.IsExternal)
                {
                    if (block.TaskId is { } doneId)
                    {
                        doneTaskIds.Add(doneId);
                    }

                    // Counted strictly off this session's own Outcome, not row.IsDone:
                    // a sibling session still resolved NeedsMoreTime/DidntHappen also
                    // renders row.IsDone = true once the whole Task is completed (the
                    // OR in BuildOccurrenceRow), but its Outcome never became Done, so
                    // it must not add a second counted unit here. Every session
                    // actually marked Done is its own unit of work — a task with two
                    // Done sessions today is two units, not one.
                    if (block.Outcome == BlockOutcome.Done)
                    {
                        doneSessionCount++;
                        if (block.TaskId is { } countedId)
                        {
                            doneCountedTaskIds.Add(countedId);
                        }
                    }
                }
            }
            else if (row.HasRecordedOutcome)
            {
                // "Needs more time" / "Didn't happen": the session is settled history
                // for this day, and the task itself continues in Unscheduled — a task
                // never sits in Scheduled and Unscheduled at once. The open work is
                // counted through the task's other rows, not this resolved session.
                completed.Add(row);
            }
            else
            {
                scheduled.Add(row);
                if (block.IsExternal)
                {
                    // External events never count toward the day's task progress.
                }
                else if (block.Recurrence is not null)
                {
                    openOccurrenceCount++;
                }
                else
                {
                    // Every unresolved session is its own unit of remaining work.
                    openSessionCount++;
                }
            }
        }

        // A skipped occurrence of the day shown stays on the list, muted at its series time, so it
        // can be restored from here; it is the only place a skipped occurrence other than the one
        // the whole-task editor resolves can be restored. It counts toward nothing.
        foreach (var skipped in _calendar.GetSkippedOccurrences(date, date))
        {
            var task = skipped.Block.TaskId is { } taskId ? _tasks.GetById(taskId) : null;
            scheduled.Add(BuildSkippedRow(skipped, task));
        }

        // Two rows of one session on one day: their circles name their times.
        foreach (var session in scheduled.Concat(completed)
            .Where(row => row.ShowOccurrenceCheck && row.BlockId is not null)
            .GroupBy(row => row.BlockId)
            .Where(group => group.Count() > 1))
        {
            foreach (var row in session)
            {
                row.NamesTimeOnCircle = true;
            }
        }

        foreach (var proposal in proposals.Where(p => p.Date == date))
        {
            var task = _tasks.GetById(proposal.TaskId);
            scheduled.Add(DailyRowViewModel.ForProposal(
                this,
                proposal,
                task?.Title ?? "(deleted task)",
                ProjectNameFor(task?.ProjectId),
                task is null ? null : ranks.GetValueOrDefault(task.Id),
                task,
                conflicts.Contains(proposal.Id)));
        }

        var proposalTaskIds = proposals.Select(p => p.TaskId).ToHashSet();
        var unscheduled = new List<DailyRowViewModel>();
        var openTaskCount = 0;
        foreach (var task in inboxTasks)
        {
            if (proposalTaskIds.Contains(task.Id))
            {
                continue; // represented by an active proposal — never show twice
            }

            unscheduled.Add(BuildTaskRow(task, ranks, isDone: false, coverage.GetValueOrDefault(task.Id)));
            // A task only reaches Unscheduled once every session is resolved, so it
            // never overlaps with a session counted above — its own unit of work.
            openTaskCount++;
        }

        var completedTaskCount = 0;
        foreach (var task in _tasks.GetAll())
        {
            if (task.IsCompleted
                && task.CompletedAt is { } at
                && DateOnly.FromDateTime(at.LocalDateTime) == date)
            {
                // HashSet.Add returns false when the id was already present, so each
                // guard fires only the first time a task earns it today — display and
                // count are independent decisions and can disagree (see the
                // NeedsMoreTime-then-completed-task regression test).
                if (doneTaskIds.Add(task.Id))
                {
                    completed.Add(BuildTaskRow(task, ranks, isDone: true, null));
                }

                if (doneCountedTaskIds.Add(task.Id))
                {
                    completedTaskCount++;
                }
            }
        }

        var done = doneOccurrenceCount + doneSessionCount + completedTaskCount;
        var total = done + openOccurrenceCount + openSessionCount + openTaskCount;
        ProgressText = $"{done} of {total} complete";

        Replace(ScheduledRows, SortScheduled(scheduled));
        Replace(UnscheduledRows, SortUnscheduled(unscheduled));
        Replace(CompletedRows, SortCompleted(completed));
        SetEditingTask(_owner.EditingTaskId);

        if (CompletedRows.Count == 0)
        {
            IsCompletedExpanded = false;
        }

        OnPropertyChanged(nameof(HeadingText));
        OnPropertyChanged(nameof(ScheduledCount));
        OnPropertyChanged(nameof(UnscheduledCount));
        OnPropertyChanged(nameof(CompletedCount));
        OnPropertyChanged(nameof(HasCompleted));
        OnPropertyChanged(nameof(IsScheduledEmpty));
        OnPropertyChanged(nameof(ShowNothingScheduled));
        OnPropertyChanged(nameof(IsUnscheduledEmpty));
        OnPropertyChanged(nameof(IsAllComplete));
        OnPropertyChanged(nameof(ShowDraftBanner));
        OnPropertyChanged(nameof(DraftTitle));
        OnPropertyChanged(nameof(DraftSummaryText));
        OnPropertyChanged(nameof(DraftRealityNote));
        OnPropertyChanged(nameof(HasDraftRealityNote));
    }

    private DailyRowViewModel BuildOccurrenceRow(
        BlockOccurrence occurrence,
        TaskItem? task,
        IReadOnlyDictionary<TaskId, PriorityRank> ranks,
        IReadOnlySet<CalendarBlockId> conflicts,
        DateOnly today,
        TimeOnly now,
        IReadOnlyDictionary<TaskId, Coverage> coverage)
    {
        var block = occurrence.Block;
        var title = block.Title ?? task?.Title ?? "(deleted task)";
        // Only a session with its own title needs its parent named beneath it.
        var parentTitle = block.Title is not null && !block.IsExternal ? task?.Title : null;
        var projectName = ProjectNameFor(task?.ProjectId);
        // A repeating session is done per occurrence; a one-off by its own outcome,
        // or because its parent Task was completed as a whole.
        var isDone = block.Recurrence is not null
            ? occurrence.IsCompleted
            : block.Outcome == BlockOutcome.Done || task?.IsCompleted == true;
        // The occurrence's own end and length: a moved one's, else the session's.
        var elapsed = occurrence.Date < today || (occurrence.Date == today && occurrence.EndTime <= now);
        var length = (int)(occurrence.EndTime - occurrence.StartTime).TotalMinutes;
        var needsOutcome = block is { IsExternal: false, Recurrence: null }
            && block.Outcome == BlockOutcome.None && task?.IsCompleted != true && elapsed;

        var row = DailyRowViewModel.ForOccurrence(
            this,
            occurrence,
            title,
            parentTitle,
            projectName,
            task is null ? null : ranks.GetValueOrDefault(task.Id),
            task,
            conflicts.Contains(block.Id),
            isDone,
            needsOutcome);

        if (task is not null && block is { IsExternal: false, Recurrence: null })
        {
            row.TaskRow = CreateTaskRow(task);
            // A rule belongs under a session that is still pending, not a resolved one.
            if (!isDone && !row.HasRecordedOutcome)
            {
                row.CoverageView = new CoverageDisplay(coverage.GetValueOrDefault(task.Id), _clock.Today);
            }

            if (!isDone)
            {
                row.ScheduleEditor = new ScheduleFlyoutViewModel(
                    this, row, "Change time", "Change time",
                    occurrence.Date, occurrence.StartTime, length);
            }
        }
        else if (block is { IsExternal: false, Recurrence: not null, Kind: BlockKind.TaskSession } && !isDone)
        {
            // A repeating row's Change time moves this one occurrence, from where it sits now.
            row.ScheduleEditor = new ScheduleFlyoutViewModel(
                this, row, "Change time", "Change time",
                occurrence.Date, occurrence.StartTime, length);
        }

        return row;
    }

    /// <summary>
    /// A skipped occurrence's row: at its series date and times, never done (a completion it kept
    /// stays keyed where it is, but counts nowhere), never in conflict, and with nothing to act on
    /// but Restore.
    /// </summary>
    private DailyRowViewModel BuildSkippedRow(BlockOccurrence occurrence, TaskItem? task)
    {
        var block = occurrence.Block;
        return DailyRowViewModel.ForOccurrence(
            this,
            occurrence,
            block.Title ?? task?.Title ?? "(deleted task)",
            block.Title is not null && !block.IsExternal ? task?.Title : null,
            ProjectNameFor(task?.ProjectId),
            rank: null,
            task,
            isConflicted: false,
            isDone: false,
            needsOutcome: false,
            isSkipped: true);
    }

    private DailyRowViewModel BuildTaskRow(
        TaskItem task, IReadOnlyDictionary<TaskId, PriorityRank> ranks, bool isDone, Coverage? coverage)
    {
        var row = DailyRowViewModel.ForTask(
            this,
            task,
            _date,
            ProjectNameFor(task.ProjectId),
            ranks.GetValueOrDefault(task.Id),
            CreateTaskRow(task),
            isDone,
            needsReview: !isDone && _ai.TaskNeedsReview(task));
        if (!isDone)
        {
            row.CoverageView = new CoverageDisplay(coverage, _clock.Today);
            row.ScheduleEditor = new ScheduleFlyoutViewModel(
                this, row, "Schedule", "Schedule",
                _date,
                ScheduleFlyoutViewModel.DefaultStartFor(_date, _clock),
                (int)(task.EstimatedDuration ?? CalendarService.DefaultTaskBlockDuration).TotalMinutes);
        }

        return row;
    }

    private IReadOnlyDictionary<TaskId, Coverage> CoverageFor(
        IReadOnlyList<TaskItem> inboxTasks, IEnumerable<BlockOccurrence> dayOccurrences)
    {
        var tasks = inboxTasks.ToList();
        var seen = inboxTasks.Select(task => task.Id).ToHashSet();
        foreach (var block in dayOccurrences.Select(o => o.Block))
        {
            if (block is { IsExternal: false, Recurrence: null, TaskId: { } taskId }
                && seen.Add(taskId)
                && _tasks.GetById(taskId) is { } task)
            {
                tasks.Add(task);
            }
        }

        return _coverage.ForAll(tasks);
    }

    private TaskRowViewModel CreateTaskRow(TaskItem task)
        => new(
            task, _calendar, _clock, _notices,
            onRemoved: _ => _owner.NotifyTasksMutated(),
            refresh: _owner.Reload,
            projectName: ProjectNameFor(task.ProjectId),
            onEditRequested: row => _owner.OpenTaskEditorForTask(row.Task.Id));

    private string? ProjectNameFor(ProjectId? projectId)
        => projectId is { } id ? _projectNames.GetValueOrDefault(id) : null;

    private static void Replace(ObservableCollection<DailyRowViewModel> target, IEnumerable<DailyRowViewModel> rows)
    {
        target.Clear();
        foreach (var row in rows)
        {
            target.Add(row);
        }
    }

    // ---- Ordering ----

    /// <summary>Time obligations by start; ranked tasks by tier and ordinal; unranked by start.</summary>
    private static IEnumerable<DailyRowViewModel> SortScheduled(List<DailyRowViewModel> rows)
        => rows
            .OrderBy(ScheduledGroup)
            .ThenBy(r => ScheduledGroup(r) == 1 ? (int)r.Rank!.Tier : 0)
            .ThenBy(r => ScheduledGroup(r) == 1 ? r.Rank!.Rank : 0)
            .ThenBy(r => ScheduledGroup(r) == 1 ? TimeOnly.MinValue : r.StartTime ?? TimeOnly.MinValue)
            .ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.BlockId?.ToString() ?? string.Empty);

    private static int ScheduledGroup(DailyRowViewModel row)
        => row.Kind == DailyRowKind.Obligation ? 0 : row.Rank is not null ? 1 : 2;

    /// <summary>Tier, ordinal rank, deadline (overdue/today first), then capture order.</summary>
    private IEnumerable<DailyRowViewModel> SortUnscheduled(List<DailyRowViewModel> rows)
        => rows
            .OrderBy(r => r.Rank is null ? 1 : 0)
            .ThenBy(r => r.Rank is { } rank ? (int)rank.Tier : int.MaxValue)
            .ThenBy(r => r.Rank is { } rank ? rank.Rank : int.MaxValue)
            .ThenBy(r => DeadlineBucket(r.Task?.Deadline))
            .ThenBy(r => r.Task?.Deadline ?? DateOnly.MaxValue)
            .ThenBy(r => r.Task?.CreatedAt ?? DateTimeOffset.MaxValue)
            .ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.TaskId?.ToString() ?? string.Empty);

    private int DeadlineBucket(DateOnly? deadline)
        => deadline is null ? 2 : deadline <= _clock.Today ? 0 : 1;

    private static IEnumerable<DailyRowViewModel> SortCompleted(List<DailyRowViewModel> rows)
        => rows
            .OrderBy(r => r.Kind switch
            {
                DailyRowKind.Obligation => 0,
                DailyRowKind.Session => 1,
                _ => 2,
            })
            .ThenBy(r => r.StartTime ?? TimeOnly.MinValue)
            .ThenBy(r => r.CompletedAt ?? DateTimeOffset.MaxValue)
            .ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase);

    // ---- Row mutations. The mutation lambda is the write and nothing else: the owner's
    // guard `refresh` owns every rebuild, announce included. Whole-branch review,
    // blocking 2 — announcing from inside the mutation meant a throw anywhere in the
    // cross-view chain the announce reaches (Inbox reload, project refresh, a CanExecute
    // predicate that reads the store) was caught by the mutation arm and reported as
    // "that didn't save", on a write that had already committed. CalendarViewModel's
    // RebuildAndAnnounceIf keeps both halves of the old behaviour — the rebuild runs
    // whatever happened, the announce only when something changed — and still rebuilds
    // exactly once per gesture. ----

    /// <summary>
    /// Completes the row's task. Once that has saved, the Calendar's toast offers to mark the
    /// task's item done when the completion offer applies (Slice C); otherwise it stays silent.
    /// </summary>
    internal void CompleteTask(DailyRowViewModel row)
    {
        var completed = false;
        TryMutate(
            // The authoritative path reconciles any one-off session outcome with the
            // Task in one transaction; a no-op announces nothing.
            () => completed = row.TaskId is { } id && _calendar.CompleteTask(id),
            refresh: _owner.RebuildAndAnnounceIf(() => completed));
        if (completed && row.TaskId is { } taskId)
        {
            _owner.OfferCompletion(taskId);
        }
    }

    internal void ReopenRow(DailyRowViewModel row)
    {
        // A skipped row has no circle: an occurrence completed and then skipped keeps its
        // completion, and nothing here may take it away.
        if (row.IsSkipped)
        {
            return;
        }

        if (row.Kind == DailyRowKind.Obligation && row.BlockId is { } occurrenceId)
        {
            // Named by its original date: a row moved onto a day its series also occurs on
            // must never reopen that day's own occurrence.
            _owner.SetOccurrenceDone(occurrenceId, row.OriginalDate, done: false);
        }
        else if (row.Kind == DailyRowKind.Session && row.BlockId is { } sessionId)
        {
            // A session row also renders done when its parent Task was completed as
            // a whole (the OR in BuildOccurrenceRow) — and the completed-task sweep
            // then suppresses the task's own row, leaving this session as the only
            // way back. Clearing just this session's outcome would leave the task
            // complete, re-render the row identically, and strand an unresolved
            // session on a completed task; so undo here means the aggregate
            // inverse — reopen the Task, which clears its Done sessions with it.
            // The Week timeline's checkbox reopens a session too, so the rule lives
            // once on the owner and both surfaces call it. The row already knows its
            // task, so it passes the id rather than making the owner look it up.
            _owner.ReopenSession(sessionId, row.TaskId);
        }
        else if (row.Kind == DailyRowKind.Task && row.TaskId is { } taskId)
        {
            // Reopening a Task still clears every Done one-off session of it — the
            // inverse of completing the Task, which resolves them all together. The
            // write only; refresh below owns the rebuild and the announce alike.
            var reopened = false;
            TryMutate(
                () => reopened = _calendar.ReopenTask(taskId),
                refresh: _owner.RebuildAndAnnounceIf(() => reopened));
        }
    }

    /// <summary>
    /// Ticking carries the row's draft note; unticking takes the note back with the tick. The
    /// occurrence is named by its original date. A skipped occurrence has no circle to tick.
    /// </summary>
    internal void ToggleOccurrenceDone(DailyRowViewModel row, string? handoffNote)
    {
        if (row.BlockId is { } id && !row.IsSkipped)
        {
            _owner.SetOccurrenceDone(id, row.OriginalDate, !row.IsDone, row.IsDone ? null : handoffNote);
        }
    }

    /// <summary>
    /// Restore to the schedule: a moved or skipped occurrence goes back where its series puts
    /// it, named by its original date. One reload and one announcement when it changed; nothing
    /// announced when it was already there. Focus stays on its row, or the nearest row if the
    /// occurrence left the day shown. A restore that changed it is recorded on the ledger.
    /// </summary>
    internal void RestoreOccurrence(DailyRowViewModel row)
    {
        if (!row.ShowRestoreAction || row.BlockId is not { } id)
        {
            return;
        }

        var original = row.OriginalDate;
        var position = RowsInOrder().IndexOf(row);
        var restored = false;
        OccurrenceChange? change = null;
        TryMutate(
            () => restored = _calendar.RestoreOccurrence(id, original, out change),
            refresh: _owner.RebuildAndAnnounceIf(() => restored));
        if (change is not null)
        {
            _owner.Offer(_owner.OccurrenceEntry(change, PlaceChange.Move));
        }

        FocusOccurrenceRow(id, original, position);
    }

    /// <summary>The rows in the order the list shows them (Completed only while it is open).</summary>
    private List<DailyRowViewModel> RowsInOrder()
        => [.. ScheduledRows, .. UnscheduledRows, .. IsCompletedExpanded ? CompletedRows : []];

    /// <summary>
    /// Asks the view to focus the row of one occurrence (by session and original date), or the
    /// row now at <paramref name="position"/> when it is no longer on the list.
    /// </summary>
    private void FocusOccurrenceRow(CalendarBlockId id, DateOnly originalDate, int position)
    {
        var rows = RowsInOrder();
        var row = rows.FirstOrDefault(r => r.Kind == DailyRowKind.Obligation
                && r.BlockId == id && r.OriginalDate == originalDate)
            ?? (rows.Count == 0 ? null : rows[Math.Clamp(position, 0, rows.Count - 1)]);
        OccurrenceRowFocusRequested?.Invoke(row);
    }

    internal void Unschedule(DailyRowViewModel row)
    {
        if (row.BlockId is { } id)
        {
            _owner.UnscheduleBlock(id);
        }
    }

    /// <summary>Marks the source row "Editing" while its task's editor is open (frame 3a).</summary>
    internal void SetEditingTask(TaskId? taskId)
    {
        foreach (var row in ScheduledRows.Concat(UnscheduledRows).Concat(CompletedRows))
        {
            row.IsEditing = taskId is not null && row.TaskId == taskId;
        }
    }

    internal void EditRow(DailyRowViewModel row)
    {
        // A list row is task-scoped even when it shows a session (spec, Approach).
        if (row.TaskId is { } taskId)
        {
            _owner.OpenTaskEditorForTask(taskId);
        }
    }

    internal void Rerank(DailyRowViewModel row)
    {
        if (row.CanRerank && row.TaskId is { } taskId)
        {
            _owner.RequestRerank(taskId);
        }
    }

    /// <summary>The date the rows' headings measure against.</summary>
    internal DateOnly Today => _clock.Today;

    /// <summary>
    /// The rank flyout's trail for the day shown, titles from the task store. A read: a
    /// failure reports the read's own sentence, leaves the trail empty and returns false.
    /// </summary>
    internal bool LoadTrail(DailyRowViewModel row)
    {
        row.Trail.Clear();
        if (!row.CanRerank || row.TaskId is not { } taskId)
        {
            return true;
        }

        IReadOnlyList<RankTrailRowViewModel> trail = [];
        var read = TryRead(
            () => trail = RankTrailRowViewModel.Load(
                _prioritySort, _tasks, PlanningPeriod.ForToday(row.Date), taskId),
            RankTrailRowViewModel.LoadFailedText);
        foreach (var entry in trail)
        {
            row.Trail.Add(entry);
        }

        return read;
    }

    internal void RecordOutcome(
        DailyRowViewModel row, BlockOutcome outcome, TimeSpan? remaining, string? handoffNote)
    {
        if (row.BlockId is { } id)
        {
            _owner.RecordOutcome(id, outcome, remaining, handoffNote);
        }
    }

    internal void ApproveProposal(DailyRowViewModel row)
    {
        if (row.BlockId is { } id)
        {
            _owner.ApproveProposalBlock(id);
        }
    }

    internal void RemoveProposal(DailyRowViewModel row)
    {
        if (row.BlockId is { } id)
        {
            _owner.RemoveProposalBlock(id);
        }
    }

    // ---- Manual scheduling ----

    /// <summary>
    /// Applies a schedule form: new block for a task row, move+resize for a block row, and for a
    /// repeating row a move of that one occurrence (its series is untouched). Success refreshes
    /// once and asks the view to focus the scheduled row; a domain error keeps the task where it
    /// was and surfaces inline. A move to where the occurrence already sits changes nothing and
    /// announces nothing. A change that committed is recorded on the ledger: the schedule with the
    /// session it created, the move or resize of a session, the move of one occurrence.
    /// </summary>
    internal bool ConfirmSchedule(DailyRowViewModel row, ScheduleFlyoutViewModel editor)
    {
        if (row.TaskId is not { } taskId)
        {
            return false;
        }

        if (editor.Date is not { } date || editor.Start is not { } start)
        {
            editor.Error = "Pick a date and start time.";
            return false;
        }

        var day = DateOnly.FromDateTime(date.Date);
        var startTime = TimeOnly.FromTimeSpan(start);
        var duration = TimeSpan.FromMinutes((double)Math.Max(5, editor.DurationMinutes));
        var occurrence = row is { Kind: DailyRowKind.Obligation, IsRecurring: true, IsExternal: false, BlockId: { } seriesId }
            ? (Id: seriesId, Original: row.OriginalDate, Position: RowsInOrder().IndexOf(row))
            : ((CalendarBlockId Id, DateOnly Original, int Position)?)null;
        var changed = true;
        IUndoEntry? entry;
        try
        {
            if (occurrence is { } moving)
            {
                // One occurrence, named by its original date; the end is clamped before
                // midnight exactly as the one-off path's is.
                changed = _calendar.MoveOccurrence(
                    moving.Id, moving.Original, day, startTime, ClampedEnd(startTime, duration), out var change);
                // Kept where it is shown with only its length changed, it is a resize.
                var how = day == row.Date && startTime == row.StartTime ? PlaceChange.Resize : PlaceChange.Move;
                entry = change is null ? null : _owner.OccurrenceEntry(change, how);
            }
            else if (row.Kind == DailyRowKind.Session && row.BlockId is { } blockId)
            {
                // Saved as it was, it changes nothing and writes nothing, as the occurrence's
                // branch: a write would stamp the session and make the entry before it stale.
                // Focus still goes back to the row, as after a change.
                if (_calendar.GetBlock(blockId) is { } stored
                    && (stored.Date, stored.StartTime, stored.EndTime) == (day, startTime, ClampedEnd(startTime, duration)))
                {
                    RowFocusRequested?.Invoke(taskId);
                    return true;
                }

                // One operation: date, start, and end move together or not at all.
                _calendar.RescheduleSession(blockId, day, startTime, duration, out var rescheduled);
                entry = _owner.ChangeTimeEntry(rescheduled);
            }
            else
            {
                // The entry keeps the session the schedule created, by its id.
                _calendar.ScheduleTask(taskId, day, startTime, duration, out var scheduled);
                entry = _owner.ScheduledEntry(scheduled);
            }
        }
        catch (DomainException exception)
        {
            editor.Error = exception.Message;
            return false;
        }
        catch (SqliteException error)
        {
            // Task 10: same wording and same reasoning as CalendarViewModel's
            // StorageFailureNotice — this method never reloads on ANY exception path
            // (only NotifyTasksMutated below, on success, does), so the view is the one
            // thing this catch cannot vouch for; the missing reload says nothing about
            // the store either way.
            Log.Error(error, "A guarded schedule confirmation failed");
            editor.Error = "That didn't save, and what's on screen may be out of date. "
                + "Settings → About shows your data folder; the log is in its logs subfolder.";
            return false;
        }

        if (!changed)
        {
            // Already where it was asked to go: nothing written, nothing to reload or announce.
            return true;
        }

        if (entry is not null)
        {
            _owner.Offer(entry);
        }

        _owner.NotifyTasksMutated();
        if (occurrence is { } moved)
        {
            FocusOccurrenceRow(moved.Id, moved.Original, moved.Position);
        }
        else
        {
            RowFocusRequested?.Invoke(taskId);
        }

        return true;
    }

    /// <summary>
    /// Overlap and constraint warnings for the schedule form. Informative only. The occurrence
    /// being moved (its session and original date) is never its own overlap; another occurrence
    /// of the same session on that day is reported like any other block.
    /// </summary>
    internal string? DescribeScheduleWarnings(
        DailyRowViewModel row, DateOnly date, TimeOnly start, TimeSpan duration)
    {
        var end = ClampedEnd(start, duration);
        var warnings = new List<string>(2);

        var overlap = _calendar.GetOccurrences(date, date)
            .FirstOrDefault(o => !(o.Block.Id == row.BlockId && o.OriginalDate == row.OriginalDate)
                && o.StartTime < end && start < o.EndTime);
        if (overlap is not null)
        {
            var title = overlap.Block.Title
                ?? (overlap.Block.TaskId is { } id ? _tasks.GetById(id)?.Title : null)
                ?? "an untitled event";
            warnings.Add($"Overlaps {title} ({DailyRowViewModel.FormatRange(overlap.StartTime, overlap.EndTime)}).");
        }

        if (row.Task?.Constraints is { } constraints
            && ((constraints.NotBefore is { } notBefore && date < notBefore)
                || (constraints.EarliestTime is { } earliest && start < earliest)
                || (constraints.LatestTime is { } latest && end > latest)))
        {
            warnings.Add("Outside this task's scheduling constraints.");
        }

        return warnings.Count == 0 ? null : string.Join(" ", warnings);
    }

    /// <summary>Blocks never cross midnight (matches the calendar service's clamp).</summary>
    internal static TimeOnly ClampedEnd(TimeOnly start, TimeSpan duration)
    {
        var minutesToMidnight = (24 * 60) - (int)start.ToTimeSpan().TotalMinutes - 1;
        var minutes = Math.Clamp((int)duration.TotalMinutes, Math.Min(5, minutesToMidnight), minutesToMidnight);
        return start.AddMinutes(minutes);
    }

    // ---- Add task: both affordances open the one canonical Task editor ----

    /// <summary>
    /// New scheduled task for the visible date, prefilled with the sensible default
    /// slot (next quarter hour today, 9:00 elsewhere; 30 minutes). Saving persists
    /// the task and its session in one atomic operation.
    /// </summary>
    [RelayCommand]
    private void AddScheduledTask()
    {
        var start = ScheduleFlyoutViewModel.DefaultStartFor(_date, _clock);
        var endMinutes = Math.Min(
            start.ToTimeSpan().TotalMinutes + CalendarService.DefaultTaskBlockDuration.TotalMinutes,
            (24 * 60.0) - 1);
        _owner.OpenNewTaskEditorAt(
            _date, start, TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(endMinutes)));
    }

    /// <summary>New unscheduled task; the visible date prefills if scheduling is enabled.</summary>
    [RelayCommand]
    private void AddUnscheduledTask() => _owner.OpenNewUnscheduledTaskEditor(_date);
}
