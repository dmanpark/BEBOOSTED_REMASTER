using BeBoosted.Application.Ai;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Ai;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure.Ai;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Projects;

/// <summary>
/// <see cref="ProjectService.MoveFile"/> over a real database and a real resources
/// directory: one test per row of the spec's interruption table, plus a name collision at
/// the target, a File with grouped and loose documents and an empty group, and AI provenance
/// that still resolves. The move is <see cref="ProjectService.RenameFile"/> with a different
/// parent, so it is held to the same two invariants the reconciler keeps: the File row names
/// where its documents should be, and each resource row names where its bytes are.
/// </summary>
public sealed class ProjectServiceMoveFileTests : IDisposable
{
    private readonly ResourceGroupFixture _f = new();

    // This class's own source project and File, made through the service, so every name
    // in these tests is fictional. The fixture's own project stays untouched in the store.
    private readonly Project _project;

    private readonly ProjectFile _file;

    public ProjectServiceMoveFileTests()
    {
        var service = _f.CreateService();
        _project = service.CreateProject("Harbor Lab");
        _file = service.CreateFile(_project.Id, "Field Recordings", null);
    }

    public void Dispose() => _f.Dispose();

    /// <summary>A real import into this class's File: bytes under its folder, a row recording them.</summary>
    private Resource Document(string name = "source.txt", string content = "sentinel")
        => _f.CreateService().ImportFile(_file.Id, ResourceKind.Document, _f.SourceFile(name, content));

    private ResourceGroup Group(string title) => _f.CreateService().CreateGroup(_file.Id, title);

    /// <summary>Files a document into a group through the service, which also reconciles its bytes.</summary>
    private void Assign(ResourceId id, ResourceGroupId groupId) => _f.CreateService().MoveResourceToGroup(id, groupId);

    /// <summary>
    /// Delegates everything and records each call. <see cref="Locked"/> stands in for a
    /// document another program holds open: <see cref="LocalResourceStorage.MoveInto"/>
    /// answers an <see cref="IOException"/> with null, and so does this, on every platform.
    /// <see cref="FailReservationOf"/> is a deterministic wall on one folder name, the shape
    /// that makes the startup backfill skip a row and defer the sweep.
    /// </summary>
    private sealed class RecordingStorage(IResourceStorage inner) : IResourceStorage
    {
        public List<string> Calls { get; } = [];

        public HashSet<string> Locked { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? FailReservationOf { get; set; }

        public string Store(
            string relativeFolder, string preferredFileName, string sourcePath,
            IReadOnlySet<string> claimedFolders)
        {
            Calls.Add($"Store {relativeFolder}");
            return inner.Store(relativeFolder, preferredFileName, sourcePath, claimedFolders);
        }

        public string? MoveInto(
            string currentStoredPath, string relativeFolder, string preferredFileName,
            IReadOnlySet<string> claimedFolders)
        {
            Calls.Add($"MoveInto {currentStoredPath}");
            return Locked.Contains(currentStoredPath)
                ? null
                : inner.MoveInto(currentStoredPath, relativeFolder, preferredFileName, claimedFolders);
        }

        public string ReserveFolderSegment(
            string relativeParent, string preferredSegment, IReadOnlySet<string> claimed, string? ownedSegment = null)
        {
            Calls.Add($"Reserve {relativeParent} {preferredSegment}");
            return string.Equals(preferredSegment, FailReservationOf, StringComparison.Ordinal)
                ? throw new IOException("the filesystem refused this name")
                : inner.ReserveFolderSegment(relativeParent, preferredSegment, claimed, ownedSegment);
        }

        public string ResolvePath(string storedPath)
        {
            Calls.Add($"ResolvePath {storedPath}");
            return inner.ResolvePath(storedPath);
        }

        public bool Exists(string storedPath)
        {
            Calls.Add($"Exists {storedPath}");
            return inner.Exists(storedPath);
        }

        public void Delete(string storedPath)
        {
            Calls.Add($"Delete {storedPath}");
            inner.Delete(storedPath);
        }
    }

