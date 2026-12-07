using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Platform;
using BeBoosted.Desktop.Services;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The Projects destination: a simple index, a deliberately sparse project view, and the
/// File reading surface. Navigation is a two-level stack (list → project → File).
/// </summary>
public sealed partial class ProjectsViewModel : GuardedViewModelBase
{
    private readonly ProjectService _service;
    private readonly IProjectRepository _projects;
    private readonly IProjectFileRepository _files;
    private readonly IResourceRepository _resources;
    private readonly Application.Calendar.CalendarService _calendar;
    private readonly IFileRevealService _opener;
    private readonly Application.Ai.AiService _ai;
    private readonly Application.Abstractions.IClock _clock;
    private readonly DriveServices _drive;
    private readonly SectionService _sections;

    public ProjectsViewModel(
        ProjectService service,
        IProjectRepository projects,
        IProjectFileRepository files,
        IResourceRepository resources,
        Application.Calendar.CalendarService calendar,
        IFileRevealService opener,
        Application.Ai.AiService ai,
        Application.Abstractions.IClock clock,
        INoticeSink notices,
        DriveServices drive,
        SectionService sections)
        : base(notices)
    {
        _sections = sections;
        _service = service;
        _projects = projects;
        _files = files;
        _resources = resources;
        _calendar = calendar;
        _opener = opener;
        _ai = ai;
        _clock = clock;
        _drive = drive;
        ReloadList();
    }

    /// <summary>Wired by the shell: "Ask BeBoosted about this project" expands the composer.</summary>
    public Action? AskRequested { get; set; }

    /// <summary>Raised when a project row asks for the one canonical Task editor.</summary>
    public event Action<Domain.TaskId>? TaskEditRequested;

    /// <summary>
    /// Raised when the project detail header's "New task" button is pressed, carrying
    /// the project the new task should be prefilled with.
    /// </summary>
    public event Action<Domain.ProjectId>? NewTaskRequested;

    /// <summary>Raised for a scheduled-session row, carrying its concrete occurrence date.</summary>
    public event Action<Domain.CalendarBlockId, DateOnly>? SessionEditRequested;

    /// <summary>
    /// Raised after any project-originated mutation (whole-task completion or an
    /// occurrence toggle) — the shell's one central post-mutation chain.
    /// </summary>
    public event Action? TasksMutated;

    internal void RequestTaskEdit(Domain.TaskId taskId) => TaskEditRequested?.Invoke(taskId);

    /// <summary>Raised when a Drive prompt sends the user to Settings to connect.</summary>
    public event Action? SettingsRequested;

    internal void RequestSettings() => SettingsRequested?.Invoke();

    internal void RequestNewTaskInProject(Domain.ProjectId projectId) => NewTaskRequested?.Invoke(projectId);

    internal void RequestSessionEdit(Domain.CalendarBlockId blockId, DateOnly occurrenceDate)
        => SessionEditRequested?.Invoke(blockId, occurrenceDate);

    internal void NotifyTasksMutated() => TasksMutated?.Invoke();

    /// <summary>
    /// Raised with the entry of an undoable change made in a project (an occurrence ticked done),
    /// for the shell to record on the Calendar's one ledger.
    /// </summary>
    internal event Action<IUndoEntry>? ChangeRecorded;

    internal void RecordChange(IUndoEntry entry) => ChangeRecorded?.Invoke(entry);

    public string? GetProjectName(Domain.ProjectId? id)
        => id is { } projectId ? _projects.GetById(projectId)?.Name : null;

    /// <summary>Navigates to the File containing the resource and selects it (citation click).</summary>
    public void ShowResource(Domain.ResourceId resourceId)
    {
        if (_resources.GetById(resourceId) is not { } resource
            || _files.GetById(resource.FileId) is not { } file
            || !OpenProject(file.ProjectId, askToLeave: false))
        {
            // Nothing to show, or the page on screen could not be left (its Writing save
            // failed): nothing opens over it.
            return;
        }

        OpenFile(file.Id);
        FileDetail?.SelectResource(resourceId);
    }

    /// <summary>
    /// The guard for a child surface that is not itself guarded — the open File's margin
    /// questions — so its failures reach the notice sink like every other mutation here.
    /// </summary>
    internal Task<bool> GuardAsync(Func<Task> mutation, Action refresh) => TryMutateAsync(mutation, refresh);

    /// <inheritdoc cref="GuardAsync"/>
    internal bool Guard(Action mutation, Action refresh) => TryMutate(mutation, refresh);

