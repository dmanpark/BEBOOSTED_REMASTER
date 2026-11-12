using BeBoosted.Application.Ai;
using BeBoosted.Application.Drive;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Tests.Support;
using static BeBoosted.Tests.Support.FakeDriveClient;

namespace BeBoosted.Tests.Drive;

/// <summary>
/// Drive behaviors the shared linked planner and apply must keep, which the original Drive
/// tests did not pin: each passes on today's code and was watched red under a mutation of the
/// line it guards.
/// </summary>
public sealed class DriveSyncPlannerRegressionTests
{
    private static readonly DateTimeOffset T1 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly ProjectFileId File = ProjectFileId.New();
    private static readonly IReadOnlyDictionary<string, string> NoTexts = new Dictionary<string, string>();

    private static DriveTreeItem Item(string id, string name, string mime = "application/pdf", string? top = null, string? path = null)
        => Entry(new DriveEntry(id, name, mime, T1, "https://drive/" + id, null, null), top, path);

    private static DriveTreeItem Entry(DriveEntry entry, string? top = null, string? path = null) => new(entry, top, path);

    private static DriveTree Tree(DriveTreeFolder[] folders, params DriveTreeItem[] items) => new(folders, items);

    private static DriveTreeFolder TreeFolder(string id, string name) => new(id, name);

    // Builds the stored state a plan describes, as the sync service would.
    private static (List<ResourceGroup> Groups, List<Resource> Resources) Mirror(DriveTree tree)
    {
        var plan = DriveSyncPlanner.Plan([], [], tree, NoTexts);
        var groups = plan.GroupsToAdd
            .Select(g => ResourceGroup.CreateForDrive(File, g.Title, g.SortOrder, g.DriveFolderId, Now))
            .ToList();
        var resources = plan.ItemsToAdd
            .Select(i => Resource.CreateFromDrive(File, i.Title, i.Url, i.Drive,
                i.TopFolderId is null ? null : groups.Single(g => g.DriveFolderId == i.TopFolderId).Id, Now))
            .ToList();
        return (groups, resources);
    }

    [Fact]
    public void MimeTypeOnlyChange_UpdatesTheRow()
    {
        var (groups, resources) = Mirror(Tree([], Item("p", "Scan", "application/pdf")));

        var plan = DriveSyncPlanner.Plan(groups, resources, Tree([], Item("p", "Scan", "image/png")), NoTexts);

        var change = Assert.Single(plan.ItemsToChange);
        Assert.Same(resources[0], change.Resource);
        Assert.Equal(new DriveItem("p", "image/png", T1, null), change.Drive);
        Assert.Equal("https://drive/p", change.Url);
        Assert.Null(change.IndexText);
        Assert.Empty(plan.ItemsToAdd);
        Assert.Empty(plan.ItemsToRemove);
    }

    [Fact]
    public void UrlOnlyChange_UpdatesTheRow()
    {
        // A shortcut retargeted to another file: same id, name, time and path; only what it opens moved.
        var before = new DriveEntry("s", "Shortcut", DriveTypes.Shortcut, T1, "https://drive/s", "t1", "application/pdf");
        var (groups, resources) = Mirror(Tree([], Entry(before)));
        Assert.Equal("https://drive.google.com/open?id=t1", resources[0].Url);

        var plan = DriveSyncPlanner.Plan(groups, resources, Tree([], Entry(before with { ShortcutTargetId = "t2" })), NoTexts);

        var change = Assert.Single(plan.ItemsToChange);
        Assert.Same(resources[0], change.Resource);
        Assert.Equal("https://drive.google.com/open?id=t2", change.Url);
        Assert.Equal("Shortcut", change.Title);
        Assert.Null(change.IndexText);
    }

    [Fact]
    public void SortOrderOnlyChange_ChangesTheGroupsThatMoved()
    {
        var (groups, resources) = Mirror(Tree([TreeFolder("f2", "Beta"), TreeFolder("f3", "Gamma")]));
        var beta = groups.Single(g => g.DriveFolderId == "f2");
        var gamma = groups.Single(g => g.DriveFolderId == "f3");

        // A new folder sorts first: the others keep their titles and move down one place.
        var plan = DriveSyncPlanner.Plan(groups, resources,
            Tree([TreeFolder("f2", "Beta"), TreeFolder("f1", "Alpha"), TreeFolder("f3", "Gamma")]), NoTexts);

        Assert.Equal(new PlannedGroup("f1", "Alpha", 0), Assert.Single(plan.GroupsToAdd));
        Assert.Equal([new GroupChange(beta, "Beta", 1), new GroupChange(gamma, "Gamma", 2)], plan.GroupsToChange);
        Assert.Empty(plan.GroupsToRemove);
    }

