using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Settings;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Projects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace BeBoosted.Desktop.ViewModels;

public sealed partial class ShellViewModel : GuardedViewModelBase
{
    private readonly PrioritySortService _prioritySort;
    private readonly ProjectSortService _projectSort;
    private readonly AiPermissionSettings _aiPermissions;
    private readonly IClock _clock;
    private readonly DeskSources _desk;

    /// <summary>The undo key as this platform names it ("Ctrl+Z", "⌘Z"), for the chat's line.</summary>
    private readonly string _undoKeyText;

    public ShellViewModel(
        CalendarViewModel calendar,
        InboxViewModel inbox,
        ProjectsViewModel projects,
        SettingsViewModel settings,
        ChatViewModel chat,
        PrioritySortService prioritySort,
        ProjectSortService projectSort,
        AiPermissionSettings aiPermissions,
        Platform.IKeymapService keymap,
        IClock clock,
        INoticeSink notices,
        FailureNotice failures,
        DeskSources desk,
        CoverageService coverage)
        : base(notices)
    {
        _desk = desk;
        ComposerShortcutText = keymap.DisplayString(keymap.ComposerGesture);
        _undoKeyText = keymap.DisplayString(keymap.UndoGesture);
        Calendar = calendar;
        // The session ledger's drawer: the Calendar's one ledger as rows, its footer naming the
        // keymap's gesture, and each row's Undo gated as Ctrl+Z is.
        Ledger = new LedgerViewModel(calendar, keymap.DisplayString(keymap.LedgerGesture), () => CanUndo);
        // The Horizon starts at the Calendar's visible week, and a title opens the same
        // whole-task editor every other task row opens. A deadline moves only while the Calendar
        // section shows: the move's undo toast lives there.
        Horizon = new HorizonViewModel(
            desk.Tasks, desk.Projects, coverage, clock, () => Calendar.VisibleDate,
            id => Calendar.OpenTaskEditorForTask(id, CompletionOfferPlace.Calendar),
            MoveDeadline, () => IsCalendarActive);
        Inbox = inbox;
        Projects = projects;
        Settings = settings;
        Chat = chat;
        _prioritySort = prioritySort;
        _projectSort = projectSort;
        _aiPermissions = aiPermissions;
        _clock = clock;
        Failures = failures;
        CurrentSection = calendar;

        Chat.Attach(
            contextProvider: () => new AiContext(ActiveChatProjectId, _clock.Today),
            projectNameLookup: Projects.GetProjectName,
            requestPlan: PlanFromChat,
            onTasksChanged: () =>
            {
                // One announcement through the shared chain: it reloads the Inbox,
                // rebuilds the Daily list, and refreshes the active project view.
                Calendar.NotifyTasksMutated();
            },
            openResource: OpenResourceInFiles);
        Projects.AskRequested = OpenProjectChat;
        Projects.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ProjectsViewModel.Detail) or nameof(ProjectsViewModel.FileDetail))
            {
                RefreshChatScope();
            }
        };

        // Scheduling and outcomes change what belongs in the Inbox queue and project views.
        Calendar.DataChanged += Inbox.Reload;
        Calendar.DataChanged += Projects.RefreshActive;

        // Every edit entry point shares the one canonical Task editor.
        // The completion offer goes where the completion happened: an editor opened from the
        // Inbox offers nowhere, one opened from a project row offers under that row, and the
        // Calendar's toast is never set while another screen shows (the owner's ruling on C6).
        Inbox.EditRequested += id => Calendar.OpenTaskEditorForTask(id, CompletionOfferPlace.None);
        Calendar.IsActiveScreen = () => IsCalendarActive;
        Calendar.CompletedFromProjectEditor += id => Projects.Detail?.OfferCompletion(id);
        Inbox.RerankRequested += StartRerank;
        Calendar.RerankRequested += StartRerank;
        // Inbox-originated completes/deletes announce through the same single chain.
        Inbox.TasksMutated += Calendar.NotifyTasksMutated;

        // Project rows share the same canonical editor and the same single
        // post-mutation chain (task completion and occurrence toggles alike).
        Projects.TaskEditRequested += id => Calendar.OpenTaskEditorForTask(id, CompletionOfferPlace.Project);
        // The affix names one session, so clicking it opens that session on that
        // occurrence. The row's title still opens the whole task - F-03's rule is that
        // a list never silently picks a session, and an affix that names it is not a
        // silent pick. Sessions are no longer rows of their own here.
        Projects.SessionEditRequested += (id, date) => Calendar.OpenTaskEditorForBlock(id, date, CompletionOfferPlace.Project);
        Projects.TasksMutated += Calendar.NotifyTasksMutated;
        // An undoable change made in a project goes on the Calendar's one ledger (H3c).
        Projects.ChangeRecorded += Calendar.Offer;
        // The header's "New task" button opens the same editor as the shell's own
        // New task button, with the project already chosen.
        Projects.NewTaskRequested += Calendar.OpenNewTaskEditorInProject;
        Projects.SettingsRequested += () => Navigate(AppSection.Settings);

        Inbox.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InboxViewModel.OpenCount))
            {
                StartPrioritySortCommand.NotifyCanExecuteChanged();
                PlanCommand.NotifyCanExecuteChanged();
                RefreshProjectSortAction();
            }
        };
        Calendar.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(CalendarViewModel.ViewKind) or nameof(CalendarViewModel.VisibleDate))
            {
                RefreshInboxRanks();
                // The sort gate is period-scoped: another day can hold no ranks yet.
                StartPrioritySortCommand.NotifyCanExecuteChanged();
                PlanCommand.NotifyCanExecuteChanged();
                // So is the project sort's: another week can hold no project order yet.
                RefreshProjectSortAction();
                // The Horizon starts at the visible week, and its chip counts while closed.
                ReloadHorizon();
            }

            if (e.PropertyName == nameof(CalendarViewModel.ViewKind))
            {
                OnPropertyChanged(nameof(ShowDragHint));
            }

            if (e.PropertyName == nameof(CalendarViewModel.ActiveTaskEditor))
            {
                // The editor covers the Horizon's chip and holds its shortcut while it is open,
                // and Ctrl+Z with it; the ledger's shortcut and its rows' Undo too.
                ToggleHorizonCommand.NotifyCanExecuteChanged();
                UndoNewestEntryCommand.NotifyCanExecuteChanged();
                ToggleLedgerCommand.NotifyCanExecuteChanged();
                Ledger.RefreshCanUndo();
            }
        };
        // Completing scheduled work changes the live set without touching the inbox
        // count, so every calendar mutation re-asks both gates.
        Calendar.DataChanged += () =>
        {
            StartPrioritySortCommand.NotifyCanExecuteChanged();
            PlanCommand.NotifyCanExecuteChanged();
            // A project gaining its first open task (or losing its last) changes the candidates.
            RefreshProjectSortAction();
        };
        // The Desk: opened from a session row or block, kept current by the calendar's
        // one announcement and its 60-second "now" tick.
        Calendar.DeskRequested += OpenDesk;
        Calendar.DataChanged += () => ActiveDesk?.Refresh();
        Calendar.NowRefreshed += () => ActiveDesk?.RefreshNow();
        // The Horizon follows the same one announcement as the Inbox: every capture, edit,
        // completion and deletion reaches it here (Inbox and Projects mutations announce
        // through Calendar.NotifyTasksMutated, chat through onTasksChanged above). Subscribed
        // last, so a failed Horizon read cannot keep the surfaces above from refreshing.
        Calendar.DataChanged += ReloadHorizon;
        Horizon.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(HorizonViewModel.IsoWeek) or nameof(HorizonViewModel.DeadlineCount))
            {
                OnPropertyChanged(nameof(HorizonChipText));
                OnPropertyChanged(nameof(HorizonChipAccessibleName));
                RefreshHorizonChip();
            }
        };
        Calendar.AttachProjectSort(StartProjectSortCommand);
        Calendar.AttachHorizon(ToggleHorizonCommand);
        RefreshInboxRanks();
        RefreshProjectSortAction();
        RefreshHorizonChip();
    }

    public CalendarViewModel Calendar { get; }

    public InboxViewModel Inbox { get; }

    public ProjectsViewModel Projects { get; }

    public SettingsViewModel Settings { get; }

    public ChatViewModel Chat { get; }

    /// <summary>The app's one transient failure notice, shown above every section.</summary>
    public FailureNotice Failures { get; }

    /// <summary>"Ctrl+J" on Windows, "⌘J" on macOS — shown on the composer chip.</summary>
    public string ComposerShortcutText { get; }

    [ObservableProperty]
    public partial ViewModelBase CurrentSection { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCalendarActive))]
    [NotifyPropertyChangedFor(nameof(IsProjectsActive))]
    [NotifyPropertyChangedFor(nameof(IsSettingsActive))]
    [NotifyPropertyChangedFor(nameof(ShowDragHint))]
    public partial AppSection ActiveSection { get; private set; } = AppSection.Calendar;

    /// <summary>Leaving the Calendar dismisses a completion offer on its toast (fix round 1 of C6).</summary>
    partial void OnActiveSectionChanged(AppSection oldValue, AppSection newValue)
    {
        if (oldValue == AppSection.Calendar && newValue != AppSection.Calendar)
        {
            Calendar.DismissCompletionOffer();
        }
    }

    /// <summary>The Inbox is a drawer over the current calendar surface, never a full page.</summary>
    [ObservableProperty]
    public partial bool IsInboxOpen { get; set; }

    partial void OnIsInboxOpenChanged(bool value)
    {
        // The drawer opens under the Desk and takes focus into its capture box, so opening
        // it — from the rail, which binds this directly, or the command — leaves the Desk.
        if (value)
        {
            CloseDesk();
        }

        OnPropertyChanged(nameof(ShowDragHint));
    }

    /// <summary>
    /// "Drag onto the calendar" is only true when a calendar grid is actually behind
    /// the drawer. Today is a list, and telling someone to drag onto it offers an
    /// interaction the surface does not have — and so do Projects and Settings, which
    /// the ungated rail toggle can open this drawer over just as easily. The section
    /// has to be part of the question, not just the calendar's own view kind.
    /// </summary>
    public bool ShowDragHint
        => IsInboxOpen && IsCalendarActive && Calendar.ViewKind == CalendarViewKind.Week;

    public bool IsCalendarActive => ActiveSection == AppSection.Calendar;

    public bool IsProjectsActive => ActiveSection == AppSection.Projects;

    public bool IsSettingsActive => ActiveSection == AppSection.Settings;

    [RelayCommand]
    private void Navigate(AppSection section)
    {
        // The rail asks before dropping a Writing editor's text whose save keeps failing (F3).
        if (ActiveSection == AppSection.Projects && section != AppSection.Projects
            && !Projects.LeaveOrAsk(() => Navigate(section)))
        {
            return;
        }

        TryNavigate(section);
    }

    /// <summary>
    /// Shows <paramref name="section"/>. Returns false when it stayed where it was: leaving
    /// Projects saves what a Writing section's editor holds (E3), before anything changes, and a
    /// save that fails keeps the person on Projects with its notice and their text.
    /// </summary>
    private bool TryNavigate(AppSection section)
    {
        if (ActiveSection == AppSection.Projects && section != AppSection.Projects && !Projects.OnLeft())
        {
            return false;
        }

        // The Desk sits over the section; going anywhere from the rail leaves it.
        CloseDesk();
        ActiveSection = section;
        CurrentSection = section switch
        {
            AppSection.Projects => Projects,
            AppSection.Settings => Settings,
            _ => Calendar,
        };
        // A failure notice is scoped to the surface where the action failed; carrying it
        // to the next section would misattribute it, so navigation clears it.
        Failures.Clear();
        RefreshChatScope();

        if (section == AppSection.Projects)
        {
            Projects.OnShown();
        }

        return true;
    }

    [RelayCommand]
    private void ToggleInbox() => IsInboxOpen = !IsInboxOpen;

    [RelayCommand]
    private void CloseInbox() => IsInboxOpen = false;

    // ---- The Horizon ----

    /// <summary>Eight weeks of deadlines from the visible week; current whether or not the drawer is open.</summary>
    public HorizonViewModel Horizon { get; }

    /// <summary>
    /// A drawer like the Inbox, on the other side; the two can be open together. The session ledger
    /// shares its place, so opening the Horizon closes the ledger.
    /// </summary>
    [ObservableProperty]
    public partial bool IsHorizonOpen { get; set; }

    partial void OnIsHorizonOpenChanged(bool value)
    {
        // The chip in the Calendar header shows checked while the drawer is open.
        Calendar.IsHorizonOpen = value;
        if (value)
        {
            IsLedgerOpen = false;

            // As the Inbox does: the drawer opens under the Desk, so opening it — from the
            // chip, which binds this directly, the shortcut, or the command — leaves the Desk.
            CloseDesk();
            ReloadHorizon();
        }
    }

    /// <summary>
    /// Every reload of the Horizon runs from an event handler: this change hook, the calendar's
    /// one announcement, and its visible-date handler. A throw there would leave the drawer
    /// flag set with nobody told, report a committed save as unsaved, or skip the handlers and
    /// notifications after it. So a failed read is logged and says nothing, as a failed
    /// annotation read says nothing, and the Horizon keeps what it last showed.
    /// </summary>
    private void ReloadHorizon()
    {
        try
        {
            Horizon.Reload();
        }
        catch (Exception error)
        {
            Log.Error(error, "The Horizon could not be read");
        }
    }

    /// <summary>
    /// The Horizon's drop, which it hands over only where its <see cref="HorizonViewModel.CanMove"/>
    /// said yes. A drop that comes back having written nothing (the task was completed, deleted or
    /// re-dated by a write that announced nothing) means the Horizon describes a deadline the task no
    /// longer has, so it reloads.
    /// </summary>
    private bool MoveDeadline(TaskId taskId, DateOnly shown, DateOnly targetWeek)
    {
        if (Calendar.MoveDeadline(taskId, shown, targetWeek))
        {
            return true;
        }

        ReloadHorizon();
        return false;
    }

    /// <summary><c>Wk 45 · 4 deadlines</c>: the visible week's ISO number and the Horizon's count.</summary>
    public string HorizonChipText => $"Wk {Horizon.IsoWeek} · {DeadlineCountText(Horizon.DeadlineCount)}";

    /// <summary><c>Open the Horizon, 4 deadlines</c>.</summary>
    public string HorizonChipAccessibleName => $"Open the Horizon, {DeadlineCountText(Horizon.DeadlineCount)}";

    /// <summary>
    /// The Horizon toggles only while nothing modal covers the window: not under the task editor,
    /// the task sort or the project sort, the surfaces the window's D key also stands aside for.
    /// Opening it there would move focus behind them. Under them the chip is disabled (it is
    /// covered anyway) and the shortcut does nothing; a drawer already open stays open.
    /// </summary>
    private bool CanToggleHorizon
        => Calendar.ActiveTaskEditor is null && ActiveSort is null && ActiveProjectSort is null;

    [RelayCommand(CanExecute = nameof(CanToggleHorizon))]
    private void ToggleHorizon() => IsHorizonOpen = !IsHorizonOpen;

    [RelayCommand]
    private void CloseHorizon() => IsHorizonOpen = false;

    // ---- The session ledger ----

    /// <summary>Every change of this session that can still be undone, newest first (H3d).</summary>
    public LedgerViewModel Ledger { get; }

    /// <summary>
    /// The ledger's drawer, in the Horizon's place on the right (ruling 9): opening one closes the
    /// other, and the Inbox can stay open beside either.
    /// </summary>
    [ObservableProperty]
    public partial bool IsLedgerOpen { get; set; }

    partial void OnIsLedgerOpenChanged(bool value)
    {
        // The undo toast stands beside the drawer, as it does beside the Horizon.
        Calendar.IsLedgerOpen = value;
        if (value)
        {
            IsHorizonOpen = false;
            // As the other drawers do: it opens under the Desk, so opening it leaves the Desk.
            CloseDesk();
        }
    }

    /// <summary>Ctrl+Shift+L / ⇧⌘L: with the Horizon's condition, so not under the editor or the sorts.</summary>
    [RelayCommand(CanExecute = nameof(CanToggleHorizon))]
    private void ToggleLedger() => IsLedgerOpen = !IsLedgerOpen;

    [RelayCommand]
    private void CloseLedger() => IsLedgerOpen = false;

    /// <summary>The chip sits in the Calendar header, whose data context is the calendar: keep its copy current.</summary>
    private void RefreshHorizonChip()
    {
        Calendar.HorizonChipText = HorizonChipText;
        Calendar.HorizonChipAccessibleName = HorizonChipAccessibleName;
    }

    private static string DeadlineCountText(int count) => count switch
    {
        0 => "no deadlines",
        1 => "1 deadline",
        _ => $"{count} deadlines",
    };

    // ---- Priority Sort ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSortActive))]
    public partial PrioritySortViewModel? ActiveSort { get; private set; }

    public bool IsSortActive => ActiveSort is not null;

    /// <summary>
    /// Only one sort is open at a time: the project sort's gate follows this one. The sort also
    /// covers the Horizon's chip and holds its shortcut, and Ctrl+Z.
    /// </summary>
    partial void OnActiveSortChanged(PrioritySortViewModel? value)
    {
        StartProjectSortCommand.NotifyCanExecuteChanged();
        ToggleHorizonCommand.NotifyCanExecuteChanged();
        UndoNewestEntryCommand.NotifyCanExecuteChanged();
        ToggleLedgerCommand.NotifyCanExecuteChanged();
        Ledger.RefreshCanUndo();
    }

    /// <summary>The period ranks apply to — follows the visible calendar view and date.</summary>
    public PlanningPeriod CurrentPlanningPeriod => Calendar.ViewKind == CalendarViewKind.Week
        ? PlanningPeriod.ForWeek(Calendar.VisibleDate)
        : PlanningPeriod.ForToday(Calendar.VisibleDate);

    /// <summary>
    /// A sort is worth opening only when it would ask something: some live task has no
    /// rank yet, or the period has no ranking at all and there are at least two tasks.
    /// </summary>
    public bool CanStartPrioritySort
    {
        get
        {
            var live = Calendar.OpenTasks;
            var ranked = _prioritySort.GetRankLookup(CurrentPlanningPeriod);
            return ranked.Count == 0
                ? live.Count >= 2
                : live.Any(task => !ranked.ContainsKey(task.Id));
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartPrioritySort))]
    private void StartPrioritySort()
    {
        if (!CanStartPrioritySort || ActiveProjectSort is not null)
        {
            // A stale-enabled button degrades to a quiet no-op — an empty session
            // constructor would throw out of the command otherwise. Only one sort is
            // open at a time.
            return;
        }

        var period = CurrentPlanningPeriod;
        var live = Calendar.OpenTasks;

        // A helper that wraps a method body cannot wrap a throw from `new`, so this
        // guards the whole construction from the outside — not just the write inside
        // PrioritySortService.Complete. Unlike ChatViewModel.AcceptDrafts's rebuild
        // (fix round 1), the one here is not separable into `refresh:`: when the
        // seeded session arrives already complete, Finish() invokes onSaved
        // (ApplyNewRanking) from inside this same constructor, before it returns — so
        // a throw from Calendar.Reload there, after PrioritySortService.Complete has
        // already succeeded, is still reported as "that didn't save" even though the
        // ranking committed. Accepted here: PrioritySortViewModel's own call chain
        // gives this method no seam to move that rebuild out to a `refresh:` argument
        // without changing how it invokes onSaved.
        TryMutate(() =>
        {
            ActiveSort = new PrioritySortViewModel(
                period,
                live,
                _prioritySort.StartIncrementalSession(period, [.. live.Select(t => t.Id)]),
                _prioritySort,
                _clock,
                _notices,
                onClosed: () => ActiveSort = null,
                onSaved: _ => ApplyNewRanking());
        });
    }

    /// <summary>
    /// New ranks land on every surface that shows them, in place: the Inbox chips and
    /// the calendar (whose Daily list both labels and orders rows by rank). Without the
    /// reload the Daily list keeps the ordering it was built with until the day changes.
    /// </summary>
    private void ApplyNewRanking()
    {
        RefreshInboxRanks();
        Calendar.Reload();
        StartPrioritySortCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Re-places one already-ranked task through the same comparison surface, seeded
    /// with the saved order minus that task. Abandoning it saves nothing.
    /// </summary>
    internal void StartRerank(TaskId taskId)
    {
        var period = CurrentPlanningPeriod;
        var live = Calendar.OpenTasks;
        if (!live.Any(task => task.Id == taskId) || ActiveProjectSort is not null)
        {
            return;
        }

        // Same reasoning as StartPrioritySort, including the same not-separable
        // onSaved rebuild — see the remark there.
        TryMutate(() =>
        {
            ActiveSort = new PrioritySortViewModel(
                period,
                live,
                _prioritySort.StartRerankSession(period, taskId, [.. live.Select(t => t.Id)]),
                _prioritySort,
                _clock,
                _notices,
                onClosed: () => ActiveSort = null,
                onSaved: _ => ApplyNewRanking(),
                isRerank: true);
        });
    }

    // ---- Project Sort ----

    /// <summary>The weekly project sort, on the same surface as the task sort; null when closed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProjectSortActive))]
    public partial ProjectSortViewModel? ActiveProjectSort { get; private set; }

    public bool IsProjectSortActive => ActiveProjectSort is not null;

    /// <summary>As with the task sort: it gates the next sort, and covers the Horizon's chip and shortcut and Ctrl+Z.</summary>
    partial void OnActiveProjectSortChanged(ProjectSortViewModel? value)
    {
        StartProjectSortCommand.NotifyCanExecuteChanged();
        ToggleHorizonCommand.NotifyCanExecuteChanged();
        UndoNewestEntryCommand.NotifyCanExecuteChanged();
        ToggleLedgerCommand.NotifyCanExecuteChanged();
        Ledger.RefreshCanUndo();
    }

    /// <summary>The week the project sort orders: the visible one.</summary>
    private PlanningPeriod ProjectSortWeek => PlanningPeriod.ForWeek(Calendar.VisibleDate);

    /// <summary>
    /// No sort is open and at least two projects have an open task. Nothing else: with
    /// nothing new to ask about, the week's order can still be redone from scratch, since
    /// changing which project matters this week is a normal mid-week move.
    /// </summary>
    public bool CanStartProjectSort
        => ActiveSort is null && ActiveProjectSort is null && LiveProjectIds().Count >= 2;

    [RelayCommand(CanExecute = nameof(CanStartProjectSort))]
    private void StartProjectSort()
    {
        if (!CanStartProjectSort)
        {
            // A stale-enabled action degrades to a quiet no-op, as the task sort's does.
            return;
        }

        // The overlay covers the Desk; leave it rather than keep it open underneath.
        CloseDesk();
        var period = ProjectSortWeek;

        // Guarded from the outside for the same reason as StartPrioritySort: a session that
        // arrives complete saves inside the constructor, and a helper wrapping a method body
        // cannot wrap a throw from `new`.
        TryMutate(() =>
        {
            var candidates = ProjectSortCandidates(period);
            List<ProjectId> live = [.. candidates.Select(c => c.Project.Id)];

            // Something new: ask only about it. Nothing new: ask everything again, from scratch.
            var session = _projectSort.StartIncrementalSession(period, live)
                ?? _projectSort.StartFullSession(period, live);
            ActiveProjectSort = new ProjectSortViewModel(
                session,
                candidates,
                _projectSort,
                _notices,
                onClosed: () => ActiveProjectSort = null,
                onSaved: _ => ApplyNewProjectOrder());
        });
    }

    /// <summary>The next draft reads the new tier; the Week action re-reads its label and gate.</summary>
    private void ApplyNewProjectOrder()
    {
        Calendar.Reload();
        RefreshProjectSortAction();
    }

    private void RefreshProjectSortAction()
    {
        Calendar.ProjectSortActionText = _projectSort.GetTierLookup(ProjectSortWeek).Count > 0
            ? "Re-sort projects"
            : "Sort projects";
        StartProjectSortCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Active projects with at least one open task, in the project list's order. A task
    /// without a project never forms a candidate, and neither does a Paused or Done project:
    /// they are left out of new sorts, while ranks the week already holds stay as they are.
    /// </summary>
    private List<ProjectId> LiveProjectIds()
    {
        var withOpenTasks = Calendar.OpenTasks
            .Select(task => task.ProjectId)
            .OfType<ProjectId>()
            .ToHashSet();
        return [.. SortableProjects().Select(p => p.Id).Where(withOpenTasks.Contains)];
    }

    /// <summary>The projects a new weekly sort may ask about: the Active ones.</summary>
    private IEnumerable<Project> SortableProjects()
        => _desk.Projects.GetAll().Where(project => project.Status == ProjectStatus.Active);

    /// <summary>
    /// Each live project with its card's counts: open tasks, and the week's approved local
    /// session minutes (external events have no task; pending proposals are not sessions yet).
    /// </summary>
    private List<ProjectSortCandidate> ProjectSortCandidates(PlanningPeriod week)
    {
        var openCounts = new Dictionary<ProjectId, int>();
        foreach (var task in Calendar.OpenTasks)
        {
            if (task.ProjectId is { } projectId)
            {
                openCounts[projectId] = openCounts.GetValueOrDefault(projectId) + 1;
            }
        }

        var projectOfTask = new Dictionary<TaskId, ProjectId>();
        foreach (var task in _desk.Tasks.GetAll())
        {
            if (task.ProjectId is { } projectId)
            {
                projectOfTask[task.Id] = projectId;
            }
        }

        var scheduled = new Dictionary<ProjectId, int>();
        foreach (var occurrence in _desk.Calendar.GetOccurrences(week.Anchor, week.Anchor.AddDays(6)))
        {
            if (occurrence.Block is { IsExternal: false, Kind: BlockKind.TaskSession, TaskId: { } taskId }
                && projectOfTask.TryGetValue(taskId, out var projectId))
            {
                scheduled[projectId] = scheduled.GetValueOrDefault(projectId)
                    + (int)(occurrence.EndTime - occurrence.StartTime).TotalMinutes;
            }
        }

        return
        [
            .. SortableProjects()
                .Where(project => openCounts.ContainsKey(project.Id))
                .Select(project => new ProjectSortCandidate(
                    project, openCounts[project.Id], scheduled.GetValueOrDefault(project.Id))),
        ];
    }

    // ---- The Desk ----

    /// <summary>The open Desk, or null. Opening another replaces it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeskActive))]
    public partial DeskViewModel? ActiveDesk { get; private set; }

    public bool IsDeskActive => ActiveDesk is not null;

    /// <summary>A Desk that leaves stops following the calendar.</summary>
    partial void OnActiveDeskChanged(DeskViewModel? oldValue, DeskViewModel? newValue) => oldValue?.Detach();

    /// <summary>
    /// Opens the Desk for one local task session on a day it occurs — a one-off or one
    /// occurrence of a series, pending or resolved. Anything else (a proposal, an external
    /// event, a session that has gone) opens nothing.
    /// </summary>
    public void OpenDesk(CalendarBlockId blockId, DateOnly occurrenceDate)
    {
        if (_desk.Calendar.GetBlock(blockId) is not
            { Kind: BlockKind.TaskSession, IsExternal: false, TaskId: not null } block
            || !block.OccursOn(occurrenceDate))
        {
            return;
        }

        ActiveDesk = new DeskViewModel(
            block, occurrenceDate, Calendar, _desk, _clock, _notices,
            onClosed: desk =>
            {
                // A replaced Desk closing late must not close the one that replaced it.
                if (ReferenceEquals(ActiveDesk, desk))
                {
                    ActiveDesk = null;
                }
            },
            openInProjects: OpenFileInProjects);
    }

    public void CloseDesk() => ActiveDesk = null;

    /// <summary>
    /// The window is closing: a Writing section's editor on the open project page saves what was
    /// typed in it, as every other way out of the editor does (final review I3). Best effort: a
    /// failed save is reported through the guard like any other, and the close goes ahead.
    /// </summary>
    public void SaveBeforeClosing() => Projects.OnLeft();

    /// <summary>
    /// The Desk's "Open in Projects": leave the Desk, and open that File where it is edited. When
    /// the page on screen could not be left (its Writing save failed), nothing opens over it.
    /// </summary>
    internal void OpenFileInProjects(ProjectId projectId, ProjectFileId fileId)
    {
        if (TryNavigate(AppSection.Projects) && Projects.OpenProject(projectId, askToLeave: false))
        {
            Projects.OpenFile(fileId);
        }
    }

    /// <summary>
    /// Escape closes the topmost temporary surface: the scope-led editor, the sort, the Desk,
    /// expanded chat, the Horizon or the session ledger (never both open), then the Inbox, then the
    /// project page's confirmation card (or a project File's, or the Projects index's), then the item panel, a Writing section's editor or a Log row
    /// in edit mode, then a selection of cards on the project Board. One press closes one thing. A File open on the
    /// Desk does not get a step of its own.
    /// </summary>
    [RelayCommand]
    private void EscapePressed()
    {
        if (Calendar.ActiveTaskEditor is not null)
        {
            // Scope-led editors: Escape steps out one level (prompt → push → close).
            Calendar.EscapeTaskEditor();
            return;
        }

        if (ActiveSort is { } sort)
        {
            sort.CloseCommand.Execute(null);
            return;
        }

        if (ActiveProjectSort is { } projectSort)
        {
            // Abandoning the project sort writes nothing; a finished one is already saved.
            projectSort.CloseCommand.Execute(null);
            return;
        }

        if (ActiveDesk is { } desk)
        {
            desk.CloseCommand.Execute(null);
            return;
        }

        if (Chat.IsExpanded)
        {
            Chat.IsExpanded = false;
            return;
        }

        if (IsHorizonOpen)
        {
            // Both drawers can be open; the Horizon goes first, the Inbox on the next press.
            IsHorizonOpen = false;
            return;
        }

        if (IsLedgerOpen)
        {
            // The ledger stands in the Horizon's place, so it takes the Horizon's step.
            IsLedgerOpen = false;
            return;
        }

        if (IsInboxOpen)
        {
            IsInboxOpen = false;
            return;
        }

        // Under every surface above: the project page's confirmation card. Escape is its Keep
        // (Stay, on the leave prompt, F3): it closes the card and changes nothing.
        if (ActiveSection == AppSection.Projects && Projects.IsDetailVisible
            && Projects.Detail is { Confirmation: not null } prompted)
        {
            prompted.KeepPromptCommand.Execute(null);
            return;
        }

        // The same rule on a File open inside a project (Frame 06): its card's Keep, and the
        // File stays open.
        if (ActiveSection == AppSection.Projects && Projects.FileDetail is { Confirmation: not null } file)
        {
            file.KeepPromptCommand.Execute(null);
            return;
        }

        // And on the Projects index: the area-delete card's Keep.
        if (ActiveSection == AppSection.Projects && Projects.IsListVisible && Projects.Confirmation is not null)
        {
            Projects.KeepPromptCommand.Execute(null);
            return;
        }

        // Under the card: the item panel over the project page's right column.
        if (ActiveSection == AppSection.Projects && Projects.IsDetailVisible
            && Projects.Detail is { IsItemPanelOpen: true } withPanel)
        {
            withPanel.CloseItemPanelKeepingEdits();
            return;
        }

        // Beside it (a Writing section closes the panel): a Writing section's editor. Escape
        // saves what changed and goes back to reading; a failed save stays in editing (E3).
        if (ActiveSection == AppSection.Projects && Projects.IsDetailVisible
            && Projects.Detail is { Writing: { IsEditing: true } writing })
        {
            writing.FinishEditing();
            return;
        }

        // Beside it too: a Log row in edit mode. Escape saves what was typed and returns the row
        // to display; a refused save keeps the row in edit mode, with the notice (F4).
        if (ActiveSection == AppSection.Projects && Projects.IsDetailVisible
            && Projects.Detail is { Log: { EditingRow: not null } log })
        {
            log.FinishEdit();
            return;
        }

        // Last, under every surface above: a selection of cards on the project's Board.
        if (ActiveSection == AppSection.Projects && Projects.IsDetailVisible
            && Projects.Detail is { Board.HasSelection: true } detail)
        {
            detail.Board.ClearSelectionCommand.Execute(null);
        }
    }

    // ---- Chatbot composer ----

    /// <summary>Raised when the composer input should take keyboard focus (Ctrl+J / ⌘J).</summary>
    public event Action? ComposerFocusRequested;

    [RelayCommand]
    private void FocusComposer()
    {
        // The composer is under the Desk; focusing it there would type into a field no one sees.
        CloseDesk();
        ComposerFocusRequested?.Invoke();
    }

    /// <summary>"Ask BeBoosted about this project": expands the composer scoped to it.</summary>
    private void OpenProjectChat()
    {
        Chat.IsExpanded = true;
        ComposerFocusRequested?.Invoke();
    }

    private ProjectId? ActiveChatProjectId
        => ActiveSection == AppSection.Projects
            ? Projects.FileDetail?.Project.Id ?? Projects.Detail?.Project.Id
            : null;

    private void RefreshChatScope()
        => Chat.SetScope(Projects.GetProjectName(ActiveChatProjectId));

    private string PlanFromChat(PlanningPeriod period)
    {
        // Held on Projects by a failed Writing save (its notice says why): no plan is drafted
        // behind the page, and the reply is the chat's own when planning can't run.
        if (!TryNavigate(AppSection.Calendar))
        {
            return "Planning isn't available right now.";
        }

        Calendar.CreateDraft(period);
        if (!Calendar.HasDraft)
        {
            return "Nothing in your Inbox fits that period right now, so there's nothing to plan.";
        }

        if (_aiPermissions.CalendarPlanning == CalendarPlanningPermission.ApplyAutomatically)
        {
            Calendar.ApproveDraftCommand.Execute(null);
            return $"Planned and applied to your calendar — every session stays labeled and undoable ({_undoKeyText}).";
        }

        return $"I've drafted a plan on your calendar ({Calendar.DraftSummaryText}). "
            + "Review the lime sessions and approve what fits.";
    }

    private void OpenResourceInFiles(ResourceId resourceId)
    {
        Chat.IsExpanded = false;
        Navigate(AppSection.Projects);
        Projects.ShowResource(resourceId);
    }

    private void RefreshInboxRanks()
    {
        var period = CurrentPlanningPeriod;
        Inbox.SetRanks(period, _prioritySort.GetRankLookup(period));
    }

    // ---- Plan drafts ----

    public bool CanPlan => Inbox.OpenCount >= 1;

    /// <summary>Builds a plan draft for the visible period and reviews it on the calendar.</summary>
    [RelayCommand(CanExecute = nameof(CanPlan))]
    private void Plan()
    {
        Calendar.CreateDraft(CurrentPlanningPeriod);
        IsInboxOpen = false;
    }

    /// <summary>Ctrl+Z / ⌘Z: undoes the newest entry on the Calendar's ledger, whichever kind it is.</summary>
    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void UndoNewestEntry() => Calendar.UndoNewestEntry();

    /// <summary>
    /// The Horizon toggle's condition: not under the task editor, the task sort or the project sort.
    /// Under the editor an undo would change the task behind it, and Save would then write the
    /// editor's copy back over the undo.
    /// </summary>
    private bool CanUndo => CanToggleHorizon;
}
