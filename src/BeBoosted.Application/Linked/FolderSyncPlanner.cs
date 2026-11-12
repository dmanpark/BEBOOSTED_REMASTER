using BeBoosted.Domain.Projects;

namespace BeBoosted.Application.Linked;

/// <summary>
/// The folder side of the neutral planner. An item's key is its path relative to the linked
/// folder, so a rename or a move is a removal and an addition; an item whose path stays is
/// updated in place, keeping its id, when its modified time or title changes.
/// </summary>
public static class FolderSyncPlanner
{
    public static LinkedSyncPlan Plan(
        IReadOnlyList<ResourceGroup> groups, IReadOnlyList<Resource> resources, IReadOnlyList<LinkedEntry> entries)
    {
        var current = new Dictionary<string, Resource>(StringComparer.Ordinal);
        foreach (var resource in resources)
        {
            if (resource.Folder is { } folder)
            {
                current.TryAdd(folder.RelativePath, resource);
            }
        }

        // The walk reads every small text file each time; an unchanged one keeps its stored
        // text (null), so a sync that finds nothing new plans nothing and flags no answer.
        var resolved = entries
            .Select(e => !e.IsFolder && current.TryGetValue(e.Key, out var row) && !TextMayHaveChanged(row, e)
                ? e with { IndexText = null }
                : e)
            .ToList();

        return LinkedSyncPlanner.Plan(groups, g => g.FolderItemPath, resources, Stored, resolved);
    }

    /// <summary>
    /// The folder chain of a relative path below the root, <c>"A / B"</c>, or null for an item
    /// directly in the root. The walk and the stored rows both read it from here.
    /// </summary>
    public static string? DisplayPath(string relativePath)
    {
        var folders = Path.GetDirectoryName(relativePath)?
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        return folders is { Length: > 0 } ? string.Join(" / ", folders) : null;
    }

    private static bool TextMayHaveChanged(Resource row, LinkedEntry entry)
        => row.Folder?.ModifiedTime != entry.Modified || row.Title != entry.Title;

    /// <summary>A folder row as the entry it was stored from; null for a row that is not a folder item.</summary>
    private static LinkedEntry? Stored(Resource resource)
        => resource.Folder is { } folder
            ? new LinkedEntry(folder.RelativePath, resource.Title, false, null, DisplayPath(folder.RelativePath),
                folder.ModifiedTime, resource.Url ?? string.Empty, null)
            : null;
}
