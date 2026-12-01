using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// The Board (Slice A, Task A5): File chips and the search drive the board query, the search
/// waits for a pause in typing, and a card opens the File's reading surface at that card.
/// Leaving the File comes back to the same chip and query.
/// </summary>
public sealed class BoardViewModelTests
{
    /// <summary>
    /// A search delay the test releases by hand. Each key starts one wait; a later key
    /// cancels the earlier one, as <see cref="Task.Delay(TimeSpan, CancellationToken)"/> would.
    /// </summary>
    private sealed class ManualDelay
    {
        public List<TaskCompletionSource> Waits { get; } = [];

        public Task Wait(CancellationToken token)
        {
            var wait = new TaskCompletionSource();
            token.Register(() => wait.TrySetCanceled(token));
            Waits.Add(wait);
            return wait.Task;
        }

        public void ReleaseAll()
        {
            foreach (var wait in Waits.ToList())
            {
                wait.TrySetResult();
            }
        }
    }

    private sealed record Scene(
        ShellViewModel Shell,
        ProjectService Service,
        ManualDelay Delay,
        Project Project,
        ProjectFile Reference,
        ProjectFile Photos,
        InMemoryResourceRepository Resources,
        InMemoryResourceGroupRepository Groups,
        FakeFileReveal Reveal)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");