    /// <summary>
    /// Delegates everything. <see cref="FaultReads"/> makes the reconciler's opening read of
    /// every recorded path throw, so the whole reconcile throws, as a process dying mid-step
    /// would leave it. <see cref="FailUpdateOf"/> rejects one resource's row update after its
    /// bytes have already moved: the crash between a byte move and its record.
    /// </summary>
    private sealed class SabotagedResources(IResourceRepository inner) : IResourceRepository
    {
        public bool FaultReads { get; set; }

        public ResourceId? FailUpdateOf { get; set; }

        public void Add(Resource resource) => inner.Add(resource);

        public void Update(Resource resource)
        {
            if (resource.Id == FailUpdateOf)
            {
                throw new InvalidOperationException("the process stopped before the record");
            }

            inner.Update(resource);
        }

        public void Delete(ResourceId id) => inner.Delete(id);

        public Resource? GetById(ResourceId id) => inner.GetById(id);

        public IReadOnlyList<Resource> GetForFile(ProjectFileId fileId)
            => FaultReads
                ? throw new InvalidOperationException("the process stopped mid-reconcile")
                : inner.GetForFile(fileId);

        public int CountForFile(ProjectFileId fileId) => inner.CountForFile(fileId);

        public void SetIndexText(ResourceId id, string text) => inner.SetIndexText(id, text);

        public IReadOnlyList<Resource> SearchInProject(ProjectId projectId, string query)
            => inner.SearchInProject(projectId, query);
    }

    /// <summary>
    /// The real service, as <see cref="ResourceGroupFixture.CreateService"/> builds it, except
    /// that the reconciler's resource repository can be sabotaged on its own. The service's
    /// own reads and writes stay on the real repository, so a sabotaged reconcile cannot
    /// also hide the row the move committed.
    /// </summary>
    private ProjectService Service(
        IResourceStorage? storage = null,
        IResourceRepository? reconcilerResources = null,
        IProjectMutations? mutations = null,
        IProvenanceInvalidator? invalidator = null,
        IResourceRepository? serviceResources = null)
    {
        var bytes = storage ?? _f.Storage;
        return new ProjectService(_f.Projects, _f.Files, serviceResources ?? _f.Resources, bytes,
            mutations ?? _f.Mutations,
            new SimpleLocalIndexer(_f.Resources, bytes, _f),
            new SqliteTaskRepository(_f.Database.Factory),
            new SqliteCalendarBlockRepository(_f.Database.Factory),
            new SqliteOccurrenceCompletionRepository(_f.Database.Factory),
            new SqliteOccurrenceExceptionRepository(_f.Database.Factory), _f, _f.Groups,
            new SqliteAreaRepository(_f.Database.Factory), new SqliteProjectSectionRepository(_f.Database.Factory),
            invalidator,
            new ResourceLayoutReconciler(
                _f.Projects, _f.Files, reconcilerResources ?? _f.Resources, bytes, _f, _f.Groups),
            dataPaths: _f);
    }

    /// <summary>The real launch pass: backfill, then the sweep only if nothing was skipped.</summary>
    private ResourceLayoutStartupResult RunStartup(IResourceStorage? storage = null)
    {
        var bytes = storage ?? _f.Storage;
        return new ResourceLayoutStartup(
            new FolderIdentityBackfill(_f.Projects, _f.Files, bytes, _f),
            _f.Reconciler(bytes)).Run();
    }

    private Project Target(string name = "Lantern Works") => _f.CreateService().CreateProject(name);

    private Resource Row(ResourceId id) => _f.Resources.GetById(id)!;

    private string Read(Resource resource) => File.ReadAllText(_f.Storage.ResolvePath(resource.StoredPath!));

    /// <summary>Every path under the resources root, so a refusal can be shown to have created nothing.</summary>
    private List<string> Disk()
        => [.. Directory.EnumerateFileSystemEntries(_f.ResourcesDirectory, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(_f.ResourcesDirectory, path))
            .Order(StringComparer.Ordinal)];

