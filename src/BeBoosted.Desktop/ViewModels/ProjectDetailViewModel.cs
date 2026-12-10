using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Services;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Domain.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// A project task's one visible state. The numeric values ARE the priority and the
/// sort order - a task qualifying for more than one takes the lowest number - so
/// reordering these members silently reorders the screen. They are written down for
/// that reason.
/// </summary>
public enum ProjectTaskStatus
{
    /// <summary>A session's end time passed without an outcome. Needs a decision.</summary>
    NeedsOutcome = 0,

    Scheduled = 1,

    Unscheduled = 2,

    Done = 3,
}

/// <summary>
/// A row's status plus whatever the affix needs to render it. The session identity
/// travels with it because clicking the affix opens that session's editor, and
/// keyboard focus has to find its way back to the same row afterwards.
/// </summary>
/// <param name="SessionDone">
/// Whether the named session is a repeating occurrence that is already ticked off.
/// The row needs it so the gutter circle can render checked and untick rather than
/// re-complete. Only ever true for a repeating occurrence: a one-off session resolved
/// Done belongs to a task the whole-task control speaks for, and saying "done" of that
/// circle while the task is still open would be a lie about the task.
/// </param>
/// <param name="SessionDate">Where the named session sits: for a moved occurrence, its shown date.</param>
/// <param name="SessionStart">The named session's own start: for a moved occurrence, its own.</param>
/// <param name="SessionOriginalDate">
/// The date the series puts the named occurrence on, which keys its circle and its editor; null
/// means the same as <paramref name="SessionDate"/> (a one-off, or an occurrence not moved).
/// </param>
public sealed record ProjectTaskStatusInfo(
    ProjectTaskStatus Kind,
    DateOnly? SessionDate = null,
    TimeOnly? SessionStart = null,
    Domain.CalendarBlockId? SessionBlockId = null,
    DateOnly? CompletedOn = null,
    bool SessionDone = false,
    DateOnly? SessionOriginalDate = null);

/// <summary>
/// The one occurrence of a repeating series a row is holding on to: which session, the day
/// it sits on and the day its series puts it on, its own start, and whether the completion
/// store holds a tick for it. Derived from the calendar's occurrences rather than from any
/// windowed or capped projection of the project's schedule, so that ticking it cannot make
/// it disappear.
/// </summary>
internal sealed record HeldOccurrence(
    Domain.CalendarBlockId BlockId, DateOnly Date, DateOnly OriginalDate, TimeOnly StartTime, bool Done);

/// <summary>
/// The project page (Slice A): a header, a section rail, the selected entry in the center, and
/// a right column with this project's tasks. Frame 05's content, rearranged; the same view
/// model hosts it.
/// </summary>
public sealed partial class ProjectDetailViewModel : GuardedViewModelBase
{
    private readonly ProjectsViewModel _owner;
    private readonly ProjectService _service;
    private readonly IProjectFileRepository _files;
    private readonly Application.Calendar.CalendarService _calendar;
    private readonly Application.Abstractions.IClock _clock;
    private readonly DriveServices _drive;
    private readonly SectionService _sections;

    public ProjectDetailViewModel(
        ProjectsViewModel owner,
        Project project,
        ProjectService service,
        IProjectFileRepository files,
        Application.Calendar.CalendarService calendar,
        Application.Abstractions.IClock clock,
        INoticeSink notices,
        DriveServices drive,
        SectionService sections)
        : base(notices)
    {
        _owner = owner;
        _service = service;
        _sections = sections;
        _files = files;
        _calendar = calendar;
        _clock = clock;
        _drive = drive;
        Project = project;
        RailEntries.Add(_boardEntry);
        SelectedRailEntry = _boardEntry;
        Board = new BoardViewModel(
            owner, this, service, clock, project.Id, project.AccentColor, owner.BoardSearchDelay, notices);
        Refresh();
    }

    /// <summary>The center's Board. It lives as long as this page, so a File opened from it comes back to it unchanged.</summary>
    public BoardViewModel Board { get; }

    public Project Project { get; private set; }

    private readonly ProjectRailEntryViewModel _boardEntry = ProjectRailEntryViewModel.Board();

    /// <summary>
    /// The section rail's entries: the Board first, then the project's sections in their order.
    /// Every kind is listed: Trackers, Sequences, Logs and Writing sections.
    /// Entries keep their instances across refreshes, so the rail's selection survives a write.
    /// </summary>
    public ObservableCollection<ProjectRailEntryViewModel> RailEntries { get; } = [];

    /// <summary>The entry the center shows. Opening a project always lands on the Board.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBoardSelected))]
    public partial ProjectRailEntryViewModel? SelectedRailEntry { get; set; }

    /// <summary>The Tracker the center shows, or null while the Board is selected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTrackerSelected))]
    public partial TrackerSectionViewModel? Tracker { get; private set; }

    /// <summary>The Sequence the center shows, or null while the Board or a Tracker is selected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSequenceSelected))]
    public partial SequenceSectionViewModel? Sequence { get; private set; }

    /// <summary>The Log the center shows, or null while another entry is selected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLogSelected))]
    public partial LogSectionViewModel? Log { get; private set; }

    /// <summary>The Writing section the center shows, or null while another entry is selected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWritingSelected))]
    public partial WritingSectionViewModel? Writing { get; private set; }

    /// <summary>The open item panel over the right column, or null when none is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsItemPanelOpen))]
    public partial ItemPanelViewModel? ItemPanel { get; private set; }

    public bool IsItemPanelOpen => ItemPanel is not null;

    public bool IsBoardSelected => SelectedRailEntry is null || SelectedRailEntry.IsBoard;

    public bool IsTrackerSelected => Tracker is not null;

    public bool IsSequenceSelected => Sequence is not null;

    public bool IsLogSelected => Log is not null;

    public bool IsWritingSelected => Writing is not null;

    public string Name => Project.Name;

    public IBrush AccentBrush => ProjectsViewModel.BrushFor(Project.AccentColor);

    // ---- the header's area chip, status button and target date (Slice B) ----------------

    /// <summary>What the area chip offers: every area, No area, then New area….</summary>
    public ObservableCollection<AreaOptionViewModel> AreaOptions { get; } = [];

    /// <summary>The project's area, or "No area".</summary>
    [ObservableProperty]
    public partial string AreaChipText { get; private set; } = ProjectGroupViewModel.NoAreaTitle;

    public string AreaChipName => $"Area: {AreaChipText}";

    /// <summary>The status button's word: Active, Paused or Done.</summary>
    public string StatusText => ProjectStatusOptionViewModel.LabelFor(Project.Status);

    public string StatusName => $"Status: {StatusText}";

    /// <summary>The status menu, in the Copy table's order.</summary>
    public IReadOnlyList<ProjectStatusOptionViewModel> StatusOptions
        => [.. Enum.GetValues<ProjectStatus>().Select(s => new ProjectStatusOptionViewModel(s, s == Project.Status))];

    public bool HasTargetDate => Project.TargetDate is not null;

    /// <summary>The target date in mono, as the index card shows it; null when unset.</summary>
    public string? TargetDateText
        => Project.TargetDate is { } date ? ProjectsViewModel.FormatTargetDate(date, _clock.Today) : null;

    public string TargetDateName => TargetDateText is { } text ? $"Target date {text}" : "Set the target date";

    /// <summary>The date the picker opens on: the target date, or today when there is none.</summary>
    public DateTimeOffset PickerDate
        => new((Project.TargetDate ?? _clock.Today).ToDateTime(TimeOnly.MinValue));

    /// <summary>The name typed into the area chip's New area… prompt.</summary>
    [ObservableProperty]
    public partial string NewAreaName { get; set; } = string.Empty;

    /// <summary>Choosing the status the project already has changes nothing and announces nothing.</summary>
    public void SetStatus(ProjectStatus status)
    {
        if (status == Project.Status)
        {
            return;
        }

        _owner.MutateProjects(() => _service.SetProjectStatus(Project.Id, status));
    }

    /// <summary>Moves the project to the chosen area, or out of every area for No area.</summary>
    public void MoveToArea(AreaOptionViewModel option)
    {
        if (option.IsNewArea || option.AreaId == Project.AreaId)
        {
            return;
        }

        _owner.MutateProjects(() => _service.MoveProjectToArea(Project.Id, option.AreaId));
    }

    /// <summary>
    /// New area… from the chip: creates the area and moves the project into it as one unit, so a
    /// failed move leaves no area behind for a retry to duplicate.
    /// A blank name is the area's to refuse, and its sentence reaches the notice bar unchanged.
    /// </summary>
    public bool TryCreateAreaHere()
    {
        var created = _owner.MutateProjects(() => _service.MoveProjectToNewArea(Project.Id, NewAreaName));
        if (created)
        {
            NewAreaName = string.Empty;
        }

        return created;
    }

    /// <summary>Sets the target date, or clears it with null.</summary>
    public void SetTargetDate(DateOnly? date)
    {
        if (date == Project.TargetDate)
        {
            return;
        }

        _owner.MutateProjects(() => _service.SetProjectTargetDate(Project.Id, date));
    }

