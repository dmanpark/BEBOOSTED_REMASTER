using System.Text;
using BeBoosted.Application.Drive;
using BeBoosted.Application.Linked;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Infrastructure.Linked;

/// <summary>
/// Walks a local folder with <c>System.IO</c>, off the calling thread, into the entries the
/// folder sync plans from. It opens files only to read them and never writes.
///
/// Top-level subfolders become groups; deeper folders flatten into their top-level group,
/// their chain kept as <c>"A / B"</c>; files in the root are loose. Hidden and system
/// entries are skipped, and a reparse point (a symlink or junction) is never followed.
///
/// A root that is missing or cannot be listed fails the read. Anything below it that cannot
/// be read — a subfolder that cannot be listed, or a text file that cannot be opened — is
/// left out of the list, and the rest is returned.
/// </summary>
public sealed class LocalFolderSource : IFolderSource
{
    /// <summary>A <c>.txt</c> or <c>.md</c> file up to this size is indexed by its text.</summary>
    public const long MaxIndexedBytes = 1_048_576;

    private const FileAttributes Refused = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint;

    private static readonly EnumerationOptions OneLevel = new()
    {
        // The filter below decides, so the predicate the tests pin is the one the walk uses.
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    public Task<IReadOnlyList<LinkedEntry>> ReadAsync(string root, CancellationToken ct)
        => Task.Run(() => Read(root, ct), ct);

    /// <summary>The walk's filter: hidden, system and reparse-point entries are never listed or entered.</summary>
    internal static bool IsSkipped(FileAttributes attributes) => (attributes & Refused) != 0;

    /// <summary>Why the root could not be read: gone (moved, deleted, or its drive unplugged), or refused.</summary>
    internal static DriveSyncProblem Classify(Exception e) => e switch
    {
        DirectoryNotFoundException or DriveNotFoundException => DriveSyncProblem.SourceMissing,
        _ => DriveSyncProblem.NoAccess,
    };

    private static IReadOnlyList<LinkedEntry> Read(string root, CancellationToken ct)
    {
        if (!Directory.Exists(root))
        {
            throw new FolderSourceException(DriveSyncProblem.SourceMissing, "The linked folder does not exist.");
        }

        List<FileSystemInfo> children;
        try
        {
            children = List(new DirectoryInfo(root));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new FolderSourceException(Classify(e), "The linked folder could not be read.", e);
        }

        var entries = new List<LinkedEntry>();
        foreach (var child in children)
        {
            ct.ThrowIfCancellationRequested();
            if (child is DirectoryInfo folder)
            {
                var below = new List<LinkedEntry>();
                if (TryWalkTopFolder(root, folder, below, ct))
                {
                    entries.Add(new LinkedEntry(Path.GetRelativePath(root, folder.FullName),
                        LinkedSyncPlanner.NormalizeTitle(folder.Name), true, null, null, null, folder.FullName, null));
                    entries.AddRange(below);
                }
            }
            else if (child is FileInfo file && TryItem(root, file, topFolderKey: null) is { } item)
            {
                entries.Add(item);
            }
        }

        return entries;
    }

    /// <summary>
    /// Every file below a top-level subfolder, breadth-first. False when the subfolder itself
    /// cannot be listed: it is left out, group and all. A deeper folder that cannot be listed
    /// is left out on its own.
    /// </summary>
    private static bool TryWalkTopFolder(string root, DirectoryInfo top, List<LinkedEntry> into, CancellationToken ct)
    {
        var topKey = Path.GetRelativePath(root, top.FullName);
        var queue = new Queue<DirectoryInfo>();
        queue.Enqueue(top);
        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var folder = queue.Dequeue();
            List<FileSystemInfo> children;
            try
            {
                children = List(folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (folder == top)
                {
                    return false;
                }

                continue;
            }

            foreach (var child in children)
            {
                if (child is DirectoryInfo sub)
                {
                    queue.Enqueue(sub);
                }
                else if (child is FileInfo file && TryItem(root, file, topKey) is { } item)
                {
                    into.Add(item);
                }
            }
        }

        return true;
    }

    /// <summary>A folder's children the filter allows, read in full so a failure mid-listing is the listing's.</summary>
    private static List<FileSystemInfo> List(DirectoryInfo folder)
        => folder.EnumerateFileSystemInfos("*", OneLevel).Where(i => !IsSkipped(i.Attributes)).ToList();

    /// <summary>The entry for a file, or null when its text should be read and cannot be.</summary>
    private static LinkedEntry? TryItem(string root, FileInfo file, string? topFolderKey)
    {
        var relative = Path.GetRelativePath(root, file.FullName);
        var title = LinkedSyncPlanner.NormalizeTitle(file.Name);
        var path = FolderSyncPlanner.DisplayPath(relative);
        string? text = null;
        if (IsIndexedByText(file))
        {
            try
            {
                text = File.ReadAllText(file.FullName, Encoding.UTF8);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        return new LinkedEntry(relative, title, false, topFolderKey, path,
            new DateTimeOffset(file.LastWriteTimeUtc), file.FullName, DriveIndexText.Build(title, path, text));
    }

    private static bool IsIndexedByText(FileInfo file)
        => (file.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase)
                || file.Extension.Equals(".md", StringComparison.OrdinalIgnoreCase))
            && file.Length <= MaxIndexedBytes;
}
