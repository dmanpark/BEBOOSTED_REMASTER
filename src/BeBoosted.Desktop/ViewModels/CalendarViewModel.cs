using System.Collections.ObjectModel;
using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Settings;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Serilog;

namespace BeBoosted.Desktop.ViewModels;

public sealed partial class CalendarViewModel : GuardedViewModelBase
{
    /// <summary>Default drag/keyboard snap; fine snap is used with the platform modifier held.</summary>
    public const int SnapMinutes = 15;
    public const int FineSnapMinutes = 5;

    /// <summary>
    /// Task 10: shown by every toast-reporting catch below on a <see cref="SqliteException"/>
    /// that reaches it beside an already-handled <see cref="DomainException"/>. None of these
    /// sites reload on ANY exception path (only their success path does), so this class
    /// never re-verifies the view against the store after this catch — the view is the one
    /// thing it cannot vouch for, which is exactly <see cref="GuardedViewModelBase"/>'s own
    /// SqliteException wording. Reused verbatim rather than "Couldn't save — nothing was
    /// changed" (the editor catches' wording): that is a claim about the store, and the
    /// missing reload here neither confirms nor refutes it — it only leaves the view
    /// unverified, which is the one thing this comment needs to justify the wording above.
    /// </summary>
    private const string StorageFailureNotice =
        "That didn't save, and what's on screen may be out of date. "
        + "Settings → About shows your data folder; the log is in its logs subfolder.";

    private readonly AppSettings _settings;
    private readonly IClock _clock;
    private readonly CalendarService _calendar;
    private readonly ITaskRepository _tasks;
    private readonly PlanningService _planning;
    private readonly IProjectRepository _projects;
    private readonly SectionService _sections;
    private readonly InboxQueryService _inboxQuery;
    private readonly CalibrationService? _calibration;
    private readonly bool _initialized;

    private PlanningProposal? _activeDraft;
    private IReadOnlyList<UnplacedTask>? _lastUnplaced;

    /// <summary>
    /// The session's one ledger of undoable changes, newest first: plan approvals, deadline moves,
    /// swaps and pushes. The toast offers the newest entry, Ctrl+Z undoes the newest, and
    /// <see cref="UndoEntry"/> undoes any entry still on it, all by the same path.
    /// </summary>
    private readonly MutationLedger _ledger;

    /// <summary>The entry the visible undo toast offers (null = none).</summary>
    private IUndoEntry? _visibleToastEntry;

    public CalendarViewModel(
        AppSettings settings,
        IClock clock,
        CalendarService calendar,
        ITaskRepository tasks,
        PlanningService planning,
        IProjectRepository projects,
        SectionService sections,
        InboxQueryService inboxQuery,
        PrioritySortService prioritySort,
        AiService ai,
        CoverageService coverage,
        INoticeSink notices,
        CalibrationService? calibration = null)
        : base(notices)
    {
        _settings = settings;
        _clock = clock;
        _ledger = new MutationLedger(clock);
        _calendar = calendar;
        _tasks = tasks;
        _planning = planning;
        _projects = projects;
        _sections = sections;
        _inboxQuery = inboxQuery;
        _calibration = calibration;
        Daily = new DailyListViewModel(
            this, inboxQuery, prioritySort, ai, calendar, coverage, tasks, projects, clock, notices);
        VisibleDate = clock.Today;
        ViewKind = settings.GetLastCalendarView();
        _initialized = true;
        Reload();
    }

    /// <summary>The Today view's priority-first list (replaces the hourly timeline there).</summary>
    public DailyListViewModel Daily { get; }

    /// <summary>Raised when blocks changed in a way that can affect the Inbox queue.</summary>
    public event Action? DataChanged;

    /// <summary>Every open task — the set eligible to hold a rank this period.</summary>
    internal IReadOnlyList<TaskItem> OpenTasks => _tasks.GetOpen();

    /// <summary>Raised when a ranked row asks to be re-placed; the shell owns the surface.</summary>
    public event Action<TaskId>? RerankRequested;

    internal void RequestRerank(TaskId taskId) => RerankRequested?.Invoke(taskId);

    /// <summary>A session row or block asks for its Desk: the session and the occurrence date.</summary>
    public event Action<CalendarBlockId, DateOnly>? DeskRequested;

    internal void RequestDesk(CalendarBlockId id, DateOnly occurrenceDate) => DeskRequested?.Invoke(id, occurrenceDate);

    /// <summary>
    /// The Week's quiet "Sort projects" action, shown under the Week header. The shell owns
    /// the project sort and its gate; the Week only hosts the entry point.
    /// </summary>
    public IRelayCommand? ProjectSortCommand { get; private set; }

    /// <summary><c>Sort projects</c>, or <c>Re-sort projects</c> once the visible week has a project order.</summary>
    [ObservableProperty]
    public partial string ProjectSortActionText { get; internal set; } = "Sort projects";

    internal void AttachProjectSort(IRelayCommand command)
    {
        ProjectSortCommand = command;
        OnPropertyChanged(nameof(ProjectSortCommand));
    }

    /// <summary>
    /// The Horizon chip in the header's right-hand group, on Today and Week. The shell owns the
    /// drawer, its state and its count; the header only hosts the entry point, as the Week does
    /// the project sort's. The shell keeps the three values below in step.
    /// </summary>
    public IRelayCommand? HorizonCommand { get; private set; }

    /// <summary><c>Wk 45 · 4 deadlines</c>: the shell's chip text.</summary>
    [ObservableProperty]
    public partial string HorizonChipText { get; internal set; } = string.Empty;

    /// <summary><c>Open the Horizon, 4 deadlines</c>: the shell's accessible name for the chip.</summary>
    [ObservableProperty]
    public partial string HorizonChipAccessibleName { get; internal set; } = string.Empty;

    /// <summary>The Horizon is open: the chip shows checked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRightDrawerOpen))]
    public partial bool IsHorizonOpen { get; internal set; }

    /// <summary>The session ledger's drawer is open, in the Horizon's place (H3d); the shell keeps it in step.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRightDrawerOpen))]
    public partial bool IsLedgerOpen { get; internal set; }

    /// <summary>A drawer stands on the right, the Horizon or the ledger: the undo toast centres in the room beside it.</summary>
    public bool IsRightDrawerOpen => IsHorizonOpen || IsLedgerOpen;

    internal void AttachHorizon(IRelayCommand toggle)
    {
        HorizonCommand = toggle;
        OnPropertyChanged(nameof(HorizonCommand));
    }

    /// <summary>
    /// The Week allocation bar (Task E4): the visible week's scheduled minutes per project,
    /// largest first, with tasks that have no project as one last segment. Empty on Today
    /// and on a week with nothing scheduled.
    /// </summary>
    public IReadOnlyList<WeekAllocationSegmentViewModel> WeekAllocation { get; private set; } = [];

    public bool HasWeekAllocation => WeekAllocation.Count > 0;

    /// <summary><c>Scheduled hours by project: DECA 6 hours, …, no project 2 hours</c>; empty when there is no bar.</summary>
    public string WeekAllocationAccessibleName { get; private set; } = string.Empty;

    /// <summary>
    /// Raised after every <see cref="RefreshNow"/> — the view's 60-second tick — so a surface
    /// that draws "now" outside the timeline (the Desk's ruled strip) moves with it.
    /// </summary>
    public event Action? NowRefreshed;

    internal string? EstimateMarginNoteFor(TaskItem task)
    {
        if (_calibration?.ForTask(task.Id) is { } history)
        {
            return $"Past sessions of this task: {DurationText.Format(history.DemandedMinutes)} "
                + $"of {DurationText.Format(history.PlannedMinutes)} planned";
        }

        if (_calibration?.ForProject(task.ProjectId) is not { } projectCalibration)
        {
            return null;
        }

        var projectName = task.ProjectId is { } projectId
            ? _projects.GetById(projectId)?.Name
            : null;
        var owner = projectName is { Length: > 0 }
            ? string.Create(CultureInfo.InvariantCulture, $"Your {projectName} sessions")
            : "Your sessions";
        var ratio = projectCalibration.Ratio.ToString("0.0", CultureInfo.InvariantCulture);
        return $"{owner} run about {ratio}× estimate "
            + $"({projectCalibration.SampleSize} sessions)";
    }

    public ObservableCollection<DayColumnViewModel> Days { get; } = [];

