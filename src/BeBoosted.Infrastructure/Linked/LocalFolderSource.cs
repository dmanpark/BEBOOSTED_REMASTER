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
/// entries are skipped, and a reparse point (a symlink or junction) is never followed. A file
/// whose content is not on this computer (a OneDrive online-only file) is never opened: it is
/// listed by title and path only, so a sync never downloads it.
///
/// A root that is missing or cannot be listed fails the read. Anything below it that cannot
/// be read — a subfolder that cannot be listed, or a text file that cannot be opened — is
/// reported as unreadable rather than listed, so the sync keeps what it stored for it, and
/// the rest is returned. Text files are opened sharing read, write and delete, so an app
/// writing to one neither blocks the read nor is blocked by it.
/// </summary>
public sealed class LocalFolderSource : IFolderSource
{
    /// <summary>A <c>.txt</c> or <c>.md</c> file up to this size is indexed by its text.</summary>
    public const long MaxIndexedBytes = 1_048_576;

    private const FileAttributes Refused = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint;

    // FILE_ATTRIBUTE_RECALL_ON_OPEN and FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS: the file's content
    // is in the cloud (a OneDrive online-only file), and opening or reading it downloads it.
    // .NET's FileAttributes has no members for them.
    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    private const FileAttributes OnlineOnly = FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess;

    private static readonly EnumerationOptions OneLevel = new()
    {
        // The filter below decides, so the predicate the tests pin is the one the walk uses.
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    /// <summary>Called with a text file's path while the walk holds it open; tests use it to act during the read.</summary>
    private readonly Action<string>? _whileReading;

    public LocalFolderSource()
    {
    }

    internal LocalFolderSource(Action<string> whileReading) => _whileReading = whileReading;

    public Task<FolderRead> ReadAsync(string root, CancellationToken ct)
        => Task.Run(() => Read(root, ct), ct);

    /// <summary>The walk's filter: hidden, system and reparse-point entries are never listed or entered.</summary>
    internal static bool IsSkipped(FileAttributes attributes) => (attributes & Refused) != 0;

    /// <summary>
    /// Whether a file's content is not on this computer: offline, or recalled from the cloud when
    /// opened or read. Such a file is never opened; it is listed by title and path only.
    /// </summary>
    internal static bool IsOnlineOnly(FileAttributes attributes) => (attributes & OnlineOnly) != 0;

    /// <summary>Why the root could not be read: gone (moved, deleted, or its drive unplugged), or refused.</summary>
    internal static DriveSyncProblem Classify(Exception e) => e switch
    {
        DirectoryNotFoundException or DriveNotFoundException => DriveSyncProblem.SourceMissing,
        _ => DriveSyncProblem.NoAccess,
    };

    private FolderRead Read(string root, CancellationToken ct)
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
        var unreadable = new List<string>();
        foreach (var child in children)
        {
            ct.ThrowIfCancellationRequested();
            if (child is DirectoryInfo folder)
            {
                var below = new List<LinkedEntry>();
                if (TryWalkTopFolder(root, folder, below, unreadable, ct))
                {
                    entries.Add(new LinkedEntry(Path.GetRelativePath(root, folder.FullName),
                        LinkedSyncPlanner.NormalizeTitle(folder.Name), true, null, null, null, folder.FullName, null));
                    entries.AddRange(below);
                }
            }
            else if (child is FileInfo file && TryItem(root, file, topFolderKey: null, unreadable) is { } item)
            {
                entries.Add(item);
            }
        }

        return new FolderRead(entries, unreadable);
    }

    /// <summary>
    /// Every file below a top-level subfolder, breadth-first. False when the subfolder itself
    /// cannot be listed: it is reported unreadable and left out, group and all. A deeper
    /// folder that cannot be listed is reported unreadable on its own.
    /// </summary>
    private bool TryWalkTopFolder(
        string root, DirectoryInfo top, List<LinkedEntry> into, List<string> unreadable, CancellationToken ct)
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
                unreadable.Add(Path.GetRelativePath(root, folder.FullName));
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
                else if (child is FileInfo file && TryItem(root, file, topKey, unreadable) is { } item)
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

    /// <summary>The entry for a file, or null, reported unreadable, when its text should be read and cannot be.</summary>
    private LinkedEntry? TryItem(string root, FileInfo file, string? topFolderKey, List<string> unreadable)
    {
        var relative = Path.GetRelativePath(root, file.FullName);
        var title = LinkedSyncPlanner.NormalizeTitle(file.Name);
        var path = FolderSyncPlanner.DisplayPath(relative);
        string? text = null;
        if (IsIndexedByText(file))
        {
            try
            {
                text = ReadText(file.FullName);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                unreadable.Add(relative);
                return null;
            }
        }

        return new LinkedEntry(relative, title, false, topFolderKey, path,
            new DateTimeOffset(file.LastWriteTimeUtc), file.FullName, DriveIndexText.Build(title, path, text));
    }

    /// <summary>
    /// A text file's content, read as UTF-8 with BOM detection, or null when it has grown past
    /// <see cref="MaxIndexedBytes"/> since it was listed. Never more than one byte over the limit
    /// is read, and the file stays open to other apps for reading, writing and deleting.
    /// </summary>
    private string? ReadText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        _whileReading?.Invoke(path);
        using var content = new MemoryStream();
        var chunk = new byte[81_920];
        var remaining = MaxIndexedBytes + 1;
        int read;
        while (remaining > 0 && (read = stream.Read(chunk, 0, (int)Math.Min(chunk.Length, remaining))) > 0)
        {
            content.Write(chunk, 0, read);
            remaining -= read;
        }

        if (content.Length > MaxIndexedBytes)
        {
            return null;
        }

        content.Position = 0;
        using var reader = new StreamReader(content, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// A <c>.txt</c> or <c>.md</c> file within the limit whose content is on this computer. The
    /// attributes come from the listing, and reading them recalls nothing.
    /// </summary>
    private static bool IsIndexedByText(FileInfo file)
        => !IsOnlineOnly(file.Attributes)
            && (file.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase)
                || file.Extension.Equals(".md", StringComparison.OrdinalIgnoreCase))
            && file.Length <= MaxIndexedBytes;
}
