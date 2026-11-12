using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Application.Linked;

/// <summary>How one kind of source turns plan entries into rows and recognizes its own.</summary>
internal interface ILinkedRows
{
    /// <summary>The File still mirrors the source this sync read; false when it was relinked or unlinked.</summary>
    bool Mirrors(ProjectFile file);

    /// <summary>A group's source key, or null for a group this source does not mirror.</summary>
    string? GroupKey(ResourceGroup group);

    ResourceGroup CreateGroup(ProjectFileId fileId, LinkedGroupAdd add, DateTimeOffset now);

    Resource Create(ProjectFileId fileId, LinkedEntry entry, ResourceGroupId? groupId, DateTimeOffset now);

    void Update(Resource resource, LinkedEntry entry, ResourceGroupId? groupId, DateTimeOffset now);
}

/// <summary>
/// Writes a linked File's sync plan in one transaction, and afterwards flags what an AI answer
/// derived from the rows it removed or re-texted. Shared by every source, so a Drive File and
/// a folder File are mirrored by the same steps in the same order.
///
/// It writes only rows belonging to the linked File and only through the repositories handed
/// to the transaction. It never changes the File's title: a rename in BeBoosted is the
/// user's, and survives every sync.
/// </summary>
internal sealed class LinkedSyncApply(
    IProjectMutations mutations,
    IResourceStorage storage,
    IClock clock,
    IProvenanceInvalidator? invalidator)
{
    /// <summary>
    /// Writes the plan in one transaction and returns true, or writes nothing and returns
    /// false when the File is gone or now mirrors another source. The File is re-read inside
    /// the transaction, so the check and the writes cannot be separated by a delete.
    /// </summary>
    public bool Apply(
        Project project, ProjectFileId fileId, IReadOnlyList<ResourceGroup> existingGroups,
        LinkedSyncPlan plan, ILinkedRows rows)
    {
        var applied = false;
        mutations.Execute((_, fileRepo, resourceRepo, _, groupRepo) =>
        {
            applied = false;
            var file = fileRepo.GetById(fileId);
            if (file is null || !rows.Mirrors(file))
            {
                return;
            }

            var now = clock.Now;
            var groupIds = new Dictionary<string, ResourceGroupId>(StringComparer.Ordinal);
            foreach (var group in existingGroups)
            {
                if (rows.GroupKey(group) is { } key)
                {
                    groupIds.TryAdd(key, group.Id);
                }
            }

            AddGroups(plan.GroupsToAdd, project, file, existingGroups, groupRepo, groupIds, rows, now);

            foreach (var change in plan.GroupsToChange)
            {
                // The folder segment stays as reserved: a renamed source folder renames the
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
                var resource = rows.Create(fileId, item, GroupFor(item.TopFolderKey, groupIds), now);
                resource.MarkIndexed(now);
                resourceRepo.Add(resource);
                resourceRepo.SetIndexText(resource.Id, item.IndexText ?? throw new InvalidOperationException(
                    $"The sync plan adds item {item.Key} without its text."));
            }

            foreach (var change in plan.ItemsToChange)
            {
                var resource = change.Resource;
                rows.Update(resource, change.Entry, GroupFor(change.Entry.TopFolderKey, groupIds), now);
                if (change.Entry.IndexText is not null)
                {
                    resource.MarkIndexed(now);
                }

                resourceRepo.Update(resource);

                // Null means keep the stored text: Update never writes index_text.
                if (change.Entry.IndexText is { } text)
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
    /// Removed items and items whose text changed flag what an AI answer derived from them.
    /// Each call is isolated: the sync has committed, so a refusal can only cost the calls
    /// after it, or misreport a sync that fully succeeded. Same reasoning as
    /// <c>ProjectService.AfterCommit</c>.
    /// </summary>
    public void InvalidateAfterCommit(LinkedSyncPlan plan)
    {
        var changed = plan.ItemsToChange.Where(c => c.Entry.IndexText is not null).Select(c => c.Resource.Id);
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

    /// <summary>
    /// Creates each new group with a reserved folder segment. A group row requires one, and
    /// reserving here — inside the File's own folder, avoiding every sibling's segment and
    /// every one reserved so far — keeps two source folders with the same or an unsafe name
    /// apart on disk while their titles stay verbatim. The directories a rolled-back
    /// transaction leaves behind are empty, which the layout already tolerates.
    /// </summary>
    private void AddGroups(
        IReadOnlyList<LinkedGroupAdd> planned,
        Project project,
        ProjectFile file,
        IReadOnlyList<ResourceGroup> existingGroups,
        IResourceGroupRepository groupRepo,
        Dictionary<string, ResourceGroupId> groupIds,
        ILinkedRows rows,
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
            var group = rows.CreateGroup(file.Id, add, now);
            var segment = storage.ReserveFolderSegment(
                parent, ResourceLayout.Sanitize(group.Title, group.Id.ToString()), claimed);
            claimed.Add(segment);
            group.RelocateTo(segment, now);
            groupRepo.Add(group);
            groupIds[add.Key] = group.Id;
        }
    }

    /// <summary>
    /// The group an item belongs in. The planner only ever names a top folder that is an
    /// existing mirrored group or one added by the same plan, so a miss is a planner bug, and
    /// throwing rolls the whole sync back rather than filing the item loose for good.
    /// </summary>
    private static ResourceGroupId? GroupFor(string? topFolderKey, Dictionary<string, ResourceGroupId> groupIds)
        => topFolderKey is null
            ? null
            : groupIds.TryGetValue(topFolderKey, out var id)
                ? id
                : throw new InvalidOperationException($"The sync plan names folder {topFolderKey}, which has no group.");
}