    /// <summary>A resource by id, wherever it is filed; null when it is gone.</summary>
    internal Resource? FindResource(ResourceId resourceId) => _resources.GetById(resourceId);

    /// <summary>Every project's card, in the order the index shows them: the groups, then Done.</summary>
    public ObservableCollection<ProjectCardViewModel> Projects { get; } = [];

    public bool HasProjects => Projects.Count > 0;

    /// <summary>
    /// The index's groups (spec "Projects index"): every area in its order, then "No area" when
    /// it holds anything. Active and Paused projects only; Done ones gather in <see cref="DoneGroups"/>.
    /// </summary>
    public ObservableCollection<ProjectGroupViewModel> Groups { get; } = [];

    /// <summary>The Done projects, grouped by area the same way, behind the one collapsed row.</summary>
    public ObservableCollection<ProjectGroupViewModel> DoneGroups { get; } = [];

    public int DoneCount { get; private set; }

    public bool HasDone => DoneCount > 0;

    /// <summary>The Done row, as the Copy table words it.</summary>
    public string DoneRowText => $"Done · {DoneCount}";

    /// <summary>The Done row starts collapsed, and stays as the user left it across reloads.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDoneProjects))]
    public partial bool IsDoneExpanded { get; set; }

    public bool ShowDoneProjects => HasDone && IsDoneExpanded;

    [RelayCommand]
    private void ToggleDone() => IsDoneExpanded = !IsDoneExpanded;

