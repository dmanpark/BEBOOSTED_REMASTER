using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using BeBoosted.Application.Drive;
using BeBoosted.Application.Linked;
using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Platform;
using BeBoosted.Domain.Projects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Serilog;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>Frame 06: an open File — flat resource list with a preview/reading pane.</summary>
public sealed partial class FileDetailViewModel : ViewModelBase
{
    private readonly ProjectsViewModel _owner;
    private readonly ProjectService _service;
    private readonly IFileRevealService _opener;
    private readonly Application.Ai.AiService _ai;
    private readonly DriveSyncService? _driveSync;
    private readonly FolderSyncService? _folderSync;
    private readonly Application.Abstractions.IClock? _clock;

    /// <summary>The last sync this view model started; a request while it runs joins it.</summary>
    private Task? _sync;

    public FileDetailViewModel(
        ProjectsViewModel owner,
        Project project,
        ProjectFile file,
        ProjectService service,
        IFileRevealService opener,
        Application.Ai.AiService ai,
        DriveSyncService? driveSync = null,
        Application.Abstractions.IClock? clock = null,
        FolderSyncService? folderSync = null)
    {
        _owner = owner;
        _service = service;
        _opener = opener;
        _ai = ai;
        _driveSync = driveSync;
        _folderSync = folderSync;
        _clock = clock;
        Project = project;
        File = file;
        Refresh();
        DriveStatus = ComputeDriveStatus();

        // The header's button reads whether it may be pressed now; its menu reads again on opening.
        PrepareMoveMenu();
    }

    /// <summary>
    /// True while <see cref="Refresh"/> is swapping the three collections. Replacing a
    /// collection makes the ListBox bound to it clear and rewrite its own SelectedItem, so a
    /// burst of selection callbacks arrives mid-rebuild describing lists that are
    /// momentarily half-built. The selection restored at the end of the refresh is the only
    /// one that means anything, so <see cref="SelectResource"/> — the one path every list
    /// writes through — ignores them until then.
    /// </summary>
    private bool _refreshingGroups;

    /// <summary>
    /// Selects a resource by id — the search/citation path, which may land on a row inside
    /// a collapsed group. Opening that group is part of the job: a reading pane showing a
    /// row the user cannot see in any list is worse than not navigating at all.
    /// </summary>
    public void SelectResource(Domain.ResourceId resourceId)
    {
        if (_refreshingGroups)
        {
            return;
        }

        if (Resources.FirstOrDefault(r => r.Resource.Id == resourceId) is not { } row)
        {
            return;
        }

        SelectAndReveal(row);
    }

    /// <summary>
    /// Selects a row and opens whatever group holds it, so the reading pane never shows a
    /// row no list is displaying. Every selection the user did not make by clicking a
    /// visible row goes through here — search navigation, a move, and the fallback a
    /// refresh lands on when the previous selection is gone.
    ///
    /// Deliberately not used when a refresh restores a selection that survived it:
    /// collapsing a group whose member is selected is a legitimate thing to do, and
    /// re-opening it on the next refresh would undo the user's own collapse.
    /// </summary>
    private void SelectAndReveal(ResourceRowViewModel row)
    {
        foreach (var group in Groups)
        {
            if (group.Resources.Contains(row))
            {
                group.IsExpanded = true;
            }
        }

        Selected = row;
    }

    public Project Project { get; }

    public ProjectFile File { get; private set; }

    public string Title => File.Title;

    public string? Description => File.Description;

    public string TabLabel => $"FILE · {Project.Name.ToUpperInvariant()}";

    public IBrush AccentBrush => ProjectsViewModel.BrushFor(Project.AccentColor);

    /// <summary>True when this File mirrors a Google Drive folder.</summary>
    public bool IsLinked => File.IsLinked;

    /// <summary>
    /// False for a linked File, whose contents belong to Drive: every add, group, move,
    /// rename and remove affordance is hidden, here and on each group and row. The File
    /// itself can still be renamed and deleted — that title and that copy are BeBoosted's.
    /// </summary>
    public bool IsEditable => !IsLinked;

    /// <summary>DRIVE or FOLDER beside the title; empty for an ordinary File.</summary>
    public string LinkBadge => LinkedFileText.Badge(File.LinkKind);

    public string LinkBadgeName => LinkedFileText.BadgeName(File.LinkKind);

    public string SyncNowName => LinkedFileText.SyncNowName(File.LinkKind);

    /// <summary>
    /// The line under "Nothing collected yet." An ordinary File points at the actions above;
    /// a linked File has none, so it says either that nothing has synced yet or that the
    /// folder really is empty.
    /// </summary>
    public string EmptyStateHint => File.Link switch
    {
        null => "Add documents, links, notes, or images with the actions above.",
        { Kind: LinkedSourceKind.Folder, LastSyncedAt: null } => "What's in the folder appears here after a sync.",
        { Kind: LinkedSourceKind.Folder } => "This folder is empty.",
        { LastSyncedAt: null } => "What's in the Drive folder appears here after a sync.",
        _ => "This Drive folder is empty.",
    };

    /// <summary>
    /// The linked File's status line ("Syncing…", "Synced 3 min ago", or the current
    /// problem); empty for an ordinary File. Kept apart from <see cref="GroupNotice"/>, which
    /// <see cref="Refresh"/> clears: this one describes the last sync, not the last edit.
    /// </summary>
    [ObservableProperty]
    public partial string DriveStatus { get; private set; } = string.Empty;

