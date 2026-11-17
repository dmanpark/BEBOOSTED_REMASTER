using System.Collections.ObjectModel;
using System.Globalization;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

public enum DailyRowKind
{
    /// <summary>
    /// A time obligation: an external synced event or one occurrence of a repeating
    /// task session. Never priority-ranked.
    /// </summary>
    Obligation = 0,

    /// <summary>A one-off scheduled task session (open, needs-outcome, or done).</summary>
    Session = 1,

    /// <summary>A pending plan-draft proposal.</summary>
    Proposal = 2,

    /// <summary>A bare task: unscheduled open work, or a directly completed task.</summary>
    Task = 3,
}

/// <summary>
/// One row of the Daily priority-first list. Time is metadata here, never a layout axis.
/// Priorities come from Priority Sort ranks; time obligations never fabricate one.
/// </summary>
public sealed partial class DailyRowViewModel : ViewModelBase, ICoverageRow
{
    private readonly DailyListViewModel _owner;

    private DailyRowViewModel(
        DailyListViewModel owner,
        DailyRowKind kind,
        string title,
        DateOnly date,
        string? projectName,
        PriorityRank? rank)
    {
        _owner = owner;
        Kind = kind;
        Title = title;
        Date = date;
        OriginalDate = date;
        ProjectName = projectName;
        Rank = rank;
    }

    /// <param name="isSkipped">
    /// The occurrence is skipped (from <c>CalendarService.GetSkippedOccurrences</c>): listed at
    /// its series date and times, never done, and acting on nothing but Restore.
    /// </param>
    internal static DailyRowViewModel ForOccurrence(
        DailyListViewModel owner,
        BlockOccurrence occurrence,
        string title,
        string? parentTitle,
        string? projectName,
        PriorityRank? rank,
        TaskItem? task,
        bool isConflicted,
        bool isDone,
        bool needsOutcome,
        bool isSkipped = false)
        => new(
            owner,
            occurrence.Block.IsExternal || occurrence.Block.Recurrence is not null
                ? DailyRowKind.Obligation
                : DailyRowKind.Session,
            title,
            occurrence.Date,
            projectName,
            occurrence.Block.IsExternal || occurrence.Block.Recurrence is not null ? null : rank)
        {
            BlockId = occurrence.Block.Id,
            TaskId = occurrence.Block.TaskId,
            Task = task,
            StartTime = occurrence.StartTime,
            EndTime = occurrence.EndTime,
            IsExternal = occurrence.Block.IsExternal,
            IsRecurring = occurrence.Block.Recurrence is not null,
            IsConflicted = isConflicted,
            IsDone = isDone,
            NeedsOutcome = needsOutcome,
            Outcome = occurrence.Block.Outcome,
            ParentTitle = parentTitle,
            OriginalDate = occurrence.OriginalDate,
            IsMoved = occurrence.IsMoved,
            IsSkipped = isSkipped,
        };

    internal static DailyRowViewModel ForProposal(
        DailyListViewModel owner,
        ProposedBlock proposal,
        string title,
        string? projectName,
        PriorityRank? rank,
        TaskItem? task,
        bool isConflicted)
        => new(owner, DailyRowKind.Proposal, title, proposal.Date, projectName, rank)
        {
            BlockId = proposal.Id,
            TaskId = proposal.TaskId,
            Task = task,
            StartTime = proposal.StartTime,
            EndTime = proposal.EndTime,
            IsConflicted = isConflicted,
            Why = proposal.Why,
            SessionLabel = proposal.SessionLabel,
        };

    internal static DailyRowViewModel ForTask(
        DailyListViewModel owner,
        TaskItem task,
        DateOnly date,
        string? projectName,
        PriorityRank? rank,
        TaskRowViewModel taskRow,
        bool isDone,
        bool needsReview = false)
        => new(owner, DailyRowKind.Task, task.Title, date, projectName, rank)
        {
            TaskId = task.Id,
            Task = task,
            TaskRow = taskRow,
            IsDone = isDone,
            CompletedAt = task.CompletedAt,
            NeedsReview = needsReview,
        };