    /// <summary>The New project flyout's Area field: No area, every area, then New area….</summary>
    public ObservableCollection<AreaOptionViewModel> NewProjectAreaOptions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNewAreaChosen))]
    public partial AreaOptionViewModel? NewProjectArea { get; set; }

    /// <summary>The name of the area New project creates when its Area field is New area….</summary>
    [ObservableProperty]
    public partial string NewProjectAreaName { get; set; } = string.Empty;

    public bool IsNewAreaChosen => NewProjectArea?.IsNewArea == true;

    /// <summary>The index's open two-step confirmation (deleting an area), or null.</summary>
    [ObservableProperty]
    public partial ConfirmationPrompt? Confirmation { get; private set; }

    private Action? _pendingConfirmedAction;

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

    /// <summary>The project as stored now, for a page that holds an older snapshot; null when gone.</summary>
    internal Project? FindProject(ProjectId id) => _projects.GetById(id);

    /// <summary>
    /// An area or project-status change from the index or a project's header. One guard, one
    /// announcement: the shell's chain comes back through <see cref="RefreshActive"/>, which
    /// refreshes the open page and rebuilds this index exactly once.
    /// </summary>
    internal bool MutateProjects(Action mutation) => TryMutate(mutation, refresh: NotifyTasksMutated);

    internal bool TryRenameArea(AreaId id, string name) => MutateProjects(() => _service.RenameArea(id, name));

    internal void MoveAreaUp(AreaId id) => MutateProjects(() => _service.MoveAreaUp(id));

    internal void MoveAreaDown(AreaId id) => MutateProjects(() => _service.MoveAreaDown(id));

    /// <summary>
    /// Deleting an area asks first. It deletes the area only: its projects fall to No area
    /// and keep everything else.
    /// </summary>
    internal void RequestDeleteArea(AreaId id, string name)
    {
        // Every project in the area, Done ones included: they all fall to No area.
        var projectCount = _projects.GetAll().Count(p => p.AreaId == id);
        Confirmation = new ConfirmationPrompt(
            projectCount switch
            {
                0 => $"Delete '{name}'? It's empty, so nothing else goes with it.",
                1 => $"Delete '{name}'? Its 1 project moves to No area. Nothing else is deleted.",
                _ => $"Delete '{name}'? Its {projectCount} projects move to No area. Nothing else is deleted.",
            },
            "Delete area",
            IsTaskDeletion: false);
        _pendingConfirmedAction = () => MutateProjects(() => _service.DeleteArea(id));
    }

    /// <summary>
    /// A target date in mono, as the project header shows it: "DEC 12", with the year only when
    /// it is not this year's. Invariant month names, as the Board's dates use.
    /// </summary>
    public static string FormatTargetDate(DateOnly date, DateOnly today)
        => (date.Year == today.Year
                ? date.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture)
                : date.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture))
            .ToUpperInvariant();

    /// <summary>The areas a picker offers, in the index's order. Read fresh each time.</summary>
    internal IReadOnlyList<Area> GetAreas() => _service.GetAreas();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListVisible))]
    [NotifyPropertyChangedFor(nameof(IsDetailVisible))]
    public partial ProjectDetailViewModel? Detail { get; private set; }

    /// <summary>A page replaced or closed lets its Board's waiting search go.</summary>
    partial void OnDetailChanged(ProjectDetailViewModel? oldValue, ProjectDetailViewModel? newValue)
        => oldValue?.Board.CancelPendingSearch();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListVisible))]
    [NotifyPropertyChangedFor(nameof(IsDetailVisible))]
    [NotifyPropertyChangedFor(nameof(IsFileVisible))]
    public partial FileDetailViewModel? FileDetail { get; private set; }

    public bool IsListVisible => Detail is null && FileDetail is null;

    public bool IsDetailVisible => Detail is not null && FileDetail is null;

    public bool IsFileVisible => FileDetail is not null;

    [ObservableProperty]
    public partial string NewProjectName { get; set; } = string.Empty;

    /// <summary>
    /// Rebuilds the index: areas in their order with "No area" last; within a group Active
    /// before Paused, each in the order the projects were made; Done projects in their own
    /// groups behind the Done row. Every area gets a group, empty or not, so its header's menu
    /// stays reachable; "No area" appears only when it holds something.
    /// </summary>
    public void ReloadList()
    {
        var today = _clock.Today;
        var areas = _service.GetAreas();
        var cards = _projects.GetAll()
            .Select(project =>
            {
                var (open, _) = _service.GetProjectTasks(project.Id);
                var fileCount = _files.GetForProject(project.Id).Count;
                return new ProjectCardViewModel(this, project, open.Count, fileCount, today);
            })
            .ToList();

        // A project whose area is gone from the list (deleted elsewhere since) reads as No area.
        var known = areas.Select(a => a.Id).ToHashSet();
        AreaId? AreaOf(ProjectCardViewModel card)
            => card.Project.AreaId is { } id && known.Contains(id) ? id : null;

        Groups.Clear();
        DoneGroups.Clear();
        Projects.Clear();
        for (var index = 0; index < areas.Count; index++)
        {
            var area = areas[index];
            var members = cards
                .Where(c => AreaOf(c) == area.Id && c.Project.Status != ProjectStatus.Done)
                .OrderBy(c => c.Project.Status)
                .ToList();
            Groups.Add(new ProjectGroupViewModel(
                this, area, members, canMoveUp: index > 0, canMoveDown: index < areas.Count - 1));
        }

        var loose = cards
            .Where(c => AreaOf(c) is null && c.Project.Status != ProjectStatus.Done)
            .OrderBy(c => c.Project.Status)
            .ToList();
        if (loose.Count > 0)
        {
            Groups.Add(new ProjectGroupViewModel(this, area: null, loose, canMoveUp: false, canMoveDown: false));
        }

        foreach (var area in areas.Select(a => (Area?)a).Append(null))
        {
            var done = cards.Where(c => AreaOf(c) == area?.Id && c.Project.Status == ProjectStatus.Done).ToList();
            if (done.Count > 0)
            {
                DoneGroups.Add(new ProjectGroupViewModel(
                    this, area, done, canMoveUp: false, canMoveDown: false, inDoneRow: true));
            }
        }

        foreach (var card in Groups.Concat(DoneGroups).SelectMany(g => g.Cards))
        {
            Projects.Add(card);
        }

        DoneCount = DoneGroups.Sum(g => g.Cards.Count);
        ReloadAreaOptions(areas);

        OnPropertyChanged(nameof(HasProjects));
        OnPropertyChanged(nameof(DoneCount));
        OnPropertyChanged(nameof(HasDone));
        OnPropertyChanged(nameof(DoneRowText));
        OnPropertyChanged(nameof(ShowDoneProjects));
    }

    /// <summary>Rebuilds the Area field's choices, keeping the one chosen when it still exists.</summary>
    private void ReloadAreaOptions(IReadOnlyList<Area> areas)
    {
        var chosen = NewProjectArea;
        NewProjectAreaOptions.Clear();
        NewProjectAreaOptions.Add(AreaOptionViewModel.NoArea(isCurrent: false));
        foreach (var area in areas)
        {
            NewProjectAreaOptions.Add(AreaOptionViewModel.For(area, isCurrent: false));
        }

        NewProjectAreaOptions.Add(AreaOptionViewModel.NewArea());
        NewProjectArea = NewProjectAreaOptions.FirstOrDefault(o => chosen is not null && o.Matches(chosen))
            ?? NewProjectAreaOptions[0];
    }

    /// <summary>
    /// Returns true when created (the view closes its flyout). A refused area name (the
    /// DomainException's own sentence) creates nothing.
    /// </summary>
    public bool TryCreateProject()
    {
        if (string.IsNullOrWhiteSpace(NewProjectName))
        {
            return false;
        }

        // One unit each way: the project is written with its area, and with New area… the area
        // and the project are written together, so a failure leaves nothing and a retry
        // cannot make a second area or a second project. One announcement on success, which
        // rebuilds this index through RefreshActive.
        var choice = NewProjectArea;
        ProjectId? createdId = null;
        if (!TryMutate(
                () => createdId = (choice switch
                {
                    { IsNewArea: true } => _service.CreateProjectInNewArea(NewProjectName, NewProjectAreaName),
                    _ => _service.CreateProject(NewProjectName, choice?.AreaId),
                }).Id,
                refresh: NotifyTasksMutated))
        {
            // A refused name or a folder that could not be claimed: the typed text
            // stays, the same as a refused File or group title elsewhere on this surface.
            return false;
        }

        NewProjectName = string.Empty;
        NewProjectAreaName = string.Empty;
        NewProjectArea = NewProjectAreaOptions.FirstOrDefault();
        if (createdId is { } id)
        {
            OpenProject(id);
        }

        return true;
    }

    /// <summary>
    /// Opens the project's page. Returns false when it did not: leaving the open page keeps what
    /// its Writing editor holds (E3), and a save that fails stays on the page with its notice and
    /// the typed text; a project that is gone opens nothing.
    /// </summary>
    public bool OpenProject(ProjectId id) => OpenProject(id, askToLeave: true);

    /// <summary>
    /// Opens the project's page. With <paramref name="askToLeave"/>, a page whose Writing save keeps
    /// failing asks before its edits are dropped (F3); without it (a citation, the Desk's Open in
    /// Projects, which open more than the page) a failed save only refuses.
    /// </summary>
    internal bool OpenProject(ProjectId id, bool askToLeave)
    {
        if (Detail is { } leaving
            && !(askToLeave ? leaving.LeaveOrAsk(() => OpenProject(id)) : leaving.SaveBeforeLeaving()))
        {
            return false;
        }

        if (_projects.GetById(id) is not { } project)
        {
            return false;
        }

        Detail = new ProjectDetailViewModel(
            this, project, _service, _files, _calendar, _clock, _notices, _drive, _sections);
        return true;
    }

    /// <summary>
    /// The sentence a removal's confirmation appends when the card is a Writing section's Note
    /// (the first such section in display order), with its leading space; empty for any other card.
    /// </summary>
    internal string WritingNoteWarning(ProjectId projectId, ResourceId cardId)
        => _sections.GetSections(projectId)
            .FirstOrDefault(s => s.Kind == SectionKind.Writing && s.NoteResourceId == cardId) is { } section
            ? $" It's the note for the '{section.Title}' section, which will be empty."
            : string.Empty;

    public void OpenFile(ProjectFileId id)
    {
        if (_files.GetById(id) is { } file && Detail is { } detail)
        {
            FileDetail = new FileDetailViewModel(
                this, detail.Project, file, _service, _opener, _ai, _drive.Sync, _clock, _drive.FolderSync);
            if (file.IsLinked)
            {
                // Not awaited: the File opens on its last good list and the sync fills it in.
                // SyncOnOpenAsync catches everything it meets, so nothing is lost here.
                _ = FileDetail.SyncOnOpenAsync();
            }
        }
    }

    /// <summary>
    /// A Writing section's reader: the Note's File's reading surface, selected at the Note, for
    /// the project page's center rather than Frame 06 (it never becomes <see cref="FileDetail"/>).
    /// Null when the Note or its File is gone.
    /// </summary>
    internal FileDetailViewModel? NoteReaderFor(Project project, ResourceId noteId)
    {
        if (_resources.GetById(noteId) is not { } note || _files.GetById(note.FileId) is not { } file)
        {
            return null;
        }

        var reader = new FileDetailViewModel(
            this, project, file, _service, _opener, _ai, _drive.Sync, _clock, _drive.FolderSync);
        reader.SelectResource(noteId);
        return reader;
    }

    /// <summary>
    /// Opens a Board card: its File's reading surface (Frame 06), selected at the card. The
    /// project detail stays as it was underneath, so Back finds the Board's chip, query and
    /// scroll where they were.
    /// </summary>
    internal void OpenResource(ProjectFileId fileId, ResourceId resourceId)
    {
        OpenFile(fileId);
        FileDetail?.SelectResource(resourceId);
    }

    /// <summary>The File each project's Board last added to, for this app session only.</summary>
    private readonly Dictionary<ProjectId, ProjectFileId> _lastAddFiles = [];

    /// <summary>The File the Board's Add last went to in this project, this session; null if none.</summary>
    internal ProjectFileId? LastAddFile(ProjectId projectId)
        => _lastAddFiles.TryGetValue(projectId, out var fileId) ? fileId : null;

    internal void RememberAddFile(ProjectId projectId, ProjectFileId fileId) => _lastAddFiles[projectId] = fileId;

    // ---- moving a File into another project: the Board's chip and Frame 06's header ----------

    /// <summary>What a move menu says when the projects could not be read.</summary>
    public const string ProjectsUnreadableText = "Couldn't read your projects.";

    /// <summary>The confirmation card's button for a File move.</summary>
    public const string MoveConfirmLabel = "Move";

    /// <summary>
    /// Every project a move may go to, by area in the index's order with No area last, each
    /// group under its mono heading and the groups a separator apart. Never
    /// <paramref name="exclude"/> (the project the File or cards are in), and never a Done one.
    /// Within a group, Active before Paused, each in the order they were made. A failed read is
    /// said in the notice bar and offers nothing.
    /// </summary>
    internal IReadOnlyList<BoardMoveTargetViewModel> ProjectPicker(
        ProjectId exclude, Func<Project, BoardMoveTargetViewModel> entryFor)
    {
        var entries = new List<BoardMoveTargetViewModel>();
        var read = TryRead(
            () =>
            {
                var areas = _service.GetAreas();
                var known = areas.Select(area => area.Id).ToHashSet();
                var candidates = _service.GetProjects()
                    .Where(project => project.Id != exclude && project.Status != ProjectStatus.Done)
                    .ToList();

                // A project whose area is gone from the list (deleted elsewhere since) reads as No area.
                AreaId? AreaOf(Project project)
                    => project.AreaId is { } id && known.Contains(id) ? id : null;

                foreach (var area in areas.Select(a => (Area?)a).Append(null))
                {
                    var members = candidates
                        .Where(project => AreaOf(project) == area?.Id)
                        .OrderBy(project => project.Status)
                        .ToList();
                    if (members.Count == 0)
                    {
                        continue;
                    }

                    if (entries.Count > 0)
                    {
                        entries.Add(BoardMoveTargetViewModel.Separator());
                    }

                    var heading = area?.Name ?? ProjectGroupViewModel.NoAreaTitle;
                    entries.Add(BoardMoveTargetViewModel.Heading(
                        heading.ToUpper(System.Globalization.CultureInfo.CurrentCulture)));
                    entries.AddRange(members.Select(entryFor));
                }
            },
            ProjectsUnreadableText);
        return read ? entries : [];
    }

    /// <summary><c>PAUSED</c> on a Paused project in a picker, as on its index card.</summary>
    internal static string TagFor(Project project)
        => project.Status == ProjectStatus.Paused ? BoardMoveTargetViewModel.PausedTag : string.Empty;

    /// <summary>
    /// Move File to…'s entries, wherever it is offered: every other project, by area, Paused
    /// ones tagged; never the File's own project, never a Done one. Choosing one calls
    /// <paramref name="choose"/>, which asks on its own surface's confirmation card.
    /// </summary>
    internal IReadOnlyList<BoardMoveTargetViewModel> MoveFileTargets(
        ProjectFileId fileId, ProjectId ownProject, string title, Action<Project> choose)
        => ProjectPicker(ownProject, project => BoardMoveTargetViewModel.Target(
            project.Name,
            $"Move File {title} to {project.Name}",
            () => choose(project),
            TagFor(project)));

    /// <summary>Move File to… may be chosen when there is somewhere to go and the File is not syncing.</summary>
    internal bool CanMoveFile(ProjectFileId fileId, LinkedSourceKind? kind, int targets)
        => targets > 0 && !IsFileSyncing(fileId, kind);

    /// <summary>
    /// The Copy table's confirmation for a File move, with its attachments line when any of the
    /// File's cards are attached to items in its project. Null when that count could not be read:
    /// the notice says so, and nothing is asked.
    /// </summary>
    internal ConfirmationPrompt? MoveFilePrompt(ProjectFileId fileId, string title, Project target)
    {
        var attached = 0;
        string? source = null;
        if (!TryRead(
                () =>
                {
                    attached = _sections.CountAttachedCards(fileId);
                    source = _files.GetById(fileId) is { } file ? _projects.GetById(file.ProjectId)?.Name : null;
                },
                "Couldn't read that File."))
        {
            return null;
        }

        var message = $"Move \"{title}\" to {target.Name}? Its documents move with it.";
        return new(
            attached > 0 && source is not null ? $"{message} {AttachmentsText(attached, source)}" : message,
            MoveConfirmLabel,
            IsTaskDeletion: false);
    }

    /// <summary>The Copy table's attachments line for a File move: singular for one card.</summary>
    internal static string AttachmentsText(int cards, string project)
        => cards == 1
            ? $"1 card attached to items in {project} will be detached."
            : string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{cards} cards attached to items in {project} will be detached.");

    /// <summary>
    /// A card move's tail when cards left their project and were detached from its items. Not in
    /// the Copy table: listed for the owner's approval with Slice D.
    /// </summary>
    internal static string DetachedText(int cards, string project)
        => cards == 1
            ? $"1 card was detached from items in {project}."
            : string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{cards} cards were detached from items in {project}.");

    /// <summary>The Copy table's tail for documents that could not move yet.</summary>
    internal static string WaitingText(int waiting)
        => waiting == 1
            ? "1 document is in use and will move the next time BeBoosted starts."
            : string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{waiting} documents are in use and will move the next time BeBoosted starts.");

    /// <summary>
    /// Moves a File into another project. A refusal is said in the domain's words and changes
    /// nothing on screen. On success (guarded apart from the move, see <see cref="GuardedViewModelBase.AfterSave"/>),
    /// <paramref name="leaving"/> runs first (Frame 06 closes
    /// itself onto the source project's Board), then the one announcement, whose refresh
    /// rebuilds the Board once; then the notice: done, or how many documents are waiting.
    /// </summary>
    internal bool MoveFile(ProjectFileId fileId, string title, Project target, Action? leaving = null)
    {
        var waiting = 0;
        if (!TryMutate(() => waiting = _service.MoveFile(fileId, target.Id).Waiting))
        {
            return false;
        }

        // Guarded on its own: the File has moved, so a refresh that fails is said as the guard
        // says it (saved, view not updated), never thrown at the confirm that asked for it.
        AfterSave(() =>
        {
            leaving?.Invoke();
            NotifyTasksMutated();
            var done = $"Moved \"{title}\" to {target.Name}.";
            _notices.Report(waiting > 0 ? $"{done} {WaitingText(waiting)}" : done);
        });
        return true;
    }

    /// <summary>
    /// Closes the open File without refreshing what is under it, for a caller that announces
    /// next: the announcement's refresh rebuilds the project page once.
    /// </summary>
    internal void LeaveFile() => FileDetail = null;

    /// <summary>
    /// Whether a linked File's sync is running now, whoever started it: the same state the open
    /// File's status line reads for "Syncing…". An ordinary File never syncs.
    /// </summary>
    internal bool IsFileSyncing(ProjectFileId fileId, LinkedSourceKind? kind) => kind switch
    {
        LinkedSourceKind.Drive => _drive.Sync.IsSyncing(fileId),
        LinkedSourceKind.Folder => _drive.FolderSync.IsSyncing(fileId),
        _ => false,
    };

    /// <summary>
    /// A Board card's Open source, through the one opener: a resource that may only be shown in
    /// its folder (a mirrored item whose type is never opened) is shown there instead.
    /// </summary>
    internal OpenResult OpenSource(Resource resource)
    {
        var opener = new ResourceOpener(_opener);
        var result = opener.Open(resource, null);
        return result.Outcome == OpenOutcome.Refused ? opener.Reveal(resource, null) : result;
    }

    /// <summary>How long the Board's search waits after the last key.</summary>
    public static readonly TimeSpan BoardSearchDebounce = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// The Board's search pause, handed to each project the page opens. Tests swap in a wait
    /// they release by hand, so no test sleeps.
    /// </summary>
    internal Func<CancellationToken, Task> BoardSearchDelay { get; set; }
        = token => Task.Delay(BoardSearchDebounce, token);

    /// <summary>
    /// The shell has brought this section back on screen. The open File survives a visit to
    /// another section, and Settings may have connected or disconnected Drive meanwhile, so
    /// a linked File asks for its sync on open again (Ruling 18): throttled as usual, but a
    /// changed connection is told at once.
    /// </summary>
    public void OnShown()
    {
        if (FileDetail is { IsLinked: true } file)
        {
            // Not awaited, like OpenFile's: SyncOnOpenAsync catches everything it meets.
            _ = file.SyncOnOpenAsync();
        }
    }

    /// <summary>
    /// The shell is about to take this section off screen (the counterpart of <see cref="OnShown"/>): a
    /// Writing section's editor on the open project page saves what was typed in it (E3).
    /// Returns false when that save failed; the notice says why.
    /// </summary>
    public bool OnLeft() => Detail?.SaveBeforeLeaving() ?? true;

    /// <summary>
    /// The rail is taking the person off Projects: as <see cref="OnLeft"/>, except that a save that
    /// keeps failing asks before the edits are dropped, and Leave runs <paramref name="leave"/> (F3).
    /// </summary>
    internal bool LeaveOrAsk(Action leave) => Detail?.LeaveOrAsk(leave) ?? true;

    [RelayCommand]
    internal void CloseFile()
    {
        FileDetail = null;
        Detail?.Refresh();
    }

    /// <summary>
    /// Closes whatever detail is open without touching the card list. Callers that go on
    /// to announce a mutation want this one: the announcement comes back through
    /// <see cref="RefreshActive"/>, which rebuilds the list itself, and closing first is
    /// what keeps that refresh off a project that has just been deleted.
    /// </summary>
    internal void ClearDetail()
    {
        FileDetail = null;
        Detail = null;
    }

    /// <summary>
    /// The back button. Nothing announces behind it, so this is the one path that has to
    /// rebuild the list itself — the counts on the cards may have moved while the detail
    /// was open.
    /// </summary>
    [RelayCommand]
    internal void CloseDetail()
    {
        if (Detail is { } leaving && !leaving.LeaveOrAsk(CloseDetail))
        {
            return;
        }

        ClearDetail();
        ReloadList();
    }

    /// <summary>Refreshes whichever surface is visible (called when tasks/blocks change).</summary>
    public void RefreshActive()
    {
        if (FileDetail is not null)
        {
            FileDetail.Refresh();
        }
        else if (Detail is not null)
        {
            Detail.Refresh();
        }

        // The cards hold their own Project snapshots and their own counts, so they go
        // stale behind whichever surface is open — including a File detail, which is two
        // levels down and used to leave them untouched. Reloading here rather than at each
        // mutation site keeps it to exactly one rebuild per announcement.
        ReloadList();
    }

    /// <summary>
    /// Immutable, so it belongs to no thread: a <c>SolidColorBrush</c> is an AvaloniaObject
    /// and gives whatever thread makes it a dispatcher, which view models made off the UI
    /// thread (every plain test) must not do.
    /// </summary>
    public static IBrush BrushFor(string hexColor) => new ImmutableSolidColorBrush(Color.Parse(hexColor));
}

