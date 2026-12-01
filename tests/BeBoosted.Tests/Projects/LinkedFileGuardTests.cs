using BeBoosted.Application.Ai;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Projects;

/// <summary>
/// A linked File mirrors a Drive folder read-only. The sync writes through
/// IProjectMutations, so these guards live only on ProjectService's public content edits.
/// </summary>
public sealed class LinkedFileGuardTests : IDisposable
{
    private const string LinkedRefusal =
        "This File mirrors a Google Drive folder, so its contents can only change in Drive.";

    public sealed record LinkedSeed(ProjectFile File, ResourceGroup Group, Resource Item);

    private sealed class RecordingInvalidator : IProvenanceInvalidator
    {
        public List<ResourceId> Invalidated { get; } = [];

        public void InvalidateForResource(ResourceId resourceId) => Invalidated.Add(resourceId);
    }

    private readonly ResourceGroupFixture _f = new();

    public void Dispose() => _f.Dispose();

    private LinkedSeed Seed()
    {
        var file = ProjectFile.CreateLinked(_f.Project.Id, "Drive notes", "folder-1", _f.Now);
        file.RelocateTo(_f.Storage.ReserveFolderSegment(_f.Project.FolderSegment, "Drive notes",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { _f.File.FolderSegment }), _f.Now);
        _f.Files.Add(file);

        var group = ResourceGroup.CreateForDrive(file.Id, "Research", 0, "folder-2", _f.Now);
        group.RelocateTo(_f.Storage.ReserveFolderSegment(
            ResourceLayout.FolderFor(_f.Project, file), "Research",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)), _f.Now);
        _f.Groups.Add(group);

        var item = Resource.CreateFromDrive(file.Id, "Syllabus", "https://drive.example/1",
            new DriveItem("drive-1", "application/pdf", _f.Now, "Research/Syllabus.pdf"), group.Id, _f.Now);
        _f.Resources.Add(item);
        return new LinkedSeed(file, group, item);
    }

    public static TheoryData<string, Action<ProjectService, LinkedSeed>> RefusedMutations() => new()
    {
        { "CreateGroup", (s, x) => s.CreateGroup(x.File.Id, "New") },
        { "RenameGroup", (s, x) => s.RenameGroup(x.Group.Id, "New") },
        { "MoveResourceToGroup", (s, x) => s.MoveResourceToGroup(x.Item.Id, null) },
        { "UngroupGroup", (s, x) => s.UngroupGroup(x.Group.Id) },
        { "DeleteGroup", (s, x) => s.DeleteGroup(x.Group.Id) },
        { "AddLink", (s, x) => s.AddLink(x.File.Id, "Link", "https://example.com") },
        { "AddNote", (s, x) => s.AddNote(x.File.Id, "Note", "body") },
        { "ImportFile", (s, x) => s.ImportFile(x.File.Id, ResourceKind.Document, "missing.txt") },
        { "RenameResource", (s, x) => s.RenameResource(x.Item.Id, "New") },
        { "DeleteResource", (s, x) => s.DeleteResource(x.Item.Id) },
        { "UpdateNote", (s, x) => s.UpdateNote(x.Item.Id, "body") },
    };

    [Fact]
    public void CreateLinkedFile_ReservesAFolderSegmentAndIsLinked()
    {
        var service = _f.CreateService();

        var file = service.CreateLinkedFile(_f.Project.Id, "Course folder", "folder-9");

        Assert.True(file.IsLinked);
        Assert.Equal("folder-9", file.Drive!.FolderId);
        Assert.NotEmpty(file.FolderSegment);
        Assert.True(Directory.Exists(Path.Combine(_f.ResourcesDirectory,
            ResourceLayout.FolderFor(_f.Project, file))));
        var stored = _f.Files.GetById(file.Id);
        Assert.NotNull(stored);
        Assert.True(stored.IsLinked);
        Assert.Equal(file.FolderSegment, stored.FolderSegment);
        Assert.Equal(file.Id, service.GetFile(file.Id)!.Id);
    }

    [Theory]
    [MemberData(nameof(RefusedMutations))]
    public void EveryContentMutation_OnALinkedFile_IsRefused(
        string name, Action<ProjectService, LinkedSeed> act)
    {
        var seed = Seed();
        var service = _f.CreateService();

        var e = Assert.Throws<DomainException>(() => act(service, seed));

        Assert.Equal(LinkedRefusal, e.Message);
        Assert.NotNull(_f.Groups.GetById(seed.Group.Id));
        Assert.NotNull(_f.Resources.GetById(seed.Item.Id));
        Assert.Single(_f.Groups.GetForFile(seed.File.Id));
        Assert.Single(_f.Resources.GetForFile(seed.File.Id));
        Assert.False(string.IsNullOrEmpty(name));
    }

    [Fact]
    public void RenameFile_OnALinkedFile_IsAllowed()
    {
        var seed = Seed();
        var service = _f.CreateService();

        var renamed = service.RenameFile(seed.File.Id, "Renamed");

        Assert.Equal("Renamed", renamed.Title);
        Assert.True(_f.Files.GetById(seed.File.Id)!.IsLinked);
    }

    [Fact]
    public void DeleteFile_OnALinkedFile_RemovesItsRowsAndLeavesDiskAlone()
    {
        var seed = Seed();
        var invalidator = new RecordingInvalidator();
        var service = _f.CreateService(invalidator: invalidator);
        var folder = Path.Combine(_f.ResourcesDirectory, ResourceLayout.FolderFor(_f.Project, seed.File));
        Assert.True(Directory.Exists(folder));

        service.DeleteFile(seed.File.Id);

        Assert.Null(_f.Files.GetById(seed.File.Id));
        Assert.Empty(_f.Resources.GetForFile(seed.File.Id));
        Assert.Empty(_f.Groups.GetForFile(seed.File.Id));
        Assert.True(Directory.Exists(folder));
        Assert.Contains(seed.Item.Id, invalidator.Invalidated);
    }

    [Fact]
    public void Reconcile_SkipsLinkedFiles()
    {
        var seed = Seed();
        var elsewhere = _f.Storage.Store("Elsewhere", "forged.txt", _f.SourceFile("forged.txt", "x"),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var forged = Resource.Rehydrate(
            ResourceId.New(), seed.File.Id, ResourceKind.Document, "Forged", null, null, "forged.txt",
            elsewhere, _f.Now, ResourceIndexState.Pending, _f.Now, null,
            new DriveItem("drive-2", "text/plain", _f.Now, "forged.txt"), null, null);
        _f.Resources.Add(forged);

        var moved = _f.Reconciler().Reconcile();

        Assert.Equal(0, moved);
        Assert.Equal(elsewhere, _f.Resources.GetById(forged.Id)!.StoredPath);
        Assert.True(_f.Storage.Exists(elsewhere));
    }

    [Fact]
    public void Backfill_LeavesLinkedFilesAloneAndDefersNothing()
    {
        var seed = Seed();
        var backfill = new FolderIdentityBackfill(_f.Projects, _f.Files, _f.Storage, _f);

        var outcome = backfill.Backfill();

        Assert.Equal(0, outcome.Skipped);
        Assert.Empty(outcome.Failures);
        Assert.Equal(seed.File.FolderSegment, _f.Files.GetById(seed.File.Id)!.FolderSegment);
    }
}