    [RelayCommand]
    private void ClearTargetDate() => SetTargetDate(null);

    /// <summary>
    /// Takes the stored project afresh (its area, status and date are changed from here and
    /// from the index) and rebuilds the chip's choices.
    /// </summary>
    private void RefreshHeader()
    {
        if (_owner.FindProject(Project.Id) is { } fresh)
        {
            Project = fresh;
        }

        var areas = _owner.GetAreas();
        AreaOptions.Clear();
        foreach (var area in areas)
        {
            AreaOptions.Add(AreaOptionViewModel.For(area, area.Id == Project.AreaId));
        }

        var current = areas.FirstOrDefault(a => a.Id == Project.AreaId);
        AreaOptions.Add(AreaOptionViewModel.NoArea(current is null));
        AreaOptions.Add(AreaOptionViewModel.NewArea());
        AreaChipText = current?.Name ?? ProjectGroupViewModel.NoAreaTitle;

        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(AreaChipName));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusName));
        OnPropertyChanged(nameof(StatusOptions));
        OnPropertyChanged(nameof(HasTargetDate));
        OnPropertyChanged(nameof(TargetDateText));
        OnPropertyChanged(nameof(TargetDateName));
        OnPropertyChanged(nameof(PickerDate));
    }

    /// <summary>
    /// Every task in this project, exactly once. A task's sessions are folded into its
    /// row as a status rather than appearing as rows of their own - which is what used
    /// to let one task render three times on this screen.
    /// </summary>
    public ObservableCollection<ProjectTaskRowViewModel> Tasks { get; } = [];

    public ObservableCollection<FolioCardViewModel> Files { get; } = [];

    public bool HasTasks => Tasks.Count > 0;

    private int _openTaskCount;

    /// <summary>
    /// Open tasks, worded exactly as the project card words it — deliberately NOT the
    /// number of rows. Tasks holds the open ones plus at most three recently completed
    /// (GetProjectTasks' recentCount), so counting rows made a project with 4 open and
    /// 20 done read "7 tasks": true of neither the screen nor the project. Counting
    /// every task would need a service method this pass may not add, and "how much is
    /// left" is the question worth answering while standing in a project anyway. Saying
    /// it the card's way makes the two agree instead of differing one click apart.
    /// </summary>
    public string TaskCountText
        => $"{_openTaskCount} open task{(_openTaskCount == 1 ? string.Empty : "s")}";

    public bool HasFiles => Files.Count > 0;

    [ObservableProperty]
    public partial string NewFileTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewFileDescription { get; set; } = string.Empty;

    // Rename-this-project flyout
    [ObservableProperty]
    public partial string RenameName { get; set; } = string.Empty;

    /// <summary>Seeds the flyout so the field opens on the current name.</summary>
    public void BeginRename() => RenameName = Project.Name;

    /// <summary>Returns true when the rename committed (the view closes its flyout).</summary>
    public bool TryCommitRename()
    {
        if (string.IsNullOrWhiteSpace(RenameName))
        {
            return false;
        }

        // Project labels are cached in Inbox, Daily, and Calendar snapshots; the one
        // central chain refreshes every dependent surface — and comes back through
        // RefreshActive, which rebuilds the cards holding the old name. refresh is the
        // guard's own rebuild; it does not clear this Detail (only ClearDetail/CloseDetail
        // do that, and neither is on this path) — on a rename that fails because the
        // project is gone, the detail stays open with Tasks/Files rebuilt empty
        // (ProjectService.GetProjectTasks filters rather than requiring the project).
        return TryMutate(
            () =>
            {
                Project = _service.RenameProject(Project.Id, RenameName);
                OnPropertyChanged(nameof(Name));
            },
            refresh: _owner.NotifyTasksMutated);
    }

    /// <summary>The open two-step delete confirmation, or null when nothing is pending.</summary>
    [ObservableProperty]
    public partial ConfirmationPrompt? Confirmation { get; private set; }

    private Action? _pendingConfirmedAction;

    /// <summary>
    /// Deleting a project takes every File and stored document with it. Its tasks
    /// survive and fall back to unassigned, which the prompt says plainly.
    /// </summary>
    [RelayCommand]
    private void RequestDelete()
    {
        var count = Files.Count;
        var scope = count == 0
            ? "It has no Files"
            : $"Its {count} File{(count == 1 ? string.Empty : "s")} and any stored documents are deleted";
        Confirmation = new ConfirmationPrompt(
            $"Delete '{Name}'? {scope}. Tasks in this project are kept, and become unassigned.",
            "Delete project",
            IsTaskDeletion: false);
        _pendingConfirmedAction = () =>
        {
            // No refresh argument: this call's only realistic exposure is the delete
            // transaction itself (SQLite only) — nothing about the project shown here
            // goes stale when it fails, so there is nothing to refresh. Only a genuine
            // success tears the detail down and rings the refresh chain.
            if (TryMutate(() => _service.DeleteProject(Project.Id)))
            {
                // Tear the detail down before ringing the refresh chain: NotifyTasksMutated
                // reaches RefreshActive, which refreshes whichever surface is open — and
                // while this detail is still open, that means refreshing the project just
                // deleted. ClearDetail rather than CloseDetail because that chain ends in
                // ReloadList, so closing must not rebuild the card list a second time.
                _owner.ClearDetail();
                _owner.NotifyTasksMutated();
            }
        };
    }

    /// <summary>
    /// Puts a Board action's two-step confirmation (Remove a card, Delete a File) on this page's
    /// confirmation card, through the same pending-action slot the project's own delete uses.
    /// </summary>
    internal void Ask(ConfirmationPrompt prompt, Action confirmed)
    {
        Confirmation = prompt;
        _pendingConfirmedAction = confirmed;
    }

    [RelayCommand]
    private void ConfirmPrompt()
    {
        var pending = _pendingConfirmedAction;
        Confirmation = null;
        _pendingConfirmedAction = null;
        pending?.Invoke();
    }

    [RelayCommand]
    private void KeepPrompt()
    {
        Confirmation = null;
        _pendingConfirmedAction = null;
    }

    // ---- sections: the rail, + Section, and the rail's menu (Slice C) ---------------------

    /// <summary>
    /// The kinds + Section offers, one line each in the Copy table's words: all four.
    /// </summary>
    public IReadOnlyList<NewSectionKindViewModel> NewSectionKinds
        => field ??= [
            new NewSectionKindViewModel(this, SectionKind.Tracker, "Tracker · Named items with a status"),
            new NewSectionKindViewModel(this, SectionKind.Sequence, "Sequence · Steps in order"),
            new NewSectionKindViewModel(this, SectionKind.Log, "Log · Dated entries with a result"),
            new NewSectionKindViewModel(this, SectionKind.Writing, "Writing · One long note"),
        ];

    /// <summary>The kind + Section will create; Tracker until another line is chosen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNewSectionLabel))]
    [NotifyPropertyChangedFor(nameof(NewSectionLabelName))]
    [NotifyPropertyChangedFor(nameof(ShowsNewSectionLogFields))]
    public partial SectionKind NewSectionKind { get; set; } = SectionKind.Tracker;

    /// <summary>A Tracker's number and a Log's result each have a label to ask for.</summary>
    public bool ShowsNewSectionLabel => NewSectionKind is SectionKind.Tracker or SectionKind.Log;

    /// <summary>The label field's caption and accessible name: a Log's is its result, a Tracker's its number.</summary>
    public string NewSectionLabelName => NewSectionKind == SectionKind.Log ? "Result label" : "Number label";

    /// <summary>Only a Log asks for its result's unit and direction.</summary>
    public bool ShowsNewSectionLogFields => NewSectionKind == SectionKind.Log;

    /// <summary>A new Log's result unit ("kg"); optional.</summary>
    [ObservableProperty]
    public partial string NewSectionUnit { get; set; } = string.Empty;

    /// <summary>Which way a new Log's best result runs; higher until Lower is chosen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewSectionLowerIsBetter))]
    public partial bool NewSectionHigherIsBetter { get; set; } = true;

    /// <summary>The other side of <see cref="NewSectionHigherIsBetter"/>, for the direction's second choice.</summary>
    public bool NewSectionLowerIsBetter
    {
        get => !NewSectionHigherIsBetter;
        set => NewSectionHigherIsBetter = !value;
    }

    partial void OnNewSectionKindChanged(SectionKind value)
    {
        foreach (var kind in NewSectionKinds)
        {
            kind.IsSelected = kind.Kind == value;
        }
    }

    /// <summary>The name typed into + Section.</summary>
    [ObservableProperty]
    public partial string NewSectionName { get; set; } = string.Empty;

    /// <summary>The Tracker's number label typed into + Section ("Qty", "HP"); optional.</summary>
    [ObservableProperty]
    public partial string NewSectionLabel { get; set; } = string.Empty;

    /// <summary>+ Section opens clean.</summary>
    public void BeginNewSection()
    {
        NewSectionName = string.Empty;
        NewSectionLabel = string.Empty;
        NewSectionUnit = string.Empty;
        NewSectionHigherIsBetter = true;
        NewSectionKind = SectionKind.Tracker;
    }

    /// <summary>
    /// Creates a section of the chosen kind at the end of the rail and shows it; a Sequence takes
    /// no number label, and only a Log takes a unit and direction, whatever was typed before the
    /// kind was chosen. A Writing section takes no label either: it is made with its Note (and,
    /// when the project has no ordinary File, a File called "Notes") in one unit.
    /// A refused name keeps what was typed and the flyout open; the notice says why.
    /// </summary>
    public bool TryCreateSection()
    {
        ProjectSectionId? created = null;
        var kind = NewSectionKind;
        var name = NewSectionName;
        var label = ShowsNewSectionLabel ? NewSectionLabel : null;
        var unit = ShowsNewSectionLogFields ? NewSectionUnit : null;
        var higherIsBetter = !ShowsNewSectionLogFields || NewSectionHigherIsBetter;
        if (!TryMutate(
                () => created = kind == SectionKind.Writing
                    ? _service.CreateWritingSection(Project.Id, name).Id
                    : _sections.CreateSection(Project.Id, kind, name, label, unit, higherIsBetter).Id,
                refresh: _owner.NotifyTasksMutated))
        {
            return false;
        }

        BeginNewSection();
        if (RailEntries.FirstOrDefault(entry => entry.SectionId == created) is { } shown)
        {
            SelectedRailEntry = shown;
        }

        return true;
    }

    internal bool RenameSection(ProjectRailEntryViewModel entry, string title)
        => entry.SectionId is { } id
            && TryMutate(() => _sections.RenameSection(id, title), refresh: _owner.NotifyTasksMutated);

    internal bool SetSectionLabel(ProjectRailEntryViewModel entry, string label)
        => entry.SectionId is { } id
            && TryMutate(() => _sections.SetSectionNumberLabel(id, label), refresh: _owner.NotifyTasksMutated);

    /// <summary>A Log's Edit labels: its result label, unit and direction, in one write.</summary>
    internal bool SetLogLabels(ProjectRailEntryViewModel entry, string label, string unit, bool higherIsBetter)
        => entry.SectionId is { } id
            && TryMutate(
                () => _sections.SetSectionLogFormat(id, label, unit, higherIsBetter),
                refresh: _owner.NotifyTasksMutated);

    /// <summary>
    /// A Log's delete sentence: its entries counted, the singular for one, and the empty
    /// section's own sentence. Log entries link to no task and no card, so nothing else is said.
    /// </summary>
    internal static string DeleteLogText(string title, int entries) => entries switch
    {
        0 => $"Delete '{title}'? It's empty, so nothing else goes with it.",
        1 => $"Delete '{title}'? Its 1 entry goes with it.",
        _ => string.Create(
            System.Globalization.CultureInfo.InvariantCulture, $"Delete '{title}'? Its {entries} entries go with it."),
    };

    /// <summary>
    /// The delete sentence in the owner's wording (2026-12-03): single quotes as the app's other
    /// delete prompts use, the singular for one item, and its own sentence for an empty section.
    /// </summary>
    internal static string DeleteSectionText(string title, int items) => items switch
    {
        0 => $"Delete '{title}'? It's empty, so nothing else goes with it.",
        1 => $"Delete '{title}'? Its 1 item goes with it. Tasks linked to it stay, unlinked. Board cards stay.",
        _ => string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"Delete '{title}'? Its {items} items go with it. Tasks linked to them stay, unlinked. Board cards stay."),
    };

    /// <summary>
    /// A Writing section's delete sentence: its Note stays, so nothing is said to go with it.
    /// It names the Note's File, or, once the Note is already gone, says nothing else is deleted.
    /// </summary>
    internal static string DeleteWritingText(string title, string? noteFile) => noteFile is { } file
        ? $"Delete '{title}'? Its note stays in {file}."
        : $"Delete '{title}'? Nothing else is deleted.";

    /// <summary>The title of the File holding a Writing section's Note, or null when there is no Note.</summary>
    private string? NoteFileTitle(ProjectSectionId id)
        => _sections.GetSections(Project.Id).FirstOrDefault(s => s.Id == id)?.NoteResourceId is { } noteId
            && _owner.FindResource(noteId) is { } note
                ? _files.GetById(note.FileId)?.Title
                : null;

    /// <summary>The confirmation card's button for a section delete.</summary>
    public const string DeleteSectionConfirmLabel = "Delete section";

    /// <summary>
    /// Deleting a section asks first, on this page's confirmation card, counting the items that
    /// go with it. Confirming deletes the section; the database takes its items and unlinks
    /// their tasks, and no Board card is touched.
    /// </summary>
    internal void RequestDeleteSection(ProjectRailEntryViewModel entry)
    {
        if (entry.SectionId is not { } id)
        {
            return;
        }

        var isLog = entry.IsLog;
        var isWriting = entry.IsWriting;
        var count = 0;
        string? noteFile = null;
        if (!TryRead(
                () =>
                {
                    if (isWriting)
                    {
                        noteFile = NoteFileTitle(id);
                    }
                    else
                    {
                        count = isLog ? _sections.GetLogEntries(id).Count : _sections.GetItems(id).Count;
                    }
                },
                TrackerSectionViewModel.ReadFailedText))
        {
            return;
        }

        var message = isWriting
            ? DeleteWritingText(entry.Title, noteFile)
            : isLog ? DeleteLogText(entry.Title, count) : DeleteSectionText(entry.Title, count);
        Ask(
            new ConfirmationPrompt(message, DeleteSectionConfirmLabel, IsTaskDeletion: false),
            () => TryMutate(() => _sections.DeleteSection(id), refresh: _owner.NotifyTasksMutated));
    }

    /// <summary>Whether dropping one rail entry on another would move a section. The Board never moves and never takes a drop.</summary>
    public bool CanMoveSection(ProjectRailEntryViewModel moved, ProjectRailEntryViewModel target)
        => moved.IsSection && target.IsSection && moved.SectionId != target.SectionId;

    /// <summary>
    /// Moves a section to the place of the section it was dropped on, in the project's full order:
    /// upward it goes before that section, downward after it.
    /// </summary>
    public bool MoveSection(ProjectRailEntryViewModel moved, ProjectRailEntryViewModel target)
    {
        if (!CanMoveSection(moved, target) || moved.SectionId is not { } id || target.SectionId is not { } onto)
        {
            return false;
        }

        return TryMutate(
            () =>
            {
                var ordered = _sections.GetSections(Project.Id);
                var index = ordered.ToList().FindIndex(section => section.Id == onto);
                if (index < 0)
                {
                    throw new DomainException("That section no longer exists.");
                }

                _sections.MoveSection(id, index);
            },
            refresh: _owner.NotifyTasksMutated);
    }

    /// <summary>A rail selection shows the Board, or builds the selected Tracker's or Sequence's view.</summary>
    partial void OnSelectedRailEntryChanged(ProjectRailEntryViewModel? value)
    {
        // The rail's list moving its entries can push a passing selection back here; the
        // refresh puts the real one back when it is done.
        if (_refreshingRail)
        {
            return;
        }

        // Leaving a Writing section keeps what was typed in its editor (E3).
        if (Writing is { } leaving && value?.SectionId != leaving.SectionId)
        {
            leaving.SaveIfDirty();
        }

        // Leaving a Log commits the row in edit mode, as clicking away would; a refused commit
        // says why and the section changes anyway, as for Writing (F4).
        if (Log is { } leavingLog && value?.SectionId != leavingLog.SectionId)
        {
            leavingLog.CommitPending();
        }

        if (value?.Section is { Kind: SectionKind.Tracker } section)
        {
            if (Tracker?.SectionId != section.Id)
            {
                var tracker = new TrackerSectionViewModel(
                    section, _sections, _clock, _notices, _owner.NotifyTasksMutated, Ask);
                tracker.ItemSelected += OpenItem;
                Sequence = null;
                Log = null;
                Writing = null;
                Tracker = tracker;
            }
        }
        else if (value?.Section is { Kind: SectionKind.Sequence } steps)
        {
            if (Sequence?.SectionId != steps.Id)
            {
                var sequence = new SequenceSectionViewModel(
                    steps, _stepLinks, _sections, _notices, _owner.NotifyTasksMutated, _owner.RequestTaskEdit, Ask);
                sequence.StepSelected += OpenItem;
                Tracker = null;
                Log = null;
                Writing = null;
                Sequence = sequence;
            }
        }
        else if (value?.Section is { Kind: SectionKind.Log } entries)
        {
            if (Log?.SectionId != entries.Id)
            {
                Tracker = null;
                Sequence = null;
                Writing = null;
                Log = new LogSectionViewModel(entries, _sections, _clock, _notices, _owner.NotifyTasksMutated, Ask);
            }
        }
        else if (value?.Section is { Kind: SectionKind.Writing } writing)
        {
            if (Writing?.SectionId != writing.Id)
            {
                Tracker = null;
                Sequence = null;
                Log = null;
                Writing = new WritingSectionViewModel(
                    writing, _owner.FindResource, noteId => _owner.NoteReaderFor(Project, noteId),
                    _service, _owner.NotifyTasksMutated, _clock, _notices);
            }
        }
        else
        {
            Tracker = null;
            Sequence = null;
            Log = null;
            Writing = null;
        }
    }

    /// <summary>
    /// The page is being left (another project, the project list, or another section of the app):
    /// a Writing section's editor saves what was typed in it (E3), and a Log row in edit mode
    /// commits its fields (F4). Returns false when that save failed.
    /// </summary>
    internal bool SaveBeforeLeaving() => (Log?.CommitPending() ?? true) && (Writing?.SaveIfDirty() ?? true);

    /// <summary>The leave prompt's buttons (spec Copy table, "Leaving after a save failed twice").</summary>
    internal const string LeaveConfirmLabel = "Leave";

    internal const string StayLabel = "Stay";

    /// <summary>
    /// A leave the person asked for (the rail, another project, Back; F3): saves a Writing
    /// section's editor first. The first failed save stays put with its notice; a later one, with
    /// nothing saved, finished or typed since, asks on this page's card. <c>Stay</c> changes
    /// nothing; <c>Leave</c> drops the unsaved text, with no write, and runs <paramref name="leave"/>.
    /// Returns true when the page can be left now.
    /// </summary>
    internal bool LeaveOrAsk(Action leave)
    {
        // A Log row in edit mode commits first; a refused commit stays put with the notice (F4).
        // The refusal puts the field back from the store, so the next leave goes.
        if (Log is { } log && !log.CommitPending())
        {
            return false;
        }

        if (Writing is not { } writing || writing.SaveToLeave(out var askToLeave))
        {
            return true;
        }

        if (askToLeave)
        {
            // The card does not block the page: text typed after it opened (or another section
            // shown) is not what was asked about, so Leave then tries the save again instead.
            var asked = writing.EditText;
            Ask(
                new ConfirmationPrompt(
                    $"Leave without saving? Your edits to '{writing.Title}' will be lost.",
                    LeaveConfirmLabel,
                    IsTaskDeletion: false)
                { KeepLabel = StayLabel },
                () =>
                {
                    if (ReferenceEquals(Writing, writing)
                        && string.Equals(writing.EditText, asked, StringComparison.Ordinal))
                    {
                        writing.DiscardEdits();
                    }

                    leave();
                });
        }

        return false;
    }

    /// <summary>Another section, or the Board, closes the item panel: it belongs to the section it opened from.</summary>
    partial void OnTrackerChanged(TrackerSectionViewModel? value) => CloseItemPanel();

    partial void OnSequenceChanged(SequenceSectionViewModel? value) => CloseItemPanel();

    partial void OnLogChanged(LogSectionViewModel? value) => CloseItemPanel();

    partial void OnWritingChanged(WritingSectionViewModel? value) => CloseItemPanel();

    /// <summary>The section the center shows, when it holds items: the item panel opens on its items.</summary>
    private ProjectSection? ShownItemSection => Tracker?.Section ?? Sequence?.Section;

    /// <summary>Marks the row of the item whose panel is open, or clears the mark.</summary>
    private void MarkSelectedItem(SectionItemId? id)
    {
        if (Tracker is { } tracker)
        {
            tracker.SelectedItemId = id;
        }

        if (Sequence is { } sequence)
        {
            sequence.SelectedItemId = id;
        }
    }

    /// <summary>
    /// Opens the item panel on an item of the shown Tracker (C4) or a step of the shown Sequence,
    /// over the right column, and marks its row. Opening the item already shown changes nothing.
    /// A failed read leaves the panel as it was; the notice says why.
    /// </summary>
    internal void OpenItem(SectionItemId id)
    {
        if (ShownItemSection is not { } section || ItemPanel?.ItemId == id)
        {
            return;
        }

        ItemPanelViewModel? panel = null;
        if (!TryRead(
                () => panel = ItemPanelViewModel.Read(
                    id, section, _sections, _notices, _owner.NotifyTasksMutated, CloseItemPanelKeepingEdits),
                TrackerSectionViewModel.ReadFailedText))
        {
            return;
        }

        ItemPanel?.MarkClosed();
        ItemPanel = panel;
        MarkSelectedItem(id);
    }

    /// <summary>
    /// × or Escape: commits what was typed in the panel, as clicking away would, then closes it.
    /// When a commit reports an error the panel stays open so the person sees the field.
    /// </summary>
    public void CloseItemPanelKeepingEdits()
    {
        if (ItemPanel is { } panel && !panel.CommitPending() && ReferenceEquals(ItemPanel, panel))
        {
            return;
        }

        CloseItemPanel();
    }

    /// <summary>Closes the item panel without committing anything (another section, or the item is gone).</summary>
    public void CloseItemPanel()
    {
        if (ItemPanel is not { } panel)
        {
            return;
        }

        panel.MarkClosed();
        ItemPanel = null;
        MarkSelectedItem(null);
    }

    /// <summary>
    /// Brings the rail up to the stored sections, keeping each entry's instance: gone ones leave,
    /// new ones arrive, the rest are updated and put in order behind the Board. A selected
    /// section that is gone falls back to the Board; a selected Tracker or Sequence reloads once.
    /// </summary>
    private void RefreshSections()
    {
        var sections = _sections.GetSections(Project.Id)
            .Where(s => s.Kind is SectionKind.Tracker or SectionKind.Sequence or SectionKind.Log or SectionKind.Writing)
            .ToList();
        var ids = sections.Select(s => s.Id).ToHashSet();
        var selected = SelectedRailEntry;
        if (selected is { SectionId: { } selectedId } && !ids.Contains(selectedId))
        {
            SelectedRailEntry = _boardEntry;
        }

        selected = SelectedRailEntry;
        _refreshingRail = true;
        try
        {
            SyncRail(sections, ids);
        }
        finally
        {
            _refreshingRail = false;
        }

        if (!ReferenceEquals(SelectedRailEntry, selected))
        {
            SelectedRailEntry = selected;
        }

        ProjectSection? shown = null;
        if (Tracker is { } tracker && sections.FirstOrDefault(s => s.Id == tracker.SectionId) is { } fresh)
        {
            tracker.Reload(fresh);
            shown = fresh;
        }
        else if (Sequence is { } sequence && sections.FirstOrDefault(s => s.Id == sequence.SectionId) is { } freshSteps)
        {
            sequence.Reload(freshSteps, _stepLinks);
            shown = freshSteps;
        }
        else if (Log is { } log && sections.FirstOrDefault(s => s.Id == log.SectionId) is { } freshLog)
        {
            log.Reload(freshLog);
        }
        else if (Writing is { } writing && sections.FirstOrDefault(s => s.Id == writing.SectionId) is { } freshWriting)
        {
            writing.Reload(freshWriting);
        }

        // The open panel reloads with the page, once; an item deleted meanwhile closes it.
        if (shown is not null && ItemPanel is { } panel && !panel.Reload(shown))
        {
            CloseItemPanel();
        }
    }

    /// <summary>The open tasks linked to items of this project, with their next sessions, as of the last refresh.</summary>
    private IReadOnlyList<SequenceStepLink> _stepLinks = [];

    /// <summary>
    /// Each open task that links to an item, with its next upcoming session in mono capitals
    /// (<c>THU 3:00 – 4:30 PM</c>), for the Sequence's linked-task lines.
    /// </summary>
    private static List<SequenceStepLink> StepLinksFor(
        IEnumerable<TaskItem> open, Dictionary<TaskId, List<ProjectScheduledBlock>> sessionsByTask)
    {
        var links = new List<SequenceStepLink>();
        foreach (var task in open)
        {
            if (task.SectionItemId is not { } itemId)
            {
                continue;
            }

            var next = sessionsByTask.GetValueOrDefault(task.Id)?
                .Where(s => s.State == ProjectBlockState.Upcoming)
                .OrderBy(s => s.Date)
                .ThenBy(s => s.StartTime)
                .FirstOrDefault();
            var text = next is null
                ? null
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"{next.Date:ddd} {SessionListBuilder.TimeRange(next.StartTime, next.EndTime)}").ToUpperInvariant();
            links.Add(new SequenceStepLink(itemId, task.Id, task.Title, text));
        }

        return links;
    }

    private bool _refreshingRail;

    private void SyncRail(List<ProjectSection> sections, HashSet<ProjectSectionId> ids)
    {
        foreach (var gone in RailEntries.Where(e => e.SectionId is { } id && !ids.Contains(id)).ToList())
        {
            RailEntries.Remove(gone);
        }

        for (var position = 0; position < sections.Count; position++)
        {
            var section = sections[position];
            var existing = RailEntries.FirstOrDefault(e => e.SectionId == section.Id);
            if (existing is null)
            {
                RailEntries.Insert(position + 1, ProjectRailEntryViewModel.For(this, section));
                continue;
            }

            existing.Update(section);
            var at = RailEntries.IndexOf(existing);
            if (at != position + 1)
            {
                RailEntries.Move(at, position + 1);
            }
        }
    }

    public void Refresh()
    {
        RefreshHeader();
        var (open, recent) = _service.GetProjectTasks(Project.Id);
        _openTaskCount = open.Count;
        var sessionsByTask = _service.GetScheduledBlocks(Project.Id)
            .Where(row => row.Block.TaskId is not null)
            .GroupBy(row => row.Block.TaskId!.Value)
            .ToDictionary(group => group.Key, group => group.ToList());

        var rows = new List<ProjectTaskRowViewModel>();
        foreach (var task in open)
        {
            var sessions = sessionsByTask.GetValueOrDefault(task.Id) ?? [];

            // Unwindowed on purpose: GetScheduledBlocks only expands a repeating series
            // across a +/-14-day window, so a series with no occurrence in that window
            // (starting three weeks out, say) would otherwise read as non-repeating and
            // let a repeating task be completed as a whole from this list - a task that
            // completes per occurrence, never as a whole, must never offer that control.
            var taskBlocks = _calendar.GetSessionsForTask(task.Id);
            var repeating = taskBlocks.Any(b => b.Recurrence is not null);
            var status = StatusForOpenTask(sessions, taskBlocks, repeating);
            // The circle acts on the original date; its name says where the occurrence sits.
            rows.Add(new ProjectTaskRowViewModel(
                task, status, OnSetDoneFor(taskBlocks, task, status, repeating),
                RequestTaskEdit, RequestSessionEdit,
                CheckOccurrenceFor(taskBlocks, status) is not null ? status.SessionDate : null));
        }

        foreach (var task in recent)
        {
            rows.Add(new ProjectTaskRowViewModel(
                task,
                new ProjectTaskStatusInfo(
                    ProjectTaskStatus.Done,
                    CompletedOn: task.CompletedAt is { } at
                        ? DateOnly.FromDateTime(at.LocalDateTime)
                        : null),

                // A completed row keeps its circle so the completion can be undone
                // here; whole-task COMPLETION is what it no longer offers.
                done => SetTaskRowDone(task, done), RequestTaskEdit));
        }

        Tasks.Clear();
        foreach (var row in rows
            .OrderBy(r => (int)r.Status)
            .ThenBy(r => r.SessionDate ?? DateOnly.MaxValue)
            .ThenBy(r => r.SessionStart ?? TimeOnly.MaxValue)
            .ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            Tasks.Add(row);
        }

        var files = _files.GetForProject(Project.Id);
        Files.Clear();
        foreach (var file in files)
        {
            Files.Add(new FolioCardViewModel(this, file));
        }

        Board.Refresh(files);
        _stepLinks = StepLinksFor(open, sessionsByTask);
        RefreshSections();

        // A change elsewhere rebuilt the rows: a standing offer goes back under its row while it
        // still applies, read afresh, and is dropped once it does not.
        // The read is guarded as the completion's own is: a failure offers nothing and throws nothing.
        if (_offer is { } standing)
        {
            _offer = CalendarViewModel.ReadCompletionOffer(_sections, standing.TaskId);
            ShowOffer();
        }

        OnPropertyChanged(nameof(HasTasks));
        OnPropertyChanged(nameof(TaskCountText));
        OnPropertyChanged(nameof(HasFiles));
    }

    /// <summary>
    /// The occurrence a repeating row holds on to, and whether it is ticked — resolved
    /// from the task's OWN sessions through the calendar's occurrences, never from
    /// GetScheduledBlocks' rows. Occurrences are where they sit now (H1): a skipped one is
    /// never held, a moved one is held at the day and time it sits at, and whether it is
    /// ticked is read by its original date.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two distinct reasons the projection cannot answer this. It keeps at most
    /// <see cref="ProjectService.RecentlyCompletedLimit"/> completed entries for the
    /// whole PROJECT, so in a project where several other tasks were finished today this
    /// task's ticked occurrence is simply absent from them. And it drops a completed
    /// occurrence from its active rows entirely (<c>nextUpcoming</c> skips done dates),
    /// so a row deriving its state from the projection loses the occurrence at the exact
    /// moment the user ticks it — the affix jumps forward, the tick cannot be undone,
    /// and that is the design the user was shown and turned down.
    /// </para>
    /// <para>
    /// The rule is the one the user stated: a row keeps naming an occurrence it ticked
    /// until that occurrence's day has passed. So this returns today's occurrence, done
    /// or not, and otherwise the earliest already-ticked occurrence lying between today
    /// and <paramref name="nextIncomplete"/> — the next thing the projection still has
    /// something to say about, which bounds the scan so the series is never expanded
    /// open-endedly here. An ELAPSED occurrence is deliberately not held: its day has
    /// passed, and pinning a past date to the row would leave the upcoming session
    /// unreachable from the affix for the rest of the series' period.
    /// </para>
    /// <para>
    /// Known limitation, recorded rather than fixed: today's occurrence is taken as the
    /// EARLIEST one today, unconditionally. A task with two occurrences today — or one
    /// today and a one-off tomorrow — therefore pins the row to the earlier one even
    /// after it is ticked, and the later session is unreachable from the affix until
    /// tomorrow. Narrow, self-correcting the next day, and the alternative (advancing off
    /// a ticked occurrence) is exactly the one-way design the user was shown and turned
    /// down, so the reversibility this exists for would be the thing paying for it.
    /// </para>
    /// </remarks>
    private HeldOccurrence? HeldOccurrenceOf(
        IReadOnlyList<Domain.Calendar.CalendarBlock> taskBlocks, DateOnly? nextIncomplete)
    {
        var series = taskBlocks.Where(IsCompletableSeries).Select(block => block.Id).ToHashSet();
        if (series.Count == 0)
        {
            return null;
        }

        var today = _clock.Today;
        if (_calendar.GetOccurrences(today, today)
                .Where(occurrence => series.Contains(occurrence.Block.Id))
                .OrderBy(occurrence => occurrence.StartTime)
                .FirstOrDefault()
            is { } todays)
        {
            return Held(todays);
        }

        if (nextIncomplete is not { } limit || limit <= today.AddDays(1))
        {
            return null;
        }

        return _calendar.GetOccurrences(today.AddDays(1), limit.AddDays(-1))
                .Where(occurrence => series.Contains(occurrence.Block.Id) && occurrence.IsCompleted)
                .OrderBy(occurrence => occurrence.Date)
                .ThenBy(occurrence => occurrence.StartTime)
                .FirstOrDefault()
            is { } ticked
            ? Held(ticked)
            : null;

        static HeldOccurrence Held(Domain.Calendar.BlockOccurrence occurrence)
            => new(
                occurrence.Block.Id, occurrence.Date, occurrence.OriginalDate,
                occurrence.StartTime, occurrence.IsCompleted);
    }

    /// <summary>
    /// A session whose occurrences can be ticked at all: repeating, local, and a task
    /// session. Anything else makes <c>EnsureOccurrenceCompletable</c> throw.
    /// </summary>
    private static bool IsCompletableSeries(Domain.Calendar.CalendarBlock block)
        => block.Recurrence is not null
            && !block.IsExternal
            && block.Kind == Domain.Calendar.BlockKind.TaskSession;

    /// <summary>
    /// The occurrence this row's circle acts on, or null when it acts on the whole task
    /// (or on nothing). A repeating task completes per occurrence, so its circle is only
    /// ever about the one its affix names — including an overdue one, where ticking it
    /// is exactly the outcome being asked for.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The named session has to be looked up and checked, not assumed: the overdue and
    /// upcoming branches read GetScheduledBlocks' rows, and that projection includes the
    /// task's ONE-OFF sessions. A weekly task that also has a one-off dated sooner names
    /// that one-off — and pointing SetOccurrenceCompletion at it throws
    /// "A one-off session records an outcome, not an occurrence completion", which
    /// neither this view model nor anything else in the Desktop project catches. Same
    /// rule as everywhere else here: no circle rather than one that cannot be clicked
    /// safely.
    /// </para>
    /// <para>
    /// Internal rather than private so a test can hold this against
    /// <c>CalendarBlock.EnsureOccurrenceCompletable</c> case for case. The two state one
    /// rule in two layers, which is deliberate — the Desktop layer must never wire a
    /// circle to a call that throws — but nothing else locks them together, and a fourth
    /// condition added to the domain guard would otherwise leave a crashing circle behind
    /// in silence.
    /// </para>
    /// <para>
    /// The occurrence is named by its original date (H1): a moved one sits on another day, and
    /// may sit on a day its series also occurs on, so the shown date would tick the wrong one or
    /// none. The returned date is the original date.
    /// </para>
    /// </remarks>
    internal static (Domain.CalendarBlockId BlockId, DateOnly Date)? CheckOccurrenceFor(
        IReadOnlyList<Domain.Calendar.CalendarBlock> taskBlocks, ProjectTaskStatusInfo status)
    {
        if (status.SessionBlockId is not { } blockId
            || (status.SessionOriginalDate ?? status.SessionDate) is not { } original)
        {
            return null;
        }

        var block = taskBlocks.FirstOrDefault(b => b.Id == blockId);
        return block is not null && IsCompletableSeries(block) && block.OccursOn(original)
            ? (blockId, original)
            : null;
    }

    /// <summary>
    /// What this row's gutter circle stands for, or null when it stands for nothing and
    /// must therefore not be drawn. A one-off task's circle is the task; a repeating
    /// task's is the occurrence its affix names, because a repeating task never
    /// completes as a whole. A repeating series naming no tickable occurrence — none in
    /// the window, or a one-off dated sooner — gets no circle rather than one that does
    /// nothing or throws.
    /// </summary>
    private Action<bool>? OnSetDoneFor(
        IReadOnlyList<Domain.Calendar.CalendarBlock> taskBlocks,
        TaskItem task,
        ProjectTaskStatusInfo status,
        bool repeating)
    {
        if (CheckOccurrenceFor(taskBlocks, status) is { } occurrence)
        {
            return done => SetOccurrenceRowDone(occurrence.BlockId, occurrence.Date, done);
        }

        return repeating ? null : done => SetTaskRowDone(task, done);
    }

    /// <summary>
    /// The one state an open task shows. Overdue outranks scheduled because a session
    /// that elapsed without an outcome is the only one asking the user for something.
    /// </summary>
    /// <param name="sessions">
    /// The windowed sessions from GetScheduledBlocks — the only source that can name a
    /// concrete date and time.
    /// </param>
    /// <param name="repeating">
    /// Whether the task has a repeating series at all, computed unwindowed by the
    /// caller. GetScheduledBlocks expands a series across +/-14 days only, so a weekly
    /// task whose next occurrence falls outside that window arrives here with an empty
    /// list — and falling through to Unscheduled would state the opposite of the truth
    /// about the user's own data. One-off sessions are never windowed out, so this is
    /// the whole of the gap. A recurrence has no end date, so a task that has one
    /// always has a next occurrence: saying "scheduled" without naming a time is the
    /// cheapest honest answer, and naming one would mean expanding the series here,
    /// duplicating in the view model what GetScheduledBlocks exists to do.
    /// </param>
    /// <param name="taskBlocks">
    /// The task's own sessions, unwindowed and uncapped, from which the occurrence a
    /// repeating row holds is resolved (see <see cref="HeldOccurrenceOf"/>).
    /// </param>
    private ProjectTaskStatusInfo StatusForOpenTask(
        IReadOnlyList<Application.Projects.ProjectScheduledBlock> sessions,
        IReadOnlyList<Domain.Calendar.CalendarBlock> taskBlocks,
        bool repeating)
    {
        // A row's date and time are where its occurrence sits (its own start, for a moved one);
        // what keys it is the original date, carried beside them.
        if (sessions
            .Where(s => s.State == Application.Projects.ProjectBlockState.Overdue)
            .OrderBy(s => s.Date)
            .ThenBy(s => s.StartTime)
            .FirstOrDefault()
            is { } overdue)
        {
            return new ProjectTaskStatusInfo(
                ProjectTaskStatus.NeedsOutcome,
                overdue.Date, overdue.StartTime, overdue.Block.Id,
                SessionOriginalDate: overdue.OriginalDate);
        }

        var next = sessions
            .Where(s => s.State == Application.Projects.ProjectBlockState.Upcoming)
            .OrderBy(s => s.Date)
            .ThenBy(s => s.StartTime)
            .FirstOrDefault();

        // A repeating row holds the occurrence it names - today's whether or not it is
        // ticked, and any occurrence between today and `next` that is already ticked -
        // in preference to the projection's next INCOMPLETE one. Not a new top-level
        // priority (overdue still outranks it) but a refinement within the scheduled
        // case, and the whole of what makes the circle reversible: ticking must leave
        // the row naming what it just acted on, with the circle checked, so a second
        // click undoes it. Letting the affix advance the instant you tick is the design
        // the user was shown and turned down, and the defect the Week timeline had
        // removed - reintroducing it here would put it back one screen over.
        if (HeldOccurrenceOf(taskBlocks, next?.Date) is { } held)
        {
            return new ProjectTaskStatusInfo(
                ProjectTaskStatus.Scheduled,
                held.Date, held.StartTime, held.BlockId, SessionDone: held.Done,
                SessionOriginalDate: held.OriginalDate);
        }

        if (next is not null)
        {
            return new ProjectTaskStatusInfo(
                ProjectTaskStatus.Scheduled, next.Date, next.StartTime, next.Block.Id,
                SessionOriginalDate: next.OriginalDate);
        }

        return repeating
            ? new ProjectTaskStatusInfo(ProjectTaskStatus.Scheduled)
            : new ProjectTaskStatusInfo(ProjectTaskStatus.Unscheduled);
    }

    /// <summary>
    /// Whole-task completion, and its undo, from a project row: the authoritative
    /// service path reconciles the Task with its one-off sessions either way, then one
    /// announcement through the central chain refreshes every dependent — including
    /// this detail — exactly once. Unlike the Today/Week paths, the announcement is
    /// not gated on a real change: <c>refresh</c> is the guard's own rebuild, which
    /// runs every time the mutation is attempted — on a no-op, and on a recoverable
    /// failure too, which is what clears a row whose task another pane already
    /// removed.
    /// </summary>
    /// <remarks>
    /// Any row's change withdraws the completion offer standing under a row. Once a completion
    /// has saved, the offer for its task, when one applies (Slice C), stands under its row as a
    /// text button until the page is left or another row changes; with none, the completion
    /// stays silent. Unticking never offers.
    /// </remarks>
    internal void SetTaskRowDone(TaskItem task, bool done)
    {
        _offer = null;
        var completed = false;
        TryMutate(
            () =>
            {
                if (done)
                {
                    completed = _calendar.CompleteTask(task.Id);
                }
                else
                {
                    _calendar.ReopenTask(task.Id);
                }
            },
            refresh: _owner.NotifyTasksMutated);
        if (completed && CalendarViewModel.ReadCompletionOffer(_sections, task.Id) is { } offer)
        {
            _offer = offer;
            ShowOffer();
        }
    }

    /// <summary>
    /// A completion saved in the task editor opened from this page's row: its offer, when one
    /// applies, stands under the row as a completion from the row's own circle does, replacing
    /// any offer standing before.
    /// </summary>
    internal void OfferCompletion(TaskId taskId)
    {
        _offer = CalendarViewModel.ReadCompletionOffer(_sections, taskId);
        ShowOffer();
    }

    /// <summary>The completion offer standing under a just-completed row; null when none stands.</summary>
    private CompletionOffer? _offer;

    /// <summary>
    /// Puts the standing offer, if any, under its row, and clears every other row's button: one
    /// inline offer at a time. A row no longer listed drops it.
    /// </summary>
    private void ShowOffer()
    {
        foreach (var listed in Tasks.Where(listed => listed.HasOffer))
        {
            listed.HideOffer();
        }

        if (_offer is not { } offer)
        {
            return;
        }

        if (Tasks.FirstOrDefault(row => row.TaskId == offer.TaskId && row.IsCompletedRow) is not { } row)
        {
            _offer = null;
            return;
        }

        row.ShowOffer(CompletionOfferText.Action(offer), () => TakeOffer(offer));
    }

    /// <summary>
    /// The inline button: marks the item Done once, through the same
    /// <see cref="SectionService.SetItemStatus"/> call the item panel makes, guarded, with one
    /// reload and one announcement when it saved; a refusal's sentence reaches the notice sink as
    /// written and the page is rebuilt without the offer. An offer already taken or withdrawn
    /// does nothing, and one that no longer applies when checked again is cleared, writing and
    /// saying nothing.
    /// </summary>
    private void TakeOffer(CompletionOffer offer)
    {
        if (_offer != offer)
        {
            return;
        }

        // Checked again first: an offer that no longer applies writes nothing and says nothing.
        _offer = null;
        if (!CalendarViewModel.StillApplies(_sections, offer))
        {
            ShowOffer();
            return;
        }

        var taken = false;
        TryMutate(
            () =>
            {
                _sections.SetItemStatus(offer.ItemId, ItemStatus.Done);
                taken = true;
            },
            refresh: () =>
            {
                if (taken)
                {
                    _owner.NotifyTasksMutated();
                }
                else
                {
                    Refresh();
                }
            });
    }

    /// <summary>
    /// The occurrence half: a repeating task completes per occurrence, so its row ticks
    /// off the one its affix names. The same service call the Today list and the Week
    /// timeline already make — only the way it is reached is new. A completion is recorded on the
    /// Calendar's ledger, as theirs is (H3c); reopening is not an entry.
    /// </summary>
    internal void SetOccurrenceRowDone(Domain.CalendarBlockId blockId, DateOnly date, bool done)
    {
        // Another row changing withdraws a completion offer standing under a row.
        _offer = null;
        Application.Calendar.RecordedOutcome? recorded = null;
        TryMutate(
            () => _ = done
                ? _calendar.CompleteOccurrence(blockId, date, handoffNote: null, out recorded)
                : _calendar.SetOccurrenceCompletion(blockId, date, completed: false),
            refresh: _owner.NotifyTasksMutated);
        if (recorded is not null)
        {
            _owner.RecordChange(new OutcomeUndoEntry(
                _calendar, recorded, remainderDraft: null, UndoEntryText.MarkedDone(recorded.Title)));
        }
    }

    /// <summary>Every edit affordance routes to the one canonical Task editor.</summary>
    internal void RequestTaskEdit(TaskItem task) => _owner.RequestTaskEdit(task.Id);

    internal void RequestSessionEdit(Domain.CalendarBlockId blockId, DateOnly occurrenceDate)
        => _owner.RequestSessionEdit(blockId, occurrenceDate);

    /// <summary>The header's way back to the projects index.</summary>
    [RelayCommand]
    private void Back() => _owner.CloseDetail();

    /// <summary>Opens the composer scoped to this project.</summary>
    [RelayCommand]
    private void AskBeBoosted() => _owner.AskRequested?.Invoke();

    /// <summary>
    /// Opens the whole-task editor with this project already chosen. Standing in a
    /// project is itself the statement of where the task belongs.
    /// </summary>
    [RelayCommand]
    private void NewTask() => _owner.RequestNewTaskInProject(Project.Id);

    /// <summary>The Drive folder link typed into the New File flyout.</summary>
    [ObservableProperty]
    public partial string NewDriveFolderLink { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? DriveLinkError { get; set; }

    [ObservableProperty]
    public partial bool IsLinkingDrive { get; set; }

    /// <summary>Read fresh each time: connecting in Settings must show here without reopening the project.</summary>
    public bool IsDriveConnected => _drive.Connection.IsConnected;

    internal void RefreshDriveConnection() => OnPropertyChanged(nameof(IsDriveConnected));

    /// <summary>
    /// The New File flyout opens clean: a link error describes the attempt it was made for, and
    /// read on a later opening it would be a stale sentence out of context.
    /// </summary>
    internal void ClearLinkErrors() => DriveLinkError = null;

    [RelayCommand]
    private void OpenDriveSettings() => _owner.RequestSettings();

    /// <summary>Checks the pasted link with Google and, when it is a folder, creates a linked File and opens it.</summary>
    public async Task<bool> TryLinkDriveFolderAsync()
    {
        RefreshDriveConnection();
        DriveLinkError = null;

        if (!IsDriveConnected)
        {
            DriveLinkError = "Connect Google Drive in Settings first.";
            return false;
        }

        const string NotAFolder = "That isn't a Google Drive folder link.";
        if (Application.Drive.DriveFolderLink.TryParse(NewDriveFolderLink) is not { } folderId)
        {
            DriveLinkError = NotAFolder;
            return false;
        }

        Application.Drive.DriveEntry entry;
        IsLinkingDrive = true;
        try
        {
            entry = await _drive.Client.GetItemAsync(folderId, CancellationToken.None);
        }
        catch (Application.Drive.DriveClientException error)
        {
            // No access is how Google answers a link to nothing the user can open — and a
            // folder in the trash reads the same way (Ruling 17): neither can be linked.
            DriveLinkError = error.Problem == DriveSyncProblem.NoAccess
                ? NotAFolder
                : DriveStatusText.ForProblem(error.Problem, null, _clock.Now);
            return false;
        }
        catch (Exception error)
        {
            Serilog.Log.Error(error, "Checking a Google Drive folder link failed");
            DriveLinkError = "Something went wrong — details are in the log.";
            return false;
        }
        finally
        {
            IsLinkingDrive = false;
        }

        if (entry.MimeType != Application.Drive.DriveTypes.Folder)
        {
            DriveLinkError = NotAFolder;
            return false;
        }

        Domain.ProjectFileId? createdId = null;
        if (!TryMutate(
                () => createdId = _service.CreateLinkedFile(Project.Id, entry.Name, LinkedSourceKind.Drive, folderId).Id,
                refresh: Refresh))
        {
            return false;
        }

        NewDriveFolderLink = string.Empty;

        // The user may have moved to another project while Google was asked. The File
        // belongs here and is created here, but opening it would put it on the screen of a
        // project it is not part of — the user's own move wins.
        if (ReferenceEquals(_owner.Detail, this))
        {
            _owner.OpenFile(createdId!.Value);
        }

        return true;
    }

    /// <summary>
    /// Links the folder the view's picker chose (null when it gave no local path), titled with
    /// the folder's name, and opens it; opening runs its first sync. The picker is modal and
    /// closes the New File flyout on its way up, so a refusal is not the flyout's to show: it
    /// goes through the guard to the notice bar, the service's sentence unchanged, and a storage
    /// failure in the guard's own words.
    /// </summary>
    public bool TryLinkLocalFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            _notices.Report("That folder can't be read.");
            return false;
        }

        var root = path.Trim();
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
        var title = string.IsNullOrWhiteSpace(name) ? root : name;
        Domain.ProjectFileId? createdId = null;
        var mutated = TryMutate(
            () => createdId = _service.CreateLinkedFile(Project.Id, title, LinkedSourceKind.Folder, root).Id,
            refresh: Refresh);

        if (!mutated || createdId is not { } id)
        {
            return false;
        }

        // As for a Drive link: the File is created here, but opened only while this project
        // is still the one on screen.
        if (ReferenceEquals(_owner.Detail, this))
        {
            _owner.OpenFile(id);
        }

        return true;
    }

    /// <summary>Returns true when the File was created (the view closes its flyout).</summary>
    public bool TryCreateFile()
    {
        if (string.IsNullOrWhiteSpace(NewFileTitle))
        {
            return false;
        }

        Domain.ProjectFileId? createdId = null;
        if (!TryMutate(
                () => createdId = _service.CreateFile(Project.Id, NewFileTitle, NewFileDescription).Id,
                refresh: Refresh))
        {
            // A refused title, or the project itself is gone: the typed text stays.
            // refresh (above) is this detail's own Refresh(), which rebuilds Tasks/Files
            // from the project — empty if it is gone, since GetProjectTasks/GetForProject
            // filter rather than requiring it — not a clear of the detail itself.
            return false;
        }

        NewFileTitle = string.Empty;
        NewFileDescription = string.Empty;
        _owner.OpenFile(createdId!.Value);
        return true;
    }

    public void OpenFile(Domain.ProjectFileId id) => _owner.OpenFile(id);
}