public sealed partial class ProjectCardViewModel(
    ProjectsViewModel owner, Project project, int openTaskCount, int fileCount, DateOnly today) : ViewModelBase
{
    public Project Project { get; } = project;

    public string Name => Project.Name;

    public IBrush AccentBrush => ProjectsViewModel.BrushFor(Project.AccentColor);

    /// <summary>Paused projects sit after the Active ones, drawn at reduced opacity and tagged.</summary>
    public bool IsPaused => Project.Status == ProjectStatus.Paused;

    /// <summary>Paused and Done cards both recede; only Paused carries the tag.</summary>
    public bool IsDimmed => Project.Status != ProjectStatus.Active;

    public bool HasTargetDate => Project.TargetDate is not null;

    /// <summary>The target date in mono when set: <c>TARGET DEC 12</c>.</summary>
    public string? TargetDateText
        => Project.TargetDate is { } date ? $"TARGET {ProjectsViewModel.FormatTargetDate(date, today)}" : null;

    public string MetaText
    {
        get
        {
            var tasks = $"{openTaskCount} open task{(openTaskCount == 1 ? string.Empty : "s")}";
            var files = $"{fileCount} File{(fileCount == 1 ? string.Empty : "s")}";
            return $"{tasks} · {files}";
        }
    }

    [RelayCommand]
    private void Open() => owner.OpenProject(Project.Id);
}

