using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Platform;
using BeBoosted.Desktop.Services;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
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
        DriveServices drive)
        : base(notices)
    {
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
            || _files.GetById(resource.FileId) is not { } file)
        {
            return;
        }

        OpenProject(file.ProjectId);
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

    public ObservableCollection<ProjectCardViewModel> Projects { get; } = [];

    public bool HasProjects => Projects.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListVisible))]
    [NotifyPropertyChangedFor(nameof(IsDetailVisible))]
    public partial ProjectDetailViewModel? Detail { get; private set; }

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

    public void ReloadList()
    {
        Projects.Clear();
        foreach (var project in _projects.GetAll())
        {
            var (open, _) = _service.GetProjectTasks(project.Id);
            var fileCount = _files.GetForProject(project.Id).Count;
            Projects.Add(new ProjectCardViewModel(this, project, open.Count, fileCount));
        }

        OnPropertyChanged(nameof(HasProjects));
    }

    /// <summary>Returns true when created (the view closes its flyout).</summary>
    public bool TryCreateProject()
    {
        if (string.IsNullOrWhiteSpace(NewProjectName))
        {
            return false;
        }

        ProjectId? createdId = null;
        if (!TryMutate(() => createdId = _service.CreateProject(NewProjectName).Id, refresh: ReloadList))
        {
            // A refused name or a folder that could not be claimed: the typed text
            // stays, the same as a refused File or group title elsewhere on this surface.
            return false;
        }

        NewProjectName = string.Empty;
        OpenProject(createdId!.Value);
        return true;
    }

    public void OpenProject(ProjectId id)
    {
        if (_projects.GetById(id) is { } project)
        {
            Detail = new ProjectDetailViewModel(
                this, project, _service, _files, _calendar, _clock, _notices, _drive);
        }
    }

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
    ProjectsViewModel owner, Project project, int openTaskCount, int fileCount) : ViewModelBase
{
    public Project Project { get; } = project;

    public string Name => Project.Name;

    public IBrush AccentBrush => ProjectsViewModel.BrushFor(Project.AccentColor);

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