/// <summary>
/// One entry in the project page's section rail: the Board, or a section with its kind glyph.
/// A section's entry carries its own Rename and Edit labels fields and its Delete.
/// </summary>
public sealed partial class ProjectRailEntryViewModel : ViewModelBase
{
    private readonly ProjectDetailViewModel? _owner;

    private ProjectRailEntryViewModel(ProjectDetailViewModel? owner, ProjectSection? section, string title)
    {
        _owner = owner;
        Section = section;
        Title = title;
    }

    /// <summary>The section this entry stands for; null for the Board.</summary>
    public ProjectSection? Section { get; private set; }

    public ProjectSectionId? SectionId => Section?.Id;

    [ObservableProperty]
    public partial string Title { get; private set; }

    public bool IsBoard => Section is null;

    public bool IsSection => Section is not null;

    public bool IsTracker => Section?.Kind == SectionKind.Tracker;

    public bool IsSequence => Section?.Kind == SectionKind.Sequence;

    public bool IsLog => Section?.Kind == SectionKind.Log;

    public bool IsWriting => Section?.Kind == SectionKind.Writing;

    /// <summary>The Edit labels field for a Log's unit.</summary>
    [ObservableProperty]
    public partial string UnitText { get; set; } = string.Empty;

    /// <summary>The Edit labels choice of a Log's direction.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LowerIsBetter))]
    public partial bool HigherIsBetter { get; set; } = true;

