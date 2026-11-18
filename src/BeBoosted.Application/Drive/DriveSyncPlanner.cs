using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Application.Drive;

public sealed record DriveSyncPlan(
    IReadOnlyList<PlannedGroup> GroupsToAdd,
    IReadOnlyList<GroupChange> GroupsToChange,
    IReadOnlyList<ResourceGroupId> GroupsToRemove,
    IReadOnlyList<PlannedItem> ItemsToAdd,
    IReadOnlyList<ItemChange> ItemsToChange,
    IReadOnlyList<ResourceId> ItemsToRemove)
{
    public bool IsEmpty =>
        GroupsToAdd.Count == 0 && GroupsToChange.Count == 0 && GroupsToRemove.Count == 0
        && ItemsToAdd.Count == 0 && ItemsToChange.Count == 0 && ItemsToRemove.Count == 0;
}

public sealed record PlannedGroup(string DriveFolderId, string Title, int SortOrder);

public sealed record GroupChange(ResourceGroup Group, string Title, int SortOrder);

public sealed record PlannedItem(string Title, string Url, DriveItem Drive, string? TopFolderId, string IndexText);

public sealed record ItemChange(Resource Resource, string Title, string Url, DriveItem Drive, string? TopFolderId, string? IndexText);

/// <summary>The pure diff between a linked File's stored Drive mirror and a freshly read tree.</summary>
public static class DriveSyncPlanner
{
    public static IReadOnlyList<DriveTreeItem> NeedsExport(IReadOnlyList<Resource> existing, DriveTree tree)
    {
        var byFileId = IndexByFileId(existing);
        return DistinctItems(tree)
            .Where(item => NeedsExportCore(item, byFileId.GetValueOrDefault(item.Entry.Id)))
            .ToList();
    }

    public static DriveSyncPlan Plan(
        IReadOnlyList<ResourceGroup> groups,
        IReadOnlyList<Resource> resources,
        DriveTree tree,
        IReadOnlyDictionary<string, string> exportedTexts)
    {
        var driveGroups = groups.Where(g => g.DriveFolderId is not null)
            .GroupBy(g => g.DriveFolderId!).ToDictionary(x => x.Key, x => x.First());
        var groupFolderById = driveGroups.Values.ToDictionary(g => g.Id, g => g.DriveFolderId!);

        var groupsToAdd = new List<PlannedGroup>();
        var groupsToChange = new List<GroupChange>();
        var order = tree.TopFolders
            .GroupBy(f => f.FolderId).Select(x => x.First())
            .OrderBy(f => NormalizeTitle(f.Name), StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.FolderId, StringComparer.Ordinal)
            .ToList();
        for (var i = 0; i < order.Count; i++)
        {
            var title = NormalizeTitle(order[i].Name);
            if (!driveGroups.TryGetValue(order[i].FolderId, out var group))
            {
                groupsToAdd.Add(new PlannedGroup(order[i].FolderId, title, i));
            }
            else if (group.Title != title || group.SortOrder != i)
            {
                groupsToChange.Add(new GroupChange(group, title, i));
            }
        }

        var liveFolders = order.Select(f => f.FolderId).ToHashSet(StringComparer.Ordinal);
        var groupsToRemove = driveGroups.Values
            .Where(g => !liveFolders.Contains(g.DriveFolderId!)).Select(g => g.Id).ToList();

        var byFileId = IndexByFileId(resources);
        var items = DistinctItems(tree).ToList();
        var itemsToAdd = new List<PlannedItem>();
        var itemsToChange = new List<ItemChange>();
        foreach (var item in items)
        {
            var entry = item.Entry;
            var title = NormalizeTitle(entry.Name);
            var url = UrlFor(entry);
            var native = DriveTypes.ExportMimeFor(entry.MimeType) is not null;
            var hasText = exportedTexts.TryGetValue(entry.Id, out var text);
            byFileId.TryGetValue(entry.Id, out var current);

            if (current is null)
            {
                var modified = native && !hasText ? null : entry.ModifiedTime;
                var drive = new DriveItem(entry.Id, entry.MimeType, modified, item.Path);
                var index = DriveIndexText.Build(title, item.Path, native && hasText ? text : null);
                itemsToAdd.Add(new PlannedItem(title, url, drive, item.TopFolderId, index));
                continue;
            }

            var old = current.Drive!;
            var metaChanged = current.Title != title || old.Path != item.Path;
            var exportNeeded = native && NeedsExportCore(item, current);
            // A failed export of an existing item stores the null retry marker, like a new item, so NeedsExport tries again.
            var newModified = exportNeeded && !hasText ? null : entry.ModifiedTime;
            string? newIndex;
            if (native)
            {
                newIndex = exportNeeded && hasText ? DriveIndexText.Build(title, item.Path, text) : null;
            }
            else
            {
                newIndex = metaChanged ? DriveIndexText.Build(title, item.Path, null) : null;
            }

            var newDrive = new DriveItem(entry.Id, entry.MimeType, newModified, item.Path);
            var currentTop = current.GroupId is { } gid && groupFolderById.TryGetValue(gid, out var f) ? f : null;
            var differs = metaChanged
                || current.Url != url
                || old != newDrive
                || currentTop != item.TopFolderId
                || newIndex is not null;
            if (differs)
            {
                itemsToChange.Add(new ItemChange(current, title, url, newDrive, item.TopFolderId, newIndex));
            }
        }

        var liveItems = items.Select(i => i.Entry.Id).ToHashSet(StringComparer.Ordinal);
        var itemsToRemove = byFileId
            .Where(kv => !liveItems.Contains(kv.Key)).Select(kv => kv.Value.Id).ToList();

        return new DriveSyncPlan(groupsToAdd, groupsToChange, groupsToRemove, itemsToAdd, itemsToChange, itemsToRemove);
    }

    private static string NormalizeTitle(string name) => string.IsNullOrWhiteSpace(name) ? "Untitled" : name.Trim();

    /// <summary>
    /// What a row opens. A shortcut's own link opens the shortcut, so a shortcut to a file
    /// opens its target instead (Ruling 19). A shortcut to a folder, or to something Drive
    /// did not name, keeps its own link.
    /// </summary>
    private static string UrlFor(DriveEntry entry)
        => entry is { MimeType: DriveTypes.Shortcut, ShortcutTargetId: { Length: > 0 } targetId, ShortcutTargetMimeType: { } targetMime }
            && targetMime != DriveTypes.Folder
                ? $"https://drive.google.com/open?id={Uri.EscapeDataString(targetId)}"
                : entry.WebViewLink;

    private static Dictionary<string, Resource> IndexByFileId(IReadOnlyList<Resource> resources)
        => resources.Where(r => r.Drive is not null)
            .GroupBy(r => r.Drive!.FileId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

    private static IEnumerable<DriveTreeItem> DistinctItems(DriveTree tree)
        => tree.Items.GroupBy(i => i.Entry.Id, StringComparer.Ordinal).Select(g => g.First());

    private static bool NeedsExportCore(DriveTreeItem item, Resource? current)
    {
        if (DriveTypes.ExportMimeFor(item.Entry.MimeType) is null)
        {
            return false;
        }

        if (current?.Drive is not { } old)
        {
            return true;
        }

        return old.ModifiedTime is null
            || old.ModifiedTime != item.Entry.ModifiedTime
            || current.Title != NormalizeTitle(item.Entry.Name)
            || old.Path != item.Path;
    }
}
