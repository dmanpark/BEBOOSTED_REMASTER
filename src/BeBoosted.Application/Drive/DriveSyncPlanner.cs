using BeBoosted.Application.Linked;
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

/// <summary>
/// The pure diff between a linked File's stored Drive mirror and a freshly read tree. An
/// adapter over <see cref="LinkedSyncPlanner"/>: it maps the tree to entries with Drive's own
/// rules applied, lets the neutral core diff them, and maps the plan back to Drive's records.
/// </summary>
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
        var plan = PlanLinked(groups, resources, tree, exportedTexts);
        return new DriveSyncPlan(
            plan.GroupsToAdd.Select(g => new PlannedGroup(g.Key, g.Title, g.SortOrder)).ToList(),
            plan.GroupsToChange.Select(g => new GroupChange(g.Group, g.Title, g.SortOrder)).ToList(),
            plan.GroupsToRemove,
            plan.ItemsToAdd.Select(e => new PlannedItem(
                e.Title, e.Open, ItemFor(e), e.TopFolderKey, e.IndexText ?? throw new InvalidOperationException(
                    $"The sync plan adds Drive item {e.Key} without its text.")))
                .ToList(),
            plan.ItemsToChange.Select(c => new ItemChange(
                c.Resource, c.Entry.Title, c.Entry.Open, ItemFor(c.Entry), c.Entry.TopFolderKey, c.Entry.IndexText))
                .ToList(),
            plan.ItemsToRemove);
    }

    /// <summary>
    /// The same diff in source-neutral terms, for the shared apply. Drive's own rules stay
    /// here: what a row opens, and when a Google-native item's text is re-exported or kept.
    /// The core matches, orders, and compares.
    /// </summary>
    internal static LinkedSyncPlan PlanLinked(
        IReadOnlyList<ResourceGroup> groups,
        IReadOnlyList<Resource> resources,
        DriveTree tree,
        IReadOnlyDictionary<string, string> exportedTexts)
    {
        var byFileId = IndexByFileId(resources);
        var entries = new List<LinkedEntry>();
        foreach (var folder in tree.TopFolders)
        {
            entries.Add(new LinkedEntry(folder.FolderId, NormalizeTitle(folder.Name), true, null, null, null, string.Empty, null));
        }

        foreach (var item in DistinctItems(tree))
        {
            entries.Add(EntryFor(item, byFileId.GetValueOrDefault(item.Entry.Id), exportedTexts));
        }

        return LinkedSyncPlanner.Plan(groups, g => g.DriveFolderId, resources, Stored, entries);
    }

    /// <summary>The DriveItem a planned entry records.</summary>
    internal static DriveItem ItemFor(LinkedEntry entry)
        => new(entry.Key, entry.Type ?? throw new InvalidOperationException(
            $"The sync plan names Drive item {entry.Key} without its type."), entry.Modified, entry.Path);

    /// <summary>
    /// What an item should look like after this sync, given the row it would update. A
    /// native item whose export failed records a null modified time — the retry marker
    /// NeedsExport reads — and keeps its old text; an existing item's text is rewritten only
    /// when its export ran (native) or its title or path changed (everything else).
    /// </summary>
    private static LinkedEntry EntryFor(
        DriveTreeItem item, Resource? current, IReadOnlyDictionary<string, string> exportedTexts)
    {
        var entry = item.Entry;
        var title = NormalizeTitle(entry.Name);
        var url = UrlFor(entry);
        var native = DriveTypes.ExportMimeFor(entry.MimeType) is not null;
        var hasText = exportedTexts.TryGetValue(entry.Id, out var text);

        if (current?.Drive is not { } old)
        {
            var modified = native && !hasText ? null : entry.ModifiedTime;
            var index = DriveIndexText.Build(title, item.Path, native && hasText ? text : null);
            return new LinkedEntry(entry.Id, title, false, item.TopFolderId, item.Path, modified, url, index, entry.MimeType);
        }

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

        return new LinkedEntry(entry.Id, title, false, item.TopFolderId, item.Path, newModified, url, newIndex, entry.MimeType);
    }

    /// <summary>A Drive row as the entry it was stored from; null for a row that is not a Drive item.</summary>
    private static LinkedEntry? Stored(Resource resource)
        => resource.Drive is { } drive
            ? new LinkedEntry(drive.FileId, resource.Title, false, null, drive.Path, drive.ModifiedTime,
                resource.Url ?? string.Empty, null, drive.MimeType)
            : null;

    private static string NormalizeTitle(string name) => LinkedSyncPlanner.NormalizeTitle(name);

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
