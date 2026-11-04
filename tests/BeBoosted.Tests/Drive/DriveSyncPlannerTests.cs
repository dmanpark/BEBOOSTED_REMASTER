using BeBoosted.Domain;
using BeBoosted.Application.Drive;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Tests.Drive;

public sealed class DriveSyncPlannerTests
{
    private static readonly DateTimeOffset T1 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T2 = new(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly ProjectFileId File = ProjectFileId.New();
    private static readonly IReadOnlyDictionary<string, string> NoTexts = new Dictionary<string, string>();

    private static DriveTreeItem Item(string id, string name, string mime = DriveTypes.Doc, string? top = null, string? path = null, DateTimeOffset? mod = null)
        => new(new DriveEntry(id, name, mime, mod ?? T1, "https://drive/" + id, null, null), top, path);

    private static DriveTree Tree(DriveTreeFolder[] folders, params DriveTreeItem[] items) => new(folders, items);

    private static DriveTreeFolder Folder(string id, string name) => new(id, name);

    private static IReadOnlyDictionary<string, string> Texts(params (string Id, string Text)[] t)
        => t.ToDictionary(x => x.Id, x => x.Text);

    // Builds the stored state a plan describes, as the sync service would.
    private static (List<ResourceGroup> Groups, List<Resource> Resources) Apply(DriveSyncPlan plan)
    {
        var groups = plan.GroupsToAdd
            .Select(g => ResourceGroup.CreateForDrive(File, g.Title, g.SortOrder, g.DriveFolderId, Now)).ToList();
        var resources = plan.ItemsToAdd
            .Select(i => Resource.CreateFromDrive(
                File, i.Title, i.Url, i.Drive,
                i.TopFolderId is null ? null : groups.Single(g => g.DriveFolderId == i.TopFolderId).Id, Now)).ToList();
        return (groups, resources);
    }

    private static (List<ResourceGroup> Groups, List<Resource> Resources) Mirror(DriveTree tree, IReadOnlyDictionary<string, string>? texts = null)
        => Apply(DriveSyncPlanner.Plan([], [], tree, texts ?? NoTexts));

    [Fact]
    public void EmptyMirror_AddsEveryGroupAndItem()
    {
        var tree = Tree([Folder("f1", "Research")], Item("a", "A", top: "f1", path: "Research"), Item("b", "B"));
        var plan = DriveSyncPlanner.Plan([], [], tree, NoTexts);
        var g = Assert.Single(plan.GroupsToAdd);
        Assert.Equal(new PlannedGroup("f1", "Research", 0), g);
        Assert.Equal(2, plan.ItemsToAdd.Count);
        Assert.Equal("f1", plan.ItemsToAdd.Single(i => i.Drive.FileId == "a").TopFolderId);
        Assert.Equal("https://drive/b", plan.ItemsToAdd.Single(i => i.Drive.FileId == "b").Url);
        Assert.False(plan.IsEmpty);
    }

    [Fact]
    public void UnchangedTree_ProducesAnEmptyPlan()
    {
        var tree = Tree([Folder("f1", "Research")], Item("a", "A", top: "f1", path: "Research"), Item("p", "P", "application/pdf"));
        var (groups, resources) = Mirror(tree, Texts(("a", "body")));
        var plan = DriveSyncPlanner.Plan(groups, resources, tree, Texts(("a", "body")));
        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void RenamedDoc_ChangesInPlace_KeepingTheResource()
    {
        var (groups, resources) = Mirror(Tree([], Item("a", "Old")), Texts(("a", "t")));
        var plan = DriveSyncPlanner.Plan(groups, resources, Tree([], Item("a", "New")), Texts(("a", "t")));
        var c = Assert.Single(plan.ItemsToChange);
        Assert.Equal(resources[0].Id, c.Resource.Id);
        Assert.Equal("New", c.Title);
        Assert.Equal(DriveIndexText.Build("New", null, "t"), c.IndexText);
        Assert.Empty(plan.ItemsToAdd);
        Assert.Empty(plan.ItemsToRemove);
    }

    [Fact]
    public void MovedDoc_ChangesTopFolderAndPath()
    {
        var before = Tree([Folder("f1", "One"), Folder("f2", "Two")], Item("a", "A", top: "f1", path: "One"));
        var (groups, resources) = Mirror(before, Texts(("a", "t")));
        var after = Tree([Folder("f1", "One"), Folder("f2", "Two")], Item("a", "A", top: "f2", path: "Two/Sub"));
        var plan = DriveSyncPlanner.Plan(groups, resources, after, Texts(("a", "t")));
        var c = Assert.Single(plan.ItemsToChange);
        Assert.Equal("f2", c.TopFolderId);
        Assert.Equal("Two/Sub", c.Drive.Path);
        Assert.Empty(plan.GroupsToAdd);
    }

    [Fact]
    public void RemovedDoc_IsRemoved()
    {
        var (groups, resources) = Mirror(Tree([], Item("a", "A"), Item("b", "B")));
        var plan = DriveSyncPlanner.Plan(groups, resources, Tree([], Item("b", "B")), NoTexts);
        var removed = Assert.Single(plan.ItemsToRemove);
        Assert.Equal(resources.Single(r => r.Drive!.FileId == "a").Id, removed);
        Assert.Empty(plan.ItemsToChange);
    }

    [Fact]
    public void RemovedSubfolder_RemovesItsGroup()
    {
        var before = Tree([Folder("f1", "One"), Folder("f2", "Two")], Item("a", "A", top: "f1", path: "One"), Item("b", "B", top: "f2", path: "Two"));
        var (groups, resources) = Mirror(before);
        var plan = DriveSyncPlanner.Plan(groups, resources, Tree([Folder("f1", "One")], Item("a", "A", top: "f1", path: "One")), NoTexts);
        Assert.Equal(groups.Single(g => g.DriveFolderId == "f2").Id, Assert.Single(plan.GroupsToRemove));
        Assert.Single(plan.ItemsToRemove);
    }

    [Fact]
    public void RenamedSubfolder_ChangesTheGroupTitleOnly()
    {
        var (groups, resources) = Mirror(Tree([Folder("f1", "One")]));
        var plan = DriveSyncPlanner.Plan(groups, resources, Tree([Folder("f1", "Uno")]), NoTexts);
        var c = Assert.Single(plan.GroupsToChange);
        Assert.Equal("Uno", c.Title);
        Assert.Equal(0, c.SortOrder);
        Assert.Same(groups[0], c.Group);
        Assert.Empty(plan.GroupsToAdd);
        Assert.Empty(plan.GroupsToRemove);
    }

    [Fact]
    public void GroupsSortByName_DuplicatesByFolderId()
    {
        var tree = Tree([Folder("z", "beta"), Folder("y", "Alpha"), Folder("b", "Same"), Folder("a", "same")]);
        var plan = DriveSyncPlanner.Plan([], [], tree, NoTexts);
        Assert.Equal(["y", "z", "a", "b"], plan.GroupsToAdd.OrderBy(g => g.SortOrder).Select(g => g.DriveFolderId));
        Assert.Equal([0, 1, 2, 3], plan.GroupsToAdd.Select(g => g.SortOrder).Order());
    }

    [Fact]
    public void NewDocWithText_IndexesTitlePathAndText()
    {
        var tree = Tree([Folder("f1", "One")], Item("a", "Doc", top: "f1", path: "One", mod: T2));
        var plan = DriveSyncPlanner.Plan([], [], tree, Texts(("a", "hello")));
        var i = Assert.Single(plan.ItemsToAdd);
        Assert.Equal("Doc\nOne\nhello", i.IndexText);
        Assert.Equal(T2, i.Drive.ModifiedTime);
    }

    [Fact]
    public void NewDocWhoseExportFailed_HasNullModifiedTimeAndTitleOnlyText()
    {
        var plan = DriveSyncPlanner.Plan([], [], Tree([], Item("a", "Doc")), NoTexts);
        var i = Assert.Single(plan.ItemsToAdd);
        Assert.Null(i.Drive.ModifiedTime);
        Assert.Equal("Doc", i.IndexText);
    }

    [Fact]
    public void ChangedDocWhoseExportFailed_KeepsItsModifiedTimeAndText()
    {
        var (groups, resources) = Mirror(Tree([], Item("a", "Doc", mod: T1)), Texts(("a", "t")));
        // Only the modified time moved and the export failed: nothing stored would differ, so the retry waits for next sync.
        Assert.True(DriveSyncPlanner.Plan(groups, resources, Tree([], Item("a", "Doc", mod: T2)), NoTexts).IsEmpty);
        var plan = DriveSyncPlanner.Plan(groups, resources, Tree([], Item("a", "Doc2", mod: T2)), NoTexts);
        var c = Assert.Single(plan.ItemsToChange);
        Assert.Equal("Doc2", c.Title);
        Assert.Null(c.IndexText);
        Assert.Equal(T1, c.Drive.ModifiedTime);
    }

    [Fact]
    public void NeedsExport_SkipsUnchangedNativeItemsAndAllNonNativeItems()
    {
        var tree = Tree([],
            Item("same", "Same"), Item("changed", "Changed", mod: T1), Item("new", "New"),
            Item("pdf", "P", "application/pdf"), Item("renamed", "Renamed"));
        var (_, resources) = Mirror(Tree([],
            Item("same", "Same"), Item("changed", "Changed", mod: T2), Item("pdf", "P", "application/pdf"), Item("renamed", "Old")),
            Texts(("same", "x"), ("changed", "x"), ("renamed", "x")));
        var ids = DriveSyncPlanner.NeedsExport(resources, tree).Select(i => i.Entry.Id).Order().ToList();
        Assert.Equal(["changed", "new", "renamed"], ids);
    }

    [Fact]
    public void NeedsExport_RetriesAnItemWhoseLastExportFailed()
    {
        var (_, resources) = Mirror(Tree([], Item("a", "A")));
        Assert.Null(resources[0].Drive!.ModifiedTime);
        var needs = DriveSyncPlanner.NeedsExport(resources, Tree([], Item("a", "A")));
        Assert.Equal("a", Assert.Single(needs).Entry.Id);
    }

    [Fact]
    public void Pdf_IsIndexedByTitleAndPathOnly()
    {
        var tree = Tree([Folder("f1", "One")], Item("p", "Paper", "application/pdf", "f1", "One", T2));
        var plan = DriveSyncPlanner.Plan([], [], tree, Texts(("p", "ignored")));
        var i = Assert.Single(plan.ItemsToAdd);
        Assert.Equal("Paper\nOne", i.IndexText);
        Assert.Equal(T2, i.Drive.ModifiedTime);
    }

    [Fact]
    public void BlankOrPaddedNames_NormalizeAndDoNotChurn()
    {
        var tree = Tree([Folder("f1", "  Notes  ")], Item("a", "  "), Item("b", " B ", top: "f1", path: "Notes"));
        var texts = Texts(("a", "x"), ("b", "y"));
        var first = DriveSyncPlanner.Plan([], [], tree, texts);
        Assert.Equal("Notes", Assert.Single(first.GroupsToAdd).Title);
        Assert.Equal(["B", "Untitled"], first.ItemsToAdd.Select(i => i.Title).Order());
        var (groups, resources) = Apply(first);
        Assert.Empty(DriveSyncPlanner.NeedsExport(resources, tree));
        Assert.True(DriveSyncPlanner.Plan(groups, resources, tree, texts).IsEmpty);
    }
}
