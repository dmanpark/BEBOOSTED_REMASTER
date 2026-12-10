using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Platform;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>What the Desk reads, bundled so the shell takes one constructor parameter for it.</summary>
public sealed record DeskSources(
    CalendarService Calendar,
    ITaskRepository Tasks,
    IProjectRepository Projects,
    IProjectFileRepository Files,
    IResourceRepository Resources,
    IAiProvenanceRepository Provenance,
    ProjectService ProjectService,
    IFileRevealService Opener,
    SectionService Sections);

/// <summary>
/// The Desk: a focused overlay for one session — one-off, or one occurrence of a series. It
/// reads the session, the note the last session left, and the task's materials, and records
/// outcomes only through <see cref="CalendarViewModel"/>'s own funnels, so the guarded write,
/// the re-slot, the one reload and the one announcement are the rows' own. It never closes
/// itself on an outcome: only Escape, <see cref="CloseCommand"/>, or the session ceasing to
/// exist close it.
/// </summary>
public sealed partial class DeskViewModel : GuardedViewModelBase
{
    private readonly CalendarViewModel _calendar;
    private readonly DeskSources _sources;
    private readonly IClock _clock;
    private readonly Action<DeskViewModel> _onClosed;
    private readonly Action<ProjectId, ProjectFileId> _openInProjects;

    private CalendarBlock _block;
    private TaskItem? _task;

    // Where the occurrence sits now: a moved one's own date and times, else the opened date
    // and the series' times. What the Desk is keyed by stays OccurrenceDate, the original date.
    private DateOnly _shownDate;
    private TimeOnly _start;
    private TimeOnly _end;
    private WaitingHandoff? _previousHandoff;

    internal DeskViewModel(
        CalendarBlock block,
        DateOnly occurrenceDate,
        CalendarViewModel calendar,
        DeskSources sources,
        IClock clock,
        INoticeSink notices,
        Action<DeskViewModel> onClosed,
        Action<ProjectId, ProjectFileId> openInProjects)
        : base(notices)
    {
        _block = block;
        _calendar = calendar;
        _sources = sources;
        _clock = clock;
        _onClosed = onClosed;
        _openInProjects = openInProjects;
        BlockId = block.Id;
        OccurrenceDate = occurrenceDate;
        _shownDate = occurrenceDate;
        _start = block.StartTime;
        _end = block.EndTime;
        _calendar.PropertyChanged += OnCalendarPropertyChanged;
        Refresh();
    }

    /// <summary>Stops following the calendar's notice; the shell calls it when the Desk leaves.</summary>
    internal void Detach() => _calendar.PropertyChanged -= OnCalendarPropertyChanged;