    public DailyRowKind Kind { get; }

    public string Title { get; }

    /// <summary>
    /// The owning Task's title, set only when this session carries its own title —
    /// the row then leads with the session and names its parent beneath.
    /// </summary>
    public string? ParentTitle { get; internal set; }

    public bool HasParentTitle => ParentTitle is not null;

    /// <summary>The day the row is listed on: for an occurrence, where it sits now (its shown date).</summary>
    public DateOnly Date { get; }

    /// <summary>
    /// The date the series puts this occurrence on — the key for everything per-occurrence (the
    /// circle, the Desk, Restore, Change time, focus). The same as <see cref="Date"/> for every
    /// row that is not a moved occurrence: two rows of one session can share a shown date, never
    /// an original one.
    /// </summary>
    public DateOnly OriginalDate { get; private init; }

    /// <summary>This one occurrence was moved off its series: it wears the `moved` chip.</summary>
    public bool IsMoved { get; private init; }

    /// <summary>
    /// This one occurrence was skipped: it stays on the list, muted at its series time, with the
    /// chip and Restore as its only action, and counts toward nothing.
    /// </summary>
    public bool IsSkipped { get; private init; }

    /// <summary>`moved` or `skipped`; null for every other row.</summary>
    public string? OccurrenceChip => IsSkipped ? "skipped" : IsMoved ? "moved" : null;

    public bool HasOccurrenceChip => OccurrenceChip is not null;

    /// <summary>Restore is offered on a moved or a skipped occurrence, whatever else it is.</summary>
    public bool ShowRestoreAction => HasOccurrenceChip;

    public string RestoreActionName => "Restore to the schedule";

    /// <summary>
    /// Set by the list when another row of the same session sits on the same day, so the two
    /// circles are told apart by their times.
    /// </summary>
    internal bool NamesTimeOnCircle { get; set; }

    public string? ProjectName { get; }

    public bool HasProject => ProjectName is not null;

    public PriorityRank? Rank { get; }

    public TaskId? TaskId { get; private init; }

    public CalendarBlockId? BlockId { get; private init; }

    internal TaskItem? Task { get; private init; }

    public TimeOnly? StartTime { get; private init; }

    public TimeOnly? EndTime { get; private init; }

    public DateTimeOffset? CompletedAt { get; private init; }

    public bool IsExternal { get; private init; }

    public bool IsRecurring { get; private init; }

    public bool IsConflicted { get; private init; }

    public bool IsDone { get; private init; }

    public bool NeedsOutcome { get; private init; }

    /// <summary>The one-off session's recorded outcome; None for every other row kind.</summary>
    public BlockOutcome Outcome { get; private init; }

    /// <summary>
    /// A settled one-off session — Done, "Needs more time", or "Didn't happen". A
    /// resolved session is history for its day, never open scheduled work.
    /// </summary>
    public bool HasRecordedOutcome => Outcome != BlockOutcome.None;

    public WhyEvidence? Why { get; private init; }

    public string? SessionLabel { get; private init; }

    public bool HasSessionLabel => SessionLabel is not null;

    /// <summary>The shared task-edit flyout DataContext (task-backed rows only).</summary>
    public TaskRowViewModel? TaskRow { get; internal set; }

    /// <summary>Schedule / Change-time flyout state; attached by the list after construction.</summary>
    public ScheduleFlyoutViewModel? ScheduleEditor { get; internal set; }

    public bool IsAiOrigin => Task?.Origin == TaskOrigin.Ai;

    public bool NeedsReview { get; internal init; }

    // ---- Coverage rule ----
    // Handed over by the list on rebuild, and only for rows that show one: unscheduled
    // task rows and one-off sessions still pending. Proposals, repeating occurrences,
    // external events and resolved rows keep the empty default.

    internal CoverageDisplay CoverageView { get; set; } = CoverageDisplay.None;

    public Coverage? Coverage => CoverageView.Coverage;

    public bool ShowCoverageRule => CoverageView.ShowCoverageRule;

    public bool ShowCoverageShortfall => CoverageView.ShowCoverageShortfall;

