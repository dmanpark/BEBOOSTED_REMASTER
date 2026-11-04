using BeBoosted.Application.Ai;
using BeBoosted.Application.Drive;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Tests.Support;
using static BeBoosted.Tests.Support.FakeDriveClient;

namespace BeBoosted.Tests.Drive;

/// <summary>
/// The sync over a real SQLite database and a real resources directory: what it writes is
/// the user's library, so the transaction, the unique Drive indexes, and the reserved group
/// directories are all exercised for real. Only Drive itself is faked.
/// </summary>
public sealed class DriveSyncServiceTests : IDisposable
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-08-01T10:00:00Z");
    private static readonly DateTimeOffset T1 = DateTimeOffset.Parse("2026-08-15T10:00:00Z");

    /// <summary>How long a gated test waits on a sync before failing rather than hanging.</summary>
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

    public DriveSyncServiceTests()
    {
        _service = new DriveSyncService(_drive, _connection, _f.Projects, _f.Files, _f.Resources, _f.Groups,
            _f.Mutations, _f.Storage, _f, _invalidator);
        _fileId = _f.CreateService().CreateLinkedFile(_f.Project.Id, "NASA Spaceapp 2026", "root").Id;

        // The sync reads the linked folder itself before listing it, as the real client must.
        _drive.SetItem(Folder("root", "NASA Spaceapp 2026"));
    }

    public void Dispose() => _f.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<DriveSyncOutcome> Sync(bool force = true) => _service.SyncAsync(_fileId, force, Ct);

    private ProjectFile LinkedFile() => _f.Files.GetById(_fileId)!;

    private Resource ByDriveId(string driveId)
        => Assert.Single(_f.Resources.GetForFile(_fileId), r => r.Drive?.FileId == driveId);

    private string AbsoluteFolder(ResourceGroup group)
        => _f.Storage.ResolvePath(ResourceLayout.FolderFor(_f.Project, LinkedFile(), group));

    /// <summary>
    /// Polls until the first sync is parked at the gate. The timeout makes a broken sync fail
    /// instead of hang, and a sync that ended before listing surfaces its own exception.
    /// </summary>
    private async Task WaitUntilListingStarted(Task<DriveSyncOutcome> first)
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
    }

    [Fact]
    public async Task FirstSync_MirrorsTheFolder()
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0), Folder("sub", "Research"));
        _drive.SetChildren("sub", Doc("d2", "Budget", T0));

        Assert.Equal(DriveSyncOutcome.Synced, await Sync());

        var items = _f.Resources.GetForFile(_fileId);
        Assert.Equal(2, items.Count);
        Assert.All(items, r =>
        {
            Assert.Equal(ResourceKind.Link, r.Kind);
            Assert.NotNull(r.Drive);
            Assert.Null(r.StoredPath);
            Assert.Equal(ResourceIndexState.Indexed, r.IndexState);
            Assert.Equal($"https://drive.google.com/open?id={r.Drive!.FileId}", r.Url);
        });

        var group = Assert.Single(_f.Groups.GetForFile(_fileId));
        Assert.Equal("Research", group.Title);
        Assert.Equal("sub", group.DriveFolderId);
        Assert.NotEqual("", group.FolderSegment);
        Assert.True(Directory.Exists(AbsoluteFolder(group)));

        var loose = ByDriveId("d1");
        Assert.Null(loose.GroupId);
        Assert.Equal(new DriveItem("d1", DriveTypes.Doc, T0, null), loose.Drive);
        var filed = ByDriveId("d2");
        Assert.Equal(group.Id, filed.GroupId);
        Assert.Equal(new DriveItem("d2", DriveTypes.Doc, T0, "Research"), filed.Drive);

        var file = LinkedFile();
        Assert.Equal(new DriveLink("root", _f.Now, DriveSyncProblem.None, null), file.Drive);
        Assert.False(_service.IsSyncing(_fileId));
    }

    [Fact]
    public async Task Sync_IsSearchableByExportedText()
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0), Doc("d2", "Budget", T0));
        _drive.SetExport("d1", "Asteroid deflection by kinetic impactor");
        _drive.SetExport("d2", "Rocket fuel costs");

        await Sync();

        var hit = Assert.Single(_f.Resources.SearchInProject(_f.Project.Id, "deflection"));
        Assert.Equal("Track Ideas", hit.Title);
    }

    [Fact]
    public async Task SecondSync_UpdatesInPlace_IdsStable()
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0), Folder("sub", "Research"));
        _drive.SetChildren("sub", Doc("d2", "Budget", T0));
        _drive.SetExport("d1", "deflection");
        await Sync();
        var firstId = ByDriveId("d1").Id;
        var secondId = ByDriveId("d2").Id;
        var group = Assert.Single(_f.Groups.GetForFile(_fileId));

        _drive.SetChildren("root", Doc("d1", "Track Ideas v2", T1), Folder("sub", "Research 2026"));
        _drive.SetChildren("sub", Doc("d2", "Budget", T0));
        _drive.SetExport("d1", "impactor");
        _f.Now = _f.Now.AddMinutes(5);
        Assert.Equal(DriveSyncOutcome.Synced, await Sync());

        var renamed = ByDriveId("d1");
        Assert.Equal(firstId, renamed.Id);
        Assert.Equal("Track Ideas v2", renamed.Title);
        Assert.Equal(T1, renamed.Drive!.ModifiedTime);
        Assert.Equal(secondId, ByDriveId("d2").Id);
        Assert.Equal(firstId, Assert.Single(_f.Resources.SearchInProject(_f.Project.Id, "impactor")).Id);
        Assert.Empty(_f.Resources.SearchInProject(_f.Project.Id, "deflection"));

        var regrouped = Assert.Single(_f.Groups.GetForFile(_fileId));
        Assert.Equal(group.Id, regrouped.Id);
        Assert.Equal("Research 2026", regrouped.Title);
        Assert.Equal(group.FolderSegment, regrouped.FolderSegment);
        Assert.Equal(group.Id, ByDriveId("d2").GroupId);
        Assert.Equal(_f.Now, LinkedFile().Drive!.LastSyncedAt);
    }

    [Fact]
    public async Task FailedListing_AppliesNothingAndRecordsTheProblem()
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0));
        await Sync();
        var syncedAt = _f.Now;
        var before = _f.Resources.GetForFile(_fileId).Select(r => r.Id).ToList();

        _drive.ListFailure = DriveSyncProblem.Unreachable;
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0), Doc("d2", "New doc", T0));
        _f.Now = _f.Now.AddMinutes(5);
        var outcome = await Sync();

        Assert.Equal(DriveSyncOutcome.Failed, outcome);
        Assert.Equal(before, _f.Resources.GetForFile(_fileId).Select(r => r.Id));
        var file = _f.Files.GetById(_fileId)!;
        Assert.Equal((DriveSyncProblem.Unreachable, _f.Now), (file.Drive!.Problem, file.Drive.ProblemAt));
        Assert.Equal(syncedAt, file.Drive.LastSyncedAt);
    }

    [Fact]
    public async Task OneFailedExport_KeepsOldTextAndRecordsNoProblem()
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0), Doc("d2", "Budget", T0));
        _drive.SetExport("d1", "deflection");
        _drive.SetExport("d2", "rocket fuel");
        await Sync();

        _drive.SetChildren("root", Doc("d1", "Track Ideas", T1), Doc("d2", "Budget", T1));
        _drive.FailExport("d1", DriveSyncProblem.Unreachable);
        _drive.SetExport("d2", "rocket fuel revised");
        _f.Now = _f.Now.AddMinutes(5);

        Assert.Equal(DriveSyncOutcome.Synced, await Sync());

        var file = LinkedFile();
        Assert.Equal(new DriveLink("root", _f.Now, DriveSyncProblem.None, null), file.Drive);
        Assert.Equal("Track Ideas", Assert.Single(_f.Resources.SearchInProject(_f.Project.Id, "deflection")).Title);
        Assert.Null(ByDriveId("d1").Drive!.ModifiedTime);
        Assert.Equal("Budget", Assert.Single(_f.Resources.SearchInProject(_f.Project.Id, "revised")).Title);
        Assert.Equal(T1, ByDriveId("d2").Drive!.ModifiedTime);
    }

    [Fact]
    public async Task UnchangedItem_IsNotExportedAgain()
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0), Doc("d2", "Budget", T0), Pdf("p1", "Poster"));
        await Sync();
        Assert.Equal(["d1", "d2"], _drive.ExportCalls.Order());

        _drive.ExportCalls.Clear();
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0), Doc("d2", "Budget", T1), Pdf("p1", "Poster"));
        await Sync();
        Assert.Equal(["d2"], _drive.ExportCalls);

        _drive.ExportCalls.Clear();
        await Sync();
        Assert.Empty(_drive.ExportCalls);
    }

    [Fact]
    public async Task RemovedAndChangedItems_InvalidateProvenance()
    {
        _drive.SetChildren("root",
            Doc("d1", "Gone soon", T0), Doc("d2", "Edited", T0), Doc("d3", "Untouched", T0), Pdf("p1", "Poster"));
        await Sync();
        Assert.Empty(_invalidator.Calls);
        var removed = ByDriveId("d1").Id;
        var edited = ByDriveId("d2").Id;

        _drive.SetChildren("root", Doc("d2", "Edited", T1), Doc("d3", "Untouched", T0), Pdf("p1", "Poster"));
        _drive.SetExport("d2", "new words");
        await Sync();

        Assert.Equal(new[] { removed, edited }.OrderBy(id => id.Value), _invalidator.Calls.OrderBy(id => id.Value));
        Assert.Null(_f.Resources.GetById(removed));
    }

    [Fact]
    public async Task NotConnected_RecordsNotConnected()
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0));
        _connection.ProtectedRefreshToken = null;

        Assert.Equal(DriveSyncOutcome.Failed, await Sync());

        var file = LinkedFile();
        Assert.Equal(new DriveLink("root", null, DriveSyncProblem.NotConnected, _f.Now), file.Drive);
        Assert.Empty(_drive.ListCalls);
        Assert.Empty(_f.Resources.GetForFile(_fileId));
    }

    /// <summary>
    /// Drive marks a trashed folder's contents trashed too, so its listing comes back empty
    /// with 200 OK. Applying that would remove every item — the folder itself is read first,
    /// and a trashed root is a failure that applies nothing.
    /// </summary>
    [Fact]
    public async Task TrashedRoot_FailsWithNoAccess_AndKeepsTheList()
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0), Folder("sub", "Research"));
        _drive.SetChildren("sub", Doc("d2", "Budget", T0));
        Assert.Equal(DriveSyncOutcome.Synced, await Sync());
        var syncedAt = _f.Now;
        var before = _f.Resources.GetForFile(_fileId).Select(r => (r.Id, r.GroupId)).OrderBy(x => x.Id.Value).ToList();
        var groupsBefore = _f.Groups.GetForFile(_fileId).Select(g => g.Id).ToList();

        _drive.Trash("root");
        _f.Now = _f.Now.AddMinutes(5);

        Assert.Equal(DriveSyncOutcome.Failed, await Sync());

        Assert.Equal(before, _f.Resources.GetForFile(_fileId).Select(r => (r.Id, r.GroupId)).OrderBy(x => x.Id.Value));
        Assert.Equal(groupsBefore, _f.Groups.GetForFile(_fileId).Select(g => g.Id));
        Assert.Equal(new DriveLink("root", syncedAt, DriveSyncProblem.NoAccess, _f.Now), LinkedFile().Drive);
        Assert.Empty(_invalidator.Calls);
    }

    [Fact]
    public async Task RootThatIsNotAFolder_FailsWithNoAccess()
    {
        _drive.SetItem(Doc("root", "Now a doc", T0));
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0));

        Assert.Equal(DriveSyncOutcome.Failed, await Sync());

        Assert.Equal(new DriveLink("root", null, DriveSyncProblem.NoAccess, _f.Now), LinkedFile().Drive);
        Assert.Empty(_drive.ListCalls);
        Assert.Empty(_f.Resources.GetForFile(_fileId));
    }

    /// <summary>
    /// Losing the sign-in while exporting is not one item's trouble: every later call fails
    /// the same way, so the sync stops, records it, and applies nothing — rather than
    /// recording a success over a half-exported mirror.
    /// </summary>
    [Theory]
    [InlineData(DriveSyncProblem.SignInExpired)]
    [InlineData(DriveSyncProblem.NotConnected)]
    public async Task SignInLostDuringExport_FailsTheSyncAndAppliesNothing(DriveSyncProblem problem)
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0));
        _drive.SetExport("d1", "deflection");
        await Sync();
        var syncedAt = _f.Now;
        var before = ByDriveId("d1");

        _drive.SetChildren("root", Doc("d1", "Track Ideas v2", T1), Doc("d2", "Budget", T1));
        _drive.FailExport("d1", problem);
        _f.Now = _f.Now.AddMinutes(5);

        Assert.Equal(DriveSyncOutcome.Failed, await Sync());

        var kept = ByDriveId("d1");
        Assert.Equal((before.Id, "Track Ideas", T0), (kept.Id, kept.Title, kept.Drive!.ModifiedTime));
        Assert.Single(_f.Resources.GetForFile(_fileId));
        Assert.Equal(new DriveLink("root", syncedAt, problem, _f.Now), LinkedFile().Drive);
        Assert.Empty(_invalidator.Calls);
    }

    /// <summary>Ruling 18: a disconnect is told at once, not hidden behind the open throttle.</summary>
    [Fact]
    public async Task Disconnected_RecordsNotConnectedEvenWithinTheThrottle()
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0));
        Assert.Equal(DriveSyncOutcome.Synced, await Sync(force: false));
        var syncedAt = _f.Now;
        var lists = _drive.ListCalls.Count;

        _connection.Clear(signInExpired: false);
        _f.Now = _f.Now.AddSeconds(30);

        Assert.Equal(DriveSyncOutcome.Failed, await Sync(force: false));

        Assert.Equal(new DriveLink("root", syncedAt, DriveSyncProblem.NotConnected, _f.Now), LinkedFile().Drive);
        Assert.Equal(lists, _drive.ListCalls.Count);
        Assert.Single(_f.Resources.GetForFile(_fileId));
    }

    /// <summary>
    /// Ruling 18: reconnecting is the remedy the sign-in line asks for, so the first open
    /// afterwards syncs at once instead of repeating the old line for two minutes. An
    /// ordinary failure stays throttled.
    /// </summary>
    [Theory]
    [InlineData(DriveSyncProblem.SignInExpired)]
    [InlineData(DriveSyncProblem.NotConnected)]
    public async Task Reconnected_AfterSignInExpired_SkipsTheThrottle(DriveSyncProblem problem)
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0));
        _drive.ListFailure = problem;
        Assert.Equal(DriveSyncOutcome.Failed, await Sync(force: false));
        Assert.Equal(problem, LinkedFile().Drive!.Problem);

        // The real client clears the connection when Google refuses the sign-in.
        _connection.Clear(signInExpired: problem == DriveSyncProblem.SignInExpired);
        _connection.ProtectedRefreshToken = "reconnected";
        _drive.ListFailure = null;
        _f.Now = _f.Now.AddMinutes(1);

        Assert.Equal(DriveSyncOutcome.Synced, await Sync(force: false));

        Assert.Equal(new DriveLink("root", _f.Now, DriveSyncProblem.None, null), LinkedFile().Drive);
        Assert.Single(_f.Resources.GetForFile(_fileId));

        // Unreachable is not something reconnecting fixes: that one stays throttled.
        _drive.ListFailure = DriveSyncProblem.Unreachable;
        _f.Now = _f.Now.AddMinutes(5);
        Assert.Equal(DriveSyncOutcome.Failed, await Sync(force: false));
        _drive.ListFailure = null;
        _f.Now = _f.Now.AddMinutes(1);
        Assert.Equal(DriveSyncOutcome.Throttled, await Sync(force: false));
    }

    [Fact]
    public async Task Throttle_CountsFailedAttempts_AndForceBypassesIt()
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0));
        _drive.ListFailure = DriveSyncProblem.Unreachable;
        Assert.Equal(DriveSyncOutcome.Failed, await Sync(force: false));
        var attempts = _drive.ListCalls.Count;

        _f.Now = _f.Now.AddMinutes(1);
        Assert.Equal(DriveSyncOutcome.Throttled, await Sync(force: false));
        Assert.Equal(attempts, _drive.ListCalls.Count);
        Assert.Equal(DriveSyncProblem.Unreachable, LinkedFile().Drive!.Problem);

        _drive.ListFailure = null;
        Assert.Equal(DriveSyncOutcome.Synced, await Sync(force: true));
        var syncedAt = _f.Now;

        _f.Now = syncedAt.Add(DriveSyncService.OpenThrottle).AddSeconds(-1);
        Assert.Equal(DriveSyncOutcome.Throttled, await Sync(force: false));

        _f.Now = syncedAt.Add(DriveSyncService.OpenThrottle);
        Assert.Equal(DriveSyncOutcome.Synced, await Sync(force: false));
        Assert.Equal(_f.Now, LinkedFile().Drive!.LastSyncedAt);
    }

    [Fact]
    public async Task ConcurrentRequest_ReturnsAlreadyRunning()
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _drive.ListGate = gate;

        var first = Task.Run(() => Sync(), Ct);
        try
        {
            await WaitUntilListingStarted(first);
            Assert.True(_service.IsSyncing(_fileId));
            Assert.Equal(DriveSyncOutcome.AlreadyRunning, await Sync(force: true).WaitAsync(Patience, Ct));
            Assert.Single(_drive.ListCalls);
        }
        finally
        {
            gate.TrySetResult();
        }

        Assert.Equal(DriveSyncOutcome.Synced, await first.WaitAsync(Patience, Ct));
        Assert.False(_service.IsSyncing(_fileId));
        Assert.Single(_f.Resources.GetForFile(_fileId));
    }

    [Fact]
    public async Task FileDeletedMidSync_DiscardsTheResult()
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0), Folder("sub", "Research"));
        _drive.SetChildren("sub", Doc("d2", "Budget", T0));
        var fileFolder = _f.Storage.ResolvePath(ResourceLayout.FolderFor(_f.Project, LinkedFile()));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _drive.ListGate = gate;

        var first = Task.Run(() => Sync(), Ct);
        try
        {
            await WaitUntilListingStarted(first);
            _f.CreateService().DeleteFile(_fileId);
        }
        finally
        {
            gate.TrySetResult();
        }

        Assert.Equal(DriveSyncOutcome.FileGone, await first.WaitAsync(Patience, Ct));
        Assert.False(_service.IsSyncing(_fileId));
        Assert.Null(_f.Files.GetById(_fileId));
        Assert.Empty(_f.Resources.GetForFile(_fileId));
        Assert.Empty(_f.Groups.GetForFile(_fileId));
        Assert.Empty(Directory.GetDirectories(fileFolder));
        Assert.Empty(_invalidator.Calls);
    }

    [Fact]
    public async Task Sync_KeepsTheBeBoostedTitleOfTheFile()
    {
        _drive.SetItem(Folder("root", "Space Apps Drive folder"));
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0));
        await Sync();
        Assert.Equal("NASA Spaceapp 2026", LinkedFile().Title);

        _f.CreateService().RenameFile(_fileId, "Hackathon");
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T1));
        _f.Now = _f.Now.AddMinutes(5);
        Assert.Equal(DriveSyncOutcome.Synced, await Sync());

        var file = LinkedFile();
        Assert.Equal("Hackathon", file.Title);
        Assert.Equal(_f.Now, file.Drive!.LastSyncedAt);
    }

    [Fact]
    public async Task Sync_DuplicateAndUnsafeSubfolderNames_BecomeDistinctGroups()
    {
        _drive.SetChildren("root", Folder("n1", "Notes"), Folder("n2", "Notes"), Folder("q", "Q1/Q2: notes?"));
        _drive.SetChildren("n1", Doc("a", "First", T0));
        _drive.SetChildren("n2", Doc("b", "Second", T0));

        Assert.Equal(DriveSyncOutcome.Synced, await Sync());

        var gs = _f.Groups.GetForFile(_fileId);
        Assert.Equal(3, gs.Count);
        Assert.Equal(["n1", "n2", "q"], gs.Select(g => g.DriveFolderId).Order());
        Assert.Equal(3, gs.Select(g => g.FolderSegment).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains(gs, g => g.Title == "Q1/Q2: notes?");
        Assert.Equal(2, gs.Count(g => g.Title == "Notes"));
        Assert.All(gs, g => Assert.True(Directory.Exists(AbsoluteFolder(g))));
        Assert.Equal(gs.Single(g => g.DriveFolderId == "n1").Id, ByDriveId("a").GroupId);
        Assert.Equal(gs.Single(g => g.DriveFolderId == "n2").Id, ByDriveId("b").GroupId);
    }

    [Fact]
    public async Task Reconcile_AfterSync_MovesNothing()
    {
        _drive.SetChildren("root", Doc("d1", "Track Ideas", T0), Pdf("p1", "Poster"), Folder("sub", "Research"));
        _drive.SetChildren("sub", Doc("d2", "Budget", T0));
        await Sync();
        var before = _f.Resources.GetForFile(_fileId).Select(r => (r.Id, r.StoredPath, r.GroupId)).ToList();

        Assert.Equal(0, _f.Reconciler().Reconcile());

        Assert.Equal(before, _f.Resources.GetForFile(_fileId).Select(r => (r.Id, r.StoredPath, r.GroupId)));
    }
}