    private void OnCalendarPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // A toast carrying the completion offer is not a plain notice: the Desk stays silent on a
        // completion, as it always was (the owner's ruling on C6).
        if (e.PropertyName is nameof(CalendarViewModel.UndoToastText)
            or nameof(CalendarViewModel.IsUndoToastVisible)
            or nameof(CalendarViewModel.IsUndoAvailable)
            or nameof(CalendarViewModel.IsToastActionAvailable))
        {
            CalendarNotice = _calendar is { IsUndoToastVisible: true, IsUndoAvailable: false, IsToastActionAvailable: false }
                ? _calendar.UndoToastText
                : null;
        }
    }

    public CalendarBlockId BlockId { get; }

    /// <summary>The occurrence's original date: the key for everything the Desk reads and records.</summary>
    public DateOnly OccurrenceDate { get; }

    public bool IsRepeating => _block.Recurrence is not null;

    // ---- Header ----

    /// <summary>"DESK · Thu, Nov 6 · 9:00 – 10:30 AM" — the range as the Today list words it.</summary>
    [ObservableProperty]
    public partial string ScopeLine { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    [NotifyPropertyChangedFor(nameof(CompletionControlName))]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>The task's title when the session carries a title of its own; null otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasParentTitle))]
    public partial string? ParentTitle { get; private set; }

    public bool HasParentTitle => ParentTitle is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProject))]
    public partial string? ProjectName { get; private set; }

    public bool HasProject => ProjectName is not null;

    private string? _projectAccent;

    /// <summary>Lazy: brushes are composition resources and must be created on the UI thread.</summary>
    public IBrush? ProjectAccentBrush => _projectAccent is { } accent ? ProjectsViewModel.BrushFor(accent) : null;

    /// <summary>The overlay's accessible name: "Desk — {title}".</summary>
    public string AccessibleName => $"Desk — {Title}";

    // ---- The previous session's note ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreviousNote))]
    [NotifyPropertyChangedFor(nameof(PreviousNoteFromText))]
    [NotifyPropertyChangedFor(nameof(PreviousNoteText))]
    public partial SessionNote? PreviousNote { get; private set; }

    public bool HasPreviousNote => PreviousNote is not null;

    /// <summary>"FROM Tue, Nov 4", formatted by the NOTE tab's own <see cref="WaitingHandoff"/>.</summary>
    public string? PreviousNoteFromText => _previousHandoff?.FromText;

    public string? PreviousNoteText => _previousHandoff?.Text;

    // ---- Materials ----

    /// <summary>The task's project Files, in the order Projects lists them.</summary>
    public ObservableCollection<DeskFolioViewModel> Materials { get; } = [];

    /// <summary>The cards attached to the item the task links to, in the item's order: first in MATERIALS.</summary>
    public ObservableCollection<DeskAttachedViewModel> Attached { get; } = [];

    [ObservableProperty]
    public partial bool HasAttached { get; private set; }

    /// <summary>The resources the task's AI provenance names that still exist, File and all.</summary>
    public ObservableCollection<DeskCitedViewModel> Cited { get; } = [];

    [ObservableProperty]
    public partial bool HasCited { get; private set; }

    [ObservableProperty]
    public partial bool HasMaterials { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMaterialsEmptyText))]
    public partial string? MaterialsEmptyText { get; private set; }

    public bool HasMaterialsEmptyText => MaterialsEmptyText is not null;

    /// <summary>The File read in the right column; null leaves a plain paper surface.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpenFile))]
    public partial DeskFileViewModel? OpenFile { get; private set; }

    public bool HasOpenFile => OpenFile is not null;

    /// <summary>
    /// The calendar's own notice — a refused one-off outcome, worded exactly as its toast
    /// words it — shown on the Desk, because that toast lives in the calendar under the Desk.
    /// Only plain notices are mirrored: an Undo offer belongs to a plan approval, which the
    /// Desk cannot make, and its Undo button is not here. Null while the toast is hidden.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCalendarNotice))]
    public partial string? CalendarNotice { get; private set; }

    public bool HasCalendarNotice => CalendarNotice is not null;

    // ---- The ruled strip ----

    public string StartText => DailyRowViewModel.FormatTime(_start);

    public string EndText => DailyRowViewModel.FormatTime(_end);

    /// <summary>Where now falls in the session's range, clamped to 0..1.</summary>
    [ObservableProperty]
    public partial double NowFraction { get; private set; }

    /// <summary>Whether now is inside the session's range on the session's date: the dot shows only then.</summary>
    [ObservableProperty]
    public partial bool IsNowInSession { get; private set; }

    [ObservableProperty]
    public partial string NowText { get; private set; } = string.Empty;

    // ---- The bottom bar ----

    /// <summary>Mirrors the row: a ticked occurrence, or a one-off done by itself or with its task.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompletionControlName))]
    [NotifyPropertyChangedFor(nameof(ShowCheck))]
    [NotifyPropertyChangedFor(nameof(ShowOutcomeAction))]
    [NotifyPropertyChangedFor(nameof(OutcomeText))]
    [NotifyPropertyChangedFor(nameof(HasOutcomeText))]
    public partial bool IsDone { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCheck))]
    [NotifyPropertyChangedFor(nameof(ShowOutcomeAction))]
    [NotifyPropertyChangedFor(nameof(OutcomeText))]
    [NotifyPropertyChangedFor(nameof(HasOutcomeText))]
    public partial BlockOutcome Outcome { get; private set; }

    /// <summary>The rows' rule: a session settled by another outcome keeps no checkbox.</summary>
    public bool ShowCheck => IsRepeating || IsDone || Outcome == BlockOutcome.None;

    /// <summary>Needs more time and Didn't happen: a pending one-off session only.</summary>
    public bool ShowOutcomeAction => !IsRepeating && !IsDone && Outcome == BlockOutcome.None;

    /// <summary>The settled outcome, worded as the Today row's status chip words it.</summary>
    public string? OutcomeText => IsDone ? null : Outcome switch
    {
        BlockOutcome.NeedsMoreTime => "Needs more time",
        BlockOutcome.DidntHappen => "Didn't happen",
        _ => null,
    };

    public bool HasOutcomeText => OutcomeText is not null;

    public string CompletionControlName => IsDone ? $"Reopen {Title}" : $"Complete {Title}";

    /// <summary>"Where I stopped": the Desk's own draft, cleared after a record and kept after a refusal.</summary>
    [ObservableProperty]
    public partial string HandoffDraft { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemainingMinutesValue))]
    public partial decimal RemainingMinutes { get; set; } = 30;

    /// <summary>The minutes field as the command's parameter, never under 5 (the rows' floor).</summary>
    public int RemainingMinutesValue => (int)Math.Max(5, RemainingMinutes);

    // ---- Commands ----

    /// <summary>
    /// The checkbox: ticks an occurrence (with the draft) or unticks it; records a one-off
    /// Done (with the draft) or takes it back the way the row's checkbox does.
    /// </summary>
    [RelayCommand]
    private void ToggleDone()
    {
        if (IsRepeating)
        {
            var done = IsDone;
            _calendar.SetOccurrenceDone(BlockId, OccurrenceDate, !done, done ? null : HandoffDraft);
            AfterCall(recording: !done);
        }
        else if (IsDone)
        {
            _calendar.ReopenSession(BlockId);
            AfterCall(recording: false);
        }
        else if (Outcome == BlockOutcome.None)
        {
            _calendar.RecordOutcome(BlockId, BlockOutcome.Done, null, HandoffDraft);
            AfterCall(recording: true);
        }
    }

    [RelayCommand]
    private void RecordNeedsMoreTime(int minutes)
    {
        if (!ShowOutcomeAction)
        {
            return;
        }

        _calendar.RecordOutcome(
            BlockId, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(Math.Max(5, minutes)), HandoffDraft);
        AfterCall(recording: true);
    }

    [RelayCommand]
    private void RecordDidntHappen()
    {
        if (!ShowOutcomeAction)
        {
            return;
        }

        _calendar.RecordOutcome(BlockId, BlockOutcome.DidntHappen, null, HandoffDraft);
        AfterCall(recording: true);
    }

    [RelayCommand]
    private void OpenMaterial(DeskFolioViewModel? card)
    {
        if (card is not null)
        {
            ShowFile(card.File.Id);
        }
    }

    [RelayCommand]
    private void OpenCited(DeskCitedViewModel? cited)
    {
        if (cited is not null)
        {
            ShowFile(cited.File.Id);
        }
    }

    [RelayCommand]
    private void OpenAttached(DeskAttachedViewModel? attached)
    {
        if (attached is not null)
        {
            ShowFile(attached.Card.FileId);
        }
    }

    [RelayCommand]
    private void Close() => _onClosed(this);

    // ---- Refresh ----

    /// <summary>
    /// The funnels report a refusal and return without telling the caller, so the Desk reads
    /// the result back: a record that left the session resolved succeeded, and only then does
    /// the draft go. A refused one keeps it, on both paths.
    /// </summary>
    private void AfterCall(bool recording)
    {
        Refresh();
        if (recording && (IsDone || Outcome != BlockOutcome.None))
        {
            HandoffDraft = string.Empty;
        }
    }

    /// <summary>
    /// Re-reads the session and everything shown with it. A session that no longer exists
    /// closes the Desk quietly; an open File that no longer exists leaves the right column.
    /// </summary>
    public void Refresh()
    {
        if (_sources.Calendar.GetBlock(BlockId) is not
            { Kind: BlockKind.TaskSession, IsExternal: false, TaskId: { } taskId } block
            || !block.OccursOn(OccurrenceDate))
        {
            _onClosed(this);
            return;
        }

        _block = block;
        _task = _sources.Tasks.GetById(taskId);
        var project = _task?.ProjectId is { } projectId ? _sources.Projects.GetById(projectId) : null;
        (_shownDate, _start, _end) = block.Recurrence is not null
            && _sources.Calendar.GetOccurrenceException(BlockId, OccurrenceDate) is
            {
                Kind: OccurrenceExceptionKind.Moved,
                MovedDate: { } movedDate,
                MovedStart: { } movedStart,
                MovedEnd: { } movedEnd,
            }
                ? (movedDate, movedStart, movedEnd)
                : (OccurrenceDate, block.StartTime, block.EndTime);

        ScopeLine = $"DESK · {_shownDate.ToString("ddd, MMM d", CultureInfo.CurrentCulture)} · "
            + DailyRowViewModel.FormatRange(_start, _end);
        Title = block.Title ?? _task?.Title ?? "(deleted task)";
        ParentTitle = block.Title is not null && _task is { } task && task.Title != Title ? task.Title : null;
        ProjectName = project?.Name;
        _projectAccent = project?.AccentColor;
        OnPropertyChanged(nameof(ProjectAccentBrush));
        var previous = _sources.Calendar.GetHandoffFor(BlockId, OccurrenceDate);
        _previousHandoff = previous is null ? null : WaitingHandoff.For(previous, _sources.Calendar);
        PreviousNote = previous;
        OnPropertyChanged(nameof(PreviousNoteFromText));
        OnPropertyChanged(nameof(PreviousNoteText));

        Outcome = IsRepeating ? BlockOutcome.None : block.Outcome;
        IsDone = IsRepeating
            ? _sources.Calendar.IsOccurrenceCompleted(BlockId, OccurrenceDate)
            : block.Outcome == BlockOutcome.Done || _task?.IsCompleted == true;

        RefreshMaterials(project);
        OnPropertyChanged(nameof(StartText));
        OnPropertyChanged(nameof(EndText));
        OnPropertyChanged(nameof(ShowCheck));
        OnPropertyChanged(nameof(ShowOutcomeAction));
        RefreshNow();
    }

    /// <summary>Moves the now-dot; called on open, on refresh, and by the calendar's tick.</summary>
    public void RefreshNow()
    {
        var now = _clock.Now.LocalDateTime;
        var start = _shownDate.ToDateTime(_start);
        var end = _shownDate.ToDateTime(_end);
        var span = (end - start).TotalMinutes;
        NowFraction = span <= 0 ? 0 : Math.Clamp((now - start).TotalMinutes / span, 0, 1);
        IsNowInSession = now >= start && now <= end;
        NowText = DailyRowViewModel.FormatTime(TimeOnly.FromDateTime(now));
    }

    private void RefreshMaterials(Project? project)
    {
        // The item the task links to lends its attached cards first; a task with no item, as
        // before Slice D, shows nothing more.
        Attached.Clear();
        if (_task?.SectionItemId is { } itemId)
        {
            foreach (var card in _sources.Sections.GetAttachedCards(itemId))
            {
                Attached.Add(new DeskAttachedViewModel(card, OpenAttachedCommand));
            }
        }

        HasAttached = Attached.Count > 0;

        Materials.Clear();
        if (project is not null)
        {
            foreach (var file in _sources.Files.GetForProject(project.Id))
            {
                Materials.Add(new DeskFolioViewModel(
                    file, _sources.ProjectService.CountResources(file.Id), project.AccentColor, OpenMaterialCommand));
            }
        }

        Cited.Clear();
        var provenance = _task?.ProvenanceId is { } provenanceId ? _sources.Provenance.GetById(provenanceId) : null;
        foreach (var resourceId in provenance?.SourceResourceIds.Distinct() ?? [])
        {
            if (_sources.Resources.GetById(resourceId) is { } resource
                && _sources.Files.GetById(resource.FileId) is { } file)
            {
                Cited.Add(new DeskCitedViewModel(resource, file, OpenCitedCommand));
            }
        }

        HasCited = Cited.Count > 0;
        HasMaterials = Materials.Count > 0;
        MaterialsEmptyText = (project, HasCited, HasMaterials) switch
        {
            (null, false, _) => "This task has no project, so there are no materials to show.",
            ({ } named, false, false) => $"No Files in {named.Name} yet.",
            _ => null,
        };

        if (OpenFile is { } open && _sources.Files.GetById(open.File.Id) is null)
        {
            OpenFile = null;
        }
    }

    private void ShowFile(ProjectFileId fileId)
    {
        if (_sources.ProjectService.GetFile(fileId) is not { } file)
        {
            return;
        }

        var rows = _sources.ProjectService.GetResources(fileId)
            .Select(resource => new DeskResourceViewModel(resource, StoredPathOf(resource), _sources.Opener))
            .ToList();
        OpenFile = new DeskFileViewModel(file, rows, () => OpenInProjects(file));
    }

    /// <summary>A tampered stored path resolves to nothing rather than breaking the view, as in Projects.</summary>
    private string? StoredPathOf(Resource resource)
    {
        try
        {
            return _sources.ProjectService.ResolveStoredPath(resource);
        }
        catch (DomainException)
        {
            return null;
        }
    }

    private void OpenInProjects(ProjectFile file) => _openInProjects(file.ProjectId, file.Id);
}