    public bool ShowCoverageLabel => CoverageView.ShowCoverageLabel;

    public double CoverageFraction => CoverageView.CoverageFraction;

    public string CoverageText => CoverageView.CoverageText;

    public string CoverageAccessibleText => CoverageView.CoverageAccessibleText;

    // ---- Priority marker ----

    public string PriorityText => Kind == DailyRowKind.Obligation
        ? string.Empty
        : Rank is { } rank ? TierLabel(rank.Tier) : "–";

    public string? PriorityAccessibleText => Kind == DailyRowKind.Obligation
        ? null
        : Rank is { } rank ? TierAccessibleLabel(rank.Tier) : "Not ranked for this day.";

    public bool IsP1 => Rank?.Tier == PlanningTier.ProtectNow;

    public bool IsP2 => Rank?.Tier == PlanningTier.AdvanceNext;

    public bool IsP3 => Rank?.Tier == PlanningTier.CanWait;

    internal static string TierLabel(PlanningTier tier) => tier switch
    {
        PlanningTier.ProtectNow => "P1",
        PlanningTier.AdvanceNext => "P2",
        _ => "P3",
    };

    internal static string TierAccessibleLabel(PlanningTier tier) => tier switch
    {
        PlanningTier.ProtectNow => "Priority 1 — Protect now",
        PlanningTier.AdvanceNext => "Priority 2 — Advance next",
        _ => "Priority 3 — Can wait",
    };

    // ---- Status ----
    // No FIXED/FLEX badges: a scheduled time already says the task is scheduled.
    // Only external synced events and pending proposals carry a chip.

    public string StatusText => Kind switch
    {
        DailyRowKind.Obligation when IsExternal => "Synced",
        DailyRowKind.Proposal => "PROPOSED",
        DailyRowKind.Session when Outcome == BlockOutcome.NeedsMoreTime => "Needs more time",
        DailyRowKind.Session when Outcome == BlockOutcome.DidntHappen => "Didn't happen",
        _ => string.Empty,
    };

    public bool HasStatus => StatusText.Length > 0;

    public bool IsProposal => Kind == DailyRowKind.Proposal;

    /// <summary>Bare-task rows show the full metadata line: project · deadline · duration.</summary>
    public string MetaText => Kind == DailyRowKind.Task ? TaskRow?.MetaText ?? string.Empty : string.Empty;

    public bool HasMeta => MetaText.Length > 0;

    /// <summary>
    /// The parent task's formatted metadata (deadline · duration), shown on a titled
    /// session's second line alongside its parent title. <see cref="TaskRow"/> is
    /// populated on session rows too, so this is reachable without touching
    /// <see cref="MetaText"/>'s Task-only gate. Empty when there is no parent line,
    /// or when the parent task itself carries no deadline or estimate.
    /// </summary>
    public string ParentMetaText => HasParentTitle ? TaskRow?.MetaText ?? string.Empty : string.Empty;

    public bool HasParentMetaText => ParentMetaText.Length > 0;

    /// <summary>Block-backed rows show just the project; the metadata line already covers Task rows.</summary>
    public bool ShowProjectLabel => HasProject && Kind != DailyRowKind.Task;

    /// <summary>
    /// A titled session moves the project onto its own second line (alongside the
    /// parent title), so the first line shows it only when there is no parent line.
    /// </summary>
    public bool ShowInlineProjectLabel => ShowProjectLabel && !HasParentTitle;

    /// <summary>Same reasoning as <see cref="ShowInlineProjectLabel"/>, for the meta text.</summary>
    public bool HasInlineMeta => HasMeta && !HasParentTitle;

    // ---- Time (metadata, right-aligned) ----

    public string TimeText => Kind switch
    {
        DailyRowKind.Obligation when StartTime is { } start && EndTime is { } end
            => FormatRange(start, end),
        DailyRowKind.Session or DailyRowKind.Proposal when StartTime is { } start
            => FormatTime(start),
        _ => string.Empty,
    };

    internal static string FormatTime(TimeOnly time)
        => time.ToString("h:mm tt", CultureInfo.CurrentCulture);

