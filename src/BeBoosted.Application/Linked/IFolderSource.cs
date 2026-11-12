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
    /// path relative to <paramref name="root"/>, and what below the root could not be read.
    /// Throws <see cref="FolderSourceException"/> when the root itself is missing or cannot
    /// be read.
    /// </summary>
    Task<FolderRead> ReadAsync(string root, CancellationToken ct);
}

/// <summary>
/// One walk of a linked folder.
/// </summary>
/// <param name="Entries">What the walk read: top-level subfolders and items.</param>
/// <param name="Unreadable">
/// The relative paths below the root that could not be read: a subfolder that could not be
/// listed, or a text file that could not be opened. Nothing at or below one is in
/// <paramref name="Entries"/>, and the sync keeps what it stored for them.
/// </param>
public sealed record FolderRead(IReadOnlyList<LinkedEntry> Entries, IReadOnlyList<string> Unreadable);

/// <summary>A linked folder's root could not be read, for a reason the sync can name.</summary>
public sealed class FolderSourceException(DriveSyncProblem problem, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public DriveSyncProblem Problem { get; } = problem;
}