    private static string Under(params string[] parts) => Path.Combine(parts);

    // ---- The ordinary move ----

    [Fact]
    public void AFileWithGroupedAndLooseDocumentsAndAnEmptyGroup_LandsWholeUnderTheTarget()
    {
        var notes = Group("Notes");
        var drafts = Group("Drafts");
        var filed = Document("buoy-readings.txt", "filed");
        var loose = Document("tide-table.txt", "loose");
        Assign(filed.Id, notes.Id);
        _f.Reconciler().Reconcile();
        Assert.Equal(Under("Harbor Lab", "Field Recordings", "Notes", "buoy-readings.txt"), Row(filed.Id).StoredPath);
        var target = Target();

        var waiting = Service().MoveFile(_file.Id, target.Id).Waiting;

        Assert.Equal(0, waiting);
        var moved = _f.Files.GetById(_file.Id)!;
        Assert.Equal(target.Id, moved.ProjectId);
        Assert.Equal("Field Recordings", moved.FolderSegment);
        Assert.Empty(_f.Files.GetForProject(_project.Id));
        Assert.Equal(Under("Lantern Works", "Field Recordings", "Notes", "buoy-readings.txt"), Row(filed.Id).StoredPath);
        Assert.Equal(Under("Lantern Works", "Field Recordings", "tide-table.txt"), Row(loose.Id).StoredPath);
        Assert.Equal("filed", Read(Row(filed.Id)));
        Assert.Equal("loose", Read(Row(loose.Id)));

        // Group rows don't change: a group's segment is relative to its File's folder.
        Assert.Equal(notes.FolderSegment, _f.Groups.GetById(notes.Id)!.FolderSegment);
        Assert.Equal(drafts.FolderSegment, _f.Groups.GetById(drafts.Id)!.FolderSegment);
        Assert.Equal(notes.Id, Row(filed.Id).GroupId);

        // The empty group's directory doesn't exist under the new folder until a member
        // arrives: the same accepted state as after a File rename.
        Assert.False(Directory.Exists(Path.Combine(_f.ResourcesDirectory, "Lantern Works", "Field Recordings", "Drafts")));

        // The emptied source folder is left where it is, as RenameFile leaves its old one.
        Assert.True(Directory.Exists(Path.Combine(_f.ResourcesDirectory, "Harbor Lab", "Field Recordings")));
    }

    [Fact]
    public void AFileNamedLikeOneInTheTarget_LandsInANumberedFolder()
    {
        var service = Service();
        var target = Target();
        var resident = service.CreateFile(target.Id, "Photos", null);
        var mover = service.CreateFile(_project.Id, "Photos", null);
        var poster = service.ImportFile(mover.Id, ResourceKind.Document, _f.SourceFile("poster.pdf", "mover's"));
        var kept = service.ImportFile(resident.Id, ResourceKind.Document, _f.SourceFile("poster.pdf", "resident's"));

        var waiting = service.MoveFile(mover.Id, target.Id).Waiting;

        Assert.Equal(0, waiting);
        Assert.Equal("Photos (2)", _f.Files.GetById(mover.Id)!.FolderSegment);
        Assert.Equal("Photos", _f.Files.GetById(resident.Id)!.FolderSegment);
        Assert.Equal(Under("Lantern Works", "Photos (2)", "poster.pdf"), Row(poster.Id).StoredPath);
        Assert.Equal(Under("Lantern Works", "Photos", "poster.pdf"), Row(kept.Id).StoredPath);
        Assert.Equal("mover's", Read(Row(poster.Id)));
        Assert.Equal("resident's", Read(Row(kept.Id)));
    }

