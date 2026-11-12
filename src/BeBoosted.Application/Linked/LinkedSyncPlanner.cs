using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Application.Linked;

/// <summary>
/// The pure, source-neutral diff between a linked File's stored mirror and a freshly read
/// source. Top-level subfolders become groups, ordered by title; items are matched to rows by
/// key, so a row keeps its id for as long as its item exists. What a key is, and what a row
/// looked like when it was stored, is the source adapter's business.
/// </summary>
public static class LinkedSyncPlanner
{
    /// <param name="groups">The File's groups.</param>
    /// <param name="groupKey">A group's source key, or null for a group the source does not mirror.</param>
    /// <param name="resources">The File's rows.</param>
    /// <param name="stored">
    /// A row as the entry it was stored from, or null for a row the source does not mirror.
    /// Its <see cref="LinkedEntry.TopFolderKey"/> and <see cref="LinkedEntry.IndexText"/> are ignored:
    /// the row's group says the first, and the stored text is never compared.
    /// </param>
    /// <param name="entries">The source as read now: its top-level subfolders and its items.</param>
    public static LinkedSyncPlan Plan(
        IReadOnlyList<ResourceGroup> groups,
        Func<ResourceGroup, string?> groupKey,
        IReadOnlyList<Resource> resources,
        Func<Resource, LinkedEntry?> stored,
        IReadOnlyList<LinkedEntry> entries)
    {
        var mirroredGroups = new Dictionary<string, ResourceGroup>(StringComparer.Ordinal);
        foreach (var group in groups)
        {
            if (groupKey(group) is { } key)
            {
                mirroredGroups.TryAdd(key, group);
            }
        }

        var keyByGroupId = mirroredGroups.ToDictionary(kv => kv.Value.Id, kv => kv.Key);

        var groupsToAdd = new List<LinkedGroupAdd>();
        var groupsToChange = new List<LinkedGroupChange>();
        var order = entries.Where(e => e.IsFolder)
            .GroupBy(e => e.Key, StringComparer.Ordinal).Select(x => x.First())
            .OrderBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Key, StringComparer.Ordinal)
            .ToList();
        for (var i = 0; i < order.Count; i++)
        {
            var title = order[i].Title;
            if (!mirroredGroups.TryGetValue(order[i].Key, out var group))
            {
                groupsToAdd.Add(new LinkedGroupAdd(order[i].Key, title, i));
            }
            else if (group.Title != title || group.SortOrder != i)
            {
                groupsToChange.Add(new LinkedGroupChange(group, title, i));
            }
        }

        var liveFolders = order.Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        var groupsToRemove = mirroredGroups
            .Where(kv => !liveFolders.Contains(kv.Key)).Select(kv => kv.Value.Id).ToList();

        var current = new Dictionary<string, (Resource Row, LinkedEntry Stored)>(StringComparer.Ordinal);
        foreach (var resource in resources)
        {
            if (stored(resource) is { } entry)
            {
                current.TryAdd(entry.Key, (resource, entry));
            }
        }

        var items = entries.Where(e => !e.IsFolder)
            .GroupBy(e => e.Key, StringComparer.Ordinal).Select(x => x.First())
            .ToList();
        var itemsToAdd = new List<LinkedEntry>();
        var itemsToChange = new List<LinkedItemChange>();
        foreach (var item in items)
        {
            if (!current.TryGetValue(item.Key, out var row))
            {
                itemsToAdd.Add(item);
                continue;
            }

            var was = row.Stored;
            var currentTop = row.Row.GroupId is { } gid && keyByGroupId.TryGetValue(gid, out var top) ? top : null;
            var differs = was.Title != item.Title
                || was.Path != item.Path
                || was.Open != item.Open
                || was.Modified != item.Modified
                || was.Type != item.Type
                || currentTop != item.TopFolderKey
                || item.IndexText is not null;
            if (differs)
            {
                itemsToChange.Add(new LinkedItemChange(row.Row, item));
            }
        }

        var liveItems = items.Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        var itemsToRemove = current
            .Where(kv => !liveItems.Contains(kv.Key)).Select(kv => kv.Value.Row.Id).ToList();

        return new LinkedSyncPlan(groupsToAdd, groupsToChange, groupsToRemove, itemsToAdd, itemsToChange, itemsToRemove);
    }

    /// <summary>A source name as a row or group title: trimmed, and <c>Untitled</c> when blank.</summary>
    public static string NormalizeTitle(string name) => string.IsNullOrWhiteSpace(name) ? "Untitled" : name.Trim();
}