    /// <summary>The other side of <see cref="HigherIsBetter"/>, for the direction's second choice.</summary>
    public bool LowerIsBetter
    {
        get => !HigherIsBetter;
        set => HigherIsBetter = !value;
    }

    /// <summary>The Save button's accessible name: a Log's form saves three fields, a Tracker's one.</summary>
    public string SaveLabelsName => IsLog ? "Save labels" : "Save number label";

    /// <summary>The Edit labels field's caption and accessible name: a Log's is its result, a Tracker's its number.</summary>
    public string LabelFieldName => IsLog ? "Result label" : "Number label";

    /// <summary>A Tracker and a Log have labels to edit; a Sequence's or a Writing section's menu leaves Edit labels out.</summary>
    public bool HasLabels => IsTracker || IsLog;

    /// <summary>The section's number label, or empty.</summary>
    public string NumberLabel => Section?.NumberLabel ?? string.Empty;

    /// <summary>The Rename field.</summary>
    [ObservableProperty]
    public partial string RenameTitle { get; set; } = string.Empty;

    /// <summary>The Edit labels field.</summary>
    [ObservableProperty]
    public partial string LabelText { get; set; } = string.Empty;

    public static ProjectRailEntryViewModel Board() => new(null, null, "Board");

    internal static ProjectRailEntryViewModel For(ProjectDetailViewModel owner, ProjectSection section)
        => new(owner, section, section.Title);