    [Fact]
    public void ProvenanceCitingAMovedDocument_StillResolves_AndIsNotFlagged()
    {
        var cited = Document("sonar-notes.txt", "cited text");
        var provenance = new SqliteAiProvenanceRepository(_f.Database.Factory);
        var record = AiProvenance.Create(AiOperationKind.ProjectAnswer, [cited.Id], _f.Now);
        provenance.Add(record);
        var invalidator = new RecordingGroupInvalidator();
        var target = Target();

        Service(invalidator: invalidator).MoveFile(_file.Id, target.Id);

        Assert.Empty(invalidator.Calls);
        var stored = provenance.GetById(record.Id)!;
        Assert.False(stored.NeedsReview);
        var source = Assert.Single(stored.SourceResourceIds);
        Assert.Equal(cited.Id, source);
        var resolved = Row(source);
        Assert.Equal(Under("Lantern Works", "Field Recordings", "sonar-notes.txt"), resolved.StoredPath);
        Assert.Equal("cited text", Read(resolved));
        Assert.Equal([record.Id], provenance.GetBySourceResource(cited.Id).Select(p => p.Id));
    }

    // ---- Row 1: refused at step 1, nothing written ----

    private void AssertRefusedWithNothingWritten(ProjectFileId fileId, ProjectId targetId, string message)
    {
        var storage = new RecordingStorage(_f.Storage);
        var rows = DatabaseDump.Of(_f.Database.Factory);
        var disk = Disk();

        var refusal = Assert.Throws<DomainException>(() => Service(storage).MoveFile(fileId, targetId));

        Assert.Equal(message, refusal.Message);
        Assert.Equal(rows, DatabaseDump.Of(_f.Database.Factory));
        Assert.Equal(disk, Disk());
        Assert.Empty(storage.Calls);
    }

    [Fact]
    public void AnUnclaimedFile_IsRefused_AndNothingIsWritten()
    {
        var unclaimed = ProjectFile.Create(_project.Id, "Kite Sketches", null, _f.Now);
        _f.Files.Add(unclaimed);
        var target = Target();

        AssertRefusedWithNothingWritten(unclaimed.Id, target.Id,
            "This project's folder isn't set up yet. Restart BeBoosted, then try again.");
    }

    [Fact]
    public void AFileInAnUnclaimedProject_IsRefused_AndNothingIsWritten()
    {
        var source = Project.Create("Copper Hollow", "#5B8DEF", _f.Now);
        _f.Projects.Add(source);
        var file = ProjectFile.Create(source.Id, "Signal Logs", null, _f.Now);
        file.RelocateTo("Signal Logs", _f.Now);
        _f.Files.Add(file);
        var target = Target();

        AssertRefusedWithNothingWritten(file.Id, target.Id,
            "This project's folder isn't set up yet. Restart BeBoosted, then try again.");
    }

    [Fact]
    public void AnUnclaimedTarget_IsRefused_AndNothingIsWritten()
    {
        Document();
        var target = Project.Create("Glass Orchard", "#5B8DEF", _f.Now);
        _f.Projects.Add(target);

        AssertRefusedWithNothingWritten(_file.Id, target.Id,
            "This project's folder isn't set up yet. Restart BeBoosted, then try again.");
    }

    [Fact]
    public void MovingAFileIntoItsOwnProject_IsRefused_AndNothingIsWritten()
    {
        Document();

        AssertRefusedWithNothingWritten(_file.Id, _project.Id,
            "That File is already in Harbor Lab.");
    }

    [Fact]
    public void ADoneTarget_IsRefused_AndNothingIsWritten()
    {
        Document();
        var target = Target();
        _f.CreateService().SetProjectStatus(target.Id, ProjectStatus.Done);

        AssertRefusedWithNothingWritten(_file.Id, target.Id,
            "Lantern Works is marked Done. Set it to Active or Paused first.");
    }