    [Fact]
    public void DuplicateStoredRowsAndGroups_TheFirstIsMirrored_AndTheRestAreLeftAlone()
    {
        var item = new DriveItem("a", "application/pdf", T1, null);
        var first = Resource.CreateFromDrive(File, "A", "https://drive/a", item, null, Now);
        var second = Resource.CreateFromDrive(File, "A", "https://drive/a", item, null, Now);
        var firstGroup = ResourceGroup.CreateForDrive(File, "One", 0, "f1", Now);
        var secondGroup = ResourceGroup.CreateForDrive(File, "One", 1, "f1", Now);
        List<ResourceGroup> groups = [firstGroup, secondGroup];
        List<Resource> resources = [first, second];

        var renamed = DriveSyncPlanner.Plan(groups, resources, Tree([TreeFolder("f1", "Uno")], Item("a", "A2")), NoTexts);

        Assert.Same(first, Assert.Single(renamed.ItemsToChange).Resource);
        Assert.Same(firstGroup, Assert.Single(renamed.GroupsToChange).Group);
        Assert.Empty(renamed.ItemsToRemove);
        Assert.Empty(renamed.GroupsToRemove);

        var gone = DriveSyncPlanner.Plan(groups, resources, Tree([]), NoTexts);

        Assert.Equal([first.Id], gone.ItemsToRemove);
        Assert.Equal([firstGroup.Id], gone.GroupsToRemove);
    }

    [Fact]
    public void SeveralRemovals_FollowTheStoredOrder()
    {
        var (_, resources) = Mirror(Tree([], Item("c", "C"), Item("a", "A"), Item("b", "B")));
        var zeta = ResourceGroup.CreateForDrive(File, "Zeta", 1, "fz", Now);
        var alpha = ResourceGroup.CreateForDrive(File, "Alpha", 0, "fa", Now);

        var plan = DriveSyncPlanner.Plan([zeta, alpha], resources, Tree([]), NoTexts);

        Assert.Equal(["c", "a", "b"], resources.Select(r => r.Drive!.FileId));
        Assert.Equal(resources.Select(r => r.Id), plan.ItemsToRemove);
        Assert.Equal([zeta.Id, alpha.Id], plan.GroupsToRemove);
    }
}

/// <summary>A File relinked to another Drive folder while its sync was listing writes nothing.</summary>
public sealed class DriveSyncRelinkRegressionTests : IDisposable
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-08-01T10:00:00Z");
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private sealed class RecordingProvenanceInvalidator : IProvenanceInvalidator
    {
        public List<ResourceId> Calls { get; } = [];

        public void InvalidateForResource(ResourceId resourceId) => Calls.Add(resourceId);
    }

    private readonly ResourceGroupFixture _f = new();
    private readonly FakeDriveClient _drive = new();
    private readonly DriveConnection _connection = new(new InMemorySettingsStore()) { ProtectedRefreshToken = "x" };
    private readonly RecordingProvenanceInvalidator _invalidator = new();
    private readonly DriveSyncService _service;
    private readonly ProjectFileId _fileId;

    public DriveSyncRelinkRegressionTests()
    {
        _service = new DriveSyncService(_drive, _connection, _f.Projects, _f.Files, _f.Resources, _f.Groups,
            _f.Mutations, _f.Storage, _f, _invalidator);
        _fileId = _f.CreateService().CreateLinkedFile(_f.Project.Id, "NASA Spaceapp 2026", "root").Id;
        _drive.SetItem(Folder("root", "NASA Spaceapp 2026"));
    }

    public void Dispose() => _f.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FileRelinkedMidSync_DiscardsTheResult()
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0), Folder("sub", "Research"));
        _drive.SetChildren("sub", Doc("d2", "Budget", T0));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _drive.ListGate = gate;
        var relinked = new DriveLink("other", null, DriveSyncProblem.None, null);

        var first = Task.Run(() => _service.SyncAsync(_fileId, true, Ct), Ct);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Patience);
            while (_drive.ListCalls.Count == 0)
            {
                if (first.IsCompleted)
                {
                    Assert.Fail($"The sync ended before listing, with {await first}.");
                }

                await Task.Delay(10, timeout.Token);
            }

            var file = _f.Files.GetById(_fileId)!;
            _f.Files.Update(ProjectFile.Rehydrate(file.Id, file.ProjectId, file.Title, file.Description,
                file.CreatedAt, file.ModifiedAt, file.FolderSegment, relinked, folder: null));
        }
        finally
        {
            gate.TrySetResult();
        }

        Assert.Equal(DriveSyncOutcome.FileGone, await first.WaitAsync(Patience, Ct));
        Assert.False(_service.IsSyncing(_fileId));
        Assert.Equal(relinked, _f.Files.GetById(_fileId)!.Drive);
        Assert.Empty(_f.Resources.GetForFile(_fileId));
        Assert.Empty(_f.Groups.GetForFile(_fileId));
        Assert.Empty(_invalidator.Calls);
    }
}
