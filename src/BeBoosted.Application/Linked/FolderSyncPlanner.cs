using BeBoosted.Domain.Projects;

namespace BeBoosted.Application.Linked;

/// <summary>
/// The folder side of the neutral planner. An item's key is its path relative to the linked
/// folder, so a rename or a move is a removal and an addition; an item whose path stays is
/// updated in place, keeping its id, when its modified time or title changes.
///
/// What the walk could not read keeps what was stored for it: every mirrored group and row at
/// or below an unreadable path is planned exactly as stored, so nothing there is changed or
/// removed, and nothing new is added beneath it. Its stored modified time stays too, so the
/// next sync that can read it sees the change and reads the text again.
/// </summary>
public static class FolderSyncPlanner
{
    public static LinkedSyncPlan Plan(
        IReadOnlyList<ResourceGroup> groups, IReadOnlyList<Resource> resources, FolderRead read)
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
        var resolved = read.Entries
            .Where(e => !IsHeld(e.Key, read.Unreadable))
            .Select(e => !e.IsFolder && current.TryGetValue(e.Key, out var row) && !TextMayHaveChanged(row, e)
                ? e with { IndexText = null }
                : e)
            .ToList();
        resolved.AddRange(AsStored(groups, current, read.Unreadable));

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

    /// <summary>
    /// Every mirrored group and row at or below an unreadable path, as the entry that plans no
    /// change to it: its stored title, place and modified time, and no text, which keeps the
    /// stored text. Groups and rows are matched first-wins, as the core matches them.
    /// </summary>
    private static List<LinkedEntry> AsStored(
        IReadOnlyList<ResourceGroup> groups, Dictionary<string, Resource> current, IReadOnlyList<string> unreadable)
    {
        var kept = new List<LinkedEntry>();
        if (unreadable.Count == 0)
        {
            return kept;
        }

        var mirrored = new Dictionary<string, ResourceGroup>(StringComparer.Ordinal);
        foreach (var group in groups)
        {
            if (group.FolderItemPath is { } key)
            {
                mirrored.TryAdd(key, group);
            }
        }

        foreach (var (key, group) in mirrored)
        {
            if (IsHeld(key, unreadable))
            {
                kept.Add(new LinkedEntry(key, group.Title, true, null, null, null, string.Empty, null));
            }
        }

        var keyByGroupId = mirrored.ToDictionary(kv => kv.Value.Id, kv => kv.Key);
        foreach (var (key, row) in current)
        {
            if (IsHeld(key, unreadable) && Stored(row) is { } entry)
            {
                var top = row.GroupId is { } id && keyByGroupId.TryGetValue(id, out var topKey) ? topKey : null;
                kept.Add(entry with { TopFolderKey = top });
            }
        }

        return kept;
    }

    /// <summary>The key is an unreadable path or lies below one.</summary>
    private static bool IsHeld(string key, IReadOnlyList<string> unreadable)
        => unreadable.Any(path => key == path
            || (key.Length > path.Length
                && key.StartsWith(path, StringComparison.Ordinal)
                && (key[path.Length] == Path.DirectorySeparatorChar || key[path.Length] == Path.AltDirectorySeparatorChar)));

    private static bool TextMayHaveChanged(Resource row, LinkedEntry entry)
        => row.Folder?.ModifiedTime != entry.Modified || row.Title != entry.Title;

    /// <summary>A folder row as the entry it was stored from; null for a row that is not a folder item.</summary>
    private static LinkedEntry? Stored(Resource resource)
        => resource.Folder is { } folder
            ? new LinkedEntry(folder.RelativePath, resource.Title, false, null, DisplayPath(folder.RelativePath),
                folder.ModifiedTime, resource.Url ?? string.Empty, null)
            : null;
}