    [Fact]
    public void AFileHoldingAWritingSectionsNote_IsRefused_BeforeAnyFolderIsReserved_AndNothingIsWritten()
    {
        Document();
        var service = _f.CreateService();
        var first = service.CreateWritingSection(_project.Id, "Ship log");
        service.CreateWritingSection(_project.Id, "Harbor diary");
        var named = Row(Assert.NotNull(first.NoteResourceId));
        Assert.Equal(_file.Id, named.FileId);
        named.SetCustomTitle("Captain's draft", _f.Now);
        _f.Resources.Update(named);
        var target = Target();

        // The first section in display order names the refusal; the reservation never ran.
        AssertRefusedWithNothingWritten(_file.Id, target.Id,
            "'Captain's draft' is the note for the 'Ship log' section, so it can't move to another project.");
        Assert.Equal(_project.Id, _f.Files.GetById(_file.Id)?.ProjectId);
        Assert.False(Directory.Exists(Path.Combine(_f.ResourcesDirectory, "Lantern Works", "Field Recordings")));
    }

    // ---- Row 2: crash before step 3 commits ----

    [Fact]
    public void ACrashBeforeTheRowCommits_LeavesOnlyAnEmptyUnclaimedFolderUnderTheTarget()
    {
        var document = Document("buoy-readings.txt", "kept");
        var target = Target();
        var before = DatabaseDump.Of(_f.Database.Factory);

        Assert.Throws<InvalidOperationException>(() =>
            Service(mutations: new FailAfterMutation(_f.Database.Factory)).MoveFile(_file.Id, target.Id));

        // Nothing committed: the File and its document are exactly where they were.
        Assert.Equal(before, DatabaseDump.Of(_f.Database.Factory));
        Assert.Equal(_project.Id, _f.Files.GetById(_file.Id)!.ProjectId);
        Assert.Equal("kept", Read(Row(document.Id)));
        Assert.Equal(Under("Harbor Lab", "Field Recordings", "buoy-readings.txt"), Row(document.Id).StoredPath);

        // The reservation's empty folder stays under the target, claimed by no row.
        var reserved = Path.Combine(_f.ResourcesDirectory, "Lantern Works", "Field Recordings");
        Assert.True(Directory.Exists(reserved));
        Assert.Empty(Directory.EnumerateFileSystemEntries(reserved));
        Assert.Empty(_f.Files.GetForProject(target.Id));

        // Harmless: a retry reserves past it and the move completes.
        Assert.Equal(0, Service().MoveFile(_file.Id, target.Id).Waiting);
        Assert.Equal(Under("Lantern Works", "Field Recordings (2)", "buoy-readings.txt"), Row(document.Id).StoredPath);
        Assert.Equal("kept", Read(Row(document.Id)));
    }

    // ---- Row 3: crash after step 3, before or during step 4 ----

    [Fact]
    public void ACrashAfterTheRowCommits_ConvergesOnTheNextStartup()
    {
        var first = Document("buoy-readings.txt", "one");
        var second = Document("depths.txt", "two");
        var target = Target();
        var dying = new SabotagedResources(_f.Resources) { FaultReads = true };

        // The reconcile throws; the move had already committed, so it still succeeds and
        // reports both documents as waiting.
        var waiting = Service(reconcilerResources: dying).MoveFile(_file.Id, target.Id).Waiting;

        Assert.Equal(2, waiting);
        Assert.Equal(target.Id, _f.Files.GetById(_file.Id)!.ProjectId);
        Assert.Equal(Under("Harbor Lab", "Field Recordings", "buoy-readings.txt"), Row(first.Id).StoredPath);
        Assert.Equal("one", Read(Row(first.Id)));
        Assert.Equal("two", Read(Row(second.Id)));

        var launch = RunStartup();

        Assert.False(launch.ReconcileDeferred);
        Assert.Equal(Under("Lantern Works", "Field Recordings", "buoy-readings.txt"), Row(first.Id).StoredPath);
        Assert.Equal(Under("Lantern Works", "Field Recordings", "depths.txt"), Row(second.Id).StoredPath);
        Assert.Equal("one", Read(Row(first.Id)));
        Assert.Equal("two", Read(Row(second.Id)));
    }

    // ---- Row 4: crash between one document's byte move and its row update ----