/// <summary>
/// One group on the index: an area, or "No area". The header is mono uppercase with a count;
/// an area's header carries a context menu (Rename, Move up, Move down, Delete). "No area" is not
/// an area and has none.
/// </summary>
public sealed partial class ProjectGroupViewModel(
    ProjectsViewModel owner,
    Area? area,
    IReadOnlyList<ProjectCardViewModel> cards,
    bool canMoveUp,
    bool canMoveDown,
    bool inDoneRow = false) : ViewModelBase
{
    /// <summary>The group with no area, as the Copy table words it.</summary>
    public const string NoAreaTitle = "No area";

    public AreaId? AreaId => area?.Id;

    /// <summary>Whether this is an area (with a menu) rather than "No area".</summary>
    public bool IsArea => area is not null;

    /// <summary>Only an area's own group offers its menu; the Done row's copy of it does not.</summary>
    public bool HasMenu => area is not null && !inDoneRow;

    public string Title => area?.Name ?? NoAreaTitle;

    /// <summary>The header shows the title in mono uppercase: <c>SCHOOL</c>.</summary>
    public string HeaderText => Title.ToUpper(System.Globalization.CultureInfo.CurrentCulture);

    public IReadOnlyList<ProjectCardViewModel> Cards { get; } = cards;

    public bool HasCards => Cards.Count > 0;

    public string CountText => Cards.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);

    public string AccessibleName => $"{Title}, {Cards.Count} project{(Cards.Count == 1 ? string.Empty : "s")}";

    public bool CanMoveUp { get; } = canMoveUp;

    public bool CanMoveDown { get; } = canMoveDown;

    /// <summary>True while the header shows its rename field in place of the title.</summary>
    [ObservableProperty]
    public partial bool IsRenaming { get; private set; }

    [ObservableProperty]
    public partial string RenameName { get; set; } = string.Empty;

    /// <summary>Seeds the field with the current name and shows it.</summary>
    [RelayCommand]
    private void BeginRename()
    {
        if (area is null)
        {
            return;
        }

        RenameName = area.Name;
        IsRenaming = true;
    }

    [RelayCommand]
    private void CancelRename() => IsRenaming = false;

    [RelayCommand]
    private void CommitRename() => TryCommitRename();

    /// <summary>
    /// Saves the name. A blank one is refused by the area itself, and its sentence reaches the
    /// notice bar unchanged; the field stays open with what was typed.
    /// </summary>
    public bool TryCommitRename()
    {
        if (area is null || !owner.TryRenameArea(area.Id, RenameName))
        {
            return false;
        }

        IsRenaming = false;
        return true;
    }

    [RelayCommand]
    private void MoveUp()
    {
        if (area is not null)
        {
            owner.MoveAreaUp(area.Id);
        }
    }

    [RelayCommand]
    private void MoveDown()
    {
        if (area is not null)
        {
            owner.MoveAreaDown(area.Id);
        }
    }

    [RelayCommand]
    private void RequestDelete()
    {
        if (area is not null)
        {
            owner.RequestDeleteArea(area.Id, area.Name);
        }
    }
}