    /// <summary>Takes the stored section afresh, keeping this instance (and the rail's selection).</summary>
    internal void Update(ProjectSection section)
    {
        Section = section;
        Title = section.Title;
        OnPropertyChanged(nameof(NumberLabel));
    }

    public void BeginRename() => RenameTitle = Title;

    /// <summary>Edit labels opens on the stored label and, for a Log, its unit and direction.</summary>
    public void BeginEditLabels()
    {
        LabelText = NumberLabel;
        UnitText = Section?.ResultUnit ?? string.Empty;
        HigherIsBetter = Section?.HigherIsBetter ?? true;
    }

    public bool TryCommitRename() => _owner?.RenameSection(this, RenameTitle) == true;

    public bool TryCommitLabels()
        => IsLog
            ? _owner?.SetLogLabels(this, LabelText, UnitText, HigherIsBetter) == true
            : _owner?.SetSectionLabel(this, LabelText) == true;

    [RelayCommand]
    private void RequestDelete() => _owner?.RequestDeleteSection(this);
}

/// <param name="onSetDone">
/// Flips whatever this row's circle stands for, to the state passed in — the whole task
/// for a one-off row, the named occurrence for a repeating one. One callback because the
/// circle is a checkbox, not a one-way button: the same control must undo what it did.
/// Null means the row has nothing to tick, and the circle is not drawn at all.
/// </param>
/// <param name="checkOccurrenceDate">
/// The day the circle acts on, when it acts on one occurrence rather than on the whole
/// task. It is only used to say so out loud: a control announced as "Complete Stats HW"
/// over a row that means Tuesday's session states the wrong scope to anyone who cannot
/// see the affix beside it.
/// </param>
public sealed partial class ProjectTaskRowViewModel(
    TaskItem task,
    ProjectTaskStatusInfo status,
    Action<bool>? onSetDone = null,
    Action<TaskItem>? onEditRequested = null,
    Action<Domain.CalendarBlockId, DateOnly>? onSessionRequested = null,
    DateOnly? checkOccurrenceDate = null)
    : ViewModelBase
{
    public string Title => task.Title;

    /// <summary>Stable row identity for keyboard-focus restoration.</summary>
    public Domain.TaskId TaskId => task.Id;

    /// <summary>
    /// Whether the row's gutter circle is on screen at all. Tied to the callback rather
    /// than to a separate flag, so a circle can never be drawn over nothing — and so
    /// that what the circle STANDS for is the one thing that decides whether it exists:
    /// a completed row offers it so the completion can be undone, a repeating row offers
    /// it for the occurrence its affix names, and a repeating row naming no tickable
    /// occurrence offers nothing. A parallel "can this task be completed as a whole"
    /// flag used to sit beside this; it answered a question no control asks any more.
    /// </summary>
    public bool ShowCheck => onSetDone is not null;

    /// <summary>Whether the circle reads as checked — what a second click would undo.</summary>
    public bool IsDone => status.Kind == ProjectTaskStatus.Done || status.SessionDone;

    public ProjectTaskStatus Status => status.Kind;

    /// <summary>Where the named session sits: for a moved occurrence, its shown date.</summary>
    public DateOnly? SessionDate => status.SessionDate;

    /// <summary>
    /// The date the series puts the named occurrence on — what the circle and the affix act on.
    /// The same as <see cref="SessionDate"/> unless the occurrence was moved.
    /// </summary>
    public DateOnly? SessionOriginalDate => status.SessionOriginalDate ?? status.SessionDate;

    public TimeOnly? SessionStart => status.SessionStart;

    /// <summary>The session the affix names, when there is one. Null otherwise.</summary>
    public Domain.CalendarBlockId? SessionBlockId => status.SessionBlockId;

    public DateOnly? CompletedOn => status.CompletedOn;

    /// <summary>
    /// Both halves, because opening the session needs both. Checking only the block
    /// would let a half-built status render an affix that silently does nothing.
    /// </summary>
    public bool HasSessionAffix => status.SessionBlockId is not null && status.SessionDate is not null;

    /// <summary>Completed rows stay in place and recede rather than moving away.</summary>
    public bool IsCompletedRow => status.Kind == ProjectTaskStatus.Done;

    public string SessionControlName => $"Edit session for {task.Title}";

    /// <summary>
    /// The gutter circle's accessible name. It says which way the click goes, because
    /// the same control now both finishes and undoes — and, for a repeating row, which
    /// occurrence it goes for, because there the circle is not about the whole task.
    /// </summary>
    public string CheckControlName
        => (IsDone ? "Reopen" : "Complete") + (checkOccurrenceDate is { } on
            ? $" {task.Title} on {on:ddd d MMM}"
            : $" {task.Title}");

    /// <summary>
    /// Display only. Tests assert <see cref="Status"/> instead, so rewording this
    /// cannot fail a test about behavior.
    /// </summary>
    public string StatusText => status.Kind switch
    {
        ProjectTaskStatus.NeedsOutcome => "needs outcome",
        ProjectTaskStatus.Scheduled => WithEstimate(
            status.SessionDate is null
                // Scheduled, but the series' next occurrence sits outside the window
                // GetScheduledBlocks expands, so there is no date to name.
                ? "scheduled"
                // A ticked occurrence says so in words, not only in a lime circle. The
                // row is not IsCompletedRow - the TASK is still open, correctly - so
                // none of the completed row's recession applies here, and on Week the
                // same occurrence already reads struck-through and recessed. The tick
                // is the Done branch's own, a couple of lines below.
                : $"{(status.SessionDone ? "✓ " : string.Empty)}"
                    + $"{status.SessionDate:ddd} {status.SessionStart:h:mm tt}"),
        ProjectTaskStatus.Done => status.CompletedOn is { } on
            ? $"✓ done {on:ddd}"
            : "✓ done",
        _ => WithEstimate("unscheduled"),
    };

    private string WithEstimate(string when)
        => task.EstimatedDuration is { } estimate
            ? $"{when} · {TaskRowViewModel.FormatDuration(estimate)}"
            : when;

    /// <summary>
    /// Asks for the opposite of what the circle currently shows, through the owner's one
    /// authoritative service path. Completing and undoing are the same click.
    /// </summary>
    [RelayCommand]
    private void ToggleDone() => onSetDone?.Invoke(!IsDone);

    /// <summary>
    /// The completion offer under this just-completed row (<c>Mark "Spore Crawler" done</c>), or
    /// null. It stays until the page is left or another row changes.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOffer))]
    public partial string? OfferText { get; private set; }

    public bool HasOffer => OfferText is not null;

    private Action? _takeOffer;

    /// <summary>The page puts its completion offer under this row.</summary>
    internal void ShowOffer(string text, Action take)
    {
        _takeOffer = take;
        OfferText = text;
    }

    /// <summary>The page clears this row's button when another row's offer takes its place.</summary>
    internal void HideOffer()
    {
        _takeOffer = null;
        OfferText = null;
    }

    /// <summary>The inline text button: takes the offer, through the page.</summary>
    [RelayCommand]
    private void TakeOffer() => _takeOffer?.Invoke();

    public string EditControlName => $"Edit task {task.Title}";

    /// <summary>Opens the one canonical Task editor for this task.</summary>
    [RelayCommand]
    private void Edit() => onEditRequested?.Invoke(task);

    /// <summary>
    /// The affix opens the one session it names — the session scope, where the row
    /// itself is whole-task scope. A row with no affix has nothing to open. Both the
    /// block id and its date are always populated together (<see cref="ProjectTaskStatusInfo"/>),
    /// so requiring both here rather than tolerating a missing date is not a narrowing. The
    /// session editor opens on the occurrence's original date, wherever it sits now.
    /// </summary>
    [RelayCommand]
    private void OpenSession()
    {
        if (status.SessionBlockId is { } blockId && SessionOriginalDate is { } original)
        {
            onSessionRequested?.Invoke(blockId, original);
        }
    }
}