    internal static string FormatRange(TimeOnly start, TimeOnly end)
    {
        var culture = CultureInfo.CurrentCulture;
        var startSuffix = start.ToString("tt", culture);
        var endSuffix = end.ToString("tt", culture);
        return startSuffix == endSuffix
            ? $"{start.ToString("h:mm", culture)} – {end.ToString("h:mm", culture)} {endSuffix}"
            : $"{start.ToString("h:mm tt", culture)} – {end.ToString("h:mm tt", culture)}";
    }

    // ---- Capabilities ----

    /// <summary>A repeating occurrence's circle; never on a skipped one.</summary>
    public bool ShowOccurrenceCheck => Kind == DailyRowKind.Obligation && !IsExternal && !IsSkipped;

    public bool ShowTaskCheck => Kind == DailyRowKind.Task;

    /// <summary>
    /// A one-off scheduled session carries the same checkbox as every other row kind:
    /// checked marks it done (before or after its slot), unchecked takes it back.
    /// A session settled by another outcome keeps no checkbox — completing that work
    /// again goes through the task's own Unscheduled row.
    /// </summary>
    public bool ShowSessionCheck
        => Kind == DailyRowKind.Session && (IsDone || !HasRecordedOutcome);

    /// <summary>The quiet side action holding "Needs more time" and "Didn't happen".</summary>
    public bool ShowSessionOutcomeAction
        => Kind == DailyRowKind.Session && !IsDone && !HasRecordedOutcome;

    public bool CanReopen => IsDone
        && (Kind is DailyRowKind.Task or DailyRowKind.Session
            || (Kind == DailyRowKind.Obligation && !IsExternal));

    /// <summary>Only a row that already holds a rank can be re-placed among the others.</summary>
    public bool CanRerank => Rank is not null && TaskId is not null;

    /// <summary>
    /// The unranked dash's tooltip cannot surface on the disabled marker, so a
    /// hit-testable overlay carries "Not ranked for this day." instead.
    /// </summary>
    public bool ShowUnrankedNote => PriorityText == "–";

    /// <summary>
    /// Obligation rows put "edit" on the title; other rows use the row action. A skipped
    /// occurrence's one action is Restore.
    /// </summary>
    public bool CanEditRow => Kind == DailyRowKind.Obligation && !IsExternal && !IsSkipped;

    public bool ShowScheduleAction => Kind == DailyRowKind.Task && !IsDone;

    /// <summary>
    /// A one-off session moves as a whole; a local repeating row that is not done moves that one
    /// occurrence (H1), never its series. A skipped occurrence has nothing to move.
    /// </summary>
    public bool ShowChangeTimeAction
        => (Kind == DailyRowKind.Session && !IsDone && !HasRecordedOutcome && !IsExternal)
            || (Kind == DailyRowKind.Obligation && IsRecurring && !IsExternal && !IsDone && !IsSkipped);

    /// <summary>A one-off session only: a repeating row's schedule is removed in its editor.</summary>
    public bool ShowUnscheduleAction
        => Kind == DailyRowKind.Session && !IsDone && !HasRecordedOutcome && !IsExternal;

    public bool ShowTaskEditAction => TaskRow is not null && !IsDone;

    public bool ShowProposalActions => Kind == DailyRowKind.Proposal;

    public bool IsLocked => Kind == DailyRowKind.Obligation && IsExternal;

    // ---- Accessible names ----

    /// <summary>
    /// One verb for the complete half, everywhere it is offered — see
    /// <see cref="CalendarBlockViewModel.CompletionControlName"/>, whose control this is
    /// the Today-list twin of. When two rows of one session share the day, each circle adds
    /// the row's time, in the form the row shows it, so a screen reader tells them apart.
    /// </summary>
    public string CompletionControlName
        => (IsDone ? $"Reopen {Title}" : $"Complete {Title}")
            + (NamesTimeOnCircle && TimeText.Length > 0 ? $", {TimeText}" : string.Empty);

    public string OutcomeControlName => $"Record outcome for {Title}";

