using BeBoosted.Application.Drive;
using BeBoosted.Domain.Projects;
using BeBoosted.Tests.Support;
using static BeBoosted.Tests.Support.FakeDriveClient;

namespace BeBoosted.Tests.Drive;

public sealed class DriveTreeReaderTests
{
    private static Task<DriveTree> Read(FakeDriveClient c) => DriveTreeReader.ReadAsync(c, "root", CancellationToken.None);

    [Fact]
    public async Task RootItems_AreLooseWithNoPath()
    {
        var c = new FakeDriveClient();
        c.SetChildren("root", Doc("a", "A"), Pdf("b", "B"));
        var tree = await Read(c);
        Assert.Empty(tree.TopFolders);
        Assert.Equal(["a", "b"], tree.Items.Select(i => i.Entry.Id));
        Assert.All(tree.Items, i => { Assert.Null(i.TopFolderId); Assert.Null(i.Path); });
    }

    [Fact]
    public async Task TopLevelSubfolder_BecomesATopFolder_AndItsChildrenPointAtIt()
    {
        var c = new FakeDriveClient();
        c.SetChildren("root", Folder("research", "Research"));
        c.SetChildren("research", Doc("a", "A"));
        var tree = await Read(c);
        Assert.Equal(new DriveTreeFolder("research", "Research"), Assert.Single(tree.TopFolders));
        var item = Assert.Single(tree.Items);
        Assert.Equal("research", item.TopFolderId);
        Assert.Equal("Research", item.Path);
    }

    [Fact]
    public async Task DeeperItems_FoldIntoTheirTopFolderWithTheFullPath()
    {
        var c = new FakeDriveClient();
        c.SetChildren("root", Folder("research", "Research"));
        c.SetChildren("research", Folder("notes", "Notes"));
        c.SetChildren("notes", Doc("a", "A"));
        var tree = await Read(c);
        Assert.Single(tree.TopFolders);
        var item = Assert.Single(tree.Items);
        Assert.Equal("research", item.TopFolderId);
        Assert.Equal("Research / Notes", item.Path);
    }

    [Fact]
    public async Task EmptySubfolder_IsStillATopFolder()
    {
        var c = new FakeDriveClient();
        c.SetChildren("root", Folder("empty", "Empty"));
        var tree = await Read(c);
        Assert.Equal("empty", Assert.Single(tree.TopFolders).FolderId);
        Assert.Empty(tree.Items);
    }

    [Fact]
    public async Task FolderShortcut_IsAnItemAndIsNotDescended()
    {
        var c = new FakeDriveClient();
        c.SetChildren("root", FolderShortcut("s", "Link", "target"));
        c.SetChildren("target", Doc("x", "X"));
        var tree = await Read(c);
        Assert.Equal("s", Assert.Single(tree.Items).Entry.Id);
        Assert.Empty(tree.TopFolders);
        Assert.DoesNotContain("target", c.ListCalls);
    }

    [Fact]
    public async Task FileShortcut_IsAnItem()
    {
        var c = new FakeDriveClient();
        c.SetChildren("root", FileShortcut("s", "Link", "t", DriveTypes.Doc));
        var tree = await Read(c);
        Assert.Equal("s", Assert.Single(tree.Items).Entry.Id);
    }

    [Fact]
    public async Task Cycle_Terminates()
    {
        var c = new FakeDriveClient();
        c.SetChildren("root", Folder("a", "A"));
        c.SetChildren("a", Folder("b", "B"));
        c.SetChildren("b", Folder("a", "A"), Doc("d", "D"));
        var tree = await Read(c);
        Assert.Equal("d", Assert.Single(tree.Items).Entry.Id);
        Assert.Equal(1, c.ListCalls.Count(x => x == "a"));
    }

    [Fact]
    public async Task ItemUnderTwoParents_IsKeptOnceAtItsFirstBreadthFirstPlace()
    {
        var c = new FakeDriveClient();
        c.SetChildren("root", Folder("one", "One"), Folder("two", "Two"));
        c.SetChildren("one", Doc("shared", "Shared"));
        c.SetChildren("two", Doc("shared", "Shared"));
        var tree = await Read(c);
        var item = Assert.Single(tree.Items);
        Assert.Equal("one", item.TopFolderId);
        Assert.Equal("One", item.Path);
    }

    [Fact]
    public async Task ListFailure_Propagates()
    {
        var c = new FakeDriveClient { ListFailure = DriveSyncProblem.Unreachable };
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => Read(c));
        Assert.Equal(DriveSyncProblem.Unreachable, ex.Problem);
    }
}