    public ObservableCollection<CalendarBlockViewModel> ReviewBlocks { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTodayView))]
    [NotifyPropertyChangedFor(nameof(IsWeekView))]
    [NotifyPropertyChangedFor(nameof(HeaderTitle))]
    [NotifyPropertyChangedFor(nameof(HeaderMeta))]
    public partial CalendarViewKind ViewKind { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderTitle))]
    [NotifyPropertyChangedFor(nameof(HeaderMeta))]
    public partial DateOnly VisibleDate { get; set; }

    [ObservableProperty]
    public partial int ReviewNoticeCount { get; private set; }

    public bool HasReviewNotice => ReviewNoticeCount > 0;

    public string ReviewNoticeText => ReviewNoticeCount == 1
        ? "1 previous session needs an outcome."
        : $"{ReviewNoticeCount} previous sessions need an outcome.";

    public bool IsTodayView
    {
        get => ViewKind == CalendarViewKind.Today;
        set
        {
            if (value)
            {
                ViewKind = CalendarViewKind.Today;
            }
        }
    }

    public bool IsWeekView
    {
        get => ViewKind == CalendarViewKind.Week;
        set
        {
            if (value)
            {
                ViewKind = CalendarViewKind.Week;
            }
        }
    }

    public string HeaderTitle
    {
        get
        {
            if (ViewKind == CalendarViewKind.Today)
            {
                return VisibleDate.ToString("dddd, MMMM d", CultureInfo.CurrentCulture);
            }

            var (monday, sunday) = WeekRange(VisibleDate);
            return monday.Month == sunday.Month
                ? string.Create(
                    CultureInfo.CurrentCulture,
                    $"{monday.ToString("MMMM d", CultureInfo.CurrentCulture)} – {sunday.Day}")
                : string.Create(
                    CultureInfo.CurrentCulture,
                    $"{monday.ToString("MMM d", CultureInfo.CurrentCulture)} – {sunday.ToString("MMM d", CultureInfo.CurrentCulture)}");
        }
    }

    /// <summary>The ISO week number (Week view). Today stays quiet — the Daily list owns progress.</summary>
    public string HeaderMeta
    {
        get
        {
            if (ViewKind == CalendarViewKind.Week)
            {
                var (monday, _) = WeekRange(VisibleDate);
                return $"Week {ISOWeek.GetWeekOfYear(monday.ToDateTime(TimeOnly.MinValue))}";
            }

            return string.Empty;
        }
    }

    // ---- Task editor (centered modal, shared by every New/Edit entry point) ----

    /// <summary>The scrim shows while a scope-led editor is open.</summary>
    public bool IsTaskEditorOpen => ActiveTaskEditor is not null;

    [RelayCommand]
    private void OpenNewTaskEditor()
        => OpenNewWholeTaskEditor(VisibleDate, start: null, end: null, scheduled: false);

    /// <summary>New task prefilled with a schedule slot (empty Week-slot click, Today's Add task).</summary>
    public void OpenNewTaskEditorAt(DateOnly date, TimeOnly start, TimeOnly end)
        => OpenNewWholeTaskEditor(date, start, end, scheduled: true);

    /// <summary>New unscheduled task; the given date prefills if scheduling is turned on.</summary>
    public void OpenNewUnscheduledTaskEditor(DateOnly date)
        => OpenNewWholeTaskEditor(date, start: null, end: null, scheduled: false);

    /// <summary>
    /// New task from a project's own header: the same unscheduled editor the shell's
    /// New task button opens, with this project already chosen instead of "No project".
    /// </summary>
    internal void OpenNewTaskEditorInProject(ProjectId projectId)
    {
        var editor = OpenNewWholeTaskEditor(
            VisibleDate, start: null, end: null, scheduled: false, project: projectId);
        editor.SelectedProject = editor.ProjectOptions.FirstOrDefault(o => o.Id == projectId)
            ?? editor.SelectedProject;
    }

    /// <summary>
    /// Opens the session editor from a calendar block, scoped to the clicked
    /// occurrence (local sessions only).
    /// </summary>
    public void OpenTaskEditorForBlock(CalendarBlockId id, DateOnly? occurrenceDate = null)
        => OpenTaskEditorForBlock(id, occurrenceDate, CompletionOfferPlace.Calendar);

    /// <summary>
    /// <see cref="OpenTaskEditorForBlock(CalendarBlockId, DateOnly?)"/> from somewhere other than
    /// the Calendar: <paramref name="place"/> is where a completion saved in it is offered.
    /// </summary>
    internal void OpenTaskEditorForBlock(CalendarBlockId id, DateOnly? occurrenceDate, CompletionOfferPlace place)
    {
        _editorOfferPlace = place;
        if (_calendar.GetBlock(id) is not { Kind: BlockKind.TaskSession, IsExternal: false } session)
        {
            return;
        }

        OpenSessionEditorForBlock(id, occurrenceDate ?? session.Date);
    }

    /// <summary>
    /// Opens the whole-task editor from a task row (Inbox, Daily list, Projects):
    /// every session listed, none silently picked (the F-03 rule).
    /// </summary>
    public void OpenTaskEditorForTask(TaskId taskId) => OpenTaskEditorForTask(taskId, CompletionOfferPlace.Calendar);

    /// <summary>
    /// <see cref="OpenTaskEditorForTask(TaskId)"/> from somewhere other than the Calendar:
    /// <paramref name="place"/> is where a completion saved in it is offered (the project page's
    /// row, or nowhere for the Inbox and the Horizon).
    /// </summary>
    internal void OpenTaskEditorForTask(TaskId taskId, CompletionOfferPlace place)
    {
        _editorOfferPlace = place;
        OpenWholeTaskEditor(taskId);
    }

    /// <summary>Where the open task editor came from, and so where a completion saved in it is offered.</summary>
    private CompletionOfferPlace _editorOfferPlace = CompletionOfferPlace.Calendar;

    /// <summary>
    /// Raised when the task editor opened from the project page saves a completion, for the page
    /// to offer under the row (the shell passes it on). The Calendar's toast is not that page's.
    /// </summary>
    internal event Action<TaskId>? CompletedFromProjectEditor;

    /// <summary>
    /// Whether the Calendar is the screen showing; the shell sets it. The toast is never set while
    /// it is not, so a completion offer never waits behind another screen.
    /// </summary>
    internal Func<bool> IsActiveScreen { get; set; } = () => true;

    /// <summary>
    /// The occurrence a task-level edit means: today's when the series occurs today,
    /// otherwise the most recent elapsed occurrence, otherwise the anchor (a series
    /// that only starts in the future). A one-off session is its own occurrence —
    /// completing it from the anchor date was never wrong for those. The rule walks
    /// original dates, the series' own: today's occurrence is the one the series puts on
    /// today, wherever a move took it and whether or not it was skipped, so the editor
    /// opens on it with its move or its skip showing. No occurrence read is needed for that.
    /// </summary>
    internal DateOnly EditorOccurrenceFor(Domain.Calendar.CalendarBlock session)
    {
        if (session.Recurrence is null)
        {
            return session.Date;
        }

        var today = _clock.Today;
        var horizon = today.AddDays(-366);
        for (var date = today; date >= session.Date && date >= horizon; date = date.AddDays(-1))
        {
            if (session.OccursOn(date))
            {
                return date;
            }
        }

        return session.Date;
    }

    /// <summary>
    /// The one per-occurrence completion path (repeating sessions): persists the
    /// requested state and, only when something actually changed, announces it exactly
    /// once. The mutation lambda is the write and nothing else — whole-branch review,
    /// blocking 2: <see cref="DataChanged"/> reaches the Inbox reload, the project
    /// refresh and a CanExecute predicate that reads the store, so announcing from
    /// inside the mutation made any failure in that chain — strictly after the write had
    /// committed — come out as "that didn't save". It belongs in <c>refresh</c>, where
    /// the guard reports it as the refresh failure it is. One rebuild either way:
    /// <see cref="RebuildAndAnnounceIf"/> reloads once and announces once.
    /// <paramref name="handoffNote"/> ("Where I stopped") is written with a completion in the
    /// same write; a blank one writes nothing, and reopening ignores it. A completion is recorded
    /// on the ledger (<c>Marked “Gym” done</c>); a reopening is not an entry (ruling 6).
    /// </summary>
    public void SetOccurrenceDone(
        CalendarBlockId id, DateOnly occurrenceDate, bool done, string? handoffNote = null)
    {
        var changed = false;
        RecordedOutcome? recorded = null;
        TryMutate(
            () => changed = done
                ? _calendar.CompleteOccurrence(id, occurrenceDate, handoffNote, out recorded)
                : _calendar.SetOccurrenceCompletion(id, occurrenceDate, completed: false),
            refresh: RebuildAndAnnounceIf(() => changed));
        if (recorded is not null)
        {
            Offer(OutcomeEntry(recorded));
        }
    }

    // ---- Scope-led editors (F-03): the ActiveTaskEditor slot ----

    /// <summary>The open scope-led editor: WholeTaskEditorViewModel or SessionEditorViewModel.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTaskEditorOpen))]
    public partial object? ActiveTaskEditor { get; private set; }

    /// <summary>The task whose row shows the "Editing" chip behind the scrim (frame 3a).</summary>
    internal TaskId? EditingTaskId { get; private set; }

    /// <summary>The block that keeps its lime halo behind the scrim (frame 3b).</summary>
    internal CalendarBlockId? EditingBlockId { get; private set; }

    partial void OnActiveTaskEditorChanged(object? value)
    {
        EditingTaskId = value switch
        {
            WholeTaskEditorViewModel wholeTask => wholeTask.TaskId,
            SessionEditorViewModel session => session.TaskId,
            _ => null,
        };
        EditingBlockId = value is SessionEditorViewModel scoped ? scoped.SessionId : null;
        foreach (var day in Days)
        {
            foreach (var block in day.Blocks)
            {
                block.IsBeingEdited = block.Id == EditingBlockId;
            }
        }

        Daily.SetEditingTask(EditingTaskId);
    }

    /// <summary>Non-null only while a session editor is pushed from the whole-task editor.</summary>
    internal EditorNavigation? Navigation { get; private set; }

    /// <summary>Raised on return to the whole-task editor: the row whose Edit button regains focus.</summary>
    public event Action<CalendarBlockId?>? EditorRowFocusRequested;

    internal void CloseActiveEditor()
    {
        Navigation = null;
        ActiveTaskEditor = null;
    }

    /// <summary>Opens the whole-task editor: every session listed, no silent selection.</summary>
    internal WholeTaskEditorViewModel? OpenWholeTaskEditor(TaskId taskId)
    {
        if (_calendar.GetTask(taskId) is not { } task)
        {
            return null;
        }

        Navigation = null;
        var editor = new WholeTaskEditorViewModel(
            this, BuildProjectOptions(task.ProjectId), task, _calendar.GetSessionsForTask(taskId));
        ActiveTaskEditor = editor;
        return editor;
    }

    internal IReadOnlyList<CalendarBlock> SessionsForTask(TaskId taskId)
        => _calendar.GetSessionsForTask(taskId);

    /// <summary>
    /// Pushes the session editor for one Schedule row. A repeating row resolves
    /// its occurrence by the F-15 rule (today's, else most recent elapsed, else
    /// the anchor); the THIS OCCURRENCE label always names the resolved date.
    /// </summary>
    internal SessionEditorViewModel? OpenSessionEditorFromWholeTask(
        WholeTaskEditorViewModel parent, CalendarBlockId sessionId)
    {
        if (_calendar.GetBlock(sessionId) is not { } block)
        {
            return null;
        }

        var occurrence = block.Recurrence is null ? block.Date : EditorOccurrenceFor(block);
        var editor = OpenSessionEditorForBlock(sessionId, occurrence);
        if (editor is not null)
        {
            Navigation = new EditorNavigation(parent, sessionId);
        }

        return editor;
    }

    /// <summary>
    /// The gated promotion out of a session editor: the whole-task editor takes
    /// over with no return leg — closing it restores the original invoker.
    /// </summary>
    internal void PromoteToWholeTask(SessionEditorViewModel editor)
    {
        Navigation = null;
        OpenWholeTaskEditor(editor.TaskId);
    }

    /// <summary>
    /// Escape steps out one level: an open confirmation or gate dismisses first;
    /// a pushed session editor returns to its whole-task parent; the top level
    /// closes (the window restores the invoker's focus).
    /// </summary>
    public void EscapeTaskEditor()
    {
        switch (ActiveTaskEditor)
        {
            case WholeTaskEditorViewModel wholeTask when wholeTask.DismissActivePrompt():
                return;
            case SessionEditorViewModel session when session.DismissActivePrompt():
                return;
            case SessionEditorViewModel when Navigation is { Parent: not null } navigation:
                ReturnToWholeTask(refreshed: true, navigation.ReturnRowId);
                return;
            default:
                CloseActiveEditor();
                return;
        }
    }

    /// <summary>Pops the push: the parent whole-task editor returns, refreshed, with row focus.</summary>
    internal void ReturnToWholeTask(bool refreshed, CalendarBlockId? focusRowId)
    {
        var parent = Navigation?.Parent;
        Navigation = null;
        if (parent is null)
        {
            CloseActiveEditor();
            return;
        }

        ActiveTaskEditor = parent;
        if (refreshed)
        {
            parent.RefreshSessions();
        }

        EditorRowFocusRequested?.Invoke(focusRowId);
    }

    /// <summary>
    /// Persists only. Reloads and announces exactly once on success and advances
    /// the editor's dirty snapshot. NEVER navigates — callers decide what follows.
    /// A save with nothing changed writes nothing (H3e): it succeeds and reloads as any
    /// save does, and announces nothing.
    /// </summary>
    internal bool TrySaveWholeTask(WholeTaskEditorViewModel editor)
    {
        if (editor.ShowInlineSchedule && editor.InlineSchedule.HasEndBeforeStart)
        {
            // Frame 4n (create mode): the END-pinned field message is
            // authoritative — no repository call, no announcement, no Error.
            return false;
        }

        try
        {
            var changed = true;
            TaskId? completedNow = null;
            if (editor.TaskId is { } taskId)
            {
                // Read before the save, which checks everything as it always has: whether this
                // save is the one that completes the task, for the completion offer after it.
                var wasOpen = _calendar.GetTask(taskId) is { IsCompleted: false };
                var completion = editor.ShowCompletion
                    ? new TaskCompletionRequest(_clock.Today, editor.IsCompleted)
                    : null;
                _calendar.UpdateTaskDetails(taskId, editor.BuildDetails(), completion, out changed);
                completedNow = wasOpen && changed && completion is { Completed: true } ? taskId : null;
            }
            else
            {
                TaskScheduleRequest? schedule = null;
                if (editor.ShowInlineSchedule)
                {
                    schedule = editor.InlineSchedule.TryBuildSchedule(out var scheduleError);
                    if (schedule is null)
                    {
                        editor.Error = scheduleError;
                        return false;
                    }
                }

                _calendar.CreateTask(editor.BuildDetails(), schedule);
            }

            editor.MarkSaved();
            RebuildAfterSave(changed);
            if (completedNow is { } completed)
            {
                OfferWhereTheEditorCameFrom(completed);
            }

            return true;
        }
        catch (DomainException exception)
        {
            editor.Error = exception.Message;
            return false;
        }
        catch (SqliteException)
        {
            editor.Error = "Couldn't save — nothing was changed. Try again.";
            return false;
        }
    }

    /// <summary>
    /// After an editor's save: the view is rebuilt either way, and the other surfaces are told
    /// only when the save wrote something.
    /// </summary>
    private void RebuildAfterSave(bool changed)
    {
        if (changed)
        {
            NotifyTasksMutated();
        }
        else
        {
            Reload();
        }
    }

    internal void SaveWholeTask(WholeTaskEditorViewModel editor)
    {
        if (TrySaveWholeTask(editor))
        {
            CloseActiveEditor();
        }
    }

    /// <summary>
    /// Create mode: one atomic CreateTask, with the inline first session when revealed.
    /// <paramref name="project"/> is the project the task is started from, which it belongs
    /// to: its picker lists that project even when it is Done.
    /// </summary>
    internal WholeTaskEditorViewModel OpenNewWholeTaskEditor(
        DateOnly date, TimeOnly? start, TimeOnly? end, bool scheduled, ProjectId? project = null)
    {
        Navigation = null;
        var editor = new WholeTaskEditorViewModel(
            this, BuildProjectOptions(project), date, start, end, scheduled);
        ActiveTaskEditor = editor;
        return editor;
    }

    /// <summary>Add session (edit mode): pushes the session editor in New mode.</summary>
    internal SessionEditorViewModel? OpenAddSessionEditor(WholeTaskEditorViewModel parent)
    {
        if (parent.TaskId is not { } taskId || _calendar.GetTask(taskId) is not { } task)
        {
            return null;
        }

        var editor = new SessionEditorViewModel(
            this, SessionEditorMode.New, task, TaskContextFor(task), session: null,
            occurrenceDate: null, isOccurrenceCompleted: false, occurrenceException: null,
            _calendar.GetSessionsForTask(taskId));
        editor.Schedule.LoadDefaults(VisibleDate, new TimeOnly(9, 0), new TimeOnly(10, 0));
        editor.MarkSaved();
        ActiveTaskEditor = editor;
        Navigation = new EditorNavigation(parent, ReturnRowId: null);
        return editor;
    }

    /// <summary>
    /// One confirmed row removal, recorded on the ledger; the whole-task editor stays open and
    /// refreshes.
    /// </summary>
    internal void RemoveSessionFromEditor(WholeTaskEditorViewModel editor, CalendarBlockId sessionId)
    {
        try
        {
            Offer(RemovalEntry(_calendar.UnscheduleSession(sessionId)));
            editor.ScheduleNotice = null;
            editor.Error = null; // an earlier failure never outlives this success
            NotifyTasksMutated();
            editor.RefreshSessions();
        }
        catch (DomainException) when (_calendar.GetBlock(sessionId) is null)
        {
            // Stale is a fact about the block, not about exception wording.
            editor.ScheduleNotice = "That session was already removed — the list has been updated.";
            editor.RefreshSessions();
        }
        catch (DomainException exception)
        {
            editor.Error = exception.Message;
        }
        catch (SqliteException)
        {
            editor.Error = "Couldn't save — nothing was changed. Try again.";
        }
    }

    /// <summary>
    /// Every block of the task in one transaction, recorded on the ledger when there was one to
    /// remove; the task and the editor survive.
    /// </summary>
    internal void UnscheduleAllFromEditor(WholeTaskEditorViewModel editor)
    {
        try
        {
            var removed = _calendar.UnscheduleAllSessions(editor.TaskId!.Value);
            if (removed.Sessions.Count > 0)
            {
                Offer(RemovalEntry(removed));
            }

            editor.ScheduleNotice = null;
            editor.Error = null; // an earlier failure never outlives this success
            NotifyTasksMutated();
            editor.RefreshSessions();
        }
        catch (DomainException exception)
        {
            editor.Error = exception.Message;
        }
        catch (SqliteException)
        {
            editor.Error = "Couldn't save — nothing was changed. Try again.";
        }
    }

    /// <summary>
    /// Deletes the task with every schedule, recorded on the ledger (a repeating schedule counts as
    /// one session); only the whole-task editor offers this.
    /// </summary>
    internal void DeleteTaskFromWholeTaskEditor(WholeTaskEditorViewModel editor)
    {
        try
        {
            var deleted = _calendar.DeleteTask(editor.TaskId!.Value);
            Offer(new DeleteTaskUndoEntry(
                _calendar, deleted, UndoEntryText.Deleted(deleted.Title, deleted.Sessions.Count)));
            NotifyTasksMutated();
            CloseActiveEditor();
        }
        catch (DomainException exception)
        {
            editor.Error = exception.Message;
        }
        catch (SqliteException)
        {
            editor.Error = "Couldn't save — nothing was changed. Try again.";
        }
    }

    /// <summary>
    /// Opens the session editor for a calendar block, scoped to the clicked
    /// occurrence. External and orphaned blocks quietly no-op, like the legacy path.
    /// <paramref name="occurrenceDate"/> is the occurrence's original date: a moved
    /// occurrence opens on the date the series puts it, with its move showing.
    /// </summary>
    internal SessionEditorViewModel? OpenSessionEditorForBlock(CalendarBlockId id, DateOnly occurrenceDate)
    {
        if (_calendar.GetBlock(id) is not { Kind: BlockKind.TaskSession, IsExternal: false } session
            || session.TaskId is not { } taskId
            || _calendar.GetTask(taskId) is not { } task)
        {
            return null;
        }

        var mode = session.Recurrence is null ? SessionEditorMode.OneOff : SessionEditorMode.Repeating;
        var completed = mode == SessionEditorMode.Repeating
            && _calendar.IsOccurrenceCompleted(id, occurrenceDate);
        var exception = mode == SessionEditorMode.Repeating
            ? _calendar.GetOccurrenceException(id, occurrenceDate)
            : null;
        var editor = new SessionEditorViewModel(
            this, mode, task, TaskContextFor(task), session, occurrenceDate, completed, exception,
            _calendar.GetSessionsForTask(taskId));
        // A top-level open has no push to return to; a pushed open (the whole-task
        // Schedule row) re-establishes Navigation right after this call.
        Navigation = null;
        ActiveTaskEditor = editor;
        return editor;
    }

    /// <summary>"DECA · due Sun, Aug 16" — project and deadline context for the session editor.</summary>
    private string TaskContextFor(TaskItem task)
    {
        var parts = new List<string>();
        if (task.ProjectId is { } projectId
            && _projects.GetAll().FirstOrDefault(p => p.Id == projectId) is { } project)
        {
            parts.Add(project.Name);
        }

        if (task.Deadline is { } due)
        {
            parts.Add($"due {due.ToString("ddd, MMM d", CultureInfo.InvariantCulture)}");
        }

        return string.Join(" · ", parts);
    }

    /// <summary>Stale is a fact about the block being gone — never inferred from text.</summary>
    private bool SessionIsGone(SessionEditorViewModel editor)
        => editor.SessionId is { } id && _calendar.GetBlock(id) is null;

    internal void CancelSession(SessionEditorViewModel editor)
    {
        if (Navigation is { Parent: not null } navigation)
        {
            ReturnToWholeTask(refreshed: true, navigation.ReturnRowId);
        }
        else
        {
            CloseActiveEditor();
        }
    }

    /// <summary>
    /// Persists only. Reloads and announces exactly once on success and advances
    /// the editor's dirty snapshot. NEVER navigates — callers decide what follows.
    /// savedSessionId: the edited block's id, or the id AddSession returned in New
    /// mode, so the caller can focus the exact new row. A save with nothing changed
    /// writes nothing (H3e): it succeeds and reloads as any save does, and announces
    /// nothing.
    /// </summary>
    internal bool TrySaveSession(SessionEditorViewModel editor, out CalendarBlockId? savedSessionId)
    {
        savedSessionId = null;
        if (editor.Schedule.HasEndBeforeStart)
        {
            // Frame 4n: the END-pinned field message is authoritative — no
            // repository call, no announcement, and no generic Error line.
            return false;
        }

        var schedule = editor.Schedule.TryBuildSchedule(out var fieldError);
        if (schedule is null)
        {
            editor.Error = fieldError;
            return false;
        }

        // Title is session-editor-only state, not a ScheduleFieldsViewModel field
        // (that type is shared with the whole-task editor's inline schedule), so
        // it's attached here rather than built into TryBuildSchedule.
        schedule = schedule with { Title = editor.SessionTitle };

        // The opened occurrence's staged move (or restore) rides the same save.
        if (!editor.TryBuildOccurrenceExceptionRequest(out var occurrenceException, out var moveError))
        {
            editor.Error = moveError;
            return false;
        }

        try
        {
            var changed = true;
            if (editor.Mode == SessionEditorMode.New)
            {
                savedSessionId = _calendar.AddSession(editor.TaskId, schedule).Id;
            }
            else
            {
                var occurrenceCompletion =
                    editor.Mode == SessionEditorMode.Repeating && editor.Schedule.RepeatsWeekly
                        ? new TaskCompletionRequest(
                            editor.OccurrenceDate!.Value, editor.IsOccurrenceCompleted)
                        : null;
                _calendar.UpdateSessionSchedule(
                    editor.TaskId, editor.SessionId!.Value, schedule, occurrenceCompletion, occurrenceException,
                    out changed);
                savedSessionId = editor.SessionId;
            }

            editor.MarkSaved();
            RebuildAfterSave(changed);
            return true;
        }
        catch (DomainException) when (SessionIsGone(editor))
        {
            editor.IsStale = true;
            return false;
        }
        catch (DomainException exception)
        {
            editor.Error = exception.Message;
            return false;
        }
        catch (SqliteException)
        {
            editor.Error = "Couldn't save — nothing was changed. Try again.";
            return false;
        }
    }

    internal void SaveSession(SessionEditorViewModel editor)
    {
        if (TrySaveSession(editor, out var savedSessionId))
        {
            if (Navigation is { Parent: not null } navigation)
            {
                // A successful child mutation supersedes the parent's earlier
                // failure line; Cancel/Escape returns never touch it.
                navigation.Parent.Error = null;
                // The saved id (the edited row, or the block AddSession created)
                // is exactly the row whose Edit button regains focus.
                ReturnToWholeTask(refreshed: true, savedSessionId);
            }
            else
            {
                CloseActiveEditor();
            }
        }
    }

    /// <summary>Remove this session / Remove schedule: one confirmed block removal, recorded on the ledger.</summary>
    internal void RemoveSessionFromSessionEditor(SessionEditorViewModel editor)
    {
        try
        {
            Offer(RemovalEntry(_calendar.UnscheduleSession(editor.SessionId!.Value)));
            NotifyTasksMutated();
            if (Navigation is { Parent: not null } navigation)
            {
                // A successful child removal supersedes the parent's earlier
                // failure line; failed removals never reach this branch.
                navigation.Parent.Error = null;
                // The removed row is gone; focus falls back to the editor default.
                ReturnToWholeTask(refreshed: true, focusRowId: null);
            }
            else
            {
                CloseActiveEditor();
            }
        }
        catch (DomainException) when (SessionIsGone(editor))
        {
            editor.IsStale = true;
        }
        catch (DomainException exception)
        {
            editor.Error = exception.Message;
        }
        catch (SqliteException)
        {
            editor.Error = "Couldn't save — nothing was changed. Try again.";
        }
    }

    /// <summary>
    /// Skip this occurrence, from the session editor, after its gate: one write, recorded on the
    /// ledger, then one reload and one announcement, and the editor closes (or returns to the
    /// whole-task editor it was pushed from, as a save does). A refusal stays inline in the open
    /// editor.
    /// </summary>
    internal void SkipOccurrenceFromSessionEditor(SessionEditorViewModel editor)
        => ApplyOccurrenceChangeFromSessionEditor(editor, _calendar.SkipOccurrence);

    /// <summary>Restore to the schedule, from a skipped occurrence's editor: as Skip.</summary>
    internal void RestoreOccurrenceFromSessionEditor(SessionEditorViewModel editor)
        => ApplyOccurrenceChangeFromSessionEditor(editor, _calendar.RestoreOccurrence);

    /// <summary>One occurrence's skip or restore, handing back what it changed (null when nothing).</summary>
    private delegate bool OccurrenceWrite(CalendarBlockId id, DateOnly occurrenceDate, out OccurrenceChange? change);

    private void ApplyOccurrenceChangeFromSessionEditor(SessionEditorViewModel editor, OccurrenceWrite write)
    {
        if (editor.SessionId is not { } sessionId || editor.OccurrenceDate is not { } original)
        {
            return;
        }

        try
        {
            // False: nothing changed, so nothing is recorded, reloads or announces.
            if (write(sessionId, original, out var change))
            {
                if (change is not null)
                {
                    Offer(OccurrenceEntry(change, PlaceChange.Move));
                }

                NotifyTasksMutated();
            }
        }
        catch (DomainException) when (SessionIsGone(editor))
        {
            editor.IsStale = true;
            return;
        }
        catch (DomainException exception)
        {
            editor.Error = exception.Message;
            return;
        }
        catch (SqliteException)
        {
            editor.Error = "Couldn't save — nothing was changed. Try again.";
            return;
        }

        if (Navigation is { Parent: not null } navigation)
        {
            navigation.Parent.Error = null;
            ReturnToWholeTask(refreshed: true, sessionId);
        }
        else
        {
            CloseActiveEditor();
        }
    }

    /// <summary>
    /// Delete path for a repeating block (Delete key or UI): opens the session
    /// editor on the rendered occurrence with the Remove-schedule confirmation
    /// already active — removal is never silent, and never deletes the task.
    /// </summary>
    public void RequestDeleteBlock(CalendarBlockId id, DateOnly occurrenceDate)
    {
        var editor = OpenSessionEditorForBlock(id, occurrenceDate);
        editor?.RequestRemoveCommand.Execute(null);
    }

    /// <summary>
    /// The task editor's project picker: Active projects, then Paused, each by name. A Done
    /// project is listed (last) only when <paramref name="current"/> is the task's own
    /// project (an existing task's, or the project a new task is started from), so the
    /// editor keeps it where it is.
    /// </summary>
    private List<ProjectOptionViewModel> BuildProjectOptions(ProjectId? current = null)
    {
        var options = new List<ProjectOptionViewModel> { new(null, "No project", null) };
        options.AddRange(_projects.GetAll()
            .Where(p => p.Status != ProjectStatus.Done || p.Id == current)
            .OrderBy(p => p.Status)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => new ProjectOptionViewModel(p.Id, p.Name, p.AccentColor)));
        return options;
    }

    /// <summary>
    /// The task editor's Item picker for <paramref name="projectId"/>: <c>None</c>, then each
    /// Tracker's and Sequence's open items under the section's title, in section and item order.
    /// Done items follow, dimmed, under <c>DONE</c>, each naming its section. A Dropped item is left out unless it is
    /// <paramref name="current"/>, the task's own; then it comes last, under <c>DROPPED</c>, so
    /// the editor keeps it where it is (the project picker's Done rule). No project, only <c>None</c>.
    /// </summary>
    internal List<ItemOptionViewModel> BuildItemOptions(ProjectId? projectId, SectionItemId? current)
    {
        var options = new List<ItemOptionViewModel> { ItemOptionViewModel.NoItem() };
        if (projectId is not { } id)
        {
            return options;
        }

        var done = new List<ItemOptionViewModel>();
        ItemOptionViewModel? dropped = null;
        foreach (var section in _sections.GetSections(id)
            .Where(s => s.Kind is SectionKind.Tracker or SectionKind.Sequence))
        {
            var items = _sections.GetItems(section.Id);
            var open = items.Where(i => i.Status is not (ItemStatus.Done or ItemStatus.Dropped)).ToList();
            if (open.Count > 0)
            {
                options.Add(ItemOptionViewModel.Heading(section.Title.ToUpperInvariant()));
                options.AddRange(open.Select(i => ItemOptionViewModel.ForItem(i.Id, i.Title, dimmed: false)));
            }

            done.AddRange(items
                .Where(i => i.Status == ItemStatus.Done)
                .Select(i => ItemOptionViewModel.ForItem(i.Id, i.Title, dimmed: true, sectionName: section.Title)));
            if (items.FirstOrDefault(i => i.Status == ItemStatus.Dropped && i.Id == current) is { } own)
            {
                dropped = ItemOptionViewModel.ForItem(own.Id, own.Title, dimmed: true);
            }
        }

        if (done.Count > 0)
        {
            options.Add(ItemOptionViewModel.Heading("DONE"));
            options.AddRange(done);
        }

        if (dropped is not null)
        {
            options.Add(ItemOptionViewModel.Heading("DROPPED"));
            options.Add(dropped);
        }

        return options;
    }

    // ---- Navigation ----

    partial void OnViewKindChanged(CalendarViewKind value)
    {
        if (_initialized)
        {
            PreferenceWriteGuard.BestEffort(() => _settings.SetLastCalendarView(value));
            Reload();
        }

        OnPropertyChanged(nameof(IsTodayView));
        OnPropertyChanged(nameof(IsWeekView));
    }

    partial void OnVisibleDateChanged(DateOnly value)
    {
        if (_initialized)
        {
            Reload();
        }
    }

    [RelayCommand]
    private void GoPrevious() => VisibleDate = VisibleDate.AddDays(ViewKind == CalendarViewKind.Week ? -7 : -1);

    [RelayCommand]
    private void GoNext() => VisibleDate = VisibleDate.AddDays(ViewKind == CalendarViewKind.Week ? 7 : 1);

    [RelayCommand]
    private void GoToToday() => VisibleDate = _clock.Today;

    // ---- Plan drafts ----

    public bool HasDraft => _activeDraft is { State: ProposalState.Draft } draft && draft.PendingBlocks.Any();

    /// <summary>Week keeps the floating draft card; Today shows an inline banner instead.</summary>
    public bool ShowFloatingDraftCard => HasDraft && IsWeekView;

    public string DraftTitle => _activeDraft?.Period.Kind == PlanningPeriodKind.Today
        ? "Plan draft · Today"
        : "Plan draft · This week";

    public string DraftSummaryText
    {
        get
        {
            if (_activeDraft is not { } draft)
            {
                return string.Empty;
            }

            var pending = draft.PendingBlocks.ToList();
            var taskCount = pending.Select(b => b.TaskId).Distinct().Count();
            var unscheduled = _lastUnplaced?.Count ?? 0;
            var text = $"{pending.Count} session{(pending.Count == 1 ? string.Empty : "s")} proposed · "
                + $"{taskCount} task{(taskCount == 1 ? string.Empty : "s")} scheduled";
            return unscheduled > 0
                ? $"{text} · {unscheduled} remain{(unscheduled == 1 ? "s" : string.Empty)} unscheduled"
                : text;
        }
    }

    public string? DraftLeftoverNote => _lastUnplaced is [{ } first, ..]
        ? $"{first.Title} stays in Inbox — {first.Reason}."
        : null;

    public bool HasDraftLeftoverNote => DraftLeftoverNote is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDraftRealityNote))]
    public partial string? DraftRealityNote { get; private set; }

    public bool HasDraftRealityNote => DraftRealityNote is not null;

    /// <summary>
    /// Creates a fresh draft for the period and shows it on the matching view. Its only
    /// realistic exposure is the transaction's own save (SQLite only); <c>refresh</c>
    /// owns the one rebuild, so nothing here reloads on its own.
    /// </summary>
    public void CreateDraft(PlanningPeriod period)
        => TryMutate(
            () =>
            {
                var result = _planning.CreateDraft(period);
                _lastUnplaced = result.Unplaced;

                // A new planning session supersedes every earlier plan: reverting one of
                // their approvals would resurrect a replaced plan beside this one, so the
                // service rejects it. Withdraw those offers instead of letting Ctrl+Z
                // retry an obsolete plan over and over.
                _ledger.RemoveAll(
                    entry => entry is ApprovalUndoEntry approval && approval.ProposalId != result.Proposal.Id);
                // Withdrawn here, not by the reload below: a reload that fails prunes nothing, and
                // the toast would go on offering an entry that is gone over one it does not name.
                WithdrawAnOrphanedOffer();
                ViewKind = period.Kind == PlanningPeriodKind.Week ? CalendarViewKind.Week : CalendarViewKind.Today;
                VisibleDate = _clock.Today;
            },
            refresh: Reload);

    [RelayCommand]
    private void ApproveDraft()
    {
        if (_activeDraft is not { } draft)
        {
            return;
        }

        IReadOnlyList<CalendarBlockId> created;
        IReadOnlyDictionary<CalendarBlockId, string> titles;
        try
        {
            // The words are read before the write, from the draft as stored, whose pending sessions
            // are the ones the approval takes: a read that fails is a failed approval, and nothing
            // is written.
            titles = SessionTitles(
                _planning.GetActiveDraft() is { } stored && stored.Id == draft.Id ? stored.PendingBlocks : []);
            created = _planning.ApproveAll(draft.Id);
        }
        catch (DomainException exception)
        {
            // The service rejected the whole batch before any write (for
            // example a legacy orphan block): surface why, change nothing.
            ShowNotice(exception.Message);
            return;
        }
        catch (SqliteException error)
        {
            Log.Error(error, "A guarded plan approval failed");
            ShowNotice(StorageFailureNotice);
            return;
        }

        if (created.Count == 0)
        {
            return;
        }

        Offer(ApprovalUndoEntry.For(_planning, draft.Id, created, titles));
        _lastUnplaced = null;
        Reload();
        DataChanged?.Invoke();
    }

    public void ApproveProposalBlock(CalendarBlockId blockId)
    {
        if (_activeDraft is not { } draft)
        {
            return;
        }

        CalendarBlockId created;
        IReadOnlyDictionary<CalendarBlockId, string> titles;
        try
        {
            // The words are read before the write: a read that fails is a failed approval, and
            // nothing is written.
            titles = SessionTitles([draft.GetBlock(blockId)]);
            created = _planning.ApproveBlock(draft.Id, blockId);
        }
        catch (DomainException exception)
        {
            ShowNotice(exception.Message);
            return;
        }
        catch (SqliteException error)
        {
            Log.Error(error, "A guarded block approval failed");
            ShowNotice(StorageFailureNotice);
            return;
        }

        Offer(ApprovalUndoEntry.For(_planning, draft.Id, [created], titles));
        Reload();
        DataChanged?.Invoke();
    }

    /// <summary>The title of each session's task, read before an approval writes; a gone task gives none.</summary>
    private Dictionary<CalendarBlockId, string> SessionTitles(IEnumerable<ProposedBlock> sessions)
    {
        var titles = new Dictionary<CalendarBlockId, string>();
        foreach (var session in sessions)
        {
            if (_tasks.GetById(session.TaskId) is { } task)
            {
                titles[session.Id] = task.Title;
            }
        }

        return titles;
    }

    public void RemoveProposalBlock(CalendarBlockId blockId)
    {
        if (_activeDraft is not { } draft)
        {
            return;
        }

        TryMutate(
            () =>
            {
                _planning.RemoveBlock(draft.Id, blockId);
                _lastUnplaced = null;
            },
            refresh: Reload);
    }

    /// <summary>
    /// Fix round 1, blocking 1: same fix as <see cref="MoveBlock"/> — its draft-side
    /// sibling <see cref="ResizeProposalBlockTo"/> already swallowed a vanished-draft
    /// <see cref="DomainException"/> in silence, so there was no compliant silent
    /// precedent to match. Both now route through <see cref="TryMutate"/> and report,
    /// closing the same <c>SqliteException</c> hole on <c>proposals.Save</c>. Neither
    /// announces <see cref="DataChanged"/> — plan drafts never did. A drop on the place the
    /// block already has (a move keeps its length) writes nothing (H3e): a write would stamp the
    /// draft, and a Needs-more-time re-slot draft that is touched can no longer be taken back by
    /// that outcome's undo. The view is rebuilt either way, so the block snaps back.
    /// </summary>
    public void MoveProposalBlock(CalendarBlockId blockId, DateOnly date, TimeOnly start)
    {
        if (_activeDraft is not { } draft)
        {
            return;
        }

        TryMutate(
            () =>
            {
                if (StoredPendingBlock(draft.Id, blockId) is { } stored && stored.Date == date && stored.StartTime == start)
                {
                    return;
                }

                _planning.MoveBlock(draft.Id, blockId, date, start);
            },
            refresh: Reload);
    }

    /// <summary>
    /// See the remark on <see cref="MoveProposalBlock"/> — same fix, same reason; to the end the
    /// block already has, it writes nothing.
    /// </summary>
    public void ResizeProposalBlockTo(CalendarBlockId blockId, TimeOnly end)
    {
        if (_activeDraft is not { } draft)
        {
            return;
        }

        TryMutate(
            () =>
            {
                if (StoredPendingBlock(draft.Id, blockId) is { } stored && stored.EndTime == end)
                {
                    return;
                }

                _planning.ResizeBlock(draft.Id, blockId, end);
            },
            refresh: Reload);
    }

    /// <summary>
    /// The draft's pending block as stored now; null when that draft is no longer the active one,
    /// or the block is gone or no longer pending, and then the write goes on and refuses as before.
    /// </summary>
    private ProposedBlock? StoredPendingBlock(PlanningProposalId draftId, CalendarBlockId blockId)
        => _planning.GetActiveDraft() is { } stored && stored.Id == draftId
            ? stored.PendingBlocks.FirstOrDefault(block => block.Id == blockId)
            : null;

    [RelayCommand]
    private void DiscardDraft()
    {
        if (_activeDraft is not { } draft)
        {
            return;
        }

        try
        {
            _planning.DiscardDraft(draft.Id);
        }
        catch (DomainException exception)
        {
            // Stale UI or a race: the plan is no longer the active draft and the
            // service discarded nothing. Say why and leave the view as it was.
            ShowNotice(exception.Message);
            return;
        }
        catch (SqliteException error)
        {
            Log.Error(error, "A guarded draft discard failed");
            ShowNotice(StorageFailureNotice);
            return;
        }

        _lastUnplaced = null;
        Reload();
    }

    // ---- Moving a deadline (the Horizon's drop) ----

    /// <summary>
    /// Where a deadline dropped on a Horizon week lands: the same weekday in the week that holds
    /// <paramref name="targetWeek"/>. Every Monday-start week has all seven weekdays, so there is
    /// no fallback day. Null where the drop is refused: the deadline's own week, or a date before
    /// today. The Horizon asks this before it shows a drop ghost; the move asks it again.
    /// </summary>
    internal static DateOnly? DeadlineMoveTarget(DateOnly deadline, DateOnly targetWeek, DateOnly today)
    {
        var (monday, _) = WeekRange(targetWeek);
        if (monday == WeekRange(deadline).Monday)
        {
            return null;
        }

        var target = monday.AddDays(((int)deadline.DayOfWeek + 6) % 7);
        return target < today ? null : target;
    }

    /// <summary>
    /// The Horizon's drop: moves a task's deadline to the same weekday in the week that holds
    /// <paramref name="targetWeek"/>. <paramref name="deadline"/> is the date the Horizon showed.
    /// A drop onto the deadline's own week, or onto a date before today, is refused silently:
    /// nothing is written or said, and it returns false. Otherwise it reads the task fresh and
    /// writes back its current title, project and estimate with the new date, reloads and
    /// announces once, and offers the move on the undo toast. A failure reports through the
    /// guard and offers nothing.
    /// </summary>
    public bool MoveDeadline(TaskId taskId, DateOnly deadline, DateOnly targetWeek)
    {
        if (DeadlineMoveTarget(deadline, targetWeek, _clock.Today) is not { } newDate)
        {
            return false;
        }

        var moved = false;
        var title = string.Empty;
        TryMutate(
            () =>
            {
                // The Horizon reloads on every announcement, so this holds unless something wrote
                // without announcing. Then the drop names a deadline the task no longer has, and
                // there is nothing of what the user saw left to move.
                if (_calendar.GetTask(taskId) is not { IsCompleted: false } task || task.Deadline != deadline)
                {
                    return;
                }

                _calendar.UpdateTaskDetails(
                    taskId, new TaskDetailsRequest(task.Title, task.ProjectId, newDate, task.EstimatedDuration, task.SectionItemId));
                title = task.Title;
                moved = true;
            },
            refresh: RebuildAndAnnounceIf(() => moved));

        if (!moved)
        {
            return false;
        }

        Offer(new DeadlineMoveUndoEntry(_calendar, taskId, title, deadline, newDate));
        return true;
    }

    // ---- Undo ----

    /// <summary>The ledger: every entry still undoable, newest first, with when it was recorded.</summary>
    internal MutationLedger Ledger => _ledger;

    /// <summary>The ledger's entries oldest first, the order the tests of the earlier undo stack read.</summary>
    internal IReadOnlyList<IUndoEntry> UndoEntries => [.. _ledger.Entries.Select(recorded => recorded.Entry).Reverse()];

    /// <summary>
    /// Records an entry on the ledger and offers it on the toast, in its own words. Every surface
    /// records here (Today and Projects through their owners). Any entry ends a run of key presses.
    /// </summary>
    internal void Offer(IUndoEntry entry)
    {
        _keyRun = null;
        _ledger.Record(entry);
        _visibleToastEntry = entry;
        ShowUndoToast(entry.Description);
    }

    /// <summary>
    /// Ctrl+Z / ⌘Z and the toast's Undo: undoes the newest entry on the ledger, whichever kind it
    /// is, and only that one.
    /// </summary>
    [RelayCommand]
    public void UndoNewestEntry()
    {
        if (_ledger.Newest is { } newest)
        {
            UndoEntry(newest);
        }
    }

    /// <summary>
    /// Undoes one entry on the ledger, the newest or an older one, by the one path every kind takes:
    /// through the guard, so a refusal's sentence reaches the notice sink as written. The entry
    /// leaves the ledger once its undo succeeded or was refused (the owner's stale rule: a refused
    /// undo can never succeed later, because the thing changed since); after a storage failure it
    /// stays, because that failure says nothing about the entry and a retry decides afresh. A
    /// refusal that can clear (<see cref="UndoBlockedException"/>: something else is in the way,
    /// and its sentence says what to do) keeps the entry too, so a press after that has cleared
    /// runs it. Only this entry is tried: a refusal never goes on to the next one. A success
    /// reloads once and announces once; a refusal only rebuilds this view. The toast is withdrawn
    /// only when the entry it offers is gone, so undoing an older entry leaves the newest on
    /// offer. An entry no longer on the ledger is left alone.
    /// </summary>
    public void UndoEntry(IUndoEntry entry)
    {
        if (!_ledger.Contains(entry))
        {
            return;
        }

        var undone = false;
        TryMutate(
            () =>
            {
                try
                {
                    entry.Undo();
                }
                catch (DomainException refusal) when (refusal is not UndoBlockedException)
                {
                    _ledger.Remove(entry);
                    throw;
                }

                _ledger.Remove(entry);
                undone = true;
            },
            refresh: RebuildAndAnnounceIf(() => undone));

        // The reload withdraws an orphaned offer too, but none runs after a storage failure or a
        // failed refresh; a click on an offer whose entry is gone would reach an older one.
        WithdrawAnOrphanedOffer();
    }

    /// <summary>The toast's Undo action: shown while the toast offers a ledger entry, hidden for plain notices.</summary>
    [ObservableProperty]
    public partial bool IsUndoAvailable { get; private set; } = true;

    [ObservableProperty]
    public partial bool IsUndoToastVisible { get; private set; }

    [ObservableProperty]
    public partial string UndoToastText { get; private set; } = string.Empty;

    /// <summary>
    /// The toast's own action in Undo's place (the completion offer, <c>Mark "Spore Crawler" done</c>),
    /// or null when the toast carries none.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToastActionAvailable))]
    public partial string? ToastActionText { get; private set; }

    /// <summary>The toast shows its action button.</summary>
    public bool IsToastActionAvailable => ToastActionText is not null;

    /// <summary>The completion offer the toast's action takes; null whenever the toast offers none.</summary>
    private CompletionOffer? _toastOffer;

    /// <summary>
    /// The toast's action: takes the completion offer it shows, once. The offer is checked again
    /// first: when it no longer applies (the task reopened, the item set Done or Dropped or deleted
    /// elsewhere, another open task linked to it) nothing is written and nothing is said. Otherwise
    /// the item becomes Done through the same <see cref="SectionService.SetItemStatus"/> call the
    /// item panel makes, guarded: one reload and one announcement when it saved; a refusal's
    /// sentence reaches the notice sink as written. The toast goes either way. With no offer
    /// showing (it timed out, was dismissed, or was taken) it does nothing.
    /// </summary>
    [RelayCommand]
    private void TakeToastAction()
    {
        if (_toastOffer is not { } offer)
        {
            return;
        }

        ExpireUndoToast();
        if (!StillApplies(_sections, offer))
        {
            return;
        }

        var taken = false;
        TryMutate(
            () =>
            {
                _sections.SetItemStatus(offer.ItemId, ItemStatus.Done);
                taken = true;
            },
            refresh: RebuildAndAnnounceIf(() => taken));
    }

    /// <summary>
    /// Called by a Calendar surface (Today's list, the task editor's save) after a task's completion
    /// has saved: when <see cref="SectionService.OfferFor"/> offers its item, the toast shows
    /// <c>Completed "{task}".</c> with the offer as its action in Undo's place, for the toast's usual
    /// time. When no offer applies it shows nothing, so the completion stays silent as it always was.
    /// The offer is not an entry on the ledger: unticking the task already reverses the completion.
    /// </summary>
    internal void OfferCompletion(TaskId taskId)
    {
        if (!IsActiveScreen() || ReadCompletionOffer(_sections, taskId) is not { } offer)
        {
            return;
        }

        // The action is in place before the toast shows, so nothing reads it as a plain notice.
        IsUndoAvailable = false;
        ShowToast(CompletionOfferText.Notice(offer), offer);
    }

    /// <summary>
    /// Whether <paramref name="offer"/> is still what <see cref="SectionService.OfferFor"/> offers
    /// for its task: the same item, still eligible. A failed read says no.
    /// </summary>
    internal static bool StillApplies(SectionService sections, CompletionOffer offer)
        => ReadCompletionOffer(sections, offer.TaskId) is { } fresh && fresh.ItemId == offer.ItemId;

    /// <summary>
    /// Leaving the Calendar dismisses a toast carrying the completion offer (the shell calls it);
    /// coming back never brings it back. A toast with no offer is left as it is.
    /// </summary>
    internal void DismissCompletionOffer()
    {
        if (_toastOffer is not null)
        {
            ExpireUndoToast();
        }
    }

    /// <summary>
    /// On every rebuild: a toast whose offer no longer applies (its task reopened, from Today's
    /// row, a Week block, the editor or anywhere else) is dismissed.
    /// </summary>
    private void DismissAStaleOffer()
    {
        if (_toastOffer is { } offer && !StillApplies(_sections, offer))
        {
            ExpireUndoToast();
        }
    }

    /// <summary>A completion saved in the task editor is offered where the editor was opened from.</summary>
    private void OfferWhereTheEditorCameFrom(TaskId taskId)
    {
        switch (_editorOfferPlace)
        {
            case CompletionOfferPlace.Calendar:
                OfferCompletion(taskId);
                break;
            case CompletionOfferPlace.Project:
                CompletedFromProjectEditor?.Invoke(taskId);
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// The offer for a task whose completion has already saved, or null. A failed read offers
    /// nothing and says nothing: the completion it follows did save, and the offer is only ever
    /// a convenience.
    /// </summary>
    internal static CompletionOffer? ReadCompletionOffer(SectionService sections, TaskId taskId)
    {
        try
        {
            return sections.OfferFor(taskId);
        }
        catch (SqliteException error)
        {
            Log.Warning(error, "The completion offer could not be read");
            return null;
        }
    }

    /// <summary>
    /// How long the toast shows: 10 seconds. The Calendar view's timer takes it from here each time
    /// it starts. Only a headless UI test sets it, to hold the toast up while it runs, since a test
    /// on a loaded machine can take longer than 10 seconds of real time (H7 commit 4).
    /// </summary>
    internal TimeSpan UndoToastTime { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Hides the toast after its 10-second window; Ctrl+Z keeps working afterwards. A completion
    /// offer it carried goes with it, unanswered: ignoring it changes nothing.
    /// </summary>
    public void ExpireUndoToast()
    {
        IsUndoToastVisible = false;
        WithdrawToastAction();
    }

    /// <summary>
    /// The toast's × (the owner's ruling, H7): hides the toast at once, as its 10 seconds running
    /// out do. Its entry stays on the ledger, so Ctrl+Z and the drawer's row still undo it; nothing
    /// is written or announced.
    /// </summary>
    [RelayCommand]
    private void DismissUndoToast() => ExpireUndoToast();

    private void ShowUndoToast(string text)
    {
        IsUndoAvailable = true;
        ShowToast(text);
    }

    /// <summary>The same transient toast, carrying a plain message with no Undo offer.</summary>
    private void ShowNotice(string text)
    {
        IsUndoAvailable = false;
        ShowToast(text);
    }

    private void ShowToast(string text, CompletionOffer? offer = null)
    {
        // A new message replaces the toast whole, an offer it carried included.
        WithdrawToastAction();
        if (offer is not null)
        {
            _toastOffer = offer;
            ToastActionText = CompletionOfferText.Action(offer);
        }

        UndoToastText = text;
        IsUndoToastVisible = false; // retrigger the view timer even for back-to-back toasts
        IsUndoToastVisible = true;
    }

    private void WithdrawToastAction()
    {
        _toastOffer = null;
        ToastActionText = null;
    }

    /// <summary>
    /// Undo can never resurrect a deleted Task, nor delete a repeating series: an
    /// approval entry's created blocks vanish with the Task's deletion, and one
    /// edited into a weekly series is no longer the one-off session the approval
    /// added. Approval entries are pruned to the block ids still undoable — per id,
    /// not wholesale — and an undo offer with nothing left to undo is withdrawn.
    /// Ordinary moves and resizes of the original session change nothing here. A
    /// deadline entry is never pruned: it reads its task afresh when it is undone.
    /// </summary>
    private void PruneApprovalEntries()
    {
        foreach (var approval in _ledger.Entries.Select(recorded => recorded.Entry).OfType<ApprovalUndoEntry>().ToList())
        {
            var alive = approval.BlockIds.Where(id => _calendar.GetBlock(id) is { Recurrence: null }).ToList();
            if (alive.Count == approval.BlockIds.Count)
            {
                continue;
            }

            if (alive.Count == 0)
            {
                _ledger.Remove(approval);
            }
            else
            {
                approval.BlockIds = alive;
            }
        }

        WithdrawAnOrphanedOffer();
    }

    /// <summary>
    /// The visible toast is bound to the entry that raised it: when that entry is fully gone,
    /// hide the toast rather than let a click silently undo an older entry (Ctrl+Z still
    /// reaches the older entries). A plain notice is left alone.
    /// </summary>
    private void WithdrawAnOrphanedOffer()
    {
        if (IsUndoToastVisible && IsUndoAvailable
            && (_visibleToastEntry is null || !_ledger.Contains(_visibleToastEntry)))
        {
            IsUndoToastVisible = false;
        }
    }

    // ---- Block operations (called by block VMs and the timeline surface) ----

    /// <summary>
    /// Fix round 1, should-fix 3: the dragged row comes from the Inbox drawer, so a
    /// rejected schedule has to clear that stale row too, not just report and leave it
    /// sitting there. <c>refresh</c> is <see cref="NotifyTasksMutated"/> — this view's
    /// own <see cref="Reload"/> plus <see cref="DataChanged"/> — rather than the bare
    /// <see cref="Reload"/> the other block operations use, because <c>ShellViewModel</c>
    /// wires <see cref="DataChanged"/> to <c>Inbox.Reload</c> and a rejected schedule
    /// never reaches <see cref="DataChanged"/> any other way. One rebuild either way:
    /// nothing in the mutation itself reloads or announces. A schedule that committed is recorded
    /// on the ledger with the session it created (an Inbox drop, and Keep the overlap on one).
    /// </summary>
    public void ScheduleTask(TaskId taskId, DateOnly date, TimeOnly start)
    {
        ScheduledSession? scheduled = null;
        TryMutate(
            () => _calendar.ScheduleTask(taskId, date, start, out scheduled),
            refresh: NotifyTasksMutated);
        if (scheduled is not null)
        {
            Offer(ScheduledEntry(scheduled));
        }
    }

    /// <summary>
    /// Fix round 1, blocking 1: this and <see cref="ResizeBlockTo"/> were matched to each
    /// other as a "silent snap-back" pair, but the review measured that
    /// <c>ResizeBlockTo</c>'s catch already swallowed a vanished-block
    /// <see cref="DomainException"/> in silence, not just the ordering-constraint
    /// rejection its comment named — there was no compliant silent precedent to copy.
    /// Both now route through <see cref="TryMutate"/> and report; this also closes
    /// blocking 2, the <c>SqliteException</c> that a bare <c>catch (DomainException)</c>
    /// let escape from <c>blocks.Update</c>.
    /// </summary>
    /// <remarks>
    /// Whole-branch review, blocking 2: the announce moved out of the mutation lambda
    /// into <c>refresh</c>. Not <see cref="NotifyTasksMutated"/> straight, the way
    /// <see cref="ScheduleTask"/> passes it — that announces unconditionally, which this
    /// site must not do: a rejected move changed nothing, and both
    /// <c>MovingABlockThatIsGone_ReportsInsteadOfThrowing</c> and
    /// <c>ResizingALinkedTask_RefreshesTheDetail_ButFailuresStayQuiet</c> pin that.
    /// <see cref="RebuildAndAnnounceIf"/> keeps the rebuild unconditional and the
    /// announce conditional, which is what the old shape did — only now the announce is
    /// on the refresh side of the guard, where its failures belong. A move that committed is
    /// recorded on the ledger (H3c), unless it left the session where it was.
    /// </remarks>
    public void MoveBlock(CalendarBlockId id, DateOnly date, TimeOnly start)
        => MoveBlock(id, date, start, PlaceChange.Move, shownOn: null);

    /// <summary>See the remark on <see cref="MoveBlock"/> — same fix, same reason.</summary>
    public void ResizeBlockTo(CalendarBlockId id, TimeOnly end) => ResizeBlockTo(id, end, PlaceChange.Resize);

    /// <summary>
    /// Moves or resizes one occurrence that was already moved off its series (the Week's drag,
    /// grip and nudges on a moved block), named by its original date; the series is untouched.
    /// The caller clamps the end before midnight, as the one-off path does. A move that
    /// changes nothing writes nothing and announces nothing; the view is rebuilt either way,
    /// so a drag's preview never outlives the gesture. A move that changed it is recorded on the
    /// ledger (H3c).
    /// </summary>
    public void MoveOccurrence(
        CalendarBlockId id, DateOnly originalDate, DateOnly date, TimeOnly start, TimeOnly end)
        => MoveOccurrence(id, originalDate, date, start, end, PlaceChange.Move);

    /// <summary>
    /// Records a one-off session's outcome. Both surfaces that offer one — the Today row
    /// and the Week block — come through here, so "Needs more time" re-slots the same way
    /// from either: once the outcome has committed, the remainder is proposed as a draft
    /// (<see cref="ProposeRemainder"/>). However that goes, the gesture ends in one rebuild
    /// and one announcement. <paramref name="handoffNote"/> ("Where I stopped") rides the
    /// outcome's own write: a blank one writes nothing, and one the service refuses refuses
    /// the outcome with it, through the same failure path — no rebuild, so the row keeps
    /// its draft. An outcome that committed is recorded on the ledger (H3c) with the re-slot
    /// draft it made, if any; the re-slot's own sentence, when it has one, then takes the toast,
    /// and the entry stays on the ledger.
    /// </summary>
    public void RecordOutcome(
        CalendarBlockId id, BlockOutcome outcome, TimeSpan? remaining, string? handoffNote = null)
    {
        RecordedOutcome recorded;
        try
        {
            recorded = _calendar.RecordOutcome(id, outcome, remaining, handoffNote);
        }
        catch (DomainException exception)
        {
            // Stale UI or a race: the service rejected the outcome and mutated
            // nothing. Surface the reason as a notice — no reload, no announcement.
            ShowNotice(exception.Message);
            return;
        }
        catch (SqliteException error)
        {
            Log.Error(error, "A guarded outcome record failed");
            ShowNotice(StorageFailureNotice);
            return;
        }

        RemainderDraftResult? reslot = null;
        if (outcome == BlockOutcome.NeedsMoreTime)
        {
            // The outcome already committed in its own transaction; the proposal is a
            // second write that can only add a draft. Guarded without a refresh, so a
            // failure here is reported (a DomainException as written, anything else as
            // the guard's own sentence, never a SqliteException's text) and the rebuild
            // below still runs — the recorded outcome is never hidden or taken back.
            TryMutate(() => reslot = ProposeRemainder(id, remaining));
        }

        Offer(OutcomeEntry(
            recorded, reslot is { Status: RemainderDraftStatus.Created, Proposal: { } draft } ? draft.Id : null));
        if (reslot is not null && RemainderNotice(reslot) is { } notice)
        {
            ShowNotice(notice);
        }

        Reload();
        DataChanged?.Invoke();
    }

    /// <summary>
    /// Re-slot on drift: the remainder of the session's task becomes a one-task draft in
    /// the nearest open slot this week, against the session's own date. A created draft
    /// reports nothing — the proposal row is the answer; the two ways it can come to
    /// nothing are said plainly (<see cref="RemainderNotice"/>), since the user may have expected a
    /// proposal. They are information, not failures, so they go to the neutral toast, never the
    /// failure notice. Null when nothing was proposed.
    /// </summary>
    private RemainderDraftResult? ProposeRemainder(CalendarBlockId sessionId, TimeSpan? remaining)
    {
        if (_calendar.GetBlock(sessionId) is not { TaskId: { } taskId } session)
        {
            return null;
        }

        // The re-slot stands in for the task's return to the Inbox, so it only runs when
        // the task really is back there — by the Inbox's own rule, not a second one. A
        // task with a session still ahead stays out of the Inbox: that session is the
        // answer (coverage shows whether it is enough), so propose nothing, say nothing.
        if (!_inboxQuery.GetInboxTasks().Any(task => task.Id == taskId))
        {
            return null;
        }

        // The view models always pass what the user gave; without it the outcome fell
        // back to the task's estimate, which is what the task now holds.
        if ((remaining ?? _tasks.GetById(taskId)?.EstimatedDuration) is not { } left)
        {
            return null;
        }

        var result = _planning.CreateRemainderDraft(taskId, left, session.Date);
        if (result.Status == RemainderDraftStatus.Created)
        {
            // Unplaced work belongs to the plan it came from, not this one.
            _lastUnplaced = null;
        }

        return result;
    }

    /// <summary>What a re-slot that came to nothing says; null for a created draft, whose row is the answer.</summary>
    private static string? RemainderNotice(RemainderDraftResult result)
        => result.Status switch
        {
            RemainderDraftStatus.DraftAlreadyOpen =>
                $"A plan draft is open, so the remaining {DurationText.Format(result.Remaining)} stays in your Inbox.",
            RemainderDraftStatus.NoOpenTime =>
                $"No open time this week for the remaining {DurationText.Format(result.Remaining)}; it stays in your Inbox.",
            _ => null,
        };

    /// <summary>
    /// Undo for a finished session, reached from a calendar block — which knows the
    /// session's task only through the block it wraps.
    /// </summary>
    public void ReopenSession(CalendarBlockId id)
        => ReopenSession(id, _calendar.GetBlock(id)?.TaskId);

    /// <summary>
    /// The one copy of the aggregate-inverse rule, shared by both surfaces that can
    /// reopen a session. When the session is only done because its parent task was
    /// completed as a whole, the inverse is reopening the task: clearing just this
    /// session would leave the task complete, re-render the session done off the task,
    /// and strand an unresolved session on a completed task. Otherwise the undo is
    /// per-session — its siblings and its task are untouched.
    /// </summary>
    /// <param name="taskId">
    /// The session's task. A built Today row already carries it; a block derives it
    /// from the block itself. Both resolve to the same <c>Block.TaskId</c>.
    /// </param>
    internal void ReopenSession(CalendarBlockId id, TaskId? taskId)
    {
        if (taskId is { } completedTaskId && _tasks.GetById(completedTaskId)?.IsCompleted == true)
        {
            // The write only; refresh owns every rebuild, announce included (whole-branch
            // review, blocking 2 — announcing from inside the mutation reported a failed
            // rebuild as a failed write). A no-op still rebuilds and still announces
            // nothing, exactly as before.
            var reopened = false;
            TryMutate(
                () => reopened = _calendar.ReopenTask(completedTaskId),
                refresh: RebuildAndAnnounceIf(() => reopened));
            return;
        }

        ClearSessionOutcome(id);
    }

    /// <summary>Takes back one session's outcome; a no-op announces nothing.</summary>
    public void ClearSessionOutcome(CalendarBlockId id)
    {
        try
        {
            if (!_calendar.ClearSessionOutcome(id))
            {
                return;
            }
        }
        catch (DomainException exception)
        {
            ShowNotice(exception.Message);
            return;
        }
        catch (SqliteException error)
        {
            Log.Error(error, "A guarded outcome clear failed");
            ShowNotice(StorageFailureNotice);
            return;
        }

        Reload();
        DataChanged?.Invoke();
    }

    /// <summary>
    /// The write only — <c>refresh</c> owns the one rebuild, announce included (see
    /// <see cref="ScheduleTask"/> and the remark on <see cref="MoveBlock"/>). A removal that
    /// committed is recorded on the ledger with the time the session had.
    /// </summary>
    public void UnscheduleBlock(CalendarBlockId id)
    {
        RemovedSessions? removed = null;
        TryMutate(
            () => removed = _calendar.UnscheduleSession(id),
            refresh: RebuildAndAnnounceIf(() => removed is not null));
        if (removed is { Sessions: [{ Session: var session }] })
        {
            Offer(new RemovalUndoEntry(
                _calendar, removed, UndoEntryText.Unscheduled(removed.Title, session.Date, session.StartTime)));
        }
    }

    // ---- Keyboard steps. A step never restores a moved occurrence (H1e, controller's ruling R1):
    // one that would land it exactly on its series' own place for it (its original date, the
    // series' start and end) takes one more step in the same direction instead, so a held key
    // never turns the occurrence ordinary and then goes on to edit the whole series. A drag onto
    // that place, or the editor, still restores. Presses of one key in a row on one session make
    // one ledger entry (H3c, ruling 5): arrows move, Shift+Up and Shift+Down resize. ----

    public void NudgeBlock(CalendarBlockViewModel block, int minutes)
    {
        var start = block.StartTime.AddMinutes(minutes);
        var duration = block.EndTime - block.StartTime;
        if (start.ToTimeSpan() + duration > TimeSpan.FromHours(24) || (minutes < 0 && block.StartTime.ToTimeSpan().TotalMinutes + minutes < 0))
        {
            return;
        }

        if (LandsOnItsSeriesPlace(block, block.Date, start, DailyListViewModel.ClampedEnd(start, duration)))
        {
            var from = start;
            start = from.AddMinutes(minutes);
            if (start.ToTimeSpan() + duration > TimeSpan.FromHours(24) || (minutes < 0 && from.ToTimeSpan().TotalMinutes + minutes < 0))
            {
                return;
            }
        }

        block.MoveTo(block.Date, start, PlaceChange.MoveKey);
    }

    public void NudgeBlockDays(CalendarBlockViewModel block, int days)
    {
        // The end the move will send: a length under five minutes is stretched to five, as
        // NudgeBlock measures it, so a short occurrence is never restored by a day step.
        var date = block.Date.AddDays(days);
        var end = DailyListViewModel.ClampedEnd(block.StartTime, block.EndTime - block.StartTime);
        if (LandsOnItsSeriesPlace(block, date, block.StartTime, end))
        {
            date = date.AddDays(days);
        }

        block.MoveTo(date, block.StartTime, PlaceChange.MoveKey);
    }

    public void ResizeBlockBy(CalendarBlockViewModel block, int minutes)
    {
        var end = block.EndTime.AddMinutes(minutes);
        if (end <= block.StartTime || end.ToTimeSpan() >= TimeSpan.FromHours(24))
        {
            return;
        }

        if (LandsOnItsSeriesPlace(block, block.Date, block.StartTime, end))
        {
            end = end.AddMinutes(minutes);
            if (end <= block.StartTime || end.ToTimeSpan() >= TimeSpan.FromHours(24))
            {
                return;
            }
        }

        block.ResizeTo(end, PlaceChange.ResizeKey);
    }

    /// <summary>Whether a step would put a moved occurrence exactly where its series puts it.</summary>
    private static bool LandsOnItsSeriesPlace(
        CalendarBlockViewModel block, DateOnly date, TimeOnly start, TimeOnly end)
        => block.IsMoved
            && date == block.OriginalDate
            && start == block.Block.StartTime
            && end == block.Block.EndTime;

    // ---- Loading ----

    public void Reload()
    {
        DismissAStaleOffer();

        // A read below that fails leaves the bar empty, never the previous range's.
        ApplyWeekAllocation([]);
        var (from, to) = ViewKind == CalendarViewKind.Week
            ? WeekRange(VisibleDate)
            : (VisibleDate, VisibleDate);

        var occurrences = _calendar.GetOccurrences(from, to);
        _activeDraft = _planning.GetActiveDraft();
        RefreshDraftRealityNote();
        var pendingProposals = _activeDraft?.PendingBlocks.ToList() ?? [];

        // Conflicts consider both approved occurrences and pending proposals.
        var timed = occurrences
            .Select(o => new TimedItem(o.Block.Id, o.Date, o.StartTime, o.EndTime))
            .Concat(pendingProposals.Select(p => new TimedItem(p.Id, p.Date, p.StartTime, p.EndTime)))
            .ToList();
        var conflicts = ConflictDetector.FindConflicts(timed);

        var titles = new Dictionary<TaskId, (string Title, bool IsDone)>();
        var projectOf = new Dictionary<TaskId, ProjectId>();
        foreach (var task in _tasks.GetAll())
        {
            titles[task.Id] = (task.Title, task.IsCompleted);
            if (task.ProjectId is { } projectId)
            {
                projectOf[task.Id] = projectId;
            }
        }

        var now = _clock.Now;
        var today = _clock.Today;
        var nowMinutes = TimeOnly.FromDateTime(now.LocalDateTime).ToTimeSpan().TotalMinutes;

        // One lookup for both surfaces: Today's range is the one day its list shows.
        var handoffs = FindWaitingHandoffs(occurrences, from, to, titles);

        Days.Clear();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            var day = new DayColumnViewModel(date, date == today, date == today ? nowMinutes : -1);
            foreach (var occurrence in occurrences.Where(o => o.Date == date))
            {
                var block = CreateBlockViewModel(occurrence, titles, conflicts, today, nowMinutes);
                if (handoffs.TryGetValue((occurrence.Block.Id, occurrence.OriginalDate), out var handoff))
                {
                    block.AttachHandoff(handoff);
                }

                day.Blocks.Add(block);
            }

            foreach (var proposal in pendingProposals.Where(p => p.Date == date))
            {
                var title = titles.TryGetValue(proposal.TaskId, out var info) ? info.Title : "(deleted task)";
                day.Blocks.Add(CalendarBlockViewModel.ForProposal(
                    this, proposal, title, conflicts.Contains(proposal.Id)));
            }

            Days.Add(day);
        }

        Daily.IsActive = ViewKind == CalendarViewKind.Today;
        if (Daily.IsActive)
        {
            Daily.Rebuild(VisibleDate, occurrences, pendingProposals, conflicts, handoffs);
        }

        RefreshWeekAllocation(occurrences, projectOf);
        PruneApprovalEntries();
        RefreshReviewNotice(titles);
        OnPropertyChanged(nameof(HeaderMeta));
        OnPropertyChanged(nameof(HasDraft));
        OnPropertyChanged(nameof(ShowFloatingDraftCard));
        OnPropertyChanged(nameof(DraftTitle));
        OnPropertyChanged(nameof(DraftSummaryText));
        OnPropertyChanged(nameof(DraftLeftoverNote));
        OnPropertyChanged(nameof(HasDraftLeftoverNote));
    }

    /// <summary>
    /// One pass over the occurrences this reload already holds: the visible week's local task
    /// sessions, one-off and repeating, whatever their outcome (a Done session was scheduled).
    /// External events have no project and are not the user's work; pending proposals are not
    /// in <paramref name="occurrences"/> at all, so they never count. Projects are read once.
    /// </summary>
    private void RefreshWeekAllocation(
        IReadOnlyList<BlockOccurrence> occurrences, Dictionary<TaskId, ProjectId> projectOf)
    {
        var segments = new List<WeekAllocationSegmentViewModel>();
        if (ViewKind == CalendarViewKind.Week)
        {
            var minutesByProject = new Dictionary<ProjectId, int>();
            var noProjectMinutes = 0;
            foreach (var occurrence in occurrences)
            {
                if (occurrence.Block is not { Kind: BlockKind.TaskSession, IsExternal: false, TaskId: { } taskId } block)
                {
                    continue;
                }

                // The occurrence's own length: a moved one's, else the series'.
                var minutes = (int)(occurrence.EndTime - occurrence.StartTime).TotalMinutes;
                if (projectOf.TryGetValue(taskId, out var projectId))
                {
                    minutesByProject[projectId] = minutesByProject.GetValueOrDefault(projectId) + minutes;
                }
                else
                {
                    noProjectMinutes += minutes;
                }
            }

            var named = new List<(Project Project, int Minutes)>();
            if (minutesByProject.Count > 0)
            {
                named.AddRange(_projects.GetAll()
                    .Where(p => minutesByProject.ContainsKey(p.Id))
                    .Select(p => (Project: p, Minutes: minutesByProject[p.Id]))
                    .OrderByDescending(entry => entry.Minutes)
                    .ThenBy(entry => entry.Project.Name, StringComparer.CurrentCultureIgnoreCase));
            }

            // A project id no project row answers to still names scheduled work: it counts as No project.
            noProjectMinutes += minutesByProject.Values.Sum() - named.Sum(entry => entry.Minutes);
            var total = named.Sum(entry => entry.Minutes) + noProjectMinutes;
            var before = 0;
            foreach (var (project, minutes) in named)
            {
                segments.Add(WeekAllocationSegmentViewModel.ForProject(
                    project.Name, project.AccentColor, minutes, before, total));
                before += minutes;
            }

            if (noProjectMinutes > 0)
            {
                segments.Add(WeekAllocationSegmentViewModel.ForNoProject(noProjectMinutes, before, total));
            }
        }

        ApplyWeekAllocation(segments);
    }

    private void ApplyWeekAllocation(IReadOnlyList<WeekAllocationSegmentViewModel> segments)
    {
        WeekAllocation = segments;
        WeekAllocationAccessibleName = segments.Count == 0
            ? string.Empty
            : "Scheduled hours by project: " + string.Join(", ", segments.Select(s => s.SpokenText));
        OnPropertyChanged(nameof(WeekAllocation));
        OnPropertyChanged(nameof(HasWeekAllocation));
        OnPropertyChanged(nameof(WeekAllocationAccessibleName));
    }

    private void RefreshDraftRealityNote()
    {
        if (!HasDraft || _calibration is null)
        {
            DraftRealityNote = null;
            return;
        }

        if (ViewKind == CalendarViewKind.Today)
        {
            DraftRealityNote = _calibration.ForWeekday(VisibleDate.DayOfWeek) is { } weekday
                ? $"Your {weekday.Day}s have realized about "
                    + $"{DurationText.Format(weekday.AverageRealizedMinutes)} "
                    + "of planned work (last 8 weeks)."
                : null;
            return;
        }

        DraftRealityNote = _calibration.ForWeeks() is { } weeks
            ? $"Your weeks have realized about {DurationText.Format(weeks.RealizedMinutes)} "
                + $"of {DurationText.Format(weeks.PlannedMinutes)} planned (last 8 weeks)."
            : null;
    }

    /// <summary>
    /// One announcement per user action: reloads the calendar (and Daily list) and tells
    /// dependents (Inbox, Projects) that task or block data changed.
    /// </summary>
    internal void NotifyTasksMutated()
    {
        Reload();
        DataChanged?.Invoke();
    }

    /// <summary>
    /// The <c>refresh</c> every guarded block and row mutation on this view model
    /// shares. Two rules in one place:
    ///
    /// <list type="bullet">
    /// <item>It always rebuilds this view, on success, a no-op and a recoverable failure
    /// alike — a rejected write usually means the row the user acted on was stale, which
    /// is exactly when the list needs rebuilding.</item>
    /// <item>It announces to the other surfaces only when something actually changed.
    /// Passing <see cref="NotifyTasksMutated"/> unconditionally would tell the Inbox and
    /// the project views about a change that never happened.</item>
    /// </list>
    ///
    /// It is a <c>refresh</c> and not part of the mutation on purpose (whole-branch
    /// review, blocking 2): the announce reaches the Inbox reload, the project refresh
    /// and a CanExecute predicate that reads the store, and a throw from any of them —
    /// strictly after the write committed — must be reported as a refresh failure, not
    /// as "that didn't save". <paramref name="changed"/> is read when the refresh runs,
    /// so callers pass a closure over a flag their mutation sets.
    /// </summary>
    internal Action RebuildAndAnnounceIf(Func<bool> changed)
        => () =>
        {
            if (changed())
            {
                NotifyTasksMutated();
            }
            else
            {
                Reload();
            }
        };

    /// <summary>
    /// Refreshes the current-time indicator in place (called by a view timer) —
    /// deliberately not a full reload so open flyouts and focus are undisturbed.
    /// </summary>
    public void RefreshNow()
    {
        var today = _clock.Today;
        var nowMinutes = TimeOnly.FromDateTime(_clock.Now.LocalDateTime).ToTimeSpan().TotalMinutes;
        foreach (var day in Days)
        {
            day.NowMinutes = day.Date == today ? nowMinutes : -1;
        }

        NowRefreshed?.Invoke();
    }

    private CalendarBlockViewModel CreateBlockViewModel(
        BlockOccurrence occurrence,
        Dictionary<TaskId, (string Title, bool IsDone)> titles,
        IReadOnlySet<CalendarBlockId> conflicts,
        DateOnly today,
        double nowMinutes)
    {
        var block = occurrence.Block;
        var taskInfo = block.TaskId is { } taskId && titles.TryGetValue(taskId, out var info)
            ? info
            : ((string Title, bool IsDone)?)null;
        var title = block.Title ?? taskInfo?.Title ?? "(deleted task)";
        // A repeating session is done per occurrence; a one-off by its own outcome,
        // or because its parent Task was completed as a whole.
        var isDone = block.Recurrence is not null
            ? occurrence.IsCompleted
            : block.Outcome == BlockOutcome.Done || taskInfo?.IsDone == true;
        var elapsed = occurrence.Date < today
            || (occurrence.Date == today && occurrence.EndTime.ToTimeSpan().TotalMinutes <= nowMinutes);
        var needsOutcome = block is { Kind: BlockKind.TaskSession, IsExternal: false, Recurrence: null }
            && block.Outcome == BlockOutcome.None && taskInfo?.IsDone != true && elapsed;
        return CalendarBlockViewModel.ForBlock(
            this, occurrence, title, conflicts.Contains(block.Id), isDone, needsOutcome);
    }

    /// <summary>
    /// Which session wears the NOTE tab. For each task the service reports a note waiting
    /// for in [<paramref name="from"/>, <paramref name="to"/>], it is the earliest session
    /// or occurrence of that task (by date, then start time) that is still pending and for
    /// which <see cref="CalendarService.GetHandoffFor"/> finds a note — one per task, so
    /// the tab marks where the work picks up rather than every session after the note.
    /// Resolved sessions never wear it: a session with an outcome, a ticked occurrence,
    /// and a session whose task was completed as a whole (the same "done" the blocks and
    /// rows show). Proposals and bare task rows are never in the map. The set is read once
    /// per reload, never once per row. Keyed by (block, original date): two occurrences of one
    /// session can share a shown date, never an original one.
    /// </summary>
    internal IReadOnlyDictionary<(CalendarBlockId, DateOnly), WaitingHandoff> FindWaitingHandoffs(
        IReadOnlyList<BlockOccurrence> occurrences,
        DateOnly from,
        DateOnly to,
        Dictionary<TaskId, (string Title, bool IsDone)> titles)
    {
        var waiting = new Dictionary<(CalendarBlockId, DateOnly), WaitingHandoff>();
        var tasksWithHandoff = _calendar.GetTaskIdsWithHandoff(from, to);
        if (tasksWithHandoff.Count == 0)
        {
            return waiting;
        }

        // The sessions this reload already holds: a note written on one that does not repeat
        // names its day without a read of the exception store.
        var held = new Dictionary<CalendarBlockId, CalendarBlock>();
        foreach (var occurrence in occurrences)
        {
            held.TryAdd(occurrence.Block.Id, occurrence.Block);
        }

        var placed = new HashSet<TaskId>();
        foreach (var occurrence in occurrences.OrderBy(o => o.Date).ThenBy(o => o.StartTime))
        {
            if (occurrence.Block is not
                {
                    Kind: BlockKind.TaskSession,
                    IsExternal: false,
                    TaskId: { } taskId,
                } block
                || !tasksWithHandoff.Contains(taskId)
                || placed.Contains(taskId))
            {
                continue;
            }

            var resolved = block.Recurrence is not null
                ? occurrence.IsCompleted
                : block.Outcome != BlockOutcome.None
                    || (titles.TryGetValue(taskId, out var info) && info.IsDone);
            if (resolved)
            {
                continue;
            }

            if (_calendar.GetHandoffFor(block.Id, occurrence.OriginalDate) is { } note)
            {
                waiting[(block.Id, occurrence.OriginalDate)] =
                    WaitingHandoff.For(note, _calendar, held.GetValueOrDefault(note.BlockId));
                placed.Add(taskId);
            }
        }

        return waiting;
    }

    private void RefreshReviewNotice(Dictionary<TaskId, (string Title, bool IsDone)> titles)
    {
        ReviewBlocks.Clear();
        foreach (var block in _calendar.GetBlocksNeedingOutcome())
        {
            var title = block.TaskId is { } taskId && titles.TryGetValue(taskId, out var info)
                ? info.Title
                : block.Title ?? "(deleted task)";
            ReviewBlocks.Add(CalendarBlockViewModel.ForBlock(
                this,
                new BlockOccurrence(block, block.Date),
                title,
                isConflicted: false,
                isDone: false,
                needsOutcome: true));
        }

        ReviewNoticeCount = ReviewBlocks.Count;
        OnPropertyChanged(nameof(HasReviewNotice));
        OnPropertyChanged(nameof(ReviewNoticeText));
    }

    /// <summary>Weeks start on Monday, matching the approved design frames.</summary>
    internal static (DateOnly Monday, DateOnly Sunday) WeekRange(DateOnly date)
    {
        var offset = ((int)date.DayOfWeek + 6) % 7;
        var monday = date.AddDays(-offset);
        return (monday, monday.AddDays(6));
    }
}

/// <summary>
/// One pushed navigation level: the whole-task editor a session editor returns
/// to, and the row whose Edit button regains focus on return.
/// </summary>
internal sealed record EditorNavigation(
    WholeTaskEditorViewModel? Parent,
    CalendarBlockId? ReturnRowId);

/// <summary>Weekday toggle used by the Task editor's repeating schedule.</summary>
public sealed partial class DayToggleViewModel(DayOfWeek day) : ViewModelBase
{
    public DayOfWeek Day { get; } = day;

    public string Label => Day.ToString()[..2].ToUpperInvariant();

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
