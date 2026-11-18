using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Tests.Domain;

public sealed class DriveLinkedDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T1 = Now.AddMinutes(1);
    private static readonly DateTimeOffset T2 = Now.AddMinutes(2);

    private static readonly DriveItem Item = new("fileA", "application/pdf", Now, "Track/Ideas");

    private static ProjectFile NewLinked()
        => ProjectFile.CreateLinked(ProjectId.New(), "NASA Spaceapp 2026", "1Tzt", Now);

    [Fact]
    public void CreateLinked_IsLinkedWithNoSyncYet()
    {
        var f = NewLinked();

        Assert.True(f.IsLinked);
        Assert.Equal(new DriveLink("1Tzt", null, DriveSyncProblem.None, null), f.Drive);
        Assert.Equal("", f.FolderSegment);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CreateLinked_BlankFolderId_Throws(string? folderId)
        => Assert.Throws<DomainException>(
            () => ProjectFile.CreateLinked(ProjectId.New(), "Title", folderId!, Now));

    [Fact]
    public void RecordSyncSucceeded_SetsTimeAndClearsProblem()
    {
        var f = NewLinked();
        f.RecordSyncFailed(DriveSyncProblem.Unreachable, T1);

        f.RecordSyncSucceeded(T2);

        Assert.Equal(T2, f.Drive!.LastSyncedAt);
        Assert.Equal(DriveSyncProblem.None, f.Drive.Problem);
        Assert.Null(f.Drive.ProblemAt);
    }

    [Fact]
    public void RecordSyncFailed_KeepsLastSyncedAt()
    {
        var f = NewLinked();
        f.RecordSyncSucceeded(T1);

        f.RecordSyncFailed(DriveSyncProblem.NoAccess, T2);

        Assert.Equal(T1, f.Drive!.LastSyncedAt);
        Assert.Equal((DriveSyncProblem.NoAccess, (DateTimeOffset?)T2), (f.Drive.Problem, f.Drive.ProblemAt));
    }

    [Fact]
    public void RecordSync_OnAnOrdinaryFile_Throws()
    {
        var f = ProjectFile.Create(ProjectId.New(), "Plain", null, Now);

        Assert.Throws<DomainException>(() => f.RecordSyncSucceeded(T1));
        Assert.Throws<DomainException>(() => f.RecordSyncFailed(DriveSyncProblem.Unreachable, T1));
    }

    [Fact]
    public void RecordSyncFailed_WithNone_Throws()
    {
        var f = NewLinked();

        Assert.Throws<DomainException>(() => f.RecordSyncFailed(DriveSyncProblem.None, T1));
    }

    [Fact]
    public void SyncBookkeeping_DoesNotTouchModifiedAt()
    {
        var f = NewLinked();

        f.RecordSyncFailed(DriveSyncProblem.Unreachable, T1);
        f.RecordSyncSucceeded(T2);

        Assert.Equal(Now, f.ModifiedAt);
    }

    [Fact]
    public void CreateFromDrive_IsALinkWithNoStoredPath()
    {
        var r = Resource.CreateFromDrive(
            ProjectFileId.New(), "Track Ideas", "https://docs.google.com/x", Item, null, Now);

        Assert.Equal(ResourceKind.Link, r.Kind);
        Assert.Null(r.StoredPath);
        Assert.Equal(Item, r.Drive);
        Assert.Equal("https://docs.google.com/x", r.Url);
        Assert.Equal(ResourceIndexState.Pending, r.IndexState);
    }

    [Fact]
    public void CreateFromDrive_BlankUrl_Throws()
        => Assert.Throws<DomainException>(
            () => Resource.CreateFromDrive(ProjectFileId.New(), "Title", " ", Item, null, Now));

    [Fact]
    public void UpdateFromDrive_ChangesInPlaceAndKeepsId()
    {
        var r = Resource.CreateFromDrive(ProjectFileId.New(), "Old", "https://old", Item, null, Now);
        var id = r.Id;
        var newItem = Item with { ModifiedTime = T1 };
        var groupId = ResourceGroupId.New();

        r.UpdateFromDrive("New", "https://new", newItem, groupId, T2);

        Assert.Equal(id, r.Id);
        Assert.Equal("New", r.Title);
        Assert.Equal("https://new", r.Url);
        Assert.Equal(newItem, r.Drive);
        Assert.Equal(groupId, r.GroupId);
        Assert.Equal(T2, r.ModifiedAt);
    }

    [Fact]
    public void UpdateFromDrive_OnAnOrdinaryResource_Throws()
    {
        var r = Resource.CreateLink(ProjectFileId.New(), "Plain", "https://x", Now);

        Assert.Throws<DomainException>(() => r.UpdateFromDrive("T", "https://y", Item, null, T1));
    }

    [Fact]
    public void CreateForDrive_CarriesTheFolderIdAndAnUnclaimedSegment()
    {
        var g = ResourceGroup.CreateForDrive(ProjectFileId.New(), "Track", 0, "sub1", Now);

        Assert.Equal("sub1", g.DriveFolderId);
        Assert.Equal("", g.FolderSegment);
        Assert.Equal("Track", g.Title);
    }
}