/// <summary>
/// One of the project's Files, as <see cref="ProjectDetailViewModel.Files"/> lists them. Nothing
/// on screen shows these since the Board's chips replaced the File shelf; the list is kept for
/// the project delete prompt's count and the callers that read a project's Files. It reads no
/// more than the Files themselves.
/// </summary>
public sealed partial class FolioCardViewModel(ProjectDetailViewModel owner, ProjectFile file) : ViewModelBase
{
    public ProjectFile File { get; } = file;

    public string Title => File.Title;

    public bool IsLinked => File.IsLinked;

    /// <summary>DRIVE or FOLDER on the card; empty for an ordinary File.</summary>
    public string LinkBadge => LinkedFileText.Badge(File.LinkKind);

    public string LinkBadgeName => LinkedFileText.BadgeName(File.LinkKind);

    [RelayCommand]
    private void Open() => owner.OpenFile(File.Id);
}

/// <summary>One kind line in + Section; choosing it makes it the kind created.</summary>
public sealed partial class NewSectionKindViewModel(ProjectDetailViewModel owner, SectionKind kind, string label)
    : ViewModelBase
{
    public SectionKind Kind { get; } = kind;

    public string Label { get; } = label;

    [ObservableProperty]
    public partial bool IsSelected { get; internal set; } = kind == SectionKind.Tracker;

    [RelayCommand]
    private void Select() => owner.NewSectionKind = Kind;
}
