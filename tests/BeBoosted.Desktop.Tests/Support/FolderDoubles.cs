using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Linked;
using BeBoosted.Infrastructure.Linked;

namespace BeBoosted.Desktop.Tests.Support;

/// <summary>
/// A real folder on disk for a folder-linked File to mirror: a uniquely named directory under
/// the temp path holding one folder named <c>name</c>, which is the root. The whole tree is
/// deleted on dispose.
/// </summary>
public sealed class TempFolderTree : IDisposable
{
    private readonly string _parent = Path.Combine(Path.GetTempPath(), $"beboosted-folderfile-{Guid.NewGuid():N}");

    public TempFolderTree(string name = "Biology 101")
    {
        Root = Path.Combine(_parent, name);
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string PathOf(string relativePath) => Path.Combine(Root, relativePath);

    /// <summary>Writes a text file below the root, creating its folders.</summary>
    public string Write(string relativePath, string content = "text")
    {
        var path = PathOf(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? Root);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Moves the root away, as a user moving or deleting the folder would.</summary>
    public void MoveRootAway() => Directory.Move(Root, Root + "-moved");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_parent, recursive: true);
        }
        catch (IOException)
        {
            // A held handle must not fail the run, as every temp helper here does.
        }
    }
}

/// <summary>
/// The real <see cref="LocalFolderSource"/>, finished before it returns, so a link, its open
/// and its first sync have all landed by the time the call that started them returns — the
/// same shape the fake Drive gives the Drive-linked File tests. <see cref="Failure"/>, when
/// set, is thrown instead of reading, for a root problem a test cannot make real.
/// </summary>
public sealed class ImmediateFolderSource : IFolderSource
{
    private readonly LocalFolderSource _inner = new();

    public FolderSourceException? Failure { get; set; }

    public Task<FolderRead> ReadAsync(string root, CancellationToken ct)
    {
        if (Failure is { } failure)
        {
            return Task.FromException<FolderRead>(failure);
        }

        return Task.FromResult(_inner.ReadAsync(root, ct).GetAwaiter().GetResult());
    }
}

/// <summary>A clock a test moves by hand.</summary>
public sealed class SettableClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset Now { get; set; } = now;

    public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);
}
