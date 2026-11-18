namespace BeBoosted.Domain.Projects;

/// <summary>Why the last Google Drive sync of a linked File did not complete.</summary>
public enum DriveSyncProblem
{
    None = 0,
    NotConnected = 1,
    Unreachable = 2,
    SignInExpired = 3,
    NoAccess = 4,
    UnreadableReply = 5,
}

/// <summary>The Drive state of a linked File: which folder it mirrors and how the last sync went.</summary>
public sealed record DriveLink(
    string FolderId,
    DateTimeOffset? LastSyncedAt,
    DriveSyncProblem Problem,
    DateTimeOffset? ProblemAt);

/// <summary>The Drive identity of a resource mirrored from a linked File's folder.</summary>
public sealed record DriveItem(
    string FileId,
    string MimeType,
    DateTimeOffset? ModifiedTime,
    string? Path);