    /// <summary>
    /// True while a sync this view model started is running. The status line and Sync now
    /// also honour a sync of this File that another screen started (see
    /// <see cref="IsFileSyncing"/>).
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SyncNowCommand))]
    public partial bool IsSyncing { get; private set; }

    /// <summary>
    /// This File is syncing, whoever started it. Leaving a linked File and coming back while
    /// its sync runs opens a new view model whose own request is refused as already running;
    /// it still has to say "Syncing…" and hold Sync now back until that sync lands.
    /// </summary>
    private bool IsFileSyncing => IsSyncing || File.LinkKind switch
    {
        LinkedSourceKind.Drive => _driveSync?.IsSyncing(File.Id) ?? false,
        LinkedSourceKind.Folder => _folderSync?.IsSyncing(File.Id) ?? false,
        _ => false,
    };

    /// <summary>The sync this File's kind runs through, or null when this screen was given none.</summary>
    private Func<Domain.ProjectFileId, bool, CancellationToken, Task<DriveSyncOutcome>>? SyncForKind()
        => File.LinkKind switch
        {
            LinkedSourceKind.Drive when _driveSync is { } drive => drive.SyncAsync,
            LinkedSourceKind.Folder when _folderSync is { } folder => folder.SyncAsync,
            _ => null,
        };

    /// <summary>
    /// The sync opening a linked File starts: non-forced, so the open throttle applies.
    /// Never throws — <see cref="ProjectsViewModel.OpenFile"/> starts it without awaiting.
    /// While a sync this view model started is still running, returns that one instead.
    /// </summary>
    public Task SyncOnOpenAsync() => StartSync(force: false);

    /// <summary>Sync now ignores the open throttle.</summary>
    [RelayCommand(CanExecute = nameof(CanSyncNow))]
    private Task SyncNowAsync() => StartSync(force: true);

    private bool CanSyncNow() => SyncForKind() is not null && !IsFileSyncing;

    private Task StartSync(bool force)
    {
        if (SyncForKind() is not { } sync)
        {
            return Task.CompletedTask;
        }

        // Joined by completion, not by a field the sync clears on its way out: a sync that
        // finishes synchronously would clear it before it had ever been assigned.
        if (_sync is { IsCompleted: false } running)
        {
            return running;
        }

        _sync = SyncAsync(sync, force);
        return _sync;
    }

    /// <summary>
    /// Runs one sync and shows how it went. The service records an ordinary failure on the
    /// File itself, so the status line reads it back from the reloaded File. Anything the
    /// service throws instead is unexpected: it is logged and named calmly, never raised,
    /// because the open path does not await this.
    ///
    /// Navigating away does not cancel the sync, and its result still lands in the library.
    /// The screen that hears about it is whichever one now shows this File (Ruling 15):
    /// this view model if it is still open, or a newer one the user opened on the same File
    /// while the sync ran. A screen showing a different File is never touched, and neither
    /// is one the user has left. A File deleted or relinked meanwhile (FileGone) is not
    /// reloaded — the owner's own refresh deals with a File that has gone.
    /// </summary>
    private async Task SyncAsync(
        Func<Domain.ProjectFileId, bool, CancellationToken, Task<DriveSyncOutcome>> sync, bool force)
    {
        var fileId = File.Id;
        var kind = File.LinkKind;
        IsSyncing = true;
        DriveStatus = ComputeDriveStatus();
        DriveSyncOutcome? outcome = null;
        string? unexpected = null;
        try
        {
            outcome = await sync(fileId, force, CancellationToken.None);
        }
        catch (Exception error)
        {
            Log.Error(error, kind == LinkedSourceKind.Folder
                ? "A folder sync of a linked File failed unexpectedly"
                : "A Google Drive sync of a linked File failed unexpectedly");
            unexpected = "Sync failed unexpectedly — details are in the log.";
        }
        finally
        {
            IsSyncing = false;
        }

        var reload = outcome is { } landed && landed != DriveSyncOutcome.FileGone;
        var current = _owner.FileDetail;

        // A newer screen on the same File that is running a sync of its own is left to it:
        // that sync's result is the newer one and will arrive the same way.
        if (current is not null && !ReferenceEquals(current, this)
            && current.File.Id == fileId && !current.IsSyncing)
        {
            current.ShowSyncResult(reload, unexpected);
        }

        ShowSyncResult(reload && ReferenceEquals(current, this), unexpected);
    }

    /// <summary>
    /// Brings this screen up to date with a sync of its File that has just ended: the File
    /// and its list reloaded when the sync left something to read, and the status line and
    /// Sync now re-read. Never throws — a failed reload is logged, and a failed rebuild
    /// leaves the previous list with <see cref="RefreshOrNotice"/>'s notice.
    /// </summary>
    private void ShowSyncResult(bool reload, string? unexpected)
    {
        if (reload)
        {
            try
            {
                File = _service.GetFile(File.Id) ?? File;
                OnPropertyChanged(nameof(Title));
                OnPropertyChanged(nameof(Description));
            }
            catch (Exception error)
            {
                Log.Error(error, "A linked File could not be reloaded after its sync");
            }

            RefreshOrNotice();
        }

        DriveStatus = unexpected ?? ComputeDriveStatus();
        SyncNowCommand.NotifyCanExecuteChanged();
    }

    private string ComputeDriveStatus() => (File.Drive, File.Folder) switch
    {
        ({ } drive, _) => DriveStatusText.For(drive, IsFileSyncing, _clock?.Now ?? DateTimeOffset.Now),
        (_, { } folder) => DriveStatusText.For(folder, IsFileSyncing, _clock?.Now ?? DateTimeOffset.Now),
        _ => string.Empty,
    };

    /// <summary>
    /// Every resource in this File, grouped or not — the canonical index. The count, the
    /// deletion prompt and selection by id all read it, and <see cref="Groups"/> and
    /// <see cref="LooseResources"/> project the very same row instances out of it.
    /// </summary>
    public ObservableCollection<ResourceRowViewModel> Resources { get; } = [];

    public ObservableCollection<ResourceGroupViewModel> Groups { get; } = [];

    /// <summary>The rows no group holds. Shares its instances with <see cref="Resources"/>.</summary>
    public ObservableCollection<ResourceRowViewModel> LooseResources { get; } = [];

    public bool HasResources => Resources.Count > 0;

    public bool HasGroups => Groups.Count != 0;

    public bool HasLooseResources => LooseResources.Count != 0;

    public bool ShowEmptyState => !HasGroups && !HasResources;

    public bool ShowLooseHeader => HasGroups && HasLooseResources;

    // New-group flyout
    [ObservableProperty]
    public partial string NewGroupTitle { get; set; } = string.Empty;

    /// <summary>
    /// What went wrong with the last list action — a group mutation, or a resource add,
    /// rename or delete; null when it went cleanly. Cleared by <see cref="Refresh"/>, so it
    /// describes the list currently on screen rather than hanging over one that a later
    /// action has since rebuilt. Import keeps its own per-file notice.
    /// </summary>
    [ObservableProperty]
    public partial string? GroupNotice { get; private set; }

    /// <summary>
    /// The presentation boundary for every mutation on this surface — group actions and
    /// resource adds, renames and deletes alike. A throw from the mutation is a failure and
    /// is reported as one: the notice says why, the collections are left exactly as they
    /// were, and nothing is rebuilt around a change that did not land.
    ///
    /// A throw from the refresh *behind* a mutation is a different thing and is not allowed
    /// to look like the same thing. The write has already committed, so reporting failure
    /// would be a lie and letting it escape would crash the [RelayCommand] or click handler
    /// that got here — the user seeing an error dialog for an operation that succeeded.
    /// Refresh is all-or-nothing, so what is left is the previous list, correct as of a
    /// moment ago, with a notice saying it is stale.
    /// </summary>
    private bool TryListMutation(Action mutation)
    {
        GroupNotice = null;
        try
        {
            mutation();
        }
        catch (Exception error)
        {
            Log.Error(error, "A guarded File-surface mutation failed");
            GroupNotice = NoticeFor(error);
            return false;
        }

        RefreshOrNotice();
        return true;
    }

    /// <summary>
    /// What the user reads when a mutation on this surface is refused. A
    /// <see cref="Domain.DomainException"/>'s message is already a sentence written for a
    /// person and passes through unchanged, the same rule
    /// <see cref="GuardedViewModelBase"/> applies.
    ///
    /// Everything else gets written wording. This matters most for a
    /// <see cref="SqliteException"/>, whose message carries SQL text and the database
    /// file's path — the spec forbids it reaching the user verbatim, and the delete
    /// confirmation on this surface can produce no other kind. The raw detail goes to the
    /// log line above instead, so it is not lost in either direction.
    ///
    /// "May be out of date" is true of every arm here, not only the storage one: unlike
    /// the guard, this helper rebuilds nothing after a failure — the collections are left
    /// exactly as they were, by design — so nothing has re-verified them against the
    /// store.
    /// </summary>
    private static string NoticeFor(Exception error) => error is Domain.DomainException
        ? error.Message
        : "That didn't save, and this list may be out of date. "
            + "Settings → About shows your data folder; the log is in its logs subfolder.";

    /// <summary>The refresh half of <see cref="TryListMutation"/>, for callers that guard
    /// their mutation another way — an import batch reports its failures per file.</summary>
    private void RefreshOrNotice()
    {
        try
        {
            Refresh();
        }
        catch (Exception error)
        {
            // The write committed and only the rebuild failed, so this must not read as a
            // failure — and it must not carry the exception's own message either, which on
            // this surface names tables and columns. The detail goes to the log.
            Log.Error(error, "A File-surface refresh failed after a committed write");
            GroupNotice = "That worked, but this list couldn't be reloaded. "
                + "Move away and back to see the current state.";
        }
    }

    /// <summary>Returns true when the group was created (the view closes its flyout).</summary>
    public bool TryCreateGroup()
    {
        if (!TryListMutation(() => _service.CreateGroup(File.Id, NewGroupTitle)))
        {
            // The typed text stays: a refused title is one the user still has to fix.
            return false;
        }

        NewGroupTitle = string.Empty;
        return true;
    }

    internal bool TryRenameGroup(Domain.ResourceGroupId id, string title)
        => TryListMutation(() => _service.RenameGroup(id, title));

    internal bool TryUngroup(Domain.ResourceGroupId id)
        => TryListMutation(() => _service.UngroupGroup(id));

    /// <summary>
    /// Files a resource into a group, or back out to loose. The moved row is reselected by
    /// id afterwards, because the refresh has just replaced the instance the caller held
    /// and the reading pane should still be showing the resource the user just filed.
    /// </summary>
    internal bool TryMoveResource(Domain.ResourceId id, Domain.ResourceGroupId? groupId)
    {
        if (!TryListMutation(() => _service.MoveResourceToGroup(id, groupId)))
        {
            return false;
        }

        SelectResource(id);
        return true;
    }

    /// <summary>
    /// Where this row may be filed: every group that is not the one already holding it,
    /// plus the File itself when it is in a group at all. Offering the current container
    /// would be a no-op dressed up as a choice.
    ///
    /// Computed once per refresh into <see cref="ResourceRowViewModel.MoveTargets"/>, the
    /// way that row's stored path and derivations already are. The list the flyout binds to
    /// is a row datum, and the surrounding ScrollViewer realizes every row, so deriving it
    /// lazily through the owner would rebuild it for every row on every refresh.
    /// </summary>
    private IReadOnlyList<ResourceMoveTargetViewModel> MoveTargetsFor(
        IReadOnlyList<ResourceGroupViewModel> groups, ResourceRowViewModel row)
    {
        var targets = groups
            .Where(group => group.Id != row.Resource.GroupId)
            .Select(group => new ResourceMoveTargetViewModel(this, row.Resource.Id, group.Id, group.Title))
            .ToList();
        if (row.Resource.GroupId is not null)
        {
            targets.Add(new ResourceMoveTargetViewModel(
                this, row.Resource.Id, null, "loose in this File"));
        }

        return targets;
    }

    /// <summary>
    /// Deleting a group destroys the documents in it, bytes included, so it asks first and
    /// counts what goes — the same two-step prompt a File deletion uses, through the same
    /// pending-action slot. Ungroup, which destroys nothing, deliberately asks nothing.
    /// </summary>
    internal void RequestDeleteGroup(ResourceGroupViewModel group)
    {
        var count = group.Count;
        Confirmation = new ConfirmationPrompt(
            $"Delete '{group.Title}'? Its {count} resource{(count == 1 ? string.Empty : "s")} "
                + "and any stored files are deleted too.",
            "Delete group",
            IsTaskDeletion: false);
        _pendingConfirmedAction = () => TryListMutation(() => _service.DeleteGroup(group.Id));
    }

    /// <summary>
    /// The loose list's view of the one canonical selection, and the mirror of
    /// <see cref="ResourceGroupViewModel.SelectedResource"/>. It reports the selection only
    /// while it holds it, and refuses a null write: several ListBoxes bind to the same
    /// selection, and each one that does not hold it clears its own SelectedItem — which
    /// would otherwise wipe the reading pane the instant another list won the click.
    /// </summary>
    public ResourceRowViewModel? LooseSelectedResource
    {
        get => Selected is { } row && LooseResources.Contains(row) ? row : null;
        set
        {
            if (value is not null)
            {
                // Through SelectResource like every other list, so there is one path into
                // the canonical selection and one place its guards live.
                SelectResource(value.Resource.Id);
            }
        }
    }

    partial void OnSelectedChanged(ResourceRowViewModel? value) => NotifySelectionAcrossLists();

    /// <summary>Every list re-reads whether it is the one holding the selection.</summary>
    private void NotifySelectionAcrossLists()
    {
        OnPropertyChanged(nameof(LooseSelectedResource));
        foreach (var group in Groups)
        {
            group.NotifySelectionChanged();
        }
    }

    public string CountText
        => $"{Resources.Count} resource{(Resources.Count == 1 ? string.Empty : "s")}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial ResourceRowViewModel? Selected { get; set; }

    public bool HasSelection => Selected is not null;

    // New-resource flyout fields
    [ObservableProperty]
    public partial string NewLinkTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewLinkUrl { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewNoteTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewNoteContent { get; set; } = string.Empty;

    // Rename-this-File flyout
    [ObservableProperty]
    public partial string RenameTitle { get; set; } = string.Empty;

    /// <summary>Seeds the flyout so the field opens on the current title.</summary>
    public void BeginRename() => RenameTitle = File.Title;

    /// <summary>
    /// Returns true when the rename committed (the view closes its flyout). Routes
    /// through <see cref="TryListMutation"/> like every other mutation on this surface —
    /// a throw (the File itself gone) reports as <see cref="GroupNotice"/>, not the shell
    /// bar.
    /// </summary>
    public bool TryCommitRename()
    {
        if (string.IsNullOrWhiteSpace(RenameTitle))
        {
            return false;
        }

        return TryListMutation(() =>
        {
            File = _service.RenameFile(File.Id, RenameTitle);
            OnPropertyChanged(nameof(Title));
            _owner.Detail?.Refresh(); // the card behind this surface carries the title too
        });
    }

    /// <summary>A sync starting or ending holds Move File to… back or lets it go.</summary>
    partial void OnIsSyncingChanged(bool value)
        => CanMoveFile = _owner.CanMoveFile(File.Id, File.LinkKind, MoveFileTargets.Count);

    /// <summary>The header's Move File to…: the Board chip's picker, read when its menu opens.</summary>
    public ObservableCollection<BoardMoveTargetViewModel> MoveFileTargets { get; } = [];

    /// <summary>False while this File syncs, or when there is nowhere to move it.</summary>
    [ObservableProperty]
    public partial bool CanMoveFile { get; private set; }

    /// <summary>
    /// Fills Move File to… with the projects the File may go to. Choosing one asks on this
    /// surface's confirmation card. A move that goes through closes this File onto its source
    /// project's Board, where it no longer appears; a refused one leaves it open.
    /// </summary>
    public void PrepareMoveMenu()
    {
        MoveFileTargets.Clear();
        var title = Title;
        var fileId = File.Id;
        foreach (var target in _owner.MoveFileTargets(fileId, Project.Id, title, project =>
                 {
                     if (_owner.MoveFilePrompt(fileId, title, project) is { } prompt)
                     {
                         Confirmation = prompt;
                         _pendingConfirmedAction = () => _owner.MoveFile(fileId, title, project, leaving: _owner.LeaveFile);
                     }
                 }))
        {
            MoveFileTargets.Add(target);
        }

        CanMoveFile = _owner.CanMoveFile(fileId, File.LinkKind, MoveFileTargets.Count);
    }

    /// <summary>The open two-step delete confirmation, or null when nothing is pending.</summary>
    [ObservableProperty]
    public partial ConfirmationPrompt? Confirmation { get; private set; }

    private Action? _pendingConfirmedAction;

    /// <summary>
    /// Deleting a File takes its resources and their bytes with it, so the prompt
    /// counts what goes rather than asking a bare "are you sure". A linked File holds no
    /// bytes, only BeBoosted's copy of the list, and its prompt says its Drive folder or
    /// local folder is untouched.
    /// </summary>
    [RelayCommand]
    private void RequestDelete()
    {
        Confirmation = DeletePrompt(Title, Resources.Count, File.LinkKind);
        _pendingConfirmedAction = () =>
        {
            // Routes through TryListMutation like every other mutation here: its only
            // realistic exposure is the delete transaction (SQLite only), and a failure
            // reports as GroupNotice, keeping the File open rather than closing it on a
            // delete that never happened.
            if (TryListMutation(() => _service.DeleteFile(File.Id)))
            {
                _owner.CloseFile();
            }
        };
    }

    /// <summary>
    /// A File's delete prompt, shared with the Board's File chip so both ask in the same words.
    /// </summary>
    internal static ConfirmationPrompt DeletePrompt(string title, int count, LinkedSourceKind? linkKind)
    {
        var untouched = LinkedFileText.Untouched(linkKind);
        return new ConfirmationPrompt(
            (count, linkKind is not null) switch
            {
                (0, false) => $"Delete '{title}'? It's empty, so nothing else goes with it.",
                (_, false) => $"Delete '{title}'? Its {count} resource{(count == 1 ? string.Empty : "s")} "
                    + "and any stored documents are deleted too.",
                (0, true) => $"Delete '{title}'? It's empty, so nothing else goes with it. {untouched}",
                (1, true) => $"Delete '{title}'? Its 1 item is removed from BeBoosted. {untouched}",
                _ => $"Delete '{title}'? Its {count} items are removed from BeBoosted. {untouched}",
            },
            "Delete File",
            IsTaskDeletion: false);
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

    /// <summary>One retitled resource; the list rebuilds so the row shows it. Returns
    /// false only when the rename itself was refused (the flyout stays open).</summary>
    internal bool RenameResource(ResourceRowViewModel row, string title)
        => TryListMutation(() => _service.RenameResource(row.Resource.Id, title));

    public void Refresh()
    {
        var previous = Selected?.Resource.Id;

        // By group id, never by position: these view models are thrown away and rebuilt
        // here, so an index would follow whatever moved into the slot instead of the group
        // whose header the user collapsed.
        var expansion = Groups.ToDictionary(group => group.Id, group => group.IsExpanded);

        // Everything that can throw happens here, into locals, before a single observable
        // collection is touched. A refresh reads twice — resources, then groups — and a
        // failure between the two used to leave the three collections permanently
        // disagreeing: rows in the canonical list that neither a group nor the loose list
        // admitted to holding. It is also run behind mutations that have already committed,
        // where a half-applied rebuild is the worst of the available outcomes.
        var rows = _service.GetResources(File.Id)
            .Select(resource => new ResourceRowViewModel(this, resource, _opener)
            {
                StoredAbsolutePath = SafeResolve(resource),
                Derivations = _ai.GetDerivations(resource.Id),
                IsEditable = IsEditable,
            })
            .ToList();

        // One pass to bucket the rows, so filling the groups is linear in the rows rather
        // than a scan of every row per group.
        var members = new Dictionary<Domain.ResourceGroupId, List<ResourceRowViewModel>>();
        var loose = new List<ResourceRowViewModel>();
        foreach (var row in rows)
        {
            if (row.Resource.GroupId is { } groupId)
            {
                if (!members.TryGetValue(groupId, out var bucket))
                {
                    bucket = [];
                    members[groupId] = bucket;
                }

                bucket.Add(row);
            }
            else
            {
                loose.Add(row);
            }
        }

        var groups = _service.GetGroups(File.Id)
            .Select(group => new ResourceGroupViewModel(
                this, group, members.TryGetValue(group.Id, out var bucket) ? bucket : [])
            {
                // A group that did not exist before this refresh arrives expanded.
                IsExpanded = !expansion.TryGetValue(group.Id, out var wasExpanded) || wasExpanded,
                IsEditable = IsEditable,
            })
            .ToList();

        foreach (var row in rows)
        {
            row.MoveTargets = MoveTargetsFor(groups, row);
        }

        // The row the selection lands on below, and its annotations — read here, once per
        // refresh, with every other read.
        var target = rows.FirstOrDefault(row => row.Resource.Id == previous) ?? rows.FirstOrDefault();
        var cards = LoadAnnotationCards(target);

        _refreshingGroups = true;
        try
        {
            // The notice describes the list being replaced, so it goes with it — and only
            // once the replacement is certain. Clearing it before the reads above would
            // discard a message still describing the list left on screen when one throws.
            GroupNotice = null;

            Resources.Clear();
            Groups.Clear();
            LooseResources.Clear();

            foreach (var row in rows)
            {
                Resources.Add(row);
            }

            foreach (var group in groups)
            {
                Groups.Add(group);
            }

            foreach (var row in loose)
            {
                LooseResources.Add(row);
            }

            if (rows.FirstOrDefault(row => row.Resource.Id == previous) is { } restored)
            {
                // Restored exactly as it was, collapse included — see SelectAndReveal.
                Selected = restored;
            }
            else if (rows.FirstOrDefault() is { } fallback)
            {
                // A selection the user never asked for, so it is revealed like any other:
                // otherwise the reading pane opens on a row inside a collapsed group and no
                // list reports holding it.
                SelectAndReveal(fallback);
            }
            else
            {
                Selected = null;
            }
        }
        finally
        {
            _refreshingGroups = false;
        }

        OnPropertyChanged(nameof(HasResources));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HasGroups));
        OnPropertyChanged(nameof(HasLooseResources));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(EmptyStateHint)); // a linked File's changes once it has synced
        OnPropertyChanged(nameof(ShowLooseHeader));
        ShowAnnotations(Selected, cards);

        // Explicitly, not only through OnSelectedChanged: when the selected value stayed
        // null — an empty File, or one whose last resource just went — nothing changed and
        // no change notification is raised, yet every list underneath it was rebuilt and
        // still has to re-read the selection it reports.
        NotifySelectionAcrossLists();
    }

    /// <summary>A tampered stored path resolves to nothing rather than breaking the view.</summary>
    private string? SafeResolve(Resource resource)
    {
        try
        {
            return _service.ResolveStoredPath(resource);
        }
        catch (Domain.DomainException)
        {
            return null;
        }
    }

    public bool TryAddLink()
    {
        if (string.IsNullOrWhiteSpace(NewLinkUrl))
        {
            return false;
        }

        var title = string.IsNullOrWhiteSpace(NewLinkTitle) ? NewLinkUrl.Trim() : NewLinkTitle;
        if (!TryListMutation(() => _service.AddLink(File.Id, title, NewLinkUrl)))
        {
            // The typed fields stay: a refused link is one the user still has to fix.
            return false;
        }

        NewLinkTitle = string.Empty;
        NewLinkUrl = string.Empty;
        return true;
    }

    public bool TryAddNote()
    {
        if (string.IsNullOrWhiteSpace(NewNoteTitle))
        {
            return false;
        }

        if (!TryListMutation(() => _service.AddNote(File.Id, NewNoteTitle, NewNoteContent)))
        {
            return false;
        }

        NewNoteTitle = string.Empty;
        NewNoteContent = string.Empty;
        return true;
    }

    /// <summary>Why part of the last import batch was skipped; null when all succeeded.</summary>
    [ObservableProperty]
    public partial string? ImportNotice { get; private set; }

    /// <summary>
    /// Imports picked files (documents or images) into app-controlled storage. One
    /// failing file (locked, disk full, vanished) must not abort its siblings — or
    /// throw through the async picker click handler.
    /// </summary>
    public void Import(ResourceKind kind, IEnumerable<string> paths)
    {
        var failures = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                _service.ImportFile(File.Id, kind, path);
            }
            catch (Exception exception) when (exception
                is IOException or UnauthorizedAccessException or Domain.DomainException or SqliteException)
            {
                // Task 10: added SqliteException to this filter rather than a second
                // catch, per the brief. The existing body already fits it without
                // change — ImportNotice below only ever names the failed file, never
                // the exception's own message, so a storage failure needs no new
                // wording. It does need its own log line, since (unlike the other
                // three types here) a storage failure is worth the log-file detail this
                // message never carries.
                if (exception is SqliteException error)
                {
                    Log.Error(error, "A guarded file import failed");
                }

                failures.Add(Path.GetFileName(path));
            }
        }

        ImportNotice = failures.Count == 0
            ? null
            : $"Couldn't import {string.Join(", ", failures)}.";
        RefreshOrNotice();
    }

    /// <summary>
    /// Removing a resource deletes its stored document too, so it asks first — the
    /// same two-step prompt a File or Project deletion uses.
    /// </summary>
    internal void RequestDeleteResource(ResourceRowViewModel row)
    {
        var message = row.Resource.StoredPath is null
            ? $"Remove '{row.Title}' from this File?"
            : $"Remove '{row.Title}' from this File? Its stored document is deleted too.";
        message += _owner.WritingNoteWarning(Project.Id, row.Resource.Id);
        Confirmation = new ConfirmationPrompt(message, "Remove", IsTaskDeletion: false);
        _pendingConfirmedAction = () => DeleteResource(row);
    }

    public void DeleteResource(ResourceRowViewModel row)
        => TryListMutation(() => _service.DeleteResource(row.Resource.Id));

    [RelayCommand]
    private void Back() => _owner.CloseFileCommand.Execute(null);

    // Margin questions. The state lives here, keyed to the selected resource's id, rather
    // than on the row: Refresh replaces every row instance, and a pinned passage or a typed
    // question must survive a refresh of the same note.

    /// <summary>The resource the annotation state below belongs to; null before any selection.</summary>
    private Domain.ResourceId? _annotatedResourceId;

    /// <summary>The note text the user has selected, as the view last reported it.</summary>
    private int _selectionStart;

    private int _selectionLength;

    /// <summary>The selected note's annotations, unplaced first, then by passage start and creation.</summary>
    public ObservableCollection<AnnotationCardViewModel> Annotations { get; } = [];

    /// <summary>
    /// The selected note as plain and highlighted segments covering its content exactly —
    /// placed annotations plus the pinned passage. Empty for anything but a note.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<NoteSegment> NoteSegments { get; private set; } = [];

    /// <summary>The annotation column shows while the note has annotations or a passage is pinned.
    /// A text selection alone never shows it — selecting must not reflow the note.</summary>
    public bool HasAnnotationColumn => Annotations.Count > 0 || PinnedPassage is not null;

    /// <summary>A note is selected and so is some of its text (more than whitespace).</summary>
    public bool CanAskAboutSelection => SelectedPassage() is not null;

    /// <summary>The passage the question field will ask about, highlighted while pinned.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnnotationColumn))]
    public partial PassageRange? PinnedPassage { get; private set; }

    [ObservableProperty]
    public partial string QuestionText { get; set; } = string.Empty;

    /// <summary>True from a submit until it settles; the question field is disabled meanwhile.</summary>
    [ObservableProperty]
    public partial bool IsAsking { get; private set; }

    /// <summary>Raised when a passage is pinned: the view moves focus to the question field.</summary>
    public event Action? QuestionFocusRequested;

    partial void OnPinnedPassageChanged(PassageRange? value) => UpdateNoteSegments();

    /// <summary>
    /// The view reports every selection change in the note's text here, normalized so the
    /// length is never negative. A length of 0 clears the selection.
    /// </summary>
    public void SetTextSelection(int start, int length)
    {
        (_selectionStart, _selectionLength) = start >= 0 && length > 0 ? (start, length) : (0, 0);
        NotifyTextSelection();
    }

    private void NotifyTextSelection()
    {
        OnPropertyChanged(nameof(CanAskAboutSelection));
        AskAboutThisCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// The current text selection in the selected note, trimmed of surrounding whitespace the
    /// way the service trims it, so the pinned highlight is exactly the passage that is saved.
    /// Null when there is none, or when it no longer fits the note.
    /// </summary>
    private PassageRange? SelectedPassage()
    {
        if (_selectionLength <= 0
            || Selected is not { IsNote: true } row
            || row.Resource.Content is not { } content
            || (long)_selectionStart + _selectionLength > content.Length)
        {
            return null;
        }

        var raw = content.AsSpan(_selectionStart, _selectionLength);
        var text = raw.Trim();
        if (text.IsEmpty)
        {
            return null;
        }

        var leading = raw.Length - raw.TrimStart().Length;
        return new PassageRange(_selectionStart + leading, text.Length, text.ToString());
    }

    /// <summary>Pins the selected passage and asks the view to focus the question field.</summary>
    [RelayCommand(CanExecute = nameof(CanAskAboutSelection))]
    private void AskAboutThis()
    {
        if (SelectedPassage() is not { } passage)
        {
            return;
        }

        PinnedPassage = passage;
        QuestionFocusRequested?.Invoke();
    }

    /// <summary>Escape: the pin and the question go, and the column hides if nothing else holds it.</summary>
    [RelayCommand]
    private void Unpin()
    {
        PinnedPassage = null;
        QuestionText = string.Empty;
    }

    /// <summary>
    /// Asks about the pinned passage. Guarded through the owner, so a refusal reaches the
    /// notice sink — the over-long passage's sentence unchanged — and the pin and the
    /// question stay for another try. The ask runs on the thread pool: the heuristic scores
    /// a passage with synchronous queries. Nothing inside that <c>Task.Run</c> may create an
    /// Avalonia object.
    /// </summary>
    [RelayCommand]
    private async Task SubmitQuestionAsync()
    {
        if (IsAsking
            || PinnedPassage is not { } pin
            || string.IsNullOrWhiteSpace(QuestionText)
            || Selected is not { IsNote: true } row)
        {
            return;
        }

        var projectId = Project.Id;
        var note = row.Resource;
        var question = QuestionText;
        IsAsking = true;
        try
        {
            var asked = await _owner.GuardAsync(
                () => Task.Run(() => _ai.AskAboutPassageAsync(projectId, note, pin.Text, pin.Start, question)),
                Refresh);

            // Only the pin this ask was for: switching notes meanwhile has already cleared it,
            // and a passage pinned since is the user's next question, not this one — even when
            // it is the same range and text, so this compares the instance, not the value.
            if (asked && ReferenceEquals(PinnedPassage, pin))
            {
                PinnedPassage = null;
                QuestionText = string.Empty;
            }
        }
        finally
        {
            IsAsking = false;
        }
    }

    /// <summary>A card's Remove. Guarded through the owner; the refresh reloads the cards once.</summary>
    internal void RemoveAnnotation(AnnotationCardViewModel card)
        => _owner.Guard(() => _ai.RemoveAnnotation(card.ProvenanceId), Refresh);

    /// <summary>
    /// The user moved to another resource. A refresh settles the annotation state itself,
    /// once, after the rows are rebuilt, so the selection it restores is ignored here.
    /// </summary>
    partial void OnSelectedChanged(ResourceRowViewModel? oldValue, ResourceRowViewModel? newValue)
    {
        if (_refreshingGroups || newValue?.Resource.Id == _annotatedResourceId)
        {
            return;
        }

        IReadOnlyList<AnnotationCardViewModel> cards;
        try
        {
            cards = LoadAnnotationCards(newValue);
        }
        catch (Exception error)
        {
            // A selection setter is written by a ListBox binding: a throw here would escape
            // into the layout pass. The note still reads; it just shows no annotations.
            Log.Error(error, "A note's annotations could not be read");
            cards = [];
        }

        ShowAnnotations(newValue, cards);
    }

    /// <summary>
    /// Reads and builds the cards for a row without touching any observable state, so a
    /// failed read leaves the screen as it was. Anything but a note has none.
    /// </summary>
    private List<AnnotationCardViewModel> LoadAnnotationCards(ResourceRowViewModel? row)
    {
        if (row is not { IsNote: true })
        {
            return [];
        }

        var content = row.Resource.Content ?? string.Empty;
        return _ai.GetAnnotations(row.Resource.Id)
            .Select(annotation => new AnnotationCardViewModel(
                this, annotation, content, CitationChipsFor(annotation.Citations)))
            .OrderBy(card => card.IsPlaced)
            .ThenBy(card => card.Start)
            .ThenBy(card => card.CreatedAt)
            .ToList();
    }

    /// <summary>
    /// Chips for the cited resources that still exist, by title (ignoring case), then id:
    /// persistence keeps no citation order. Each opens like a chat citation chip.
    /// </summary>
    private List<CitationChipViewModel> CitationChipsFor(IReadOnlyList<Domain.ResourceId> citations)
        => citations
            .Select(_owner.FindResource)
            .OfType<Resource>()
            .OrderBy(resource => resource.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(resource => resource.Id.Value)
            .Select(resource => new CitationChipViewModel(resource.Title, resource.Id, _owner.ShowResource))
            .ToList();

    /// <summary>
    /// Shows the cards for a row. A different resource than before also drops the text
    /// selection, the pin and the question; the same one (a refresh) keeps them.
    /// </summary>
    private void ShowAnnotations(ResourceRowViewModel? row, IReadOnlyList<AnnotationCardViewModel> cards)
    {
        // The cards first, so the segments recomputed when the pin clears read the new note's.
        Annotations.Clear();
        foreach (var card in cards)
        {
            Annotations.Add(card);
        }

        var id = row?.Resource.Id;
        if (id != _annotatedResourceId)
        {
            _annotatedResourceId = id;
            (_selectionStart, _selectionLength) = (0, 0);
            PinnedPassage = null;
            QuestionText = string.Empty;
        }

        OnPropertyChanged(nameof(HasAnnotationColumn));
        NotifyTextSelection();
        UpdateNoteSegments();
    }

    private void UpdateNoteSegments()
    {
        if (Selected is not { IsNote: true } row)
        {
            NoteSegments = [];
            return;
        }

        var ranges = Annotations
            .Where(card => card.IsPlaced)
            .Select(card => (card.Start, card.Length))
            .ToList();
        if (PinnedPassage is { } pin)
        {
            ranges.Add((pin.Start, pin.Length));
        }

        NoteSegments = PassagePlacement.Segments(row.Resource.Content ?? string.Empty, ranges);
    }
}

public sealed partial class ResourceRowViewModel : ViewModelBase
{
    private readonly FileDetailViewModel _owner;
    private readonly ResourceOpener _opener;

    public ResourceRowViewModel(FileDetailViewModel owner, Resource resource, IFileRevealService opener)
    {
        _owner = owner;
        _opener = new ResourceOpener(opener);
        Resource = resource;
    }

    public Resource Resource { get; }

    public string Title => Resource.Title;

    /// <summary>
    /// Type chip: PDF / DOC / URL / NOTE / IMG. A folder item is a link underneath but a file to
    /// the reader, so it is chipped by its extension the way a document is.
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

    /// <summary>
    /// Whether this row's rename, remove and move actions are offered: false inside a
    /// linked File. Set by the refresh that built the row, from its File.
    /// </summary>
    public bool IsEditable { get; init; } = true;

    /// <summary>A Drive item's type ("Google Doc", "PDF"…); empty for a resource BeBoosted holds itself.</summary>
    public string TypeLabel => Resource.Drive is { } drive ? DriveTypes.LabelFor(drive.MimeType) : string.Empty;

    /// <summary>
    /// A Drive or folder item's folder path, only when it sits deeper than a top-level folder
    /// ("Research / Notes"). A shallower path says no more than the group header above it.
    /// </summary>
    public string PathLabel
        => (Resource.Drive?.Path ?? (Resource.Folder is { } folder ? FolderSyncPlanner.DisplayPath(folder.RelativePath) : null))
            is { } path && path.Contains(" / ", StringComparison.Ordinal)
            ? path
            : string.Empty;

    /// <summary>
    /// The row's second line. A Drive item names its type and, when deep, its path; a folder
    /// item, which has no type to name, its last change and, when deep, its path; an ordinary
    /// resource keeps its source, date and index state.
    /// </summary>
    public string MetaText
    {
        get
        {
            if (Resource.Drive is not null)
            {
                return PathLabel.Length == 0 ? TypeLabel : $"{TypeLabel} · {PathLabel}";
            }

            if (Resource.Folder is { } folder)
            {
                var changed = folder.ModifiedTime.LocalDateTime.ToString("MMM d", CultureInfo.CurrentCulture);
                return PathLabel.Length == 0 ? changed : $"{changed} · {PathLabel}";
            }

            var added = Resource.AddedAt.LocalDateTime.ToString("MMM d", CultureInfo.CurrentCulture);
            var state = Resource.IndexState switch
            {
                ResourceIndexState.Indexed => "Indexed",
                ResourceIndexState.Failed => "Index failed",
                _ => "Indexing…",
            };
            var source = Resource.Kind switch
            {
                ResourceKind.Link => TryHost(Resource.Url),
                ResourceKind.Note => "Note",
                ResourceKind.Image => "Image",
                _ => "Uploaded",
            };
            return $"{source} · {added} · {state}";
        }
    }

    public string PreviewMeta
    {
        get
        {
            var added = Resource.AddedAt.LocalDateTime.ToString("MMM d", CultureInfo.CurrentCulture);
            if (Resource.Folder is { } folder)
            {
                return $"{Path.GetFileName(folder.RelativePath)} · added {added}";
            }

            return Resource.Kind switch
            {
                ResourceKind.Note => $"note · added {added}",
                ResourceKind.Link => $"link · added {added}",
                ResourceKind.Image => $"image · added {added}",
                _ => $"{Resource.OriginalFileName} · added {added}",
            };
        }
    }

    public string IndexChip => Resource.IndexState switch
    {
        ResourceIndexState.Indexed => "Indexed",
        ResourceIndexState.Failed => "Index failed",
        _ => "Indexing…",
    };

    public bool IsNote => Resource.Kind == ResourceKind.Note;

    /// <summary>A web link, Drive items included. A folder item is Link-kind but has its own panel.</summary>
    public bool IsLink => Resource.Kind == ResourceKind.Link && Resource.Folder is null;

    public bool IsImage => Resource.Kind == ResourceKind.Image;

    public bool IsDocument => Resource.Kind == ResourceKind.Document;

    public bool HasStoredFile => Resource.StoredPath is not null;

    /// <summary>A file in a folder this File mirrors: opened locally or shown in its folder, never in a browser.</summary>
    public bool IsFolderItem => Resource.Folder is not null;

    /// <summary>A folder item's path inside the mirrored folder, shown where a link shows its URL.</summary>
    public string? FolderPath => Resource.Folder?.RelativePath;

    public string? NoteContent => Resource.Content;

    public string? LinkUrl => Resource.Url;

    /// <summary>Image preview bitmap; null when the bytes are unavailable.</summary>
    public Bitmap? ImagePreview
    {
        get
        {
            if (!IsImage || _owner is null)
            {
                return null;
            }

            try
            {
                var path = StoredAbsolutePath;
                return path is not null && File.Exists(path) ? new Bitmap(path) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Where this row may be filed: every group it is not already in, plus the File.
    /// Filled by the refresh that built this row, like <see cref="StoredAbsolutePath"/> and
    /// <see cref="Derivations"/> — a row datum, not a lazy call back into the owner.
    /// </summary>
    public IReadOnlyList<ResourceMoveTargetViewModel> MoveTargets { get; internal set; } = [];

    public bool HasMoveTargets => MoveTargets.Count != 0;

    public string? StoredAbsolutePath { get; internal set; }

    /// <summary>Tasks and answers derived from this resource ("Used by…", "Cited in…").</summary>
    public IReadOnlyList<Application.Ai.ResourceDerivation> Derivations { get; internal set; } = [];

    public bool HasDerivations => Derivations.Count > 0;

    /// <summary>Why the last open/reveal attempt did nothing: a missing stored file
    /// (an interrupted move, or bytes removed externally) or a launch failure.</summary>
    [ObservableProperty]
    public partial string? OpenNotice { get; private set; }

    [RelayCommand]
    private void Select() => _owner.Selected = this;

    /// <summary>
    /// Whether this row offers Open: not for a note, nor for a mirrored folder item whose type is
    /// not on the open list, nor for a stored file whose path did not resolve. Read from the path
    /// Open itself uses.
    /// </summary>
    public bool CanOpenExternally => _opener.CanOpen(Resource, StoredAbsolutePath);

    /// <summary>Whether this row offers Show in folder: a resolved stored file or a mirrored folder item.</summary>
    public bool CanRevealInFolder => _opener.CanReveal(Resource, StoredAbsolutePath);

    [RelayCommand]
    private void OpenExternally() => Report(_opener.Open(Resource, StoredAbsolutePath));

    [RelayCommand]
    private void RevealInFolder() => Report(_opener.Reveal(Resource, StoredAbsolutePath));

    /// <summary>
    /// A launch clears the notice. A missing file says so. An open or a reveal that failed or was
    /// refused says so in one plain sentence, never in the platform's words. Anything else leaves it.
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

    [RelayCommand]
    private void Delete() => _owner.RequestDeleteResource(this);

    // Rename-this-resource flyout
    [ObservableProperty]
    public partial string RenameTitle { get; set; } = string.Empty;

    public void BeginRename() => RenameTitle = Title;

    /// <summary>Returns true when the rename committed (the view closes its flyout).</summary>
    public bool TryCommitRename()
    {
        if (string.IsNullOrWhiteSpace(RenameTitle))
        {
            return false;
        }

        return _owner.RenameResource(this, RenameTitle);
    }

    private static string TryHost(string? url)
    {
        if (url is null)
        {
            return "Link";
        }

        var candidate = url.Contains("://", StringComparison.Ordinal) ? url : "https://" + url;
        return Uri.TryCreate(candidate, UriKind.Absolute, out var uri) ? uri.Host : "Link";
    }
}