    public string ScheduleActionName => $"Schedule {Title}";

    public string ChangeTimeActionName => $"Change time for {Title}";

    public string AccessibleName
    {
        get
        {
            var parts = new List<string>(6) { Title, Date.ToString("MMMM d", CultureInfo.CurrentCulture) };
            if (StartTime is { } start && EndTime is { } end)
            {
                parts.Add(FormatRange(start, end));
            }

            parts.Add(Kind switch
            {
                DailyRowKind.Obligation when IsExternal => "Synced event — locked",
                DailyRowKind.Obligation => "repeating task",
                DailyRowKind.Session => "scheduled task",
                DailyRowKind.Proposal => "proposed — not yet on your calendar",
                _ => IsDone ? "completed task" : "unscheduled task",
            });
            if (IsDone)
            {
                parts.Add("done");
            }
            else if (NeedsOutcome)
            {
                parts.Add("needs an outcome");
            }

            if (IsConflicted)
            {
                parts.Add("conflict");
            }

            // A moved or skipped occurrence says so, as the Week block's name says `moved`.
            if (OccurrenceChip is { } chip)
            {
                parts.Add(chip);
            }

            if (PriorityAccessibleText is { } priority)
            {
                parts.Add(priority);
            }

            // The tab is not focusable, so the row a keyboard reaches carries its words too.
            if (HandoffAccessibleName is { } handoff)
            {
                parts.Add(handoff);
            }

            return string.Join(", ", parts);
        }
    }

    // ---- Commands (all delegate to the list, which guarantees one refresh) ----

    /// <summary>The row's checkbox: complete/reopen a task or a scheduled session,
    /// or check off one occurrence of a repeating schedule.</summary>
    [RelayCommand]
    private void ToggleDone()
    {
        switch (Kind)
        {
            case DailyRowKind.Obligation:
                _owner.ToggleOccurrenceDone(this, HandoffDraft);
                break;
            case DailyRowKind.Task or DailyRowKind.Session when IsDone:
                _owner.ReopenRow(this);
                break;
            case DailyRowKind.Task:
                _owner.CompleteTask(this);
                break;
            case DailyRowKind.Session:
                // A session's Done is local to that session; the Task stays open. The
                // note typed in the flyout goes with it: type, then tick.
                _owner.RecordOutcome(this, BlockOutcome.Done, null, HandoffDraft);
                break;
        }
    }

    [RelayCommand]
    private void Reopen() => _owner.ReopenRow(this);

    /// <summary>Opens the one canonical Task editor for this row.</summary>
    /// <summary>This row's task is open in an editor — the quiet "Editing" chip shows (frame 3a).</summary>
    [ObservableProperty]
    public partial bool IsEditing { get; internal set; }

    [RelayCommand]
    private void EditRow() => _owner.EditRow(this);

    [RelayCommand]
    private void Unschedule() => _owner.Unschedule(this);

    /// <summary>Restore to the schedule: a moved or skipped occurrence goes back where its series puts it.</summary>
    [RelayCommand]
    private void RestoreOccurrence() => _owner.RestoreOccurrence(this);

    /// <summary>The rank flyout's Re-rank: re-place this task among the others.</summary>
    [RelayCommand]
    private void Rerank() => _owner.Rerank(this);

    // ---- The rank flyout: the comparisons that placed this task today ----

    /// <summary>"Why #2 · Today" for the day shown; empty when the row holds no rank.</summary>
    public string TrailHeading => Rank is { } rank
        ? RankTrailRowViewModel.Heading(rank.Rank, PlanningPeriod.ForToday(Date), _owner.Today)
        : string.Empty;

    /// <summary>
    /// The marker's name: the heading in words ("Why Lab app is rank 2 today"). A marker with
    /// nothing to explain keeps saying why.
    /// </summary>
    public string? RankAccessibleName => CanRerank && Rank is { } rank
        ? RankTrailRowViewModel.SpokenName(Title, rank.Rank, PlanningPeriod.ForToday(Date), _owner.Today)
        : PriorityAccessibleText;

