#if DEBUG
using BeBoosted.Desktop.Seeding;

namespace BeBoosted.Desktop.Tests.Seeding;

/// <summary>
/// <c>bb seed</c> only ever clears a folder it made itself, and never the real profile, the
/// repository, a drive root or the home folder. Every protected path here is a throwaway
/// temp folder handed to the guard as input, so no test comes near a real one.
/// </summary>
public sealed class SeedFolderGuardTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), $"beboosted-seedguard-{Guid.NewGuid():N}");

    public SeedFolderGuardTests() => Directory.CreateDirectory(_scratch);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_scratch, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of this run's own temp folder.
        }
    }

    [Fact]
    public void MissingFolder_IsCreatedAndClaimedWithTheMarker()
    {
        var folder = Path.Combine(_scratch, "profile");

        var result = SeedFolderGuard.Prepare(folder, Protection());

        Assert.Null(result.Refusal);
        Assert.Equal(folder, result.Folder);
        Assert.True(Directory.Exists(folder));
        Assert.Equal([SeedFolderGuard.MarkerFileName], Entries(folder));
    }

    [Fact]
    public void EmptyFolder_IsAccepted()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, "profile")).FullName;

        var result = SeedFolderGuard.Prepare(folder, Protection());

        Assert.Null(result.Refusal);
        Assert.Equal([SeedFolderGuard.MarkerFileName], Entries(folder));
    }

    [Fact]
    public void FolderHoldingTheMarker_IsEmptiedDownToTheMarker()
    {
        var folder = SeededFolder("profile");

        var result = SeedFolderGuard.Prepare(folder, Protection());

        Assert.Null(result.Refusal);
        Assert.Equal([SeedFolderGuard.MarkerFileName], Entries(folder));
    }

    [Fact]
    public void NonEmptyFolderWithoutTheMarker_IsRefusedWithTheCopy_AndNothingIsDeleted()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, "profile")).FullName;
        File.WriteAllText(Path.Combine(folder, "homework.txt"), "keep me");

        var result = SeedFolderGuard.Prepare(folder, Protection());

        Assert.Equal($"Won't clear {folder}: it isn't empty and wasn't made by bb seed.", result.Refusal);
        Assert.Equal(["homework.txt"], Entries(folder));
    }

    [Fact]
    public void DefaultProfile_IsRefusedEvenWithTheMarker_AndNothingIsDeleted()
    {
        var profile = SeededFolder("BeBoosted");

        var result = SeedFolderGuard.Prepare(profile, Protection(defaultProfile: profile));

        Assert.Equal($"Won't use {profile}: it's BeBoosted's real profile.", result.Refusal);
        Assert.Equal(SeededEntries, Entries(profile));
    }

    [Fact]
    public void DefaultProfile_IsRecognisedWhateverTheCaseOrTrailingSeparator()
    {
        var profile = SeededFolder("BeBoosted");
        var spelled = profile.ToUpperInvariant() + Path.DirectorySeparatorChar;

        var result = SeedFolderGuard.Prepare(spelled, Protection(defaultProfile: profile));

        Assert.NotNull(result.Refusal);
        Assert.EndsWith("it's BeBoosted's real profile.", result.Refusal);
        Assert.Equal(SeededEntries, Entries(profile));
    }

    [Fact]
    public void FolderHoldingTheDefaultProfile_IsRefusedEvenWithTheMarker()
    {
        var parent = SeededFolder("LocalAppData");
        var profile = Directory.CreateDirectory(Path.Combine(parent, "BeBoosted")).FullName;

        var result = SeedFolderGuard.Prepare(parent, Protection(defaultProfile: profile));

        Assert.Equal($"Won't use {parent}: it holds BeBoosted's real profile.", result.Refusal);
        Assert.True(Directory.Exists(profile));
        Assert.Contains("data.txt", Entries(parent));
    }

    [Fact]
    public void RepositoryRoot_IsRefusedEvenWithTheMarker_AndNothingIsDeleted()
    {
        var repository = SeededFolder("repo");

        var result = SeedFolderGuard.Prepare(repository, Protection(repository: repository));

        Assert.Equal($"Won't use {repository}: it's the BeBoosted repository.", result.Refusal);
        Assert.Equal(SeededEntries, Entries(repository));
    }

    [Fact]
    public void UserProfileFolder_IsRefusedEvenWithTheMarker_AndNothingIsDeleted()
    {
        var home = SeededFolder("home");

        var result = SeedFolderGuard.Prepare(home, Protection(userProfile: home));

        Assert.Equal($"Won't use {home}: it's your home folder.", result.Refusal);
        Assert.Equal(SeededEntries, Entries(home));
    }

    [Fact]
    public void DriveRoot_IsRefusedForBeingARoot_NotForBeingNonEmpty()
    {
        var root = Path.GetPathRoot(_scratch) ?? throw new InvalidOperationException("No drive root.");

        var result = SeedFolderGuard.Prepare(root, Protection());

        Assert.Equal($"Won't use {root}: it's a drive root.", result.Refusal);
    }

    [Fact]
    public void PathNamingAFile_IsRefused_AndTheFileIsKept()
    {
        var file = Path.Combine(_scratch, "notes.txt");
        File.WriteAllText(file, "keep me");

        var result = SeedFolderGuard.Prepare(file, Protection());

        Assert.Equal($"Won't use {file}: it's a file, not a folder.", result.Refusal);
        Assert.Equal("keep me", File.ReadAllText(file));
    }

    [Fact]
    public void RepositoryRoot_IsTheNearestAncestorHoldingTheSolution()
    {
        var repository = Directory.CreateDirectory(Path.Combine(_scratch, "repo")).FullName;
        File.WriteAllText(Path.Combine(repository, "BeBoosted.slnx"), "<Solution />");
        var deep = Directory.CreateDirectory(Path.Combine(repository, "src", "bin", "Debug")).FullName;

        Assert.Equal(repository, SeedFolderGuard.FindRepositoryRoot(deep));
        Assert.Null(SeedFolderGuard.FindRepositoryRoot(Path.Combine(_scratch, "nowhere")));
    }

    private static readonly string[] SeededEntries = [SeedFolderGuard.MarkerFileName, "beboosted.db", "data.txt", "resources"];

    /// <summary>A folder exactly as a previous seed leaves it: the marker, a database and a resource.</summary>
    private string SeededFolder(string name)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, name)).FullName;
        File.WriteAllText(Path.Combine(folder, SeedFolderGuard.MarkerFileName), string.Empty);
        File.WriteAllText(Path.Combine(folder, "beboosted.db"), "db");
        File.WriteAllText(Path.Combine(folder, "data.txt"), "data");
        var resources = Directory.CreateDirectory(Path.Combine(folder, "resources", "Physics Bridge"));
        File.WriteAllText(Path.Combine(resources.FullName, "spec.pdf"), "pdf");
        return folder;
    }

    /// <summary>
    /// Protected paths that lie outside this test's scratch folder unless a test names one,
    /// so only the rule under test can refuse.
    /// </summary>
    private SeedFolderProtection Protection(
        string? defaultProfile = null, string? repository = null, string? userProfile = null)
        => new(
            defaultProfile ?? Path.Combine(_scratch + "-elsewhere", "BeBoosted"),
            repository is null ? [] : [repository],
            userProfile ?? Path.Combine(_scratch + "-elsewhere", "home"));

    private static string[] Entries(string folder)
        => [.. Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];
}
#endif
