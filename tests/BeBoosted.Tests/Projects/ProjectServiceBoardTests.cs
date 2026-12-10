using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Projects;

/// <summary>The Board query, pins and card renames, against the real SQLite stack.</summary>
public sealed class ProjectServiceBoardTests : IDisposable
{
    private sealed class MovingClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(2026, 9, 1, 9, 0, 0, TimeSpan.Zero);

        public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);

        public void Advance() => Now = Now.AddMinutes(1);
    }

    private sealed class Paths : IAppDataPaths, IDisposable
    {
        public Paths()
        {
            DataDirectory = Path.Combine(Path.GetTempPath(), $"beboosted-board-{Guid.NewGuid():N}");
            Directory.CreateDirectory(DataDirectory);
        }

        public string DataDirectory { get; }

        public string LogsDirectory => Path.Combine(DataDirectory, "logs");

        public string ResourcesDirectory => Path.Combine(DataDirectory, "resources");

        public void Dispose()
        {
            try
            {
                Directory.Delete(DataDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private readonly TempDatabase _database = new();
    private readonly Paths _paths = new();
    private readonly MovingClock _clock = new();
    private readonly SqliteResourceRepository _resources;
    private readonly ProjectService _service;
    private readonly Project _project;
    private readonly ProjectFile _file;

    public ProjectServiceBoardTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        var projects = new SqliteProjectRepository(_database.Factory);
        var files = new SqliteProjectFileRepository(_database.Factory);
        _resources = new SqliteResourceRepository(_database.Factory);
        var storage = new LocalResourceStorage(_paths);
        var groups = new SqliteResourceGroupRepository(_database.Factory);
        _service = new ProjectService(
            projects, files, _resources, storage, new SqliteProjectMutations(_database.Factory),
            new SimpleLocalIndexer(_resources, storage, _clock), new SqliteTaskRepository(_database.Factory),
            new SqliteCalendarBlockRepository(_database.Factory),
            new SqliteOccurrenceCompletionRepository(_database.Factory),
            new SqliteOccurrenceExceptionRepository(_database.Factory), _clock, groups,
            new SqliteAreaRepository(_database.Factory), new SqliteProjectSectionRepository(_database.Factory));
        _project = _service.CreateProject("Physics Bridge");
        _file = _service.CreateFile(_project.Id, "Reference", null);
    }

    public void Dispose()
    {
        _database.Dispose();
        _paths.Dispose();
    }

    private Resource Note(ProjectFileId fileId, string title, string content = "body")
    {
        _clock.Advance();
        return _service.AddNote(fileId, title, content);
    }

    private (ProjectFile File, Resource Card) LinkedCard(string title)
    {
        var drive = _service.CreateLinkedFile(_project.Id, "Lab Drive", "folder-1");
        _clock.Advance();
        var card = Resource.CreateFromDrive(
            drive.Id, title, "https://drive.example/d",
            new DriveItem("fid", "text/plain", null, "A"), null, _clock.Now);
        _resources.Add(card);
        return (drive, card);
    }

    [Fact]
    public void GetBoard_ListsPinsInPinOrder_ThenTheRestNewestFirst()
    {
        var oldest = Note(_file.Id, "Oldest");
        var middle = Note(_file.Id, "Middle");
        var newest = Note(_file.Id, "Newest");
        _clock.Advance();
        _service.PinResource(newest.Id);
        _clock.Advance();
        _service.PinResource(oldest.Id);

        var board = _service.GetBoard(_project.Id, null, null);

        Assert.Equal(["Newest", "Oldest"], board.Pinned.Select(c => c.Title));
        Assert.Equal(["Middle"], board.Cards.Select(c => c.Title));
        Assert.Equal(middle.Id, board.Cards[0].Id);
    }

    [Fact]
    public void GetBoard_OrdersUnpinnedCardsMostRecentlyAddedFirst_AndDropsAnUnpinnedCardBackIn()
    {
        var a = Note(_file.Id, "A");
        Note(_file.Id, "B");
        Note(_file.Id, "C");
        _service.PinResource(a.Id);
        _service.UnpinResource(a.Id);

        var board = _service.GetBoard(_project.Id, null, null);

        Assert.Empty(board.Pinned);
        Assert.Equal(["C", "B", "A"], board.Cards.Select(c => c.Title));
        Assert.Null(board.Cards[2].PinnedAt);
    }

    [Fact]
    public void GetBoard_WithAFile_ShowsOnlyThatFilesCards_PinnedIncluded()
    {
        var other = _service.CreateFile(_project.Id, "Photos", null);
        var mine = Note(_file.Id, "Mine");
        var theirs = Note(other.Id, "Theirs");
        _service.PinResource(theirs.Id);

        var board = _service.GetBoard(_project.Id, _file.Id, null);

        Assert.Empty(board.Pinned);
        Assert.Equal(mine.Id, Assert.Single(board.Cards).Id);
    }

    [Fact]
    public void GetBoard_CarriesTheFileTitleAndLinkKindOnEachCard()
    {
        Note(_file.Id, "Ordinary");
        var (drive, _) = LinkedCard("Mirrored");

        var board = _service.GetBoard(_project.Id, null, null);

        var ordinary = Assert.Single(board.Cards, c => c.Title == "Ordinary");
        Assert.Equal("Reference", ordinary.FileTitle);
        Assert.Null(ordinary.FileLink);
        var mirrored = Assert.Single(board.Cards, c => c.Title == "Mirrored");
        Assert.Equal(drive.Id, mirrored.FileId);
        Assert.Equal("Lab Drive", mirrored.FileTitle);
        Assert.Equal(LinkedSourceKind.Drive, mirrored.FileLink);
    }

    [Fact]
    public void GetBoard_WithAQuery_ReturnsEveryMatchInCards_IgnoringThePinnedSplit()
    {
        var pinned = Note(_file.Id, "Glue cure times", "PVA clamps for thirty minutes");
        Note(_file.Id, "Unrelated", "nothing here");
        var plain = Note(_file.Id, "Spec", "cure notes for epoxy");
        _service.PinResource(pinned.Id);

        var board = _service.GetBoard(_project.Id, null, "cure");

        Assert.Empty(board.Pinned);
        Assert.Equal([plain.Id, pinned.Id], board.Cards.Select(c => c.Id));
        Assert.NotNull(board.Cards[1].PinnedAt);
    }

    [Fact]
    public void GetBoard_WithAQuery_MatchesTitleCustomTitleAndNoteText()
    {
        var byTitle = Note(_file.Id, "Zephyr plan");
        var byBody = Note(_file.Id, "Plain", "the zephyr is light");
        var (_, linked) = LinkedCard("Original name");
        _service.RenameCard(linked.Id, "Zephyr bookmark");
        Note(_file.Id, "Nope");

        var board = _service.GetBoard(_project.Id, null, "zephyr");

        Assert.Equal(
            new HashSet<ResourceId> { byTitle.Id, byBody.Id, linked.Id },
            board.Cards.Select(c => c.Id).ToHashSet());
        Assert.Equal("Zephyr bookmark", board.Cards.Single(c => c.Id == linked.Id).Title);
    }

    [Fact]
    public void GetBoard_WithAQueryAndAFile_RespectsTheFile()
    {
        var other = _service.CreateFile(_project.Id, "Photos", null);
        var mine = Note(_file.Id, "Zephyr mine");
        Note(other.Id, "Zephyr theirs");

        var board = _service.GetBoard(_project.Id, _file.Id, "zephyr");

        Assert.Equal(mine.Id, Assert.Single(board.Cards).Id);
    }

    [Fact]
    public void GetBoard_WithABlankQuery_IsTheUnfilteredBoard()
    {
        var a = Note(_file.Id, "A");
        _service.PinResource(a.Id);
        Note(_file.Id, "B");

        var board = _service.GetBoard(_project.Id, null, "   ");

        Assert.Equal(["A"], board.Pinned.Select(c => c.Title));
        Assert.Equal(["B"], board.Cards.Select(c => c.Title));
    }

    [Fact]
    public void GetBoard_NotePreviewIsTheFirstTwoNonEmptyLines_AndOnlyNotesHaveOne()
    {
        Note(_file.Id, "Glue", "\nPVA: clamp 30 min.\n\n  \nCA: sets in 10 s.\nThird line");
        _service.AddLink(_file.Id, "Site", "https://example.com");

        var board = _service.GetBoard(_project.Id, null, null);

        Assert.Equal("PVA: clamp 30 min.\nCA: sets in 10 s.", board.Cards.Single(c => c.Title == "Glue").NotePreview);
        Assert.Null(board.Cards.Single(c => c.Title == "Site").NotePreview);
    }

    [Fact]
    public void GetBoard_ExtensionIsUpperCaseForDocumentsOnly_AndLinksCarryTheirUrl()
    {
        var source = Path.Combine(_paths.DataDirectory, "spec_sheet.pdf");
        File.WriteAllText(source, "%PDF-1.4");
        _service.ImportFile(_file.Id, ResourceKind.Document, source, "Spec sheet");
        _service.AddLink(_file.Id, "Site", "https://example.com");
        Note(_file.Id, "Note");

        var board = _service.GetBoard(_project.Id, null, null);

        var document = board.Cards.Single(c => c.Title == "Spec sheet");
        Assert.Equal("PDF", document.Extension);
        Assert.NotNull(document.StoredPath);
        Assert.Equal("https://example.com", board.Cards.Single(c => c.Title == "Site").Url);
        Assert.Null(board.Cards.Single(c => c.Title == "Site").Extension);
        Assert.Null(board.Cards.Single(c => c.Title == "Note").Extension);
    }

    /// <summary>
    /// What a card needs beyond the File (A6): a document's original file name and the
    /// modified time its thumbnail is cached under, read with the board rather than once per
    /// card, and the group it sits in for Move to.
    /// </summary>
    [Fact]
    public void GetBoard_CarriesEachCardsOriginalFileName_ModifiedTime_AndGroup()
    {
        var source = Path.Combine(_paths.DataDirectory, "spec_sheet_v2.pdf");
        File.WriteAllText(source, "%PDF-1.4");
        _clock.Advance();
        var document = _service.ImportFile(_file.Id, ResourceKind.Document, source, "Spec sheet");
        var group = _service.CreateGroup(_file.Id, "Specs");
        _clock.Advance();
        _service.MoveResourceToGroup(document.Id, group.Id);
        var note = Note(_file.Id, "Loose note");
        _clock.Advance();
        _service.RenameCard(note.Id, "Loose note, renamed");

        var cards = _service.GetBoard(_project.Id, null, null).Cards.ToDictionary(c => c.Id);

        Assert.Equal("spec_sheet_v2.pdf", cards[document.Id].OriginalFileName);
        Assert.Equal(_resources.GetById(document.Id)!.ModifiedAt, cards[document.Id].ModifiedAt);
        Assert.Equal(group.Id, cards[document.Id].GroupId);
        Assert.Null(cards[note.Id].OriginalFileName);
        Assert.Equal(_clock.Now, cards[note.Id].ModifiedAt);
        Assert.Null(cards[note.Id].GroupId);
    }

    [Fact]
    public void RenameCard_OnAnOrdinaryCard_RenamesItsTitle()
    {
        var card = Note(_file.Id, "Before");

        var renamed = _service.RenameCard(card.Id, "After");

        Assert.Equal("After", renamed.Title);
        Assert.Null(renamed.CustomTitle);
        Assert.Equal("After", _resources.GetById(card.Id)!.Title);
    }

    [Fact]
    public void RenameCard_OnALinkedCard_SetsTheCustomTitleAndLeavesTheSyncedTitle()
    {
        var (_, card) = LinkedCard("Synced name");

        var renamed = _service.RenameCard(card.Id, "  My name  ");

        Assert.Equal("My name", renamed.CustomTitle);
        var stored = _resources.GetById(card.Id)!;
        Assert.Equal("Synced name", stored.Title);
        Assert.Equal("My name", stored.CustomTitle);
        Assert.Equal("My name", _service.GetBoard(_project.Id, null, null).Cards.Single().Title);
    }

    [Fact]
    public void RenameCard_OnALinkedCard_SurvivesTheSourceBeingRenamedInDrive()
    {
        var (_, card) = LinkedCard("Synced name");
        _service.RenameCard(card.Id, "My name");

        var fromSync = _resources.GetById(card.Id)!;
        fromSync.UpdateFromDrive(
            "Renamed in Drive", "https://drive.example/d", new DriveItem("fid", "text/plain", null, "A"), null, _clock.Now);
        _resources.Update(fromSync);

        var stored = _resources.GetById(card.Id)!;
        Assert.Equal("Renamed in Drive", stored.Title);
        Assert.Equal("My name", stored.DisplayTitle);
    }

    [Fact]
    public void RenameCard_WithABlankName_OnALinkedCard_RestoresTheSyncedName()
    {
        var (_, card) = LinkedCard("Synced name");
        _service.RenameCard(card.Id, "My name");

        _service.RenameCard(card.Id, "   ");

        var stored = _resources.GetById(card.Id)!;
        Assert.Null(stored.CustomTitle);
        Assert.Equal("Synced name", stored.DisplayTitle);
    }

    [Fact]
    public void RenameCard_WithABlankName_OnAnOrdinaryCard_IsRefused()
    {
        var card = Note(_file.Id, "Keep");

        Assert.Throws<DomainException>(() => _service.RenameCard(card.Id, " "));

        Assert.Equal("Keep", _resources.GetById(card.Id)!.Title);
    }

    [Fact]
    public void RenameCard_OnAMissingCard_Throws()
        => Assert.Throws<DomainException>(() => _service.RenameCard(ResourceId.New(), "x"));

    [Fact]
    public void PinResource_StampsThePinTime_AndUnpinClearsIt()
    {
        var card = Note(_file.Id, "Pin me");
        _clock.Advance();

        _service.PinResource(card.Id);
        Assert.Equal(_clock.Now, _resources.GetById(card.Id)!.PinnedAt);

        _service.UnpinResource(card.Id);
        Assert.Null(_resources.GetById(card.Id)!.PinnedAt);
    }

    [Fact]
    public void PinResource_OnALinkedCard_IsAllowed()
    {
        var (_, card) = LinkedCard("Mirrored");

        _service.PinResource(card.Id);

        Assert.NotNull(_resources.GetById(card.Id)!.PinnedAt);
    }

    [Fact]
    public void PinResource_OnAMissingCard_Throws()
        => Assert.Throws<DomainException>(() => _service.PinResource(ResourceId.New()));
}
