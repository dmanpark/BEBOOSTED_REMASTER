using BeBoosted.Domain.Projects;

namespace BeBoosted.Application.Linked;

/// <summary>
/// Reads a local folder a File mirrors. It only ever reads: nothing is written to the folder.
/// The implementation lives in Infrastructure.
/// </summary>
public interface IFolderSource
{
    /// <summary>
    /// The folder's top-level subfolders and every item below it, as entries keyed by their
    /// path relative to <paramref name="root"/>. Throws <see cref="FolderSourceException"/>
    /// when the root itself is missing or cannot be read.
    /// </summary>
    Task<IReadOnlyList<LinkedEntry>> ReadAsync(string root, CancellationToken ct);
}

/// <summary>A linked folder's root could not be read, for a reason the sync can name.</summary>
public sealed class FolderSourceException(DriveSyncProblem problem, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public DriveSyncProblem Problem { get; } = problem;
}
