using BeBoosted.Application.Projects;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Projects;

/// <summary>
/// <see cref="ProjectService.MoveResources"/> over a real database and a real resources
/// directory. A card move is <see cref="ProjectService.MoveResourceToGroup"/> with a wider
/// target, and it keeps the File move's two invariants one card at a time: the row's File and
/// group name where its document should be, and its stored path names where the bytes are. So
/// every interruption case of the File move is here again per card, plus the batch refusals
/// (nothing written, the first refused card named), the cheap note and link case, pins, and
/// filing into a group of the target File.
/// </summary>
public sealed class ProjectServiceMoveResourcesTests : IDisposable
{
    private readonly ResourceGroupFixture _f = new();

    // Fictional names only. The fixture's own project stays untouched in the store.
    private readonly Project _project;

    private readonly ProjectFile _file;

    private readonly Project _target;

    private readonly ProjectFile _targetFile;

    public ProjectServiceMoveResourcesTests()
    {
        var service = _f.CreateService();
        _project = service.CreateProject("Harbor Lab");
        _file = service.CreateFile(_project.Id, "Field Recordings", null);
        _target = service.CreateProject("Lantern Works");
        _targetFile = service.CreateFile(_target.Id, "Survey Notes", null);
    }

    public void Dispose() => _f.Dispose();

    private Resource Document(string name = "source.txt", string content = "sentinel", ProjectFile? file = null)
        => _f.CreateService().ImportFile((file ?? _file).Id, ResourceKind.Document, _f.SourceFile(name, content));

    private Resource Note(string title = "Tide observations", ProjectFile? file = null)
        => _f.CreateService().AddNote((file ?? _file).Id, title, "High water at dawn.");

    private Resource Link(string title = "Buoy map")
        => _f.CreateService().AddLink(_file.Id, title, "https://example.org/buoys");

    /// <summary>A card mirrored from Drive, in a Drive-linked File of the source project.</summary>
    private Resource DriveCard(string title)
    {
        var linked = _f.CreateService().CreateLinkedFile(
            _project.Id, "Mirror Archive", LinkedSourceKind.Drive, "drive-folder-fictional");
        var card = Resource.CreateFromDrive(linked.Id, title, "https://drive.example/tide",
            new DriveItem("drive-fictional", "application/pdf", _f.Now, "Tide.pdf"), null, _f.Now);
        _f.Resources.Add(card);
        return card;
    }

    /// <summary>A card mirrored from a local folder, in a folder-linked File of the source project.</summary>
    private Resource FolderCard(string title)
    {
        var root = Path.Combine(Path.GetTempPath(), "beboosted-fictional-" + Guid.NewGuid().ToString("N"));
        var linked = ProjectFile.CreateFolderLinked(_project.Id, title + " folder", root, _f.Now);
        linked.RelocateTo("Folder Mirror", _f.Now);
        _f.Files.Add(linked);
        var card = Resource.CreateFromFolder(linked.Id, title, Path.Combine(root, "log.txt"),
            new FolderItem("log.txt", _f.Now), null, _f.Now);
        _f.Resources.Add(card);
        return card;
    }

    private ResourceGroup TargetGroup(string title) => _f.CreateService().CreateGroup(_targetFile.Id, title);

    /// <summary>
    /// Delegates everything and records each call. <see cref="Locked"/> stands in for a
    /// document another program holds open (<see cref="LocalResourceStorage.MoveInto"/> answers
    /// an <see cref="IOException"/> with null, and so does this). <see cref="FailReservationOf"/>
    /// walls off one folder name, the shape that makes the startup backfill defer the sweep.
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
    /// Delegates everything. <see cref="FaultReads"/> makes every File read throw, so a
    /// reconcile dies at its first step, as a process stopping would leave it.
    /// <see cref="FailUpdateOf"/> rejects one resource's row update after its bytes moved:
    /// the crash between a byte move and its record.
    /// </summary>
    private sealed class SabotagedResources(IResourceRepository inner) : IResourceRepository
    {
        public bool FaultReads { get; set; }

        public bool FaultSingleReads { get; set; }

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