    [Fact]
    public void AByteMoveWhoseRecordWasLost_IsAdoptedNextLaunch_NeverIntoASlotAnotherResourceRecords()
    {
        // Two documents share a name, so they compete for one slot under the new folder:
        // whichever goes first records the bare name, and the other must never adopt it.
        var recorded = Document("scan.pdf", "recorded");
        var orphan = Document("scan.pdf", "orphan");
        var target = Target();
        var crashing = new SabotagedResources(_f.Resources) { FailUpdateOf = orphan.Id };

        var waiting = Service(reconcilerResources: crashing).MoveFile(_file.Id, target.Id).Waiting;

        // Bytes at the new path, row at the old one, which no longer holds anything.
        Assert.Equal(1, waiting);
        var stale = Row(orphan.Id);
        Assert.Equal(orphan.StoredPath, stale.StoredPath);
        Assert.False(_f.Storage.Exists(stale.StoredPath!));
        Assert.StartsWith(Under("Lantern Works", "Field Recordings") + Path.DirectorySeparatorChar, Row(recorded.Id).StoredPath);

        RunStartup();

        var adopted = Row(orphan.Id);
        var sibling = Row(recorded.Id);
        Assert.NotEqual(sibling.StoredPath, adopted.StoredPath);
        Assert.StartsWith(Under("Lantern Works", "Field Recordings") + Path.DirectorySeparatorChar, adopted.StoredPath);
        Assert.Equal("orphan", Read(adopted));
        Assert.Equal("recorded", Read(sibling));
    }

    // ---- Row 5: a document is open in another app ----

    [Fact]
    public void ALockedDocument_StaysOpenableAtItsOldPath_IsCounted_AndMovesOnALaterLaunch()
    {
        var locked = Document("harbor-chart.docx", "in use");
        var free = Document("route.txt", "free");
        var target = Target();
        var storage = new RecordingStorage(_f.Storage);
        storage.Locked.Add(locked.StoredPath!);

        var waiting = Service(storage).MoveFile(_file.Id, target.Id).Waiting;

        Assert.Equal(1, waiting);
        Assert.Equal(Under("Harbor Lab", "Field Recordings", "harbor-chart.docx"), Row(locked.Id).StoredPath);
        Assert.True(_f.Storage.Exists(Row(locked.Id).StoredPath!));
        Assert.Equal("in use", Read(Row(locked.Id)));
        Assert.Equal(Under("Lantern Works", "Field Recordings", "route.txt"), Row(free.Id).StoredPath);

        // Still locked at the next launch: retried, and still openable where it is.
        RunStartup(storage);
        Assert.Equal(Under("Harbor Lab", "Field Recordings", "harbor-chart.docx"), Row(locked.Id).StoredPath);
        Assert.Equal("in use", Read(Row(locked.Id)));

        storage.Locked.Clear();
        RunStartup(storage);
        Assert.Equal(Under("Lantern Works", "Field Recordings", "harbor-chart.docx"), Row(locked.Id).StoredPath);
        Assert.Equal("in use", Read(Row(locked.Id)));
    }

    // ---- Row 6: the startup sweep is deferred ----

    [Fact]
    public void ADeferredStartupSweep_LeavesWaitingDocumentsInPlace_UntilALaterRenameInTheTarget()
    {
        var waitingDocument = Document("harbor-chart.docx", "in use");
        var target = Target();
        var storage = new RecordingStorage(_f.Storage);
        storage.Locked.Add(waitingDocument.StoredPath!);
        Assert.Equal(1, Service(storage).MoveFile(_file.Id, target.Id).Waiting);
        storage.Locked.Clear();

        // A legacy Project the backfill can't claim holds the whole sweep back.
        var legacy = Project.Create("Tidepool Survey", "#5B8DEF", _f.Now);
        _f.Projects.Add(legacy);
        storage.FailReservationOf = "Tidepool Survey";

        var launch = RunStartup(storage);

        Assert.True(launch.ReconcileDeferred);
        Assert.Equal(Under("Harbor Lab", "Field Recordings", "harbor-chart.docx"), Row(waitingDocument.Id).StoredPath);
        Assert.Equal("in use", Read(Row(waitingDocument.Id)));

        // A later rename in the target reconciles it and catches the document.
        Service(storage).RenameFile(_file.Id, "Field Recordings");
        Assert.Equal(Under("Lantern Works", "Field Recordings", "harbor-chart.docx"), Row(waitingDocument.Id).StoredPath);
        Assert.Equal("in use", Read(Row(waitingDocument.Id)));
    }

