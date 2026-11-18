namespace BeBoosted.Application.Drive;

/// <summary>Walks a linked Drive folder breadth-first into a flat tree the sync planner consumes.</summary>
public static class DriveTreeReader
{
    public static async Task<DriveTree> ReadAsync(IDriveClient client, string rootFolderId, CancellationToken ct)
    {
        var topFolders = new List<DriveTreeFolder>();
        var items = new List<DriveTreeItem>();
        var visitedFolders = new HashSet<string> { rootFolderId };
        var seenItems = new HashSet<string>();
        var queue = new Queue<(string FolderId, string? TopId, string[] Chain)>();
        queue.Enqueue((rootFolderId, null, []));

        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (folderId, topId, chain) = queue.Dequeue();
            var children = await client.ListChildrenAsync(folderId, ct);

            foreach (var child in children)
            {
                if (child.MimeType == DriveTypes.Folder)
                {
                    if (!visitedFolders.Add(child.Id)) continue;
                    if (topId is null) topFolders.Add(new DriveTreeFolder(child.Id, child.Name));
                    queue.Enqueue((child.Id, topId ?? child.Id, [.. chain, child.Name]));
                }
                else if (seenItems.Add(child.Id))
                {
                    items.Add(new DriveTreeItem(child, topId, chain.Length == 0 ? null : string.Join(" / ", chain)));
                }
            }
        }

        return new DriveTree(topFolders, items);
    }
}

public sealed record DriveTree(IReadOnlyList<DriveTreeFolder> TopFolders, IReadOnlyList<DriveTreeItem> Items);

/// <summary>A top-level subfolder of the linked root.</summary>
public sealed record DriveTreeFolder(string FolderId, string Name);

/// <summary>An item with the top-level folder it lives under and its folder chain below the root.</summary>
public sealed record DriveTreeItem(DriveEntry Entry, string? TopFolderId, string? Path);
