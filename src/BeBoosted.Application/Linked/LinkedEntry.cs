using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Application.Linked;

/// <summary>
/// One thing a linked source holds, in source-neutral terms: a top-level subfolder
/// (<see cref="IsFolder"/>, which becomes a group) or an item (which becomes a row).
/// </summary>
/// <param name="Key">The item's identity in its source: a Drive id, or a path relative to the linked folder.</param>
/// <param name="Title">The row or group title, already normalized.</param>
/// <param name="IsFolder">A top-level subfolder of the root rather than an item.</param>
/// <param name="TopFolderKey">The key of the top-level subfolder an item lives under, or null for a loose item.</param>
/// <param name="Path">The item's folder chain below the root, <c>"A / B"</c>, or null for a loose item.</param>
/// <param name="Modified">When the source last changed the item, as the row records it.</param>
/// <param name="Open">What the row opens: a URL for Drive, an absolute local path for a folder.</param>
/// <param name="IndexText">
/// The searchable text. Null on an item that is already mirrored keeps the stored text; a
/// new item always carries its text.
/// </param>
/// <param name="Type">
/// The source's own type for the item (a Drive mime type), or null when the source has none.
/// A change of type is a change to the row.
/// </param>
public sealed record LinkedEntry(
    string Key,
    string Title,
    bool IsFolder,
    string? TopFolderKey,
    string? Path,
    DateTimeOffset? Modified,
    string Open,
    string? IndexText,
    string? Type = null);

/// <summary>The diff between a linked File's stored mirror and a freshly read source.</summary>
public sealed record LinkedSyncPlan(
    IReadOnlyList<LinkedGroupAdd> GroupsToAdd,
    IReadOnlyList<LinkedGroupChange> GroupsToChange,
    IReadOnlyList<ResourceGroupId> GroupsToRemove,
    IReadOnlyList<LinkedEntry> ItemsToAdd,
    IReadOnlyList<LinkedItemChange> ItemsToChange,
    IReadOnlyList<ResourceId> ItemsToRemove)
{
    public bool IsEmpty =>
        GroupsToAdd.Count == 0 && GroupsToChange.Count == 0 && GroupsToRemove.Count == 0
        && ItemsToAdd.Count == 0 && ItemsToChange.Count == 0 && ItemsToRemove.Count == 0;
}

/// <summary>A top-level subfolder with no group yet.</summary>
public sealed record LinkedGroupAdd(string Key, string Title, int SortOrder);

/// <summary>A mirrored group whose title or place changed.</summary>
public sealed record LinkedGroupChange(ResourceGroup Group, string Title, int SortOrder);

/// <summary>A mirrored row that differs from its entry. A null <see cref="LinkedEntry.IndexText"/> keeps the stored text.</summary>
public sealed record LinkedItemChange(Resource Resource, LinkedEntry Entry);