        public BoardViewModel Board => Detail.Board;
    }

    private static Scene Open(bool withCards = true)
    {
        var resources = new InMemoryResourceRepository();
        var groups = new InMemoryResourceGroupRepository();
        var reveal = new FakeFileReveal();
        var shell = TestShell.Create(resources: resources, reveal: reveal, groups: groups);
        var service = TestShell.ProjectServiceOf(shell);
        var delay = new ManualDelay();
        shell.Projects.BoardSearchDelay = delay.Wait;

        var project = service.CreateProject("Physics Bridge");
        var reference = service.CreateFile(project.Id, "Reference", null);
        var photos = service.CreateFile(project.Id, "Photos", null);
        if (withCards)
        {
            service.ImportFile(reference.Id, ResourceKind.Document, Path.Combine("source", "spec_sheet_v2.pdf"), "Spec sheet");
            service.AddLink(reference.Id, "Truss calculator", "https://calc.example/truss");
            service.AddNote(reference.Id, "Truss notes", "Warren truss.\nPratt next.\nThird line.");
            service.ImportFile(photos.Id, ResourceKind.Image, Path.Combine("source", "truss.png"), "Final truss design");
            service.ImportFile(photos.Id, ResourceKind.Image, Path.Combine("source", "joint.png"), "Joint test");
        }

        shell.Projects.OpenProject(project.Id);
        return new Scene(shell, service, delay, project, reference, photos, resources, groups, reveal);
    }

    private static List<string> Titles(IEnumerable<BoardCardViewModel> cards)
        => cards.Select(c => c.Title).Order(StringComparer.Ordinal).ToList();

    private static void Search(Scene scene, string query)
    {
        scene.Board.SearchText = query;
        scene.Delay.ReleaseAll();
    }

    [Fact]
    public void TheBoard_OpensOnAll_WithEveryCard()
    {
        var scene = Open();

        Assert.Equal(["All", "Reference", "Photos"], scene.Board.Chips.Select(c => c.Title));
        Assert.True(scene.Board.Chips[0].IsSelected);
        Assert.Equal(
            ["Final truss design", "Joint test", "Spec sheet", "Truss calculator", "Truss notes"],
            Titles(scene.Board.Cards));
    }

    [Fact]
    public void ChoosingAFileChip_ShowsOnlyThatFilesCards()
    {
        var scene = Open();

        scene.Board.Chips.Single(c => c.Title == "Photos").SelectCommand.Execute(null);

        Assert.Equal(["Final truss design", "Joint test"], Titles(scene.Board.Cards));
        Assert.True(scene.Board.Chips.Single(c => c.Title == "Photos").IsSelected);
        Assert.False(scene.Board.Chips[0].IsSelected);
    }

    [Fact]
    public void TheQuery_FiltersTheCards_WithinTheSelectedChip()
    {
        var scene = Open();
        scene.Board.Chips.Single(c => c.Title == "Reference").SelectCommand.Execute(null);

        Search(scene, "truss");

        Assert.Equal(["Truss calculator", "Truss notes"], Titles(scene.Board.Cards));
    }

    [Fact]
    public void TheQuery_WaitsForTheDelay_BeforeSearching()
    {
        var scene = Open();

        scene.Board.SearchText = "joint";

        Assert.Equal(5, scene.Board.Cards.Count);
        Assert.False(scene.Board.IsSearching);
        scene.Delay.ReleaseAll();
        Assert.Equal(["Joint test"], Titles(scene.Board.Cards));
        Assert.True(scene.Board.IsSearching);
    }

    [Fact]
    public void ABurstOfKeys_SearchesOnce_ForTheLastText()
    {
        var scene = Open();
        var rebuilds = 0;
        scene.Board.Cards.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
            {
                rebuilds++;
            }
        };

        scene.Board.SearchText = "j";
        scene.Board.SearchText = "jo";
        scene.Board.SearchText = "joi";
        scene.Delay.ReleaseAll();

        Assert.Equal(3, scene.Delay.Waits.Count);
        Assert.Equal(2, scene.Delay.Waits.Count(w => w.Task.IsCanceled));
        Assert.Equal(1, rebuilds);
        Assert.Equal(["Joint test"], Titles(scene.Board.Cards));
    }

    [Theory]
    [InlineData("nothing like it", "0 CARDS MATCH")]
    [InlineData("calculator", "1 CARD MATCHES")]
    [InlineData("truss", "3 CARDS MATCH")]
    public void TheResultLine_CountsTheMatches(string query, string expected)
    {
        var scene = Open();

        Search(scene, query);

        Assert.Equal(expected, scene.Board.ResultText);
    }

    [Fact]
    public void Searching_HidesThePinnedRow()
    {
        var scene = Open();
        var spec = scene.Board.Cards.Single(c => c.Title == "Spec sheet");
        scene.Service.PinResource(spec.Id);
        scene.Detail.Refresh();
        Assert.True(scene.Board.HasPinned);
        Assert.Equal(["Spec sheet"], Titles(scene.Board.Pinned));
        Assert.DoesNotContain(scene.Board.Cards, c => c.Title == "Spec sheet");

        Search(scene, "spec");

        Assert.False(scene.Board.HasPinned);
        Assert.Equal(["Spec sheet"], Titles(scene.Board.Cards));
    }

    [Fact]
    public void AnEmptyBoard_SaysSo()
    {
        var scene = Open(withCards: false);

        Assert.True(scene.Board.IsEmpty);
        Assert.Equal("Nothing here yet. Add a document, link, note, or image.", scene.Board.EmptyText);
    }

    [Fact]
    public void ASearchWithNoMatches_SaysSo()
    {
        var scene = Open();

        Search(scene, "  zeppelin ");

        Assert.True(scene.Board.IsEmpty);
        Assert.Equal("No cards match \"zeppelin\".", scene.Board.EmptyText);
    }

    [Fact]
    public void ClearingTheSearch_RestoresTheBoardAtOnce()
    {
        var scene = Open();
        Search(scene, "joint");

        scene.Board.ClearSearchCommand.Execute(null);

        Assert.Equal(string.Empty, scene.Board.SearchText);
        Assert.False(scene.Board.IsSearching);
        Assert.Equal(5, scene.Board.Cards.Count);
    }

    [Fact]
    public void Cards_ShowWhatTheyStore()
    {
        var scene = Open();
        var cards = scene.Board.Cards.ToDictionary(c => c.Title);

        Assert.Equal("PDF", cards["Spec sheet"].KindLabel);
        Assert.True(cards["Spec sheet"].IsDocument);
        Assert.Equal("spec_sheet_v2.pdf", cards["Spec sheet"].DocumentFileName);

        Assert.Equal("LINK", cards["Truss calculator"].KindLabel);
        Assert.Equal("calc.example", cards["Truss calculator"].LinkDomain);

        Assert.Equal("NOTE", cards["Truss notes"].KindLabel);
        Assert.Equal("Warren truss.\nPratt next.", cards["Truss notes"].NotePreview);

        Assert.Equal("IMAGE", cards["Joint test"].KindLabel);
        Assert.True(cards["Joint test"].IsImage);
        Assert.NotNull(cards["Joint test"].ImagePath);

        Assert.Equal("Photos", cards["Joint test"].FileTitle);
        Assert.Equal("AUG 11", cards["Joint test"].DateText);
        Assert.False(cards["Joint test"].IsPinned);
    }

    [Fact]
    public void ALinkedFilesChip_CarriesItsBadge()
    {
        var scene = Open();
        scene.Service.CreateLinkedFile(scene.Project.Id, "Lab Drive", "drive-folder");
        scene.Detail.Refresh();

        var chip = scene.Board.Chips.Single(c => c.Title == "Lab Drive");

        Assert.True(chip.IsLinked);
        Assert.Equal("DRIVE", chip.LinkBadge);
        Assert.False(scene.Board.Chips.Single(c => c.Title == "Reference").IsLinked);
    }

    [Fact]
    public void OpeningACard_OpensItsFile_AtThatCard()
    {
        var scene = Open();
        var card = scene.Board.Cards.Single(c => c.Title == "Truss notes");

        card.OpenCommand.Execute(null);

        var file = scene.Shell.Projects.FileDetail;
        Assert.NotNull(file);
        Assert.Equal("Reference", file.Title);
        Assert.Equal(card.Id, file.Selected?.Resource.Id);
    }

    [Fact]
    public void AChipsOpenFile_OpensTheFile()
    {
        var scene = Open(withCards: false);

        scene.Board.Chips.Single(c => c.Title == "Photos").OpenFileCommand.Execute(null);

        Assert.Equal("Photos", scene.Shell.Projects.FileDetail?.Title);
    }

    [Fact]
    public void Back_KeepsTheChipAndTheQuery()
    {
        var scene = Open();
        var board = scene.Board;
        board.Chips.Single(c => c.Title == "Reference").SelectCommand.Execute(null);
        Search(scene, "truss");
        board.Cards.Single(c => c.Title == "Truss calculator").OpenCommand.Execute(null);
        Assert.True(scene.Shell.Projects.IsFileVisible);

        scene.Shell.Projects.CloseFileCommand.Execute(null);

        Assert.True(scene.Shell.Projects.IsDetailVisible);
        Assert.Same(board, scene.Board);
        Assert.Equal("truss", board.SearchText);
        Assert.True(board.Chips.Single(c => c.Title == "Reference").IsSelected);
        Assert.Equal(["Truss calculator", "Truss notes"], Titles(board.Cards));
    }

    // ---- A6: card menu, File chip menu and Add ------------------------------------------

    /// <summary>A Drive-linked File holding one synced card, added behind the service as sync would.</summary>
    private static (ProjectFile File, Resource Card) AddDriveFile(Scene scene, string title = "Lab Drive")
    {
        var drive = scene.Service.CreateLinkedFile(scene.Project.Id, title, "drive-folder");
        var card = Resource.CreateFromDrive(
            drive.Id, "Load test results", "https://drive.example/d/load",
            new DriveItem("drive-item", "application/pdf", null, "Lab Drive"), null,
            new DateTimeOffset(TestShell.DesignDate.ToDateTime(new TimeOnly(9, 0))));
        scene.Resources.Add(card);
        scene.Detail.Refresh();
        return (drive, card);
    }

    /// <summary>Counts the Board's reloads (one Reset of its grid each) and the shell's announcements.</summary>
    private sealed class Counts
    {
        public Counts(Scene scene)
        {
            scene.Board.Cards.CollectionChanged += (_, e) =>
            {
                if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                {
                    Reloads++;
                }
            };
            scene.Shell.Calendar.DataChanged += () => Announcements++;
        }

        public int Reloads { get; private set; }

        public int Announcements { get; private set; }
    }

    [Fact]
    public void OpenSource_IsOfferedOnLinkedCardsOnly_AndOpensTheSource()
    {
        var scene = Open();
        AddDriveFile(scene);

        Assert.All(scene.Board.Cards.Where(c => !c.IsLinked), c => Assert.False(c.CanOpenSource));
        var linked = scene.Board.Cards.Single(c => c.Title == "Load test results");
        Assert.True(linked.CanOpenSource);
        Assert.False(linked.CanRemove);
        Assert.False(linked.CanMove);

        linked.OpenSourceCommand.Execute(null);

        Assert.Equal(["https://drive.example/d/load"], scene.Reveal.OpenedUrls);
    }

    [Fact]
    public void Pin_MovesACardIntoThePinnedRow_AndUnpinMovesItBack_EachWithOneReload()
    {
        var scene = Open();
        var counts = new Counts(scene);
        var card = scene.Board.Cards.Single(c => c.Title == "Truss notes");
        Assert.Equal("Pin", card.PinLabel);

        card.TogglePinCommand.Execute(null);

        Assert.Equal(["Truss notes"], Titles(scene.Board.Pinned));
        Assert.DoesNotContain(scene.Board.Cards, c => c.Title == "Truss notes");
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
        var pinned = scene.Board.Pinned.Single();
        Assert.True(pinned.IsPinned);
        Assert.Equal("Unpin", pinned.PinLabel);

        pinned.TogglePinCommand.Execute(null);

        Assert.Empty(scene.Board.Pinned);
        Assert.Contains(scene.Board.Cards, c => c.Title == "Truss notes");
        Assert.Equal((2, 2), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void Rename_OnALinkedCard_WritesTheCustomTitle_AndTheCardShowsIt()
    {
        var scene = Open();
        var (_, synced) = AddDriveFile(scene);
        var counts = new Counts(scene);
        var card = scene.Board.Cards.Single(c => c.Id == synced.Id);
        Assert.Equal(
            "Sync won't change this name. Clear it to use the name from Drive.",
            card.RenameHint);

        card.BeginRename();
        Assert.Equal("Load test results", card.RenameTitle);
        card.RenameTitle = "Load test 5";
        Assert.True(card.TryCommitRename());

        Assert.Equal("Load test 5", scene.Board.Cards.Single(c => c.Id == synced.Id).Title);
        var stored = scene.Resources.GetById(synced.Id)!;
        Assert.Equal("Load test 5", stored.CustomTitle);
        Assert.Equal("Load test results", stored.Title);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));

        var renamed = scene.Board.Cards.Single(c => c.Id == synced.Id);
        renamed.BeginRename();
        renamed.RenameTitle = "  ";
        Assert.True(renamed.TryCommitRename());

        Assert.Equal("Load test results", scene.Board.Cards.Single(c => c.Id == synced.Id).Title);
    }

    [Fact]
    public void Rename_OnAnOrdinaryCard_RenamesIt_AndHasNoHint()
    {
        var scene = Open();
        var card = scene.Board.Cards.Single(c => c.Title == "Truss notes");
        Assert.Equal(string.Empty, card.RenameHint);

        card.BeginRename();
        card.RenameTitle = "Warren truss notes";
        Assert.True(card.TryCommitRename());

        Assert.Contains(scene.Board.Cards, c => c.Title == "Warren truss notes");
    }

    [Fact]
    public void TheAddFlyout_PreselectsTheLastUsedFile_AndNeverOffersALinkedFile()
    {
        var scene = Open();
        AddDriveFile(scene);
        var board = scene.Board;

        board.BeginAdd();
        Assert.True(board.AsksWhichFile);
        Assert.Equal(["Reference", "Photos", "Lab Drive"], board.AddTargets.Select(t => t.Title));
        Assert.Equal(scene.Reference.Id, board.AddFileId);
        var linked = board.AddTargets.Single(t => t.Title == "Lab Drive");
        Assert.False(linked.IsEnabled);
        Assert.Equal("Synced from Drive. Add files there.", linked.LinkedSentence);
        linked.IsChosen = true;
        Assert.False(linked.IsChosen);
        Assert.Equal(scene.Reference.Id, board.AddFileId);

        board.AddTargets.Single(t => t.Title == "Photos").IsChosen = true;
        Assert.Equal(scene.Photos.Id, board.AddFileId);
        board.NewNoteTitle = "Joint photo notes";
        Assert.True(board.TryAddNote());
        Assert.Contains(board.Cards, c => c.Title == "Joint photo notes" && c.FileId == scene.Photos.Id);

        // Back to the projects and in again: a new page, the same session.
        scene.Shell.Projects.CloseDetail();
        scene.Shell.Projects.OpenProject(scene.Project.Id);
        scene.Board.BeginAdd();

        Assert.Equal(scene.Photos.Id, scene.Board.AddFileId);
        Assert.True(scene.Board.AddTargets.Single(t => t.Title == "Photos").IsChosen);
        Assert.DoesNotContain(scene.Board.AddTargets, t => t.IsLinked && t.IsChosen);
    }

    [Fact]
    public void TheAddFlyout_WithOnlyLinkedFiles_ChoosesNothing()
    {
        var scene = Open(withCards: false);
        scene.Service.DeleteFile(scene.Reference.Id);
        scene.Service.DeleteFile(scene.Photos.Id);
        AddDriveFile(scene);

        scene.Board.BeginAdd();

        Assert.Null(scene.Board.AddFileId);
        Assert.False(scene.Board.CanAddToFile);
        scene.Board.NewNoteTitle = "Nowhere";
        Assert.False(scene.Board.TryAddNote());
    }

    [Fact]
    public void Add_IsDisabled_OnALinkedChip_AndGoesToTheChipsFile_OnAnOrdinaryOne()
    {
        var scene = Open();
        AddDriveFile(scene);
        var board = scene.Board;
        Assert.True(board.IsAddEnabled);

        board.Chips.Single(c => c.Title == "Lab Drive").SelectCommand.Execute(null);

        Assert.False(board.IsAddEnabled);
        Assert.Null(board.AddFileId);

        board.Chips.Single(c => c.Title == "Photos").SelectCommand.Execute(null);

        Assert.True(board.IsAddEnabled);
        Assert.False(board.AsksWhichFile);
        Assert.Equal(scene.Photos.Id, board.AddFileId);
        board.NewLinkUrl = "https://example.com/joint";
        Assert.True(board.TryAddLink());
        Assert.Contains(board.Cards, c => c.Title == "https://example.com/joint" && c.FileId == scene.Photos.Id);
    }

    [Fact]
    public void Remove_AsksFirst_AndOnConfirmRemovesTheCard_WithOneReload()
    {
        var scene = Open();
        var counts = new Counts(scene);
        var card = scene.Board.Cards.Single(c => c.Title == "Spec sheet");

        card.RemoveCommand.Execute(null);

        Assert.Equal(
            "Remove 'Spec sheet' from this File? Its stored document is deleted too.",
            scene.Detail.Confirmation?.Message);
        Assert.Equal("Remove", scene.Detail.Confirmation?.ConfirmLabel);
        Assert.Contains(scene.Board.Cards, c => c.Title == "Spec sheet");

        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.DoesNotContain(scene.Board.Cards, c => c.Title == "Spec sheet");
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void MoveTo_OffersTheGroupsOfTheCardsFile_AndMovesIntoOne()
    {
        var scene = Open();
        var specs = scene.Service.CreateGroup(scene.Reference.Id, "Specs");
        scene.Detail.Refresh();
        var card = scene.Board.Cards.Single(c => c.Title == "Truss notes");

        card.PrepareMenu();
        var target = Assert.Single(card.MoveTargets);
        Assert.Equal("Specs", target.Title);
        target.MoveCommand.Execute(null);

        Assert.Equal(specs.Id, scene.Resources.GetById(card.Id)!.GroupId);
        var moved = scene.Board.Cards.Single(c => c.Title == "Truss notes");
        moved.PrepareMenu();
        Assert.Equal(["loose in this File"], moved.MoveTargets.Select(t => t.Title));
    }

    [Fact]
    public void AChipsRename_RenamesTheFile()
    {
        var scene = Open();
        var chip = scene.Board.Chips.Single(c => c.Title == "Photos");

        chip.BeginRename();
        chip.RenameTitle = "Photographs";
        Assert.True(chip.TryCommitRename());

        Assert.Equal(["All", "Reference", "Photographs"], scene.Board.Chips.Select(c => c.Title));
    }

    [Fact]
    public void AChipsDelete_AsksInTheFileSurfacesWords_AndDeletesTheFile()
    {
        var scene = Open();
        scene.Board.Chips.Single(c => c.Title == "Photos").SelectCommand.Execute(null);

        scene.Board.Chips.Single(c => c.Title == "Photos").RequestDeleteCommand.Execute(null);

        Assert.Equal(
            "Delete 'Photos'? Its 2 resources and any stored documents are deleted too.",
            scene.Detail.Confirmation?.Message);
        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal(["All", "Reference"], scene.Board.Chips.Select(c => c.Title));
        Assert.True(scene.Board.Chips[0].IsSelected);
        Assert.Equal(3, scene.Board.Cards.Count);
    }

    [Fact]
    public void AFailedSearch_IsReportedInTheDomainsWords_AndKeepsTheLastGoodCards()
    {
        var scene = Open();
        scene.Resources.NextSearchFailure = new DomainException("The search index is being rebuilt.");

        Search(scene, "truss");

        Assert.Equal("The search index is being rebuilt.", scene.Shell.Failures.Message);
        Assert.Equal(5, scene.Board.Cards.Count);
        Assert.False(scene.Board.IsSearching);
    }

    [Fact]
    public void AFailedSearch_InStorage_NeverShowsTheStoragesMessage()
    {
        var scene = Open();
        scene.Resources.NextSearchFailure =
            new Microsoft.Data.Sqlite.SqliteException("SQLite Error 5: 'database is locked'.", 5);

        Search(scene, "truss");

        Assert.Equal(
            "Couldn't search this project. The cards shown are from before the search.",
            scene.Shell.Failures.Message);
        Assert.Equal(5, scene.Board.Cards.Count);
    }

    // ---- A7: the notices in the owner's words ---------------------------------------------

    [Fact]
    public void MoveTo_WhenTheFilesGroupsCannotBeRead_SaysSo_AndOffersNoTargets()
    {
        var scene = Open();
        var card = scene.Board.Cards.Single(c => c.Title == "Truss notes");
        scene.Groups.ReadsUntilFailure = 0;

        var targets = scene.Board.MoveTargetsFor(card);

        Assert.Empty(targets);
        Assert.Equal("Couldn't read that File's groups.", scene.Shell.Failures.Message);
    }

    [Fact]
    public void DeleteFromAChip_WhenTheFileCannotBeRead_SaysSo_AndAsksNothing()
    {
        var scene = Open();
        scene.Resources.NextCountFailure = new IOException("The resources table could not be read.");

        scene.Board.Chips.Single(c => c.Title == "Photos").RequestDeleteCommand.Execute(null);

        Assert.Equal("Couldn't read that File.", scene.Shell.Failures.Message);
        Assert.Null(scene.Detail.Confirmation);
    }

    [Fact]
    public void OpenSource_OnAFolderItemMissingFromDisk_SaysSoInTheFileSurfacesWords()
    {
        var scene = Open();
        // The folder exists (a linked File needs one); the item it listed has since gone.
        var root = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"beboosted-board-folder-{Guid.NewGuid():N}")).FullName;
        try
        {
            var folder = scene.Service.CreateLinkedFile(scene.Project.Id, "Lab folder", LinkedSourceKind.Folder, root);
            scene.Resources.Add(
                ResourceOpenPathTests.FolderItem(folder.Id, "analysis", Path.Combine(root, "analysis.pdf")));
            scene.Detail.Refresh();
            var card = scene.Board.Cards.Single(c => c.Title == "analysis");

            card.OpenSourceCommand.Execute(null);

            Assert.Equal("The stored file for 'analysis' is missing from disk.", scene.Shell.Failures.Message);
            Assert.Empty(scene.Reveal.Opened);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
