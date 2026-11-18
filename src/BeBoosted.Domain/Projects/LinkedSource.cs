namespace BeBoosted.Domain.Projects;

/// <summary>What a linked File mirrors. Persisted as <c>'drive'</c> / <c>'folder'</c>; null for an ordinary File.</summary>
public enum LinkedSourceKind
{
    Drive,
    Folder,
}

/// <summary>
/// The source-neutral view of a linked File: which kind of source it mirrors, its root (the
/// Drive folder id or the local folder path) and how the last sync went.
/// </summary>
public sealed record LinkedSource(
    LinkedSourceKind Kind,
    string Root,
    DateTimeOffset? LastSyncedAt,
    DriveSyncProblem Problem,
    DateTimeOffset? ProblemAt);

/// <summary>The folder state of a linked File: which local folder it mirrors and how the last sync went.</summary>
public sealed record FolderLink(
    string Root,
    DateTimeOffset? LastSyncedAt,
    DriveSyncProblem Problem,
    DateTimeOffset? ProblemAt);

/// <summary>The folder identity of a resource mirrored from a linked File's local folder.</summary>
public sealed record FolderItem(
    string RelativePath,
    DateTimeOffset ModifiedTime);

/// <summary>
/// The one rule for a path inside a linked folder: present, and relative to that folder. It is
/// kept verbatim, never trimmed: a name may start with a space, and the path is the item's identity.
/// </summary>
internal static class FolderPaths
{
    internal static string RequireRelative(string? relativePath, string refusal)
        => string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath)
            ? throw new DomainException(refusal)
            : relativePath;
}
