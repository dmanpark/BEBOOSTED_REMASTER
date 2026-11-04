using System.Collections.Concurrent;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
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
    public static readonly TimeSpan OpenThrottle = TimeSpan.FromMinutes(2);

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
            var plan = DriveSyncPlanner.Plan(existingGroups, resources.GetForFile(fileId), tree, texts);
            if (!Apply(project, fileId, link.FolderId, existingGroups, plan))
            {
                return DriveSyncOutcome.FileGone;
            }

            InvalidateAfterCommit(plan);
            return DriveSyncOutcome.Synced;
        }
        finally
        {
            _running.TryRemove(fileId, out _);
        }
    }

    /// <summary>The later of the last success and the last failure counts, so an offline File is not retried on every open.</summary>
    private bool IsThrottled(DriveLink link)
    {
        var last = (link.LastSyncedAt, link.ProblemAt) switch
        {
            ({ } synced, { } problem) => synced > problem ? synced : problem,
            ({ } synced, null) => synced,
            (null, { } problem) => problem,
            _ => (DateTimeOffset?)null,
        };
        return last is { } at && clock.Now - at < OpenThrottle;
    }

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
    /// Writes the plan in one transaction and returns true, or writes nothing and returns
    /// false when the File is gone or now mirrors another folder. The File is re-read inside
    /// the transaction, so the check and the writes cannot be separated by a delete.
    /// </summary>
    private bool Apply(
        Project project, ProjectFileId fileId, string folderId, IReadOnlyList<ResourceGroup> existingGroups,
        DriveSyncPlan plan)
    {
        var applied = false;
        mutations.Execute((_, fileRepo, resourceRepo, _, groupRepo) =>
        {
            applied = false;
            var file = fileRepo.GetById(fileId);
            if (file?.Drive?.FolderId != folderId)
            {
                return;
            }

            var now = clock.Now;
            var groupIds = new Dictionary<string, ResourceGroupId>(StringComparer.Ordinal);
            foreach (var group in existingGroups)
            {
                if (group.DriveFolderId is { } driveFolderId)
                {
                    groupIds.TryAdd(driveFolderId, group.Id);
                }
            }

            AddGroups(plan.GroupsToAdd, project, file, existingGroups, groupRepo, groupIds, now);

            foreach (var change in plan.GroupsToChange)
            {
                // The folder segment stays as reserved: a renamed Drive folder renames the
                // group's title only, exactly like a group rename that needs no move.
                var group = change.Group;
                if (group.Title != change.Title)
                {
                    group.Rename(change.Title, now);
                }

                if (group.SortOrder != change.SortOrder)
                {
                    group.Reorder(change.SortOrder, now);
                }

                groupRepo.Update(group);
            }

            foreach (var item in plan.ItemsToAdd)
            {
                var resource = Resource.CreateFromDrive(
                    fileId, item.Title, item.Url, item.Drive, GroupFor(item.TopFolderId, groupIds), now);
                resource.MarkIndexed(now);
                resourceRepo.Add(resource);
                resourceRepo.SetIndexText(resource.Id, item.IndexText);
            }

            foreach (var change in plan.ItemsToChange)
            {
                var resource = change.Resource;
                resource.UpdateFromDrive(
                    change.Title, change.Url, change.Drive, GroupFor(change.TopFolderId, groupIds), now);
                if (change.IndexText is not null)
                {
                    resource.MarkIndexed(now);
                }

                resourceRepo.Update(resource);

                // Null means keep the stored text: Update never writes index_text.
                if (change.IndexText is { } text)
                {
                    resourceRepo.SetIndexText(resource.Id, text);
                }
            }

            // Items before groups. Every surviving member has already been moved off a
            // doomed group above, so the group deletes' SET NULL touches nothing live.
            foreach (var id in plan.ItemsToRemove)
            {
                resourceRepo.Delete(id);
            }

            foreach (var id in plan.GroupsToRemove)
            {
                groupRepo.Delete(id);
            }

            file.RecordSyncSucceeded(now);
            fileRepo.Update(file);
            applied = true;
        });

        return applied;
    }

    /// <summary>
    /// Creates each new Drive group with a reserved folder segment. A group row requires
    /// one, and reserving here — inside the File's own folder, avoiding every sibling's
    /// segment and every one reserved so far — keeps two Drive folders with the same or an
    /// unsafe name apart on disk while their titles stay verbatim. The directories a
    /// rolled-back transaction leaves behind are empty, which the layout already tolerates.
    /// </summary>
    private void AddGroups(
        IReadOnlyList<PlannedGroup> planned,
        Project project,
        ProjectFile file,
        IReadOnlyList<ResourceGroup> existingGroups,
        IResourceGroupRepository groupRepo,
        Dictionary<string, ResourceGroupId> groupIds,
        DateTimeOffset now)
    {
        if (planned.Count == 0)
        {
            return;
        }

        // The guard ProjectService.RequireClaimedGroupParent states for every group action:
        // Path.Combine swallows an empty part, so an unclaimed parent would put the group's
        // directory somewhere no part of the layout agrees with, recorded on the row for good.
        if (project.FolderSegment.Length == 0 || file.FolderSegment.Length == 0)
        {
            throw new DomainException(
                "This File's storage folders are not ready. Reopen the app and try again.");
        }

        // Two-argument FolderFor on purpose: this is the groups' PARENT folder.
        var parent = ResourceLayout.FolderFor(project, file);
        var claimed = existingGroups
            .Select(g => g.FolderSegment)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var add in planned)
        {
            var group = ResourceGroup.CreateForDrive(file.Id, add.Title, add.SortOrder, add.DriveFolderId, now);
            var segment = storage.ReserveFolderSegment(
                parent, ResourceLayout.Sanitize(group.Title, group.Id.ToString()), claimed);
            claimed.Add(segment);
            group.RelocateTo(segment, now);
            groupRepo.Add(group);
            groupIds[add.DriveFolderId] = group.Id;
        }
    }

    /// <summary>
    /// The group an item belongs in. The planner only ever names a top folder that is an
    /// existing Drive group or one added by the same plan, so a miss is a planner bug, and
    /// throwing rolls the whole sync back rather than filing the item loose for good.
    /// </summary>
    private static ResourceGroupId? GroupFor(string? topFolderId, Dictionary<string, ResourceGroupId> groupIds)
        => topFolderId is null
            ? null
            : groupIds.TryGetValue(topFolderId, out var id)
                ? id
                : throw new InvalidOperationException($"The sync plan names Drive folder {topFolderId}, which has no group.");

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

    /// <summary>
    /// Removed items and items whose text changed flag what an AI answer derived from them.
    /// Each call is isolated: the sync has committed, so a refusal can only cost the calls
    /// after it, or misreport a sync that fully succeeded. Same reasoning as
    /// <c>ProjectService.AfterCommit</c>.
    /// </summary>
    private void InvalidateAfterCommit(DriveSyncPlan plan)
    {
        var changed = plan.ItemsToChange.Where(c => c.IndexText is not null).Select(c => c.Resource.Id);
        foreach (var id in plan.ItemsToRemove.Concat(changed))
        {
            try
            {
                invalidator?.InvalidateForResource(id);
            }
            catch (Exception)
            {
                // Deliberately unreported at this layer, as in ProjectService.AfterCommit.
            }
        }
    }
}