/// <summary>One of the task's project Files on the Desk's shelf, worded as the Projects card words it.</summary>
public sealed class DeskFolioViewModel(
    ProjectFile file, int resourceCount, string accentColor, IRelayCommand<DeskFolioViewModel> open) : ViewModelBase
{
    public ProjectFile File { get; } = file;

    public string Title => File.Title;

    public string? Description => File.Description;

    public bool HasDescription => File.Description is not null;

    /// <summary>Lazy: brushes are composition resources and must be created on the UI thread.</summary>
    public IBrush AccentBrush => ProjectsViewModel.BrushFor(accentColor);

    public string CountText => $"{resourceCount} resource{(resourceCount == 1 ? string.Empty : "s")}";

    public bool IsLinked => File.IsLinked;

    public string LinkBadge => LinkedFileText.Badge(File.LinkKind);

    public string LinkBadgeName => LinkedFileText.BadgeName(File.LinkKind);

    public string OpenActionName => $"Open File {Title}";

    public IRelayCommand<DeskFolioViewModel> OpenCommand { get; } = open;
}

/// <summary>
/// A card attached to the task's item, listed first in MATERIALS with its kind label in mono, as the
/// Board's card words it; choosing it reads its File in the right column.
/// </summary>
public sealed class DeskAttachedViewModel(AttachedCard card, IRelayCommand<DeskAttachedViewModel> open) : ViewModelBase
{
    public AttachedCard Card { get; } = card;

