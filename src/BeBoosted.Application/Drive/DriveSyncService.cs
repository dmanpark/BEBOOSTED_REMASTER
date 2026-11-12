using System.Collections.Concurrent;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Linked;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Application.Drive;

/// <summary>What one sync request came to.</summary>
public enum DriveSyncOutcome
{
    /// <summary>The listing was applied and the File's sync time recorded.</summary>
    Synced,

    /// <summary>An attempt was made within <see cref="DriveSyncService.OpenThrottle"/>; nothing ran.</summary>
    Throttled,

    /// <summary>A sync of this File is already in flight; this request was ignored.</summary>
    AlreadyRunning,

    /// <summary>Not connected, or the folder could not be read. The problem is recorded; the last good list is kept.</summary>
    Failed,

    /// <summary>The File is missing, is not linked, or was deleted or relinked mid-sync. Nothing was written.</summary>
    FileGone,
}

/// <summary>
/// Mirrors a linked File's Drive folder: lists it, exports the text of new and changed
/// Google-native items, plans the diff, and applies it in one transaction.
///
/// The fetch is async and network-only. Every library write happens inside one
/// <see cref="IProjectMutations.Execute"/>, against the File as it stands at that moment, so
/// a failed listing applies nothing and a File deleted mid-sync is never written to. Items
/// are updated in place, so a <see cref="ResourceId"/> survives every sync for as long as
/// its Drive item does.
///
/// The service writes only rows belonging to the linked File and only through the
/// repositories handed to the transaction. It never changes the File's title: a rename in
/// BeBoosted is the user's, and survives every sync.
/// </summary>
public sealed class DriveSyncService(
    IDriveClient client,
    DriveConnection connection,
    IProjectRepository projects,
    IProjectFileRepository files,
    IResourceRepository resources,
    IResourceGroupRepository groups,
    IProjectMutations mutations,
    IResourceStorage storage,
    IClock clock,
    IProvenanceInvalidator? invalidator = null)
{
    /// <summary>
    /// Opening a File does not sync it again within this long of the last attempt,
    /// successful or not — unless that attempt failed for want of a connection that is now
    /// back. Sync now passes <c>force</c> and ignores it.
    /// </summary>
    public static readonly TimeSpan OpenThrottle = LinkedSync.OpenThrottle;

    /// <summary>The apply step every linked source shares.</summary>
    private LinkedSyncApply Shared => new(mutations, storage, clock, invalidator);

    // Requests can arrive from any thread (tests run on the pool), so membership is a
    // concurrent set: TryAdd is the single atomic "claim this File" step.
    private readonly ConcurrentDictionary<ProjectFileId, byte> _running = new();

    public bool IsSyncing(ProjectFileId fileId) => _running.ContainsKey(fileId);

    public async Task<DriveSyncOutcome> SyncAsync(ProjectFileId fileId, bool force, CancellationToken ct)
    {
        if (files.GetById(fileId) is not { Drive: { } link } loaded)
        {
            return DriveSyncOutcome.FileGone;
        }

        if (!_running.TryAdd(fileId, 0))
        {
            return DriveSyncOutcome.AlreadyRunning;
        }

        try
        {
            // Before the throttle (Ruling 18): a disconnect costs no network, and a File
            // opened within two minutes of its last sync must still say it is not connected.
            if (!connection.IsConnected)
            {
                return RecordFailure(fileId, link.FolderId, DriveSyncProblem.NotConnected);
            }

            if (!force && !IsReconnected(link) && IsThrottled(link))
            {
                return DriveSyncOutcome.Throttled;
            }

            DriveTree tree;
            IReadOnlyDictionary<string, string> texts;
            try
            {
                // The folder itself first (Ruling 17). Drive trashes a trashed folder's
                // contents with it, so its listing is empty with 200 OK — applying that
                // would remove every item. Only the folder's own read shows the trash.
                var root = await client.GetItemAsync(link.FolderId, ct);
                if (root.MimeType != DriveTypes.Folder)
                {
                    return RecordFailure(fileId, link.FolderId, DriveSyncProblem.NoAccess);
                }

                // All-or-nothing: one failed list call means the tree is incomplete, and
                // applying it would remove every item the missing pages held. A sign-in
                // lost during the exports fails the sync the same way.
                tree = await DriveTreeReader.ReadAsync(client, link.FolderId, ct);
                texts = await ExportChangedAsync(fileId, tree, ct);
            }
            catch (DriveClientException e) when (!ct.IsCancellationRequested)
            {
                return RecordFailure(fileId, link.FolderId, e.Problem);
            }

            // A cancelled sync applies nothing, even when every call happened to finish.
            ct.ThrowIfCancellationRequested();

            // Fresh reads, after the last await: from here to the commit is synchronous, so on
            // the UI thread nothing can change the rows the plan is computed from before it is
            // applied. A Project deleted mid-sync took the File with it.
            if (projects.GetById(loaded.ProjectId) is not { } project)
            {
                return DriveSyncOutcome.FileGone;
            }

            var existingGroups = groups.GetForFile(fileId);
            var plan = DriveSyncPlanner.PlanLinked(existingGroups, resources.GetForFile(fileId), tree, texts);
            var shared = Shared;
            if (!shared.Apply(project, fileId, existingGroups, plan, new DriveRows(link.FolderId)))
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

    /// <summary>The later of the last success and the last failure counts, so an offline File is not retried on every open.</summary>
    private bool IsThrottled(DriveLink link) => LinkedSync.IsThrottled(link.LastSyncedAt, link.ProblemAt, clock.Now);

    /// <summary>
    /// The last attempt failed for want of a connection, and there is one now: the user has
    /// done what the status line asked, so the next open syncs at once (Ruling 18).
    /// </summary>
    private static bool IsReconnected(DriveLink link)
        => link.Problem is DriveSyncProblem.NotConnected or DriveSyncProblem.SignInExpired;

    /// <summary>
    /// Exports the text of every Google-native item that is new or changed. One item's
    /// failed export only skips that item: the planner keeps its old text and marks it for
    /// a retry, and the sync records no problem. A lost sign-in is not one item's problem —
    /// every later call fails the same way — so it leaves and fails the whole sync.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> ExportChangedAsync(
        ProjectFileId fileId, DriveTree tree, CancellationToken ct)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in DriveSyncPlanner.NeedsExport(resources.GetForFile(fileId), tree))
        {
            if (DriveTypes.ExportMimeFor(item.Entry.MimeType) is not { } exportMime)
            {
                continue;
            }

            try
            {
                texts[item.Entry.Id] = await client.ExportTextAsync(item.Entry.Id, exportMime, ct);
            }
            catch (DriveClientException e) when (!ct.IsCancellationRequested
                && e.Problem is not (DriveSyncProblem.SignInExpired or DriveSyncProblem.NotConnected))
            {
                // Skipped: absent from texts is exactly what the planner reads as "export failed".
            }
        }

        return texts;
    }

    /// <summary>
    /// Outside any transaction: the failure is bookkeeping on the File alone, and the last
    /// good list is untouched. Reloaded so a rename since the sync began is kept.
    /// </summary>
    private DriveSyncOutcome RecordFailure(ProjectFileId fileId, string folderId, DriveSyncProblem problem)
    {
        var file = files.GetById(fileId);
        if (file?.Drive?.FolderId != folderId)
        {
            return DriveSyncOutcome.FileGone;
        }

        file.RecordSyncFailed(problem, clock.Now);
        files.Update(file);
        return DriveSyncOutcome.Failed;
    }

    /// <summary>How the shared apply writes Drive rows for the File linked to <paramref name="folderId"/>.</summary>
    private sealed class DriveRows(string folderId) : ILinkedRows
    {
        public bool Mirrors(ProjectFile file) => file.Drive?.FolderId == folderId;

        public string? GroupKey(ResourceGroup group) => group.DriveFolderId;

        public ResourceGroup CreateGroup(ProjectFileId fileId, LinkedGroupAdd add, DateTimeOffset now)
            => ResourceGroup.CreateForDrive(fileId, add.Title, add.SortOrder, add.Key, now);

        public Resource Create(ProjectFileId fileId, LinkedEntry entry, ResourceGroupId? groupId, DateTimeOffset now)
            => Resource.CreateFromDrive(fileId, entry.Title, entry.Open, DriveSyncPlanner.ItemFor(entry), groupId, now);

        public void Update(Resource resource, LinkedEntry entry, ResourceGroupId? groupId, DateTimeOffset now)
            => resource.UpdateFromDrive(entry.Title, entry.Open, DriveSyncPlanner.ItemFor(entry), groupId, now);
    }
}
