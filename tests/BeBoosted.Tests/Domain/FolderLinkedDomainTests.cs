using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Tests.Domain;

/// <summary>
/// The folder half of a linked File: a File may mirror a folder on this computer instead of a
/// Drive folder, and its resources and groups carry folder identity instead of Drive identity.
/// </summary>
public sealed class FolderLinkedDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 12, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T1 = Now.AddMinutes(1);
    private static readonly DateTimeOffset T2 = Now.AddMinutes(2);

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "Courses", "Biology");
    private static readonly string NotesPath = Path.Combine(Root, "Week 1", "notes.md");
    private static readonly FolderItem Item = new(Path.Combine("Week 1", "notes.md"), Now);

    private static ProjectFile NewFolderLinked()
        => ProjectFile.CreateFolderLinked(ProjectId.New(), "Biology", Root, Now);

    [Fact]
    public void SourceMissing_IsStoredAsSix()
        => Assert.Equal(6, (int)DriveSyncProblem.SourceMissing);

    [Fact]
    public void CreateFolderLinked_IsAFolderLinkedFileWithNoSyncYet()
    {
        var file = ProjectFile.CreateFolderLinked(ProjectId.New(), "  Biology ", $"  {Root}  ", Now);

        Assert.True(file.IsLinked);
        Assert.Equal(LinkedSourceKind.Folder, file.LinkKind);
        Assert.Equal(new FolderLink(Root, null, DriveSyncProblem.None, null), file.Folder);
        Assert.Null(file.Drive);
        Assert.Equal(new LinkedSource(LinkedSourceKind.Folder, Root, null, DriveSyncProblem.None, null), file.Link);
        Assert.Equal("Biology", file.Title);
        Assert.Equal("", file.FolderSegment);
        Assert.Equal(Now, file.ModifiedAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Courses")]
    [InlineData("Courses/Biology")]
    [InlineData(@"Courses\Biology")]
    [InlineData(@"\Courses")]
    [InlineData("C:Courses")]
    public void CreateFolderLinked_BlankOrRelativeRoot_IsRefusedWithTheFlyoutSentence(string? root)
    {
        var refused = Assert.Throws<DomainException>(
            () => ProjectFile.CreateFolderLinked(ProjectId.New(), "Biology", root!, Now));

        Assert.Equal("That folder can't be read.", refused.Message);
    }

    [Fact]
    public void DriveLinkedFile_ReadsAsADriveLink()
    {
        var file = ProjectFile.CreateLinked(ProjectId.New(), "NASA", "1Tzt", Now);

        Assert.True(file.IsLinked);
        Assert.Equal(LinkedSourceKind.Drive, file.LinkKind);
        Assert.Null(file.Folder);
        Assert.Equal(new LinkedSource(LinkedSourceKind.Drive, "1Tzt", null, DriveSyncProblem.None, null), file.Link);
    }

    [Fact]
    public void DriveLinkedFile_LinkFollowsItsSyncState()
    {
        var file = ProjectFile.CreateLinked(ProjectId.New(), "NASA", "1Tzt", Now);
        file.RecordSyncSucceeded(T1);
        file.RecordSyncFailed(DriveSyncProblem.NoAccess, T2);

        Assert.Equal(new LinkedSource(LinkedSourceKind.Drive, "1Tzt", T1, DriveSyncProblem.NoAccess, T2), file.Link);
    }

    [Fact]
    public void OrdinaryFile_HasNoLink()
    {
        var file = ProjectFile.Create(ProjectId.New(), "Plain", null, Now);

        Assert.False(file.IsLinked);
        Assert.Null(file.LinkKind);
        Assert.Null(file.Link);
        Assert.Null(file.Drive);
        Assert.Null(file.Folder);
    }

    [Fact]
    public void RecordSyncFailed_SourceMissing_OnAFolderFile_KeepsLastSyncedAt()
    {
        var file = NewFolderLinked();
        file.RecordSyncSucceeded(T1);

        file.RecordSyncFailed(DriveSyncProblem.SourceMissing, T2);

        Assert.Equal(new FolderLink(Root, T1, DriveSyncProblem.SourceMissing, T2), file.Folder);
        Assert.Equal(new LinkedSource(LinkedSourceKind.Folder, Root, T1, DriveSyncProblem.SourceMissing, T2), file.Link);
        Assert.Null(file.Drive);
        Assert.Equal(Now, file.ModifiedAt);
    }

    [Fact]
    public void RecordSyncSucceeded_OnAFolderFile_SetsTimeAndClearsProblem()
    {
        var file = NewFolderLinked();
        file.RecordSyncFailed(DriveSyncProblem.SourceMissing, T1);

        file.RecordSyncSucceeded(T2);

        Assert.Equal(new FolderLink(Root, T2, DriveSyncProblem.None, null), file.Folder);
        Assert.Null(file.Drive);
        Assert.Equal(Now, file.ModifiedAt);
    }

    [Fact]
    public void Rehydrate_WithAFolderLink_ReadsAsAFolderFile()
    {
        var folder = new FolderLink(Root, T1, DriveSyncProblem.SourceMissing, T2);

        var file = ProjectFile.Rehydrate(
            ProjectFileId.New(), ProjectId.New(), "Biology", null, Now, Now, "Biology", drive: null, folder: folder);

        Assert.Equal(folder, file.Folder);
        Assert.Null(file.Drive);
        Assert.Equal(LinkedSourceKind.Folder, file.LinkKind);
    }

    [Fact]
    public void Rehydrate_WithBothADriveAndAFolderLink_Throws()
        => Assert.Throws<DomainException>(() => ProjectFile.Rehydrate(
            ProjectFileId.New(), ProjectId.New(), "Both", null, Now, Now, "Both",
            new DriveLink("1Tzt", null, DriveSyncProblem.None, null),
            new FolderLink(Root, null, DriveSyncProblem.None, null)));

    [Fact]
    public void CreateFromFolder_IsALinkWhoseUrlIsTheLocalPath()
    {
        var groupId = ResourceGroupId.New();

        var resource = Resource.CreateFromFolder(ProjectFileId.New(), " notes ", $" {NotesPath} ", Item, groupId, Now);

        Assert.Equal(ResourceKind.Link, resource.Kind);
        Assert.Equal("notes", resource.Title);
        Assert.Equal(NotesPath, resource.Url);
        Assert.Equal(Item, resource.Folder);
        Assert.Null(resource.Drive);
        Assert.Null(resource.StoredPath);
        Assert.Equal(groupId, resource.GroupId);
        Assert.Equal(ResourceIndexState.Pending, resource.IndexState);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("notes.md")]
    [InlineData(@"Week 1\notes.md")]
    [InlineData("C:notes.md")]
    public void CreateFromFolder_WithoutAFullLocalPath_Throws(string path)
        => Assert.Throws<DomainException>(
            () => Resource.CreateFromFolder(ProjectFileId.New(), "notes", path, Item, null, Now));

    [Theory]
    [MemberData(nameof(BadRelativePaths))]
    public void CreateFromFolder_WithABlankOrRootedRelativePath_Throws(string relativePath)
        => Assert.Throws<DomainException>(
            () => Resource.CreateFromFolder(
                ProjectFileId.New(), "notes", NotesPath, new FolderItem(relativePath, Now), null, Now));

    public static TheoryData<string> BadRelativePaths()
        => new() { "", "   ", NotesPath, @"\Week 1\notes.md", "/Week 1/notes.md" };

    /// <summary>
    /// A file or folder name may start with a space. The relative path is the item's identity,
    /// so it is kept exactly as given: trimming it would disagree with the Url and could collide
    /// with a real sibling of the trimmed name.
    /// </summary>
    [Fact]
    public void CreateFromFolder_KeepsALeadingSpaceInTheRelativePath()
    {
        var item = new FolderItem(" notes.md", Now);

        var resource = Resource.CreateFromFolder(
            ProjectFileId.New(), "notes", Path.Combine(Root, " notes.md"), item, null, Now);

        Assert.Equal(" notes.md", resource.Folder?.RelativePath);
    }

    [Fact]
    public void UpdateFromFolder_KeepsALeadingSpaceInTheRelativePath()
    {
        var resource = Resource.CreateFromFolder(ProjectFileId.New(), "notes", NotesPath, Item, null, Now);

        resource.UpdateFromFolder("notes", Path.Combine(Root, " notes.md"), new FolderItem(" notes.md", T1), null, T1);

        Assert.Equal(" notes.md", resource.Folder?.RelativePath);
    }

    [Fact]
    public void UpdateFromFolder_ChangesInPlaceAndKeepsId()
    {
        var resource = Resource.CreateFromFolder(ProjectFileId.New(), "notes", NotesPath, Item, null, Now);
        var id = resource.Id;
        var movedPath = Path.Combine(Root, "Week 2", "notes.md");
        var moved = new FolderItem(Path.Combine("Week 2", "notes.md"), T1);
        var groupId = ResourceGroupId.New();

        resource.UpdateFromFolder("Notes", movedPath, moved, groupId, T2);

        Assert.Equal(id, resource.Id);
        Assert.Equal("Notes", resource.Title);
        Assert.Equal(movedPath, resource.Url);
        Assert.Equal(moved, resource.Folder);
        Assert.Equal(groupId, resource.GroupId);
        Assert.Equal(T2, resource.ModifiedAt);
    }

    [Fact]
    public void UpdateFromFolder_WithARelativePath_Throws()
    {
        var resource = Resource.CreateFromFolder(ProjectFileId.New(), "notes", NotesPath, Item, null, Now);

        Assert.Throws<DomainException>(() => resource.UpdateFromFolder("notes", "notes.md", Item, null, T1));
        Assert.Equal(NotesPath, resource.Url);
    }

    [Fact]
    public void UpdateFromFolder_WithARootedRelativePath_Throws()
    {
        var resource = Resource.CreateFromFolder(ProjectFileId.New(), "notes", NotesPath, Item, null, Now);

        Assert.Throws<DomainException>(
            () => resource.UpdateFromFolder("notes", NotesPath, new FolderItem(NotesPath, T1), null, T1));
        Assert.Equal(Item, resource.Folder);
    }

    [Fact]
    public void UpdateFromFolder_OnAnOrdinaryResource_IsRefused()
    {
        var resource = Resource.CreateLink(ProjectFileId.New(), "Plain", "https://x", Now);

        var refused = Assert.Throws<DomainException>(
            () => resource.UpdateFromFolder("notes", NotesPath, Item, null, T1));

        Assert.Equal("Only a resource mirrored from a folder can be updated from a folder.", refused.Message);
        Assert.Null(resource.Folder);
    }

    [Fact]
    public void UpdateFromFolder_OnADriveResource_IsRefused()
    {
        var resource = Resource.CreateFromDrive(ProjectFileId.New(), "Doc", "https://drive.google.com/d",
            new DriveItem("fid", "application/pdf", Now, null), null, Now);

        Assert.Throws<DomainException>(() => resource.UpdateFromFolder("notes", NotesPath, Item, null, T1));
        Assert.Null(resource.Folder);
    }

    [Fact]
    public void Resource_Rehydrate_WithAFolderItem_ReadsItBack()
    {
        var resource = Resource.Rehydrate(
            ResourceId.New(), ProjectFileId.New(), ResourceKind.Link, "notes", NotesPath, null, null, null,
            Now, ResourceIndexState.Indexed, Now, null, drive: null, folder: Item, pinnedAt: null, customTitle: null);

        Assert.Equal(Item, resource.Folder);
        Assert.Null(resource.Drive);
    }

    [Fact]
    public void Resource_Rehydrate_WithBothADriveAndAFolderItem_Throws()
        => Assert.Throws<DomainException>(() => Resource.Rehydrate(
            ResourceId.New(), ProjectFileId.New(), ResourceKind.Link, "notes", NotesPath, null, null, null,
            Now, ResourceIndexState.Indexed, Now, null,
            new DriveItem("fid", "text/plain", null, null), Item, null, null));

    [Fact]
    public void CreateForFolder_CarriesTheRelativePathAndAnUnclaimedSegment()
    {
        var group = ResourceGroup.CreateForFolder(ProjectFileId.New(), " Week 1 ", 2, " Week 1", Now);

        Assert.Equal(" Week 1", group.FolderItemPath);
        Assert.Null(group.DriveFolderId);
        Assert.Equal("Week 1", group.Title);
        Assert.Equal(2, group.SortOrder);
        Assert.Equal("", group.FolderSegment);
    }

    [Theory]
    [MemberData(nameof(BadRelativePaths))]
    public void CreateForFolder_WithABlankOrRootedPath_Throws(string relativePath)
        => Assert.Throws<DomainException>(
            () => ResourceGroup.CreateForFolder(ProjectFileId.New(), "Week 1", 0, relativePath, Now));

    [Fact]
    public void ResourceGroup_Rehydrate_WithAFolderPath_ReadsItBack()
    {
        var group = ResourceGroup.Rehydrate(
            ResourceGroupId.New(), ProjectFileId.New(), "Week 1", 0, Now, Now, "Week 1",
            driveFolderId: null, folderItemPath: "Week 1");

        Assert.Equal("Week 1", group.FolderItemPath);
        Assert.Null(group.DriveFolderId);
    }

    [Fact]
    public void ResourceGroup_Rehydrate_WithBothADriveFolderAndAFolderPath_Throws()
        => Assert.Throws<DomainException>(() => ResourceGroup.Rehydrate(
            ResourceGroupId.New(), ProjectFileId.New(), "Week 1", 0, Now, Now, "Week 1", "sub1", "Week 1"));
}
