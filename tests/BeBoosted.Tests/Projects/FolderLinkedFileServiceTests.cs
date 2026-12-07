using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Projects;

/// <summary>
/// Creating a File that mirrors a folder on this computer, and the guard that keeps its
/// contents read-only. The root must be a real local folder that neither lies inside the app's
/// own data directory nor contains it.
/// </summary>
public sealed class FolderLinkedFileServiceTests : IDisposable
{
    private const string Unreadable = "That folder can't be read.";
    private const string PartOfTheData =
        "That folder is part of BeBoosted's own data, so it can't be linked.";
    private const string ContainsTheData =
        "That folder contains BeBoosted's own data, so it can't be linked. Pick a folder inside it.";
    private const string FolderRefusal =
        "This File mirrors a folder on this computer, so its contents can only change there.";
    private const string DriveRefusal =
        "This File mirrors a Google Drive folder, so its contents can only change in Drive.";

    private readonly ResourceGroupFixture _f = new();
    private readonly TempFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
        _f.Dispose();
    }

    [Fact]
    public void CreateLinkedFile_WithAFolder_CreatesAFolderFile()
    {
        var service = _f.CreateService();

        var file = service.CreateLinkedFile(_f.Project.Id, "Course folder", LinkedSourceKind.Folder, _folder.Root);

        Assert.Equal(LinkedSourceKind.Folder, file.LinkKind);
        Assert.Equal(_folder.Root, file.Folder?.Root);
        Assert.Null(file.Drive);
        Assert.NotEmpty(file.FolderSegment);
        var stored = _f.Files.GetById(file.Id);
        Assert.NotNull(stored);
        Assert.Equal(LinkedSourceKind.Folder, stored.LinkKind);
        Assert.Equal(_folder.Root, stored.Folder?.Root);
        Assert.Null(stored.Folder?.LastSyncedAt);
        Assert.Equal(file.FolderSegment, stored.FolderSegment);
    }

    /// <summary>
    /// Each refused root with its sentence: a folder that can't be read says so; a folder in
    /// the app's own data says that instead, and one that holds the data says to pick inside it.
    /// </summary>
    public static TheoryData<string, string> RefusedRoots() => new()
    {
        { "blank", Unreadable },
        { "relative", Unreadable },
        { "missing", Unreadable },
        { "a file", Unreadable },
        { "the data directory", PartOfTheData },
        { "inside the data directory", PartOfTheData },
        { "containing the data directory", ContainsTheData },
        { "the drive root", ContainsTheData },
    };

    private string RootFor(string name) => name switch
    {
        "blank" => "   ",
        "relative" => "Course folder",
        "missing" => Path.Combine(_folder.Root, "gone"),
        "a file" => _folder.Write("notes.txt", "x"),
        "the data directory" => _f.DataDirectory,
        "inside the data directory" => Directory.CreateDirectory(Path.Combine(_f.DataDirectory, "inputs")).FullName,
        "containing the data directory" => Path.GetDirectoryName(_f.DataDirectory)!,
        "the drive root" => Path.GetPathRoot(_f.DataDirectory)!,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [MemberData(nameof(RefusedRoots))]
    public void CreateLinkedFile_RefusesARootThatCannotBeMirrored(string name, string sentence)
    {
        var root = RootFor(name);
        var service = _f.CreateService();
        var before = _f.Files.GetForProject(_f.Project.Id).Count;

        var e = Assert.Throws<DomainException>(
            () => service.CreateLinkedFile(_f.Project.Id, "Course folder", LinkedSourceKind.Folder, root));

        Assert.Equal(sentence, e.Message);
        Assert.Equal(before, _f.Files.GetForProject(_f.Project.Id).Count);
    }

    [Fact]
    public void CreateLinkedFile_RefusesTheDataDirectoryWrittenAnotherWay()
    {
        var service = _f.CreateService();
        var spelled = _f.DataDirectory.ToUpperInvariant() + Path.DirectorySeparatorChar;

        var e = Assert.Throws<DomainException>(
            () => service.CreateLinkedFile(_f.Project.Id, "Course folder", LinkedSourceKind.Folder, spelled));

        Assert.Equal(PartOfTheData, e.Message);
    }

    [Fact]
    public void CreateLinkedFile_WithoutKnowingTheDataDirectory_RefusesEveryFolder()
    {
        var service = new ProjectService(
            _f.Projects, _f.Files, _f.Resources, _f.Storage, _f.Mutations,
            new BeBoosted.Infrastructure.Projects.SimpleLocalIndexer(_f.Resources, _f.Storage, _f),
            new BeBoosted.Infrastructure.Tasks.SqliteTaskRepository(_f.Database.Factory),
            new BeBoosted.Infrastructure.Calendar.SqliteCalendarBlockRepository(_f.Database.Factory),
            new BeBoosted.Infrastructure.Calendar.SqliteOccurrenceCompletionRepository(_f.Database.Factory),
            new BeBoosted.Infrastructure.Calendar.SqliteOccurrenceExceptionRepository(_f.Database.Factory),
            _f, _f.Groups, new BeBoosted.Infrastructure.Projects.SqliteAreaRepository(_f.Database.Factory),
            new BeBoosted.Infrastructure.Projects.SqliteProjectSectionRepository(_f.Database.Factory));

        var e = Assert.Throws<DomainException>(
            () => service.CreateLinkedFile(_f.Project.Id, "Course folder", LinkedSourceKind.Folder, _folder.Root));

        Assert.Equal(Unreadable, e.Message);
    }

    [Fact]
    public void CreateLinkedFile_WithDrive_IsTheDriveOverload()
    {
        var service = _f.CreateService();

        var viaKind = service.CreateLinkedFile(_f.Project.Id, "Essays", LinkedSourceKind.Drive, "folder-9");
        var viaOld = service.CreateLinkedFile(_f.Project.Id, "Essays", "folder-9");

        foreach (var file in new[] { viaKind, viaOld })
        {
            var stored = _f.Files.GetById(file.Id);
            Assert.NotNull(stored);
            Assert.Equal(LinkedSourceKind.Drive, stored.LinkKind);
            Assert.Equal(new DriveLink("folder-9", null, DriveSyncProblem.None, null), stored.Drive);
            Assert.Null(stored.Folder);
            Assert.NotEmpty(stored.FolderSegment);
        }
    }

    [Fact]
    public void ContentEdits_OnAFolderFile_AreRefusedWithTheFolderSentence()
    {
        var service = _f.CreateService();
        var file = service.CreateLinkedFile(_f.Project.Id, "Course folder", LinkedSourceKind.Folder, _folder.Root);

        var add = Assert.Throws<DomainException>(() => service.AddLink(file.Id, "Link", "https://example.com"));
        var group = Assert.Throws<DomainException>(() => service.CreateGroup(file.Id, "New"));

        Assert.Equal(FolderRefusal, add.Message);
        Assert.Equal(FolderRefusal, group.Message);
        Assert.Empty(_f.Resources.GetForFile(file.Id));
        Assert.Empty(_f.Groups.GetForFile(file.Id));
    }

    [Fact]
    public void ContentEdits_OnADriveFile_KeepTheDriveSentence()
    {
        var service = _f.CreateService();
        var file = service.CreateLinkedFile(_f.Project.Id, "Essays", LinkedSourceKind.Drive, "folder-9");

        var e = Assert.Throws<DomainException>(() => service.AddNote(file.Id, "Note", "body"));

        Assert.Equal(DriveRefusal, e.Message);
    }
}
