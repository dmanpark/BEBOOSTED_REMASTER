using System.Collections.Concurrent;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Drive;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Application.Linked;

/// <summary>
/// Mirrors a folder-linked File's local folder: walks it, plans the diff, and applies it in
/// one transaction through the same apply step as Drive. It never writes to the folder.
///
/// The walk is async and read-only. A root that is missing or unreadable applies nothing:
/// the problem is recorded on the File and the last good list is kept. Items are updated in
/// place, so a <see cref="ResourceId"/> survives every sync for as long as its file keeps its
/// path. There is no connection to gate on.
/// </summary>
public sealed class FolderSyncService(
    IFolderSource source,
    IProjectRepository projects,
    IProjectFileRepository files,
    IResourceRepository resources,
    IResourceGroupRepository groups,
    IProjectMutations mutations,
    IResourceStorage storage,
    IClock clock,
    IProvenanceInvalidator? invalidator = null)
{
    /// <summary>The same throttle as Drive: opening a File does not sync it again within this long of the last attempt.</summary>
    public static readonly TimeSpan OpenThrottle = LinkedSync.OpenThrottle;

    // One sync per File at a time, claimed atomically, exactly as DriveSyncService does.
    private readonly ConcurrentDictionary<ProjectFileId, byte> _running = new();

    /// <summary>The apply step every linked source shares.</summary>
    private LinkedSyncApply Shared => new(mutations, storage, clock, invalidator);

    public bool IsSyncing(ProjectFileId fileId) => _running.ContainsKey(fileId);

    public async Task<DriveSyncOutcome> SyncAsync(ProjectFileId fileId, bool force, CancellationToken ct)
    {
        if (files.GetById(fileId) is not { Folder: { } link } loaded)
        {
            return DriveSyncOutcome.FileGone;
        }

        if (!_running.TryAdd(fileId, 0))
        {
            return DriveSyncOutcome.AlreadyRunning;
        }

        try
        {
            if (!force && LinkedSync.IsThrottled(link.LastSyncedAt, link.ProblemAt, clock.Now))
            {
                return DriveSyncOutcome.Throttled;
            }

            IReadOnlyList<LinkedEntry> entries;
            try
            {
                entries = await source.ReadAsync(link.Root, ct);
            }
            catch (FolderSourceException e) when (!ct.IsCancellationRequested)
            {
                return RecordFailure(fileId, link.Root, e.Problem);
            }

            // A cancelled sync applies nothing, even when the walk happened to finish.
            ct.ThrowIfCancellationRequested();

            // Fresh reads, after the last await: from here to the commit is synchronous. A
            // Project deleted mid-sync took the File with it.
            if (projects.GetById(loaded.ProjectId) is not { } project)
            {
                return DriveSyncOutcome.FileGone;
            }

            var existingGroups = groups.GetForFile(fileId);
            var plan = FolderSyncPlanner.Plan(existingGroups, resources.GetForFile(fileId), entries);
            var shared = Shared;
            if (!shared.Apply(project, fileId, existingGroups, plan, new FolderRows(link.Root)))
            {
                return DriveSyncOutcome.FileGone;
            }

            shared.InvalidateAfterCommit(plan);
            return DriveSyncOutcome.Synced;
        }
        finally
        {
            _running.TryRemove(fileId, out _);
        }
    }

    /// <summary>
    /// Outside any transaction: the failure is bookkeeping on the File alone, and the last
    /// good list is untouched. Reloaded so a rename since the sync began is kept.
    /// </summary>
    private DriveSyncOutcome RecordFailure(ProjectFileId fileId, string root, DriveSyncProblem problem)
    {
        var file = files.GetById(fileId);
        if (file?.Folder?.Root != root)
        {
            return DriveSyncOutcome.FileGone;
        }

        file.RecordSyncFailed(problem, clock.Now);
        files.Update(file);
        return DriveSyncOutcome.Failed;
    }

    /// <summary>How the shared apply writes folder rows for the File linked to <paramref name="root"/>.</summary>
    private sealed class FolderRows(string root) : ILinkedRows
    {
        public bool Mirrors(ProjectFile file) => file.Folder?.Root == root;

        public string? GroupKey(ResourceGroup group) => group.FolderItemPath;

        public ResourceGroup CreateGroup(ProjectFileId fileId, LinkedGroupAdd add, DateTimeOffset now)
            => ResourceGroup.CreateForFolder(fileId, add.Title, add.SortOrder, add.Key, now);

        public Resource Create(ProjectFileId fileId, LinkedEntry entry, ResourceGroupId? groupId, DateTimeOffset now)
            => Resource.CreateFromFolder(fileId, entry.Title, entry.Open, ItemFor(entry), groupId, now);

        public void Update(Resource resource, LinkedEntry entry, ResourceGroupId? groupId, DateTimeOffset now)
            => resource.UpdateFromFolder(entry.Title, entry.Open, ItemFor(entry), groupId, now);

        private static FolderItem ItemFor(LinkedEntry entry)
            => new(entry.Key, entry.Modified ?? throw new InvalidOperationException(
                $"The sync plan names folder item {entry.Key} without its modified time."));
    }
}