    /// <summary>Filled by the list when the flyout opens; empty until then.</summary>
    public ObservableCollection<RankTrailRowViewModel> Trail { get; } = [];

    public bool HasTrail => Trail.Count > 0;

    public string TrailEmptyText => RankTrailRowViewModel.EmptyText;

    private bool _trailReadFailed;

    /// <summary>
    /// Whether the flyout says the empty sentence: only after a read that worked and found no
    /// comparisons. After a failed read the failure notice says why, and "Placed from an earlier
    /// sort" would not be true (B38).
    /// </summary>
    public bool ShowsTrailEmptyText => !HasTrail && !_trailReadFailed;

    /// <summary>Re-reads the trail on every open (a read; see the list's LoadTrail).</summary>
    [RelayCommand]
    private void LoadTrail()
    {
        _trailReadFailed = !_owner.LoadTrail(this);
        OnPropertyChanged(nameof(HasTrail));
        OnPropertyChanged(nameof(ShowsTrailEmptyText));
    }

    [ObservableProperty]
    public partial decimal RemainingMinutes { get; set; } = 30;

    // ---- Where I stopped ----
    // The draft lives on the row, like RemainingMinutes: typed in the outcome flyout, it
    // goes out with whichever outcome the row records next, the checkbox included. A
    // successful record rebuilds the list, so the draft goes with the old row; a failed
    // one reports without a rebuild, so the row on screen keeps what was typed.

    [ObservableProperty]
    public partial string HandoffDraft { get; set; } = string.Empty;

    /// <summary>The note waiting for this session; set by the list on rebuild, on one row per task.</summary>
    public string? HandoffText { get; private set; }

    /// <summary>"FROM Tue, Nov 4" — the date of the session the note was written on.</summary>
    public string? HandoffFromText { get; private set; }

    public bool HasHandoffWaiting => HandoffText is not null;

    /// <summary>The NOTE tab's accessible name, so the note is heard without the Desk.</summary>
    public string? HandoffAccessibleName { get; private set; }

    internal void AttachHandoff(WaitingHandoff handoff)
    {
        HandoffText = handoff.Text;
        HandoffFromText = handoff.FromText;
        HandoffAccessibleName = handoff.AccessibleName;
        OnPropertyChanged(nameof(HandoffText));
        OnPropertyChanged(nameof(HandoffFromText));
        OnPropertyChanged(nameof(HasHandoffWaiting));
        OnPropertyChanged(nameof(HandoffAccessibleName));
        OnPropertyChanged(nameof(AccessibleName));
    }

    [RelayCommand]
    private void RecordDone() => _owner.RecordOutcome(this, BlockOutcome.Done, null, HandoffDraft);

    [RelayCommand]
    private void RecordNeedsMoreTime()
        => _owner.RecordOutcome(
            this,
            BlockOutcome.NeedsMoreTime,
            TimeSpan.FromMinutes((double)Math.Max(5, RemainingMinutes)),
            HandoffDraft);

    [RelayCommand]
    private void RecordDidntHappen()
        => _owner.RecordOutcome(this, BlockOutcome.DidntHappen, null, HandoffDraft);

    // ---- The Desk ----

    /// <summary>
    /// A local task session's row — a one-off session or a repeating occurrence, pending or
    /// resolved. Never a proposal, an external event, a bare task row, or a skipped occurrence.
    /// </summary>
    public bool CanOpenDesk
        => BlockId is not null && TaskId is not null && !IsSkipped
            && (Kind == DailyRowKind.Session || (Kind == DailyRowKind.Obligation && !IsExternal));

    public string OpenDeskActionName => $"Open desk for {Title}";

    /// <summary>The Desk is keyed by the occurrence's original date, wherever the row sits.</summary>
    [RelayCommand]
    private void OpenDesk()
    {
        if (CanOpenDesk && BlockId is { } id)
        {
            _owner.Owner.RequestDesk(id, OriginalDate);
        }
    }

    [RelayCommand]
    private void ApproveProposal() => _owner.ApproveProposal(this);

    [RelayCommand]
    private void RemoveProposal() => _owner.RemoveProposal(this);
}
