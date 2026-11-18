using BeBoosted.Domain.Projects;

namespace BeBoosted.Application.Drive;

/// <summary>The Drive operations the sync needs. The Google implementation lives in Infrastructure.</summary>
public interface IDriveClient
{
    Task<DriveEntry> GetItemAsync(string id, CancellationToken ct);

    /// <summary>Every child of the folder, across all pages.</summary>
    Task<IReadOnlyList<DriveEntry>> ListChildrenAsync(string folderId, CancellationToken ct);

    Task<string> ExportTextAsync(string fileId, string exportMimeType, CancellationToken ct);

    Task<string> GetAccountEmailAsync(CancellationToken ct);
}

public sealed record DriveEntry(
    string Id,
    string Name,
    string MimeType,
    DateTimeOffset? ModifiedTime,
    string WebViewLink,
    string? ShortcutTargetId,
    string? ShortcutTargetMimeType);

/// <summary>A Drive call failed in a way the sync can name.</summary>
public sealed class DriveClientException(DriveSyncProblem problem, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public DriveSyncProblem Problem { get; } = problem;
}