/// <summary>
/// One choice where a project's area is picked: an area, "No area", or "New area…", which asks
/// for a name and creates the area.
/// </summary>
public sealed class AreaOptionViewModel
{
    /// <summary>The choice that creates an area.</summary>
    public const string NewAreaLabel = "New area…";

    private AreaOptionViewModel(AreaId? areaId, string name, bool isNewArea, bool isCurrent)
    {
        AreaId = areaId;
        Name = name;
        IsNewArea = isNewArea;
        IsCurrent = isCurrent;
    }

    public AreaId? AreaId { get; }

    public string Name { get; }

    public bool IsNewArea { get; }

    /// <summary>The project's area now, ticked in the header's list.</summary>
    public bool IsCurrent { get; }

    public string AccessibleName => $"Move to area {Name}";

    public static AreaOptionViewModel For(Area area, bool isCurrent) => new(area.Id, area.Name, false, isCurrent);

    public static AreaOptionViewModel NoArea(bool isCurrent) => new(null, ProjectGroupViewModel.NoAreaTitle, false, isCurrent);

    public static AreaOptionViewModel NewArea() => new(null, NewAreaLabel, true, false);

    /// <summary>The same choice across a rebuild of the list.</summary>
    public bool Matches(AreaOptionViewModel other) => other.IsNewArea == IsNewArea && other.AreaId == AreaId;

    public override string ToString() => Name;
}

/// <summary>One entry of the header's status menu: <c>Active</c> · <c>Paused</c> · <c>Done</c>.</summary>
public sealed class ProjectStatusOptionViewModel(ProjectStatus status, bool isCurrent)
{
    public ProjectStatus Status { get; } = status;

    public string Label => LabelFor(Status);

    public bool IsCurrent { get; } = isCurrent;

    public string AccessibleName => $"Set status {Label}";

    /// <summary>The Copy table's words for each status.</summary>
    public static string LabelFor(ProjectStatus status) => status switch
    {
        ProjectStatus.Paused => "Paused",
        ProjectStatus.Done => "Done",
        _ => "Active",
    };
}