        public Resource? GetById(ResourceId id)
            => FaultSingleReads ? throw new InvalidOperationException("the read failed") : inner.GetById(id);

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
    /// The real service, except that the reconciler's resource repository can be sabotaged on
    /// its own, so a sabotaged reconcile cannot also hide the rows the move committed.
    /// </summary>
    private ProjectService Service(
        IResourceStorage? storage = null,
        IResourceRepository? reconcilerResources = null,
        IProjectMutations? mutations = null,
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
            new SqliteAreaRepository(_f.Database.Factory), new SqliteProjectSectionRepository(_f.Database.Factory), null,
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

    private Resource Row(ResourceId id) => _f.Resources.GetById(id)!;

    private string Read(Resource resource) => File.ReadAllText(_f.Storage.ResolvePath(resource.StoredPath!));

    private List<string> Disk()
        => [.. Directory.EnumerateFileSystemEntries(_f.ResourcesDirectory, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(_f.ResourcesDirectory, path))
            .Order(StringComparer.Ordinal)];

    private static string Under(params string[] parts) => Path.Combine(parts);

    // ---- The ordinary move ----

    [Fact]
    public void NotesAndLinks_MoveToAnotherProjectsFile_WithNoStorageCalls()
    {
        var note = Note();
        var link = Link();
        var storage = new RecordingStorage(_f.Storage);

        var result = Service(storage).MoveResources([note.Id, link.Id], _targetFile.Id, null);

        Assert.Equal(new CardMoveResult(2, 0), result);
        Assert.Equal(_targetFile.Id, Row(note.Id).FileId);
        Assert.Equal(_targetFile.Id, Row(link.Id).FileId);
        Assert.Equal("High water at dawn.", Row(note.Id).Content);
        Assert.Equal("https://example.org/buoys", Row(link.Id).Url);
        Assert.Empty(_f.Resources.GetForFile(_file.Id));

        // No bytes, so the row update is the whole move: nothing reads, moves, stores or
        // deletes a byte.
        Assert.Empty(storage.Calls);
    }

    [Fact]
    public void Documents_MoveIntoTheTargetFilesFolder_WithTheirIdsAndBytes()
    {
        var first = Document("buoy-readings.txt", "one");
        var second = Document("depths.txt", "two");

        var result = Service().MoveResources([first.Id, second.Id], _targetFile.Id, null);

        Assert.Equal(new CardMoveResult(2, 0), result);
        Assert.Equal(_targetFile.Id, Row(first.Id).FileId);
        Assert.Equal(Under("Lantern Works", "Survey Notes", "buoy-readings.txt"), Row(first.Id).StoredPath);
        Assert.Equal(Under("Lantern Works", "Survey Notes", "depths.txt"), Row(second.Id).StoredPath);
        Assert.Equal("one", Read(Row(first.Id)));
        Assert.Equal("two", Read(Row(second.Id)));
    }

    [Fact]
    public void MovingIntoAGroupOfTheTargetFile_FilesThemThere()
    {
        var group = TargetGroup("Soundings");
        var document = Document("depths.txt", "filed");
        var note = Note();

        var result = Service().MoveResources([document.Id, note.Id], _targetFile.Id, group.Id);

        Assert.Equal(new CardMoveResult(2, 0), result);
        Assert.Equal(group.Id, Row(document.Id).GroupId);
        Assert.Equal(group.Id, Row(note.Id).GroupId);
        Assert.Equal(Under("Lantern Works", "Survey Notes", "Soundings", "depths.txt"), Row(document.Id).StoredPath);
        Assert.Equal("filed", Read(Row(document.Id)));
    }

    [Fact]
    public void AGroupedCardMovedLooseIntoAnotherFile_LeavesItsOldGroup()
    {
        var group = _f.CreateService().CreateGroup(_file.Id, "Drafts");
        var document = Document("sketch.txt", "grouped");
        _f.CreateService().MoveResourceToGroup(document.Id, group.Id);
        Assert.Equal(Under("Harbor Lab", "Field Recordings", "Drafts", "sketch.txt"), Row(document.Id).StoredPath);

        Service().MoveResources([document.Id], _targetFile.Id, null);

        Assert.Null(Row(document.Id).GroupId);
        Assert.Equal(Under("Lantern Works", "Survey Notes", "sketch.txt"), Row(document.Id).StoredPath);
        Assert.Equal("grouped", Read(Row(document.Id)));
    }

    [Fact]
    public void PinsAndCustomTitles_MoveWithTheCard_AndTheTargetBoardShowsItPinned()
    {
        var note = Note("Pinned tide note");
        _f.CreateService().PinResource(note.Id);
        var named = Row(note.Id);
        named.SetCustomTitle("Morning tides", _f.Now);
        _f.Resources.Update(named);
        var pinnedAt = Row(note.Id).PinnedAt;
        Assert.NotNull(pinnedAt);

        Service().MoveResources([note.Id], _targetFile.Id, null);

        var moved = Row(note.Id);
        Assert.Equal(note.Id, moved.Id);
        Assert.Equal(pinnedAt, moved.PinnedAt);
        Assert.Equal("Morning tides", moved.CustomTitle);
        var board = _f.CreateService().GetBoard(_target.Id, null, null);
        var card = Assert.Single(board.Pinned);
        Assert.Equal(note.Id, card.Id);
        Assert.Equal("Morning tides", card.Title);
        Assert.Empty(_f.CreateService().GetBoard(_project.Id, null, null).Pinned);
    }

    [Fact]
    public void MovingBetweenFilesOfADoneProject_IsAllowed_BecauseTheTargetProjectIsTheCardsOwn()
    {
        var other = _f.CreateService().CreateFile(_project.Id, "Archive", null);
        var document = Document("route.txt", "kept");
        _f.CreateService().SetProjectStatus(_project.Id, ProjectStatus.Done);

        var result = Service().MoveResources([document.Id], other.Id, null);

        Assert.Equal(new CardMoveResult(1, 0), result);
        Assert.Equal(Under("Harbor Lab", "Archive", "route.txt"), Row(document.Id).StoredPath);
    }

    // ---- Refused, whole batch, before writing ----

    private void AssertRefusedWithNothingWritten(
        IReadOnlyCollection<ResourceId> ids, ProjectFileId targetFileId, ResourceGroupId? groupId, string message)
    {
        var storage = new RecordingStorage(_f.Storage);
        var rows = DatabaseDump.Of(_f.Database.Factory);
        var disk = Disk();

        var refusal = Assert.Throws<DomainException>(() => Service(storage).MoveResources(ids, targetFileId, groupId));

        Assert.Equal(message, refusal.Message);
        Assert.Equal(rows, DatabaseDump.Of(_f.Database.Factory));
        Assert.Equal(disk, Disk());
        Assert.Empty(storage.Calls);
    }

    [Fact]
    public void AMixedBatchWithOneLinkedCard_WritesNothing_AndNamesThatCard()
    {
        var note = Note();
        var document = Document("buoy-readings.txt", "stays");
        var synced = DriveCard("Tide Chart");
        var alsoSynced = FolderCard("Gauge Log");

        AssertRefusedWithNothingWritten([note.Id, document.Id, synced.Id, alsoSynced.Id], _targetFile.Id, null,
            "\"Tide Chart\" is synced from Drive, so it can't move. Nothing was moved.");
        Assert.Equal(_file.Id, Row(note.Id).FileId);
        Assert.Equal("stays", Read(Row(document.Id)));
    }

    [Fact]
    public void ACardFromAFolderLinkedFile_IsRefusedInTheFoldersWords()
    {
        var note = Note();
        var synced = FolderCard("Gauge Log");

        AssertRefusedWithNothingWritten([note.Id, synced.Id], _targetFile.Id, null,
            "\"Gauge Log\" is synced from a folder, so it can't move. Nothing was moved.");
    }

    [Fact]
    public void ALinkedCardIsNamedByTheNameTheBoardShows()
    {
        var synced = DriveCard("Tide Chart");
        _f.CreateService().RenameCard(synced.Id, "Spring tides");

        AssertRefusedWithNothingWritten([synced.Id], _targetFile.Id, null,
            "\"Spring tides\" is synced from Drive, so it can't move. Nothing was moved.");
    }

    [Fact]
    public void ALinkedTargetFile_IsRefused_AndNothingIsWritten()
    {
        var note = Note();
        var linked = _f.CreateService().CreateLinkedFile(
            _target.Id, "Mirror Archive", LinkedSourceKind.Drive, "drive-folder-fictional");

        AssertRefusedWithNothingWritten([note.Id], linked.Id, null,
            "This File mirrors a Google Drive folder, so its contents can only change in Drive.");
    }

    [Fact]
    public void AGroupOutsideTheTargetFile_IsRefused_AndNothingIsWritten()
    {
        var note = Note();
        var elsewhere = _f.CreateService().CreateGroup(_file.Id, "Drafts");

        AssertRefusedWithNothingWritten([note.Id], _targetFile.Id, elsewhere.Id,
            "That group isn't in the File you're moving to.");
    }

    [Fact]
    public void AnUnclaimedTargetProject_IsRefused_AndNothingIsWritten()
    {
        var note = Note();
        var unclaimed = Project.Create("Glass Orchard", "#5B8DEF", _f.Now);
        _f.Projects.Add(unclaimed);
        var file = ProjectFile.Create(unclaimed.Id, "Signal Logs", null, _f.Now);
        file.RelocateTo("Signal Logs", _f.Now);
        _f.Files.Add(file);

        AssertRefusedWithNothingWritten([note.Id], file.Id, null,
            "This project's folder isn't set up yet. Restart BeBoosted, then try again.");
    }

    [Fact]
    public void AnUnclaimedTargetFile_IsRefused_AndNothingIsWritten()
    {
        var note = Note();
        var unclaimed = ProjectFile.Create(_target.Id, "Kite Sketches", null, _f.Now);
        _f.Files.Add(unclaimed);

        AssertRefusedWithNothingWritten([note.Id], unclaimed.Id, null,
            "This project's folder isn't set up yet. Restart BeBoosted, then try again.");
    }

    [Fact]
    public void ADoneTargetProject_IsRefused_AndNothingIsWritten()
    {
        var note = Note();
        _f.CreateService().SetProjectStatus(_target.Id, ProjectStatus.Done);

        AssertRefusedWithNothingWritten([note.Id], _targetFile.Id, null,
            "Lantern Works is marked Done. Set it to Active or Paused first.");
    }

    [Fact]
    public void AnEmptyBatch_IsRefused_AndNothingIsWritten()
        => AssertRefusedWithNothingWritten([], _targetFile.Id, null, "Select at least one card to move.");

    [Fact]
    public void AnUnknownCard_RefusesTheBatch_AndNothingIsWritten()
    {
        var note = Note();

        AssertRefusedWithNothingWritten([note.Id, ResourceId.New()], _targetFile.Id, null,
            "That resource no longer exists.");
    }

    [Fact]
    public void AnUnknownTargetFile_IsRefused_AndNothingIsWritten()
    {
        var note = Note();

        AssertRefusedWithNothingWritten([note.Id], ProjectFileId.New(), null, "That file no longer exists.");
    }

    [Fact]
    public void AnUnknownTargetGroup_IsRefused_AndNothingIsWritten()
    {
        var note = Note();

        AssertRefusedWithNothingWritten([note.Id], _targetFile.Id, ResourceGroupId.New(),
            "That group no longer exists.");
    }

    // ---- A Writing section's Note stays in its project (owner ruling, 2026-12-06) ----

    /// <summary>A Writing section in the source project; its Note goes in <see cref="_file"/>, the only File there.</summary>
    private (ProjectSection Section, ResourceId Note) WritingSection(string title)
    {
        var section = _f.CreateService().CreateWritingSection(_project.Id, title);
        var note = Assert.NotNull(section.NoteResourceId);
        Assert.Equal(_file.Id, Row(note).FileId);
        return (section, note);
    }

    [Fact]
    public void AWritingSectionsNote_MovedToAnotherProject_IsRefused_AndNothingIsWritten()
    {
        var (_, note) = WritingSection("Ship log");
        var named = Row(note);
        named.SetCustomTitle("Captain's draft", _f.Now);
        _f.Resources.Update(named);

        AssertRefusedWithNothingWritten([note], _targetFile.Id, null,
            "'Captain's draft' is the note for the 'Ship log' section, so it can't move to another project.");
        Assert.Equal(_file.Id, Row(note).FileId);
    }

    [Fact]
    public void ABatchHoldingWritingNotes_IsRefusedWhole_AndNamesTheFirstNoteInTheOrderGiven()
    {
        var ordinary = Note();
        var (_, first) = WritingSection("Ship log");
        var (_, second) = WritingSection("Harbor diary");

        AssertRefusedWithNothingWritten([ordinary.Id, second, first], _targetFile.Id, null,
            "'Harbor diary' is the note for the 'Harbor diary' section, so it can't move to another project.");
        Assert.Equal(_file.Id, Row(ordinary.Id).FileId);
        Assert.Equal(_file.Id, Row(second).FileId);
        Assert.Equal(_file.Id, Row(first).FileId);
    }

    [Fact]
    public void AWritingSectionsNote_MovedToAnotherFileOfItsProject_Moves_AndTheSectionStillPointsAtIt()
    {
        var (section, note) = WritingSection("Ship log");
        var sibling = _f.CreateService().CreateFile(_project.Id, "Instruments", null);

        var result = Service().MoveResources([note], sibling.Id, null);

        Assert.Equal(new CardMoveResult(1, 0), result);
        Assert.Equal(sibling.Id, Row(note).FileId);
        Assert.Equal(note, new SqliteProjectSectionRepository(_f.Database.Factory).GetById(section.Id)?.NoteResourceId);
    }

    // ---- The File move's interruption cases, one card at a time ----

    [Fact]
    public void ACrashBeforeTheRowsCommit_LeavesEveryCardWhereItWas()
    {
        var document = Document("buoy-readings.txt", "kept");
        var note = Note();
        var before = DatabaseDump.Of(_f.Database.Factory);
        var disk = Disk();

        Assert.Throws<InvalidOperationException>(() =>
            Service(mutations: new FailAfterMutation(_f.Database.Factory))
                .MoveResources([document.Id, note.Id], _targetFile.Id, null));

        Assert.Equal(before, DatabaseDump.Of(_f.Database.Factory));
        Assert.Equal(disk, Disk());
        Assert.Equal(_file.Id, Row(note.Id).FileId);
        Assert.Equal(Under("Harbor Lab", "Field Recordings", "buoy-readings.txt"), Row(document.Id).StoredPath);
        Assert.Equal("kept", Read(Row(document.Id)));
    }

    [Fact]
    public void ACrashAfterTheRowsCommit_ConvergesOnTheNextStartup()
    {
        var first = Document("buoy-readings.txt", "one");
        var second = Document("depths.txt", "two");
        var dying = new SabotagedResources(_f.Resources) { FaultReads = true };

        // The reconcile throws; the rows had already committed, so the move still succeeds
        // and reports both documents as waiting, each recorded where its bytes are.
        var result = Service(reconcilerResources: dying).MoveResources([first.Id, second.Id], _targetFile.Id, null);

        Assert.Equal(new CardMoveResult(2, 2), result);
        Assert.Equal(_targetFile.Id, Row(first.Id).FileId);
        Assert.Equal(Under("Harbor Lab", "Field Recordings", "buoy-readings.txt"), Row(first.Id).StoredPath);
        Assert.Equal("one", Read(Row(first.Id)));
        Assert.Equal("two", Read(Row(second.Id)));

        var launch = RunStartup();

        Assert.False(launch.ReconcileDeferred);
        Assert.Equal(Under("Lantern Works", "Survey Notes", "buoy-readings.txt"), Row(first.Id).StoredPath);
        Assert.Equal(Under("Lantern Works", "Survey Notes", "depths.txt"), Row(second.Id).StoredPath);
        Assert.Equal("one", Read(Row(first.Id)));
        Assert.Equal("two", Read(Row(second.Id)));
    }

    [Fact]
    public void AByteMoveWhoseRecordWasLost_IsAdoptedNextLaunch_NeverIntoTheSlotAResidentRecords()
    {
        // The target File already holds a "scan.pdf" at the bare name, so the moving one goes
        // to the numbered slot beside it, and must never adopt the resident's.
        var resident = Document("scan.pdf", "resident", _targetFile);
        var orphan = Document("scan.pdf", "orphan");
        var crashing = new SabotagedResources(_f.Resources) { FailUpdateOf = orphan.Id };

        var result = Service(reconcilerResources: crashing).MoveResources([orphan.Id], _targetFile.Id, null);

        // Bytes at the new path, row at the old one, which no longer holds anything.
        Assert.Equal(new CardMoveResult(1, 1), result);
        var stale = Row(orphan.Id);
        Assert.Equal(orphan.StoredPath, stale.StoredPath);
        Assert.False(_f.Storage.Exists(stale.StoredPath!));
        Assert.Equal(Under("Lantern Works", "Survey Notes", "scan.pdf"), Row(resident.Id).StoredPath);

        RunStartup();

        var adopted = Row(orphan.Id);
        Assert.NotEqual(Row(resident.Id).StoredPath, adopted.StoredPath);
        Assert.StartsWith(Under("Lantern Works", "Survey Notes") + Path.DirectorySeparatorChar, adopted.StoredPath);
        Assert.Equal("orphan", Read(adopted));
        Assert.Equal("resident", Read(Row(resident.Id)));
    }

    [Fact]
    public void ALockedDocument_StaysOpenableAtItsOldPath_IsCounted_AndMovesOnALaterLaunch()
    {
        var locked = Document("harbor-chart.docx", "in use");
        var free = Document("route.txt", "free");
        var storage = new RecordingStorage(_f.Storage);
        storage.Locked.Add(locked.StoredPath!);

        var result = Service(storage).MoveResources([locked.Id, free.Id], _targetFile.Id, null);

        Assert.Equal(new CardMoveResult(2, 1), result);
        Assert.Equal(_targetFile.Id, Row(locked.Id).FileId);
        Assert.Equal(Under("Harbor Lab", "Field Recordings", "harbor-chart.docx"), Row(locked.Id).StoredPath);
        Assert.Equal("in use", Read(Row(locked.Id)));
        Assert.Equal(Under("Lantern Works", "Survey Notes", "route.txt"), Row(free.Id).StoredPath);

        RunStartup(storage);
        Assert.Equal(Under("Harbor Lab", "Field Recordings", "harbor-chart.docx"), Row(locked.Id).StoredPath);
        Assert.Equal("in use", Read(Row(locked.Id)));

        storage.Locked.Clear();
        RunStartup(storage);
        Assert.Equal(Under("Lantern Works", "Survey Notes", "harbor-chart.docx"), Row(locked.Id).StoredPath);
        Assert.Equal("in use", Read(Row(locked.Id)));
    }

    [Fact]
    public void ALockedDocumentTakenOutOfAGroup_IsCountedUntilItIsLooseInTheFilesFolder()
    {
        // Moved within the target File, from a group to loose: its old path is already under
        // the File's folder, so only the exact destination folder counts as arrived.
        var group = TargetGroup("Soundings");
        var locked = Document("depths.txt", "in use", _targetFile);
        _f.CreateService().MoveResourceToGroup(locked.Id, group.Id);
        var filed = Row(locked.Id).StoredPath!;
        Assert.Equal(Under("Lantern Works", "Survey Notes", "Soundings", "depths.txt"), filed);
        var storage = new RecordingStorage(_f.Storage);
        storage.Locked.Add(filed);

        var result = Service(storage).MoveResources([locked.Id], _targetFile.Id, null);

        Assert.Equal(new CardMoveResult(1, 1), result);
        Assert.Null(Row(locked.Id).GroupId);
        Assert.Equal(filed, Row(locked.Id).StoredPath);
        Assert.Equal("in use", Read(Row(locked.Id)));
    }

    [Fact]
    public void ADeferredStartupSweep_LeavesWaitingDocumentsInPlace_UntilALaterRenameInTheTarget()
    {
        var waiting = Document("harbor-chart.docx", "in use");
        var storage = new RecordingStorage(_f.Storage);
        storage.Locked.Add(waiting.StoredPath!);
        Assert.Equal(new CardMoveResult(1, 1), Service(storage).MoveResources([waiting.Id], _targetFile.Id, null));
        storage.Locked.Clear();

        // A legacy Project the backfill can't claim holds the whole sweep back.
        var legacy = Project.Create("Tidepool Survey", "#5B8DEF", _f.Now);
        _f.Projects.Add(legacy);
        storage.FailReservationOf = "Tidepool Survey";

        var launch = RunStartup(storage);

        Assert.True(launch.ReconcileDeferred);
        Assert.Equal(Under("Harbor Lab", "Field Recordings", "harbor-chart.docx"), Row(waiting.Id).StoredPath);
        Assert.Equal("in use", Read(Row(waiting.Id)));

        // A later rename in the target reconciles it and catches the document.
        Service(storage).RenameFile(_targetFile.Id, "Survey Notes");
        Assert.Equal(Under("Lantern Works", "Survey Notes", "harbor-chart.docx"), Row(waiting.Id).StoredPath);
        Assert.Equal("in use", Read(Row(waiting.Id)));
    }

    /// <summary>
    /// The waiting count is read after the commit. If that read faults, the cards have still
    /// moved, so the call returns normally with nothing reported waiting rather than an error.
    /// </summary>
    [Fact]
    public void AFailedReadOfTheWaitingCount_StillReportsTheMove_AsNothingWaiting()
    {
        var locked = Document("harbor-chart.docx", "in use");
        var storage = new RecordingStorage(_f.Storage);
        storage.Locked.Add(locked.StoredPath!);
        var unreadable = new SabotagedResources(_f.Resources);
        var plan = new FaultAfterCommit(_f.Mutations, () => unreadable.FaultSingleReads = true);

        var result = Service(storage, mutations: plan, serviceResources: unreadable)
            .MoveResources([locked.Id], _targetFile.Id, null);

        Assert.Equal(new CardMoveResult(1, 0), result);
        Assert.Equal(_targetFile.Id, Row(locked.Id).FileId);
        Assert.Equal(Under("Harbor Lab", "Field Recordings", "harbor-chart.docx"), Row(locked.Id).StoredPath);
        Assert.Equal("in use", Read(Row(locked.Id)));
    }

    // ---- Attachments (Slice D): a card leaving its project is detached in the same unit ----

    [Fact]
    public void CardsLeavingTheProject_AreDetachedFromItsItems_AndEachDetachedCardCountsOnce()
    {
        var rig = new AttachmentRig(_f);
        var chart = Note("Harbor chart");
        var log = Note("Tide log");
        var loose = Note("Loose sketch");
        var stays = Note("Hydrophone manual");
        var buoy = rig.Item(_project, "Buoy array");
        var pier = rig.Item(_project, "Pier survey");
        rig.Attach(buoy, chart);
        rig.Attach(pier, chart);
        rig.Attach(pier, log);
        rig.Attach(pier, stays);

        var result = Service().MoveResources([chart.Id, log.Id, loose.Id], _targetFile.Id, null);

        Assert.Equal(new CardMoveResult(3, 0, 2), result);
        Assert.Empty(rig.AttachedTo(buoy));
        Assert.Equal([stays.Id], rig.AttachedTo(pier));
    }

    [Fact]
    public void CardsMovingBetweenFilesOfTheSameProject_KeepTheirAttachments()
    {
        var rig = new AttachmentRig(_f);
        var sibling = _f.CreateService().CreateFile(_project.Id, "Instruments", null);
        var chart = Note("Harbor chart");
        var buoy = rig.Item(_project, "Buoy array");
        rig.Attach(buoy, chart);

        var result = Service().MoveResources([chart.Id], sibling.Id, null);

        Assert.Equal(new CardMoveResult(1, 0, 0), result);
        Assert.Equal(sibling.Id, Row(chart.Id).FileId);
        Assert.Equal([chart.Id], rig.AttachedTo(buoy));
    }

    /// <summary>Commits through the real unit, then runs <paramref name="afterCommit"/>.</summary>
    private sealed class FaultAfterCommit(IProjectMutations inner, Action afterCommit) : IProjectMutations
    {
        public void Execute(
            Action<IProjectRepository, IProjectFileRepository, IResourceRepository, ITaskRepository,
                IResourceGroupRepository, IAreaRepository, IProjectSectionRepository> mutation)
        {
            inner.Execute(mutation);
            afterCommit();
        }
    }
}
