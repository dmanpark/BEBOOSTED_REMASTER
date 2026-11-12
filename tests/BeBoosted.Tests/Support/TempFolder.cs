namespace BeBoosted.Tests.Support;

/// <summary>
/// A uniquely named directory under the temp path standing in for a folder on the user's
/// computer, deleted on dispose. Paths are relative to <see cref="Root"/>.
/// </summary>
public sealed class TempFolder : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), $"beboosted-folder-{Guid.NewGuid():N}");

    public TempFolder() => Directory.CreateDirectory(Root);

    public string PathOf(string relativePath) => Path.Combine(Root, relativePath);

    /// <summary>Writes a file, creating its folders, and stamps its last write time when given.</summary>
    public string Write(string relativePath, string content, DateTime? lastWriteUtc = null)
    {
        var path = PathOf(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (lastWriteUtc is { } stamp)
        {
            File.SetLastWriteTimeUtc(path, stamp);
        }

        return path;
    }

    public string WriteBytes(string relativePath, byte[] content)
    {
        var path = PathOf(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    /// <summary>Every entry below the root with its attributes and last write time, to prove nothing changed.</summary>
    public IReadOnlyList<(string Path, FileAttributes Attributes, DateTime LastWriteUtc, long Length)> Snapshot()
        => new DirectoryInfo(Root)
            .EnumerateFileSystemInfos("*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = 0,
            })
            .Select(i => (
                Path.GetRelativePath(Root, i.FullName),
                i.Attributes,
                i.LastWriteTimeUtc,
                i is FileInfo f ? f.Length : -1L))
            .OrderBy(x => x.Item1, StringComparer.Ordinal)
            .ToList();

    public void Dispose()
    {
        if (!Directory.Exists(Root))
        {
            return;
        }

        try
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(Root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(path, File.GetAttributes(path)
                    & ~(FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly));
            }

            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Matches every existing temp-paths helper: a held handle must not fail the run.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