    public string Title => Card.Title;

    public string KindLabel => AttachedCardViewModel.KindLabelFor(Card);

    public string OpenActionName => $"Open {Title}";

    public IRelayCommand<DeskAttachedViewModel> OpenCommand { get; } = open;
}

/// <summary>A resource the task's provenance cites, listed above the folios with the lime-wash chip.</summary>
public sealed class DeskCitedViewModel(
    Resource resource, ProjectFile file, IRelayCommand<DeskCitedViewModel> open) : ViewModelBase
{
    public Resource Resource { get; } = resource;

    public ProjectFile File { get; } = file;

    public string Title => Resource.Title;

    public IRelayCommand<DeskCitedViewModel> OpenCommand { get; } = open;
}

/// <summary>
/// One File read on the Desk: its resources flat, notes readable in place, and nothing that
/// edits or syncs. Editing lives in Projects, one button away.
/// </summary>
public sealed partial class DeskFileViewModel(
    ProjectFile file, IReadOnlyList<DeskResourceViewModel> resources, Action openInProjects) : ViewModelBase
{
    public ProjectFile File { get; } = file;

    public string Title => File.Title;

    public bool IsLinked => File.IsLinked;

    public string LinkBadge => LinkedFileText.Badge(File.LinkKind);

    public string LinkBadgeName => LinkedFileText.BadgeName(File.LinkKind);

    public IReadOnlyList<DeskResourceViewModel> Resources { get; } = resources;

    public bool HasResources => Resources.Count > 0;

    public string EmptyText => "No resources in this File yet.";

    [RelayCommand]
    private void OpenInProjects() => openInProjects();
}