    // ---- Step 5's fallback ----

    /// <summary>
    /// The count is read after the commit. If that read faults, the move has still happened,
    /// so MoveFile returns normally and reports nothing waiting rather than an error; a
    /// waiting document stays recorded where it is and converges later either way.
    /// </summary>
    [Fact]
    public void AFailedReadOfTheWaitingCount_StillReportsTheMove_AsNothingWaiting()
    {
        var locked = Document("harbor-chart.docx", "in use");
        var target = Target();
        var storage = new RecordingStorage(_f.Storage);
        storage.Locked.Add(locked.StoredPath!);
        var unreadable = new SabotagedResources(_f.Resources) { FaultReads = true };

        var waiting = Service(storage, serviceResources: unreadable).MoveFile(_file.Id, target.Id).Waiting;

        Assert.Equal(0, waiting);
        Assert.Equal(target.Id, _f.Files.GetById(_file.Id)!.ProjectId);
        Assert.Equal(Under("Harbor Lab", "Field Recordings", "harbor-chart.docx"), Row(locked.Id).StoredPath);
        Assert.Equal("in use", Read(Row(locked.Id)));
    }

    // ---- Row 7: a linked File ----

    [Fact]
    public void ALinkedFile_MovesItsRowWithNoByteOperations()
    {
        var linked = _f.CreateService().CreateLinkedFile(
            _project.Id, "Mirror Archive", LinkedSourceKind.Drive, "drive-folder-fictional");
        var target = Target();
        var storage = new RecordingStorage(_f.Storage);

        var waiting = Service(storage).MoveFile(linked.Id, target.Id).Waiting;

        Assert.Equal(0, waiting);
        var moved = _f.Files.GetById(linked.Id)!;
        Assert.Equal(target.Id, moved.ProjectId);
        Assert.Equal("Mirror Archive", moved.FolderSegment);
        Assert.Equal(LinkedSourceKind.Drive, moved.LinkKind);

        // The one storage call is step 2's folder reservation, which every File holds,
        // linked or not. Nothing reads, moves, stores or deletes a byte.
        Assert.Equal(["Reserve Lantern Works Mirror Archive"], storage.Calls);
    }

    // ---- Attachments (Slice D): the commit detaches what would cross projects ----

    [Fact]
    public void MovingAFile_DetachesItsCardsFromItemsInTheSourceProject_AndCountsEachCardOnce()
    {
        var rig = new AttachmentRig(_f);
        var chart = _f.CreateService().AddNote(_file.Id, "Harbor chart", "Soundings.");
        var log = _f.CreateService().AddNote(_file.Id, "Tide log", "High water at dawn.");
        _f.CreateService().AddNote(_file.Id, "Loose sketch", "Unattached.");
        var otherFile = _f.CreateService().CreateFile(_project.Id, "Instruments", null);
        var staying = _f.CreateService().AddNote(otherFile.Id, "Hydrophone manual", "Stays.");
        var buoy = rig.Item(_project, "Buoy array");
        var pier = rig.Item(_project, "Pier survey");
        rig.Attach(buoy, chart);
        rig.Attach(pier, chart);
        rig.Attach(pier, log);
        rig.Attach(pier, staying);
        var target = Target();

        var result = Service().MoveFile(_file.Id, target.Id);

        // Two cards lost their items (the chart two rows, counted once); the card in a File that
        // stays behind keeps its attachment.
        Assert.Equal(new FileMoveResult(0, 2), result);
        Assert.Empty(rig.AttachedTo(buoy));
        Assert.Equal([staying.Id], rig.AttachedTo(pier));
    }
}
