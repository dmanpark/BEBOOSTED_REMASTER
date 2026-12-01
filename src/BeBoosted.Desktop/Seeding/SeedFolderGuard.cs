#if DEBUG
namespace BeBoosted.Desktop.Seeding;

/// <summary>
/// The folders <c>bb seed</c> must never clear, marker or not: the real profile (the
/// platform default root, never the <c>BEBOOSTED_DATA_DIR</c> override), every repository
/// checkout the launch can see, and the user's home folder. Drive roots are recognised from
/// the path itself.
/// </summary>
internal sealed record SeedFolderProtection(
    string DefaultProfileRoot, IReadOnlyList<string> RepositoryRoots, string UserProfileRoot);

/// <summary>The prepared folder's full path, or the sentence saying why nothing was touched.</summary>
internal sealed record SeedFolderResult(string Folder, string? Refusal);

/// <summary>
/// Readies the disposable profile <c>bb seed</c> writes into. It only ever clears a folder it
/// made itself: a missing folder is created, an empty one accepted, and one holding
/// <see cref="MarkerFileName"/> at its root is emptied. Anything else is refused with nothing
/// touched. The marker is written as soon as the folder is ready, before the app opens its
/// database there, so a seed that fails part-way still leaves a folder the next run may clear.
/// </summary>
internal static class SeedFolderGuard
{
    public const string MarkerFileName = ".beboosted-seed";

    private const string SolutionFileName = "BeBoosted.slnx";

    public static SeedFolderResult Prepare(string folder, SeedFolderProtection protectedPaths)
    {
        string full;
        try
        {
            full = Normalize(folder);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new SeedFolderResult(folder, $"Won't use {folder}: it isn't a usable folder path.");
        }

        if (ProtectedReason(full, protectedPaths) is { } reason)
        {
            return new SeedFolderResult(full, $"Won't use {full}: {reason}.");
        }

        if (File.Exists(full))
        {
            return new SeedFolderResult(full, $"Won't use {full}: it's a file, not a folder.");
        }

        try
        {
            if (Directory.Exists(full))
            {
                var marker = Path.Combine(full, MarkerFileName);
                var entries = Directory.EnumerateFileSystemEntries(full).ToList();
                if (entries.Count > 0 && !File.Exists(marker))
                {
                    return new SeedFolderResult(
                        full, $"Won't clear {full}: it isn't empty and wasn't made by bb seed.");
                }

                // The marker goes last (it is kept), so a clear that fails part-way still
                // leaves a folder the next run recognises as its own.
                foreach (var entry in entries.Where(e => !string.Equals(e, marker, StringComparison.OrdinalIgnoreCase)))
                {
                    if (Directory.Exists(entry))
                    {
                        Directory.Delete(entry, recursive: true);
                    }
                    else
                    {
                        File.Delete(entry);
                    }
                }
            }
            else
            {
                Directory.CreateDirectory(full);
            }

            File.WriteAllText(Path.Combine(full, MarkerFileName), "Made by bb seed. bb seed may clear this folder.\n");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new SeedFolderResult(full, $"Couldn't prepare {full}: {exception.Message}");
        }

        return new SeedFolderResult(full, null);
    }

    /// <summary>The nearest ancestor of <paramref name="start"/> (itself included) holding BeBoosted.slnx.</summary>
    public static string? FindRepositoryRoot(string start)
    {
        for (var directory = new DirectoryInfo(Path.GetFullPath(start)); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, SolutionFileName)))
            {
                return Path.TrimEndingDirectorySeparator(directory.FullName);
            }
        }

        return null;
    }

    private static string? ProtectedReason(string full, SeedFolderProtection protectedPaths)
    {
        // Normalize keeps a root's own separator ("C:\"), so a root equals its own path root.
        if (string.Equals(Path.GetPathRoot(full), full, StringComparison.OrdinalIgnoreCase))
        {
            return "it's a drive root";
        }

        var named = new List<(string Path, string Is, string Holds)>
        {
            (protectedPaths.DefaultProfileRoot, "it's BeBoosted's real profile", "it holds BeBoosted's real profile"),
            (protectedPaths.UserProfileRoot, "it's your home folder", "it holds your home folder"),
        };
        named.AddRange(protectedPaths.RepositoryRoots.Select(
            root => (root, "it's the BeBoosted repository", "it holds the BeBoosted repository")));
        named.RemoveAll(entry => string.IsNullOrWhiteSpace(entry.Path));

        foreach (var (path, isReason, _) in named)
        {
            if (SamePath(full, path))
            {
                return isReason;
            }
        }

        // Clearing a folder that holds a protected one would clear that too.
        foreach (var (path, _, holdsReason) in named)
        {
            if (Holds(full, path))
            {
                return holdsReason;
            }
        }

        return null;
    }

    private static bool SamePath(string full, string other)
        => string.Equals(full, Normalize(other), StringComparison.OrdinalIgnoreCase);

    private static bool Holds(string full, string other)
        => Normalize(other).StartsWith(
            Path.EndsInDirectorySeparator(full) ? full : full + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>Full path with no trailing separator, except for a root, which keeps its own.</summary>
    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
#endif