/// <summary>
/// One resource on the Desk's reading surface. It opens, or is shown in its folder, through the
/// same <see cref="ResourceOpener"/> as the File view's rows, with the same wording.
/// </summary>
public sealed partial class DeskResourceViewModel(
    Resource resource, string? storedAbsolutePath, IFileRevealService opener) : ViewModelBase
{
    private readonly ResourceOpener _opener = new(opener);

    public Resource Resource { get; } = resource;

    public string Title => Resource.Title;

    /// <summary>
    /// Type chip: PDF / DOC / URL / NOTE / IMG, worded as the File view's; an item mirrored from
    /// a folder on this computer is chipped by its extension (MD, TXT, EXE), as its row is.
    /// </summary>
    public string KindChip => Resource switch
    {
        { Folder: { } folder } => ExtensionChip(folder.RelativePath),
        { Kind: ResourceKind.Link } => "URL",
        { Kind: ResourceKind.Note } => "NOTE",
        { Kind: ResourceKind.Image } => "IMG",
        _ => ExtensionChip(Resource.OriginalFileName ?? string.Empty),
    };

    private static string ExtensionChip(string fileName)
        => Path.GetExtension(fileName).TrimStart('.').ToUpperInvariant()
            is { Length: > 0 and <= 4 } extension ? extension : "DOC";

    public bool IsNote => Resource.Kind == ResourceKind.Note;

    public string? NoteContent => IsNote ? Resource.Content : null;

    public bool HasNoteContent => !string.IsNullOrWhiteSpace(NoteContent);

    /// <summary>
    /// A link, a document or an image opens outside BeBoosted; a note is read here, and a
    /// mirrored folder item whose type is not on the open list is never opened.
    /// </summary>
    public bool CanOpen => _opener.CanOpen(Resource, storedAbsolutePath);

    public string OpenActionName => $"Open {Title}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpenNotice))]
    public partial string? OpenNotice { get; private set; }

    public bool HasOpenNotice => OpenNotice is not null;

    /// <summary>
    /// Show in folder, in Open's place on a mirrored folder item that has no Open (its type is
    /// off the open list), so no row is left with a title and no action. Every other resource,
    /// and a folder item that has Open, offers nothing more here. Revealing reads; it changes
    /// nothing.
    /// </summary>
    public bool CanRevealInFolder
        => Resource.Folder is not null && !CanOpen && _opener.CanReveal(Resource, storedAbsolutePath);

    [RelayCommand]
    private void Open() => Report(_opener.Open(Resource, storedAbsolutePath));

    [RelayCommand]
    private void RevealInFolder()
    {
        if (CanRevealInFolder)
        {
            Report(_opener.Reveal(Resource, storedAbsolutePath));
        }
    }

    /// <summary>
    /// As the File view's row: a launch clears the notice; a missing file says so; an open or a
    /// reveal that failed or was refused says so in one plain sentence, never in the platform's
    /// words; anything else leaves it.
    /// </summary>
    private void Report(OpenResult result)
    {
        switch (result.Outcome)
        {
            case OpenOutcome.Launched:
                OpenNotice = null;
                break;
            case OpenOutcome.Missing:
                OpenNotice = OpenNoticeText.Missing(Title);
                break;
            case OpenOutcome.CouldNotOpen:
                OpenNotice = $"Couldn't open '{Title}'.";
                break;
            case OpenOutcome.CouldNotReveal:
                OpenNotice = $"Couldn't show '{Title}' in its folder.";
                break;
        }
    }
}
