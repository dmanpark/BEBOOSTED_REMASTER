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
        var target = card.MoveTargets[0];
        Assert.Equal("Specs", target.Title);
        Assert.True(card.MoveTargets[1].IsSeparator);
        target.MoveCommand.Execute(null);

        Assert.Equal(specs.Id, scene.Resources.GetById(card.Id)!.GroupId);
        var moved = scene.Board.Cards.Single(c => c.Title == "Truss notes");
        moved.PrepareMenu();
        Assert.Equal("loose in this File", moved.MoveTargets[0].Title);
        Assert.True(moved.MoveTargets[1].IsSeparator);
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

    // ---- B6: moving Files and cards from the Board ---------------------------------------

    /// <summary>
    /// Other projects to move into, all fictional: Physics Bridge (the open one) and Bird
    /// Survey in School, Choir Tour and the Paused Kite Build in Personal, Garden Plan in no
    /// area, and Old Essay in School marked Done.
    /// </summary>
    private sealed record Elsewhere(Project BirdSurvey, Project ChoirTour, Project KiteBuild, Project GardenPlan, Project OldEssay);

    private static Elsewhere AddOtherProjects(Scene scene)
    {
        var school = scene.Service.CreateArea("School");
        var personal = scene.Service.CreateArea("Personal");
        scene.Service.MoveProjectToArea(scene.Project.Id, school.Id);
        var oldEssay = scene.Service.CreateProject("Old Essay", school.Id);
        scene.Service.SetProjectStatus(oldEssay.Id, ProjectStatus.Done);
        var kite = scene.Service.CreateProject("Kite Build", personal.Id);
        scene.Service.SetProjectStatus(kite.Id, ProjectStatus.Paused);
        var choir = scene.Service.CreateProject("Choir Tour", personal.Id);
        var bird = scene.Service.CreateProject("Bird Survey", school.Id);
        var garden = scene.Service.CreateProject("Garden Plan", null);
        scene.Detail.Refresh();
        return new Elsewhere(bird, choir, kite, garden, oldEssay);
    }

    /// <summary>A menu as text, one line per entry: headings as they read, separators as "-", tags after a space.</summary>
    private static List<string> Lines(IEnumerable<BoardMoveTargetViewModel> nodes)
        => nodes.Select(n => n.IsSeparator ? "-" : n.HasTag ? $"{n.Title} {n.Tag}" : n.Title).ToList();

    private static BoardMoveTargetViewModel Entry(IEnumerable<BoardMoveTargetViewModel> nodes, string title)
        => Assert.Single(nodes, n => n.Title == title);

    [Fact]
    public void MoveFileTo_ListsProjectsByArea_PausedTagged_WithoutDoneProjects_OrTheFilesOwnProject()
    {
        var scene = Open();
        AddOtherProjects(scene);
        var chip = scene.Board.Chips.Single(c => c.Title == "Photos");

        chip.PrepareMenu();

        Assert.True(chip.CanMoveFile);
        Assert.Equal(
            ["SCHOOL", "Bird Survey", "-", "PERSONAL", "Choir Tour", "Kite Build PAUSED", "-", "NO AREA", "Garden Plan"],
            Lines(chip.MoveFileTargets));
        Assert.All(chip.MoveFileTargets.Where(n => n.IsHeading || n.IsSeparator), n => Assert.False(n.IsEnabled));
        Assert.DoesNotContain(chip.MoveFileTargets, n => n.Title is "Physics Bridge" or "Old Essay");
    }

    [Fact]
    public void MoveFileTo_AsksInTheCopysWords_AndOnConfirmMovesTheFile_WithOneReloadAndOneAnnouncement()
    {
        var scene = Open();
        var others = AddOtherProjects(scene);
        var lab = scene.Service.CreateFile(scene.Project.Id, "Lab notes", null);
        scene.Service.AddNote(lab.Id, "Glue cure times", "Two hours.");
        scene.Detail.Refresh();
        var chip = scene.Board.Chips.Single(c => c.Title == "Lab notes");
        chip.SelectCommand.Execute(null);
        chip = scene.Board.Chips.Single(c => c.Title == "Lab notes");
        var counts = new Counts(scene);

        chip.PrepareMenu();
        Entry(chip.MoveFileTargets, "Garden Plan").MoveCommand.Execute(null);

        Assert.Equal("Move \"Lab notes\" to Garden Plan? Its documents move with it.", scene.Detail.Confirmation?.Message);
        Assert.Equal("Move", scene.Detail.Confirmation?.ConfirmLabel);
        Assert.Equal(scene.Project.Id, scene.Service.GetFile(lab.Id)!.ProjectId);

        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal(others.GardenPlan.Id, scene.Service.GetFile(lab.Id)!.ProjectId);
        Assert.Equal("Moved \"Lab notes\" to Garden Plan.", scene.Shell.Failures.Message);
        Assert.Equal(["All", "Reference", "Photos"], scene.Board.Chips.Select(c => c.Title));
        Assert.True(scene.Board.Chips[0].IsSelected);
        Assert.DoesNotContain(scene.Board.Cards, c => c.Title == "Glue cure times");
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void MoveFileTo_WithDocumentsStillInTheOldFolder_SaysHowManyAreWaiting()
    {
        var scene = Open();
        var others = AddOtherProjects(scene);
        var chip = scene.Board.Chips.Single(c => c.Title == "Photos");

        chip.PrepareMenu();
        Entry(chip.MoveFileTargets, "Choir Tour").MoveCommand.Execute(null);
        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal(others.ChoirTour.Id, scene.Service.GetFile(scene.Photos.Id)!.ProjectId);
        Assert.Equal(
            "Moved \"Photos\" to Choir Tour. 2 documents are in use and will move the next time BeBoosted starts.",
            scene.Shell.Failures.Message);
    }

    [Fact]
    public void MoveFileTo_WhenTheTargetWasMarkedDoneMeanwhile_SaysSoInTheDomainsWords_AndMovesNothing()
    {
        var scene = Open();
        var others = AddOtherProjects(scene);
        var chip = scene.Board.Chips.Single(c => c.Title == "Photos");
        chip.PrepareMenu();
        Entry(chip.MoveFileTargets, "Bird Survey").MoveCommand.Execute(null);
        scene.Service.SetProjectStatus(others.BirdSurvey.Id, ProjectStatus.Done);

        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal("Bird Survey is marked Done. Set it to Active or Paused first.", scene.Shell.Failures.Message);
        Assert.Equal(scene.Project.Id, scene.Service.GetFile(scene.Photos.Id)!.ProjectId);
    }

    [Fact]
    public async Task MoveFileTo_IsDisabled_WhileThatFileIsSyncing()
    {
        var drive = new TestDriveHost();
        drive.Connection.ProtectedRefreshToken = "x";
        drive.Client.SetItem(FakeDriveClient.Folder("folder123", "Lab Drive"));
        drive.Client.SetChildren("folder123", FakeDriveClient.Doc("d1", "Load test results"));
        var shell = TestShell.Create(drive: drive);
        var service = TestShell.ProjectServiceOf(shell);
        var project = service.CreateProject("Physics Bridge");
        service.CreateFile(project.Id, "Reference", null);
        service.CreateLinkedFile(project.Id, "Lab Drive", "folder123");
        service.CreateProject("Garden Plan");
        shell.Projects.OpenProject(project.Id);
        var board = shell.Projects.Detail!.Board;

        // Opening the linked File starts its sync; the gate holds it running.
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        drive.Client.ListGate = gate;
        board.Chips.Single(c => c.Title == "Lab Drive").OpenFileCommand.Execute(null);
        var sync = shell.Projects.FileDetail!.SyncOnOpenAsync();
        shell.Projects.CloseFile();
        var chip = shell.Projects.Detail!.Board.Chips.Single(c => c.Title == "Lab Drive");

        chip.PrepareMenu();
        Assert.False(chip.CanMoveFile);
        var other = shell.Projects.Detail.Board.Chips.Single(c => c.Title == "Reference");
        other.PrepareMenu();
        Assert.True(other.CanMoveFile);

        drive.Client.ListGate = null;
        gate.SetResult();
        await sync.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        chip = shell.Projects.Detail.Board.Chips.Single(c => c.Title == "Lab Drive");
        chip.PrepareMenu();

        Assert.True(chip.CanMoveFile);
    }

    private const string NoteSentence = " It's the note for the 'Bridge journal' section, which will be empty.";

    private static void ExpectNoteGone(Scene scene)
    {
        scene.Detail.Refresh();
        scene.Detail.SelectedRailEntry = scene.Detail.RailEntries.Single(e => e.Title == "Bridge journal");
        var writing = scene.Detail.Writing ?? throw new InvalidOperationException("No Writing.");
        Assert.True(writing.IsNoteGone);
        Assert.Equal("This section's note was deleted.", writing.PlainLineText);
    }

    [Fact]
    public void Remove_OnAWritingSectionsNote_AppendsTheSectionSentence_AndTheSectionShowsTheDeletedLine()
    {
        var scene = Open();
        scene.Service.CreateWritingSection(scene.Project.Id, "Bridge journal");
        scene.Detail.Refresh();
        var note = scene.Board.Cards.Single(c => c.Title == "Bridge journal");

        note.RemoveCommand.Execute(null);

        Assert.Equal(
            "Remove 'Bridge journal' from this File?" + NoteSentence,
            scene.Detail.Confirmation?.Message);

        scene.Detail.ConfirmPromptCommand.Execute(null);

        ExpectNoteGone(scene);
    }

    [Fact]
    public void Remove_OnAnOrdinaryCard_KeepsTodaysSentence_EvenWithAWritingSectionPresent()
    {
        var scene = Open();
        scene.Service.CreateWritingSection(scene.Project.Id, "Bridge journal");
        scene.Detail.Refresh();

        scene.Board.Cards.Single(c => c.Title == "Spec sheet").RemoveCommand.Execute(null);
        Assert.Equal(
            "Remove 'Spec sheet' from this File? Its stored document is deleted too.",
            scene.Detail.Confirmation?.Message);
        scene.Detail.KeepPromptCommand.Execute(null);

        scene.Board.Cards.Single(c => c.Title == "Truss calculator").RemoveCommand.Execute(null);
        Assert.Equal("Remove 'Truss calculator' from this File?", scene.Detail.Confirmation?.Message);
    }

    [Fact]
    public void Frame06Remove_OnAWritingSectionsNote_AppendsTheSectionSentence_AndTheSectionShowsTheDeletedLine()
    {
        var scene = Open();
        scene.Service.CreateWritingSection(scene.Project.Id, "Bridge journal");
        scene.Detail.Refresh();
        var chip = scene.Board.Cards.Single(c => c.Title == "Bridge journal");
        scene.Shell.Projects.OpenFile(chip.FileId);
        var frame = scene.Shell.Projects.FileDetail ?? throw new InvalidOperationException("No File open.");

        frame.RequestDeleteResource(frame.Resources.Single(r => r.Title == "Bridge journal"));

        Assert.Equal(
            "Remove 'Bridge journal' from this File?" + NoteSentence,
            frame.Confirmation?.Message);

        frame.ConfirmPromptCommand.Execute(null);

        ExpectNoteGone(scene);
    }

    [Fact]
    public void Frame06Remove_OnAnOrdinaryCard_KeepsTodaysSentence()
    {
        var scene = Open();
        scene.Service.CreateWritingSection(scene.Project.Id, "Bridge journal");
        var frame = OpenFrame06(scene, "Reference");

        frame.RequestDeleteResource(frame.Resources.Single(r => r.Title == "Spec sheet"));
        Assert.Equal(
            "Remove 'Spec sheet' from this File? Its stored document is deleted too.",
            frame.Confirmation?.Message);
        frame.KeepPromptCommand.Execute(null);

        frame.RequestDeleteResource(frame.Resources.Single(r => r.Title == "Truss calculator"));
        Assert.Equal("Remove 'Truss calculator' from this File?", frame.Confirmation?.Message);
    }

    // ---- Escape on Frame 06's card is Keep (G2) ------------------------------------------

    [Fact]
    public void ShellEscape_OnFrame06sRemoveCard_WithTheWritingNoteWarning_KeepsTheNote_AndTheFileStaysOpen()
    {
        var scene = Open();
        scene.Service.CreateWritingSection(scene.Project.Id, "Bridge journal");
        scene.Detail.Refresh();
        var chip = scene.Board.Cards.Single(c => c.Title == "Bridge journal");
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        scene.Shell.Projects.OpenFile(chip.FileId);
        var frame = scene.Shell.Projects.FileDetail ?? throw new InvalidOperationException("No File open.");
        var counts = new Counts(scene);
        frame.RequestDeleteResource(frame.Resources.Single(r => r.Title == "Bridge journal"));
        Assert.Equal("Remove 'Bridge journal' from this File?" + NoteSentence, frame.Confirmation?.Message);

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Null(frame.Confirmation);
        Assert.Same(frame, scene.Shell.Projects.FileDetail);
        Assert.Contains(frame.Resources, r => r.Title == "Bridge journal");
        Assert.Contains(scene.Service.GetResources(chip.FileId), r => r.Title == "Bridge journal");
        Assert.Equal(0, counts.Announcements);
    }

    [Fact]
    public void ShellEscape_OnFrame06sMoveFileCard_KeepsTheFileWhereItIs_AndOpen()
    {
        var scene = Open();
        AddOtherProjects(scene);
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        var file = OpenFrame06(scene, "Photos");
        var counts = new Counts(scene);
        file.PrepareMoveMenu();
        Entry(file.MoveFileTargets, "Choir Tour").MoveCommand.Execute(null);
        Assert.Equal("Move", file.Confirmation?.ConfirmLabel);

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Null(file.Confirmation);
        Assert.Same(file, scene.Shell.Projects.FileDetail);
        Assert.Equal(scene.Project.Id, scene.Service.GetFile(scene.Photos.Id)?.ProjectId);
        Assert.Equal(0, counts.Announcements);
    }

    [Fact]
    public void ShellEscape_OnFrame06sDeleteFileCard_KeepsTheFile_AndOpen()
    {
        var scene = Open();
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        var file = OpenFrame06(scene, "Photos");
        var counts = new Counts(scene);
        file.RequestDeleteCommand.Execute(null);
        Assert.Equal("Delete File", file.Confirmation?.ConfirmLabel);

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Null(file.Confirmation);
        Assert.Same(file, scene.Shell.Projects.FileDetail);
        Assert.NotNull(scene.Service.GetFile(scene.Photos.Id));
        Assert.Equal(2, scene.Service.GetResources(scene.Photos.Id).Count);
        Assert.Equal(0, counts.Announcements);
    }

    // ---- Move File to… from Frame 06's header ---------------------------------------------

    private static FileDetailViewModel OpenFrame06(Scene scene, string chipTitle)
    {
        scene.Board.Chips.Single(c => c.Title == chipTitle).OpenFileCommand.Execute(null);
        return scene.Shell.Projects.FileDetail ?? throw new InvalidOperationException("No File open.");
    }

    [Fact]
    public void Frame06sMoveFileTo_OffersTheSamePicker_WithoutDoneProjects_OrTheFilesOwnProject()
    {
        var scene = Open();
        AddOtherProjects(scene);
        var file = OpenFrame06(scene, "Photos");

        file.PrepareMoveMenu();

        Assert.True(file.CanMoveFile);
        Assert.Equal(
            ["SCHOOL", "Bird Survey", "-", "PERSONAL", "Choir Tour", "Kite Build PAUSED", "-", "NO AREA", "Garden Plan"],
            Lines(file.MoveFileTargets));
    }

    [Fact]
    public void Frame06sMoveFileTo_AsksInTheCopysWords_ThenClosesTheFile_OnTheSourceBoard_WithOneReloadAndOneAnnouncement()
    {
        var scene = Open();
        var others = AddOtherProjects(scene);
        var file = OpenFrame06(scene, "Photos");
        var counts = new Counts(scene);

        file.PrepareMoveMenu();
        Entry(file.MoveFileTargets, "Choir Tour").MoveCommand.Execute(null);

        Assert.Equal("Move \"Photos\" to Choir Tour? Its documents move with it.", file.Confirmation?.Message);
        Assert.Equal("Move", file.Confirmation?.ConfirmLabel);

        file.ConfirmPromptCommand.Execute(null);

        Assert.Equal(others.ChoirTour.Id, scene.Service.GetFile(scene.Photos.Id)!.ProjectId);
        Assert.Null(scene.Shell.Projects.FileDetail);
        Assert.True(scene.Shell.Projects.IsDetailVisible);
        Assert.Equal(scene.Project.Id, scene.Detail.Project.Id);
        Assert.Equal(["All", "Reference"], scene.Board.Chips.Select(c => c.Title));
        Assert.Equal(
            "Moved \"Photos\" to Choir Tour. 2 documents are in use and will move the next time BeBoosted starts.",
            scene.Shell.Failures.Message);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void AFileMove_WhoseRefreshFailsInStorage_StaysMoved_AndSaysTheViewCouldNotBeUpdated()
    {
        var scene = Open();
        var others = AddOtherProjects(scene);
        Search(scene, "truss");
        var chip = scene.Board.Chips.Single(c => c.Title == "Photos");
        chip.PrepareMenu();
        Entry(chip.MoveFileTargets, "Choir Tour").MoveCommand.Execute(null);

        // The move commits; the Board's search, re-run by the refresh after it, fails.
        scene.Resources.NextSearchFailure =
            new Microsoft.Data.Sqlite.SqliteException("SQLite Error 5: 'database is locked'.", 5);
        var confirm = Record.Exception(() => scene.Detail.ConfirmPromptCommand.Execute(null));

        Assert.Null(confirm);
        Assert.Equal(others.ChoirTour.Id, scene.Service.GetFile(scene.Photos.Id)!.ProjectId);
        Assert.Equal(
            "Your change was saved, but this view could not be updated. Move away and back to see the current state.",
            scene.Shell.Failures.Message);
    }

    [Fact]
    public void Frame06sMoveFileTo_WhoseRefreshFails_StillLeavesTheFile_AndSaysTheViewCouldNotBeUpdated()
    {
        var scene = Open();
        var others = AddOtherProjects(scene);
        Search(scene, "truss");
        var file = OpenFrame06(scene, "Photos");
        file.PrepareMoveMenu();
        Entry(file.MoveFileTargets, "Choir Tour").MoveCommand.Execute(null);

        scene.Resources.NextSearchFailure =
            new Microsoft.Data.Sqlite.SqliteException("SQLite Error 5: 'database is locked'.", 5);
        var confirm = Record.Exception(() => file.ConfirmPromptCommand.Execute(null));

        Assert.Null(confirm);
        Assert.Null(scene.Shell.Projects.FileDetail);
        Assert.Equal(others.ChoirTour.Id, scene.Service.GetFile(scene.Photos.Id)!.ProjectId);
        Assert.Equal(
            "Your change was saved, but this view could not be updated. Move away and back to see the current state.",
            scene.Shell.Failures.Message);
    }

    [Fact]
    public void Frame06sMoveFileTo_WhenRefused_KeepsTheFileOpen_WithTheRefusal()
    {
        var scene = Open();
        var others = AddOtherProjects(scene);
        var file = OpenFrame06(scene, "Photos");
        file.PrepareMoveMenu();
        Entry(file.MoveFileTargets, "Bird Survey").MoveCommand.Execute(null);
        scene.Service.SetProjectStatus(others.BirdSurvey.Id, ProjectStatus.Done);

        file.ConfirmPromptCommand.Execute(null);

        Assert.Same(file, scene.Shell.Projects.FileDetail);
        Assert.Equal("Bird Survey is marked Done. Set it to Active or Paused first.", scene.Shell.Failures.Message);
        Assert.Equal(scene.Project.Id, scene.Service.GetFile(scene.Photos.Id)!.ProjectId);
    }

    [Fact]
    public async Task Frame06sMoveFileTo_IsDisabled_WhileTheFileIsSyncing()
    {
        var drive = new TestDriveHost();
        drive.Connection.ProtectedRefreshToken = "x";
        drive.Client.SetItem(FakeDriveClient.Folder("folder123", "Lab Drive"));
        drive.Client.SetChildren("folder123", FakeDriveClient.Doc("d1", "Load test results"));
        var shell = TestShell.Create(drive: drive);
        var service = TestShell.ProjectServiceOf(shell);
        var project = service.CreateProject("Physics Bridge");
        service.CreateLinkedFile(project.Id, "Lab Drive", "folder123");
        service.CreateProject("Garden Plan");
        shell.Projects.OpenProject(project.Id);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        drive.Client.ListGate = gate;
        shell.Projects.Detail!.Board.Chips.Single(c => c.Title == "Lab Drive").OpenFileCommand.Execute(null);
        var file = shell.Projects.FileDetail!;
        var sync = file.SyncOnOpenAsync();

        file.PrepareMoveMenu();
        Assert.False(file.CanMoveFile);

        drive.Client.ListGate = null;
        gate.SetResult();
        await sync.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        file.PrepareMoveMenu();

        Assert.True(file.CanMoveFile);
    }

    // ---- selection ------------------------------------------------------------------------

    private static BoardCardViewModel Card(Scene scene, string title)
        => scene.Board.Pinned.Concat(scene.Board.Cards).Single(c => c.Title == title);

    /// <summary>The Board's visible order: the pinned row, then the grid.</summary>
    private static List<string> Visible(Scene scene)
        => scene.Board.Pinned.Concat(scene.Board.Cards).Select(c => c.Title).ToList();

    private static List<string> Selected(Scene scene)
        => scene.Board.Pinned.Concat(scene.Board.Cards).Where(c => c.IsSelected).Select(c => c.Title).ToList();

    [Fact]
    public void CtrlClick_TogglesACard_AndTheBarCountsTheSelection()
    {
        var scene = Open();
        Assert.False(scene.Board.HasSelection);

        scene.Board.ToggleSelection(Card(scene, "Truss notes"));
        scene.Board.ToggleSelection(Card(scene, "Joint test"));

        Assert.True(scene.Board.HasSelection);
        Assert.Equal("2 selected", scene.Board.SelectionText);
        Assert.Equal(["Joint test", "Truss notes"], Selected(scene).Order());

        scene.Board.ToggleSelection(Card(scene, "Truss notes"));

        Assert.Equal(["Joint test"], Selected(scene));
        Assert.Equal("1 selected", scene.Board.SelectionText);
    }

    [Fact]
    public void ShiftClick_ExtendsARange_InTheBoardsVisibleOrder_PinnedRowFirst()
    {
        var scene = Open();
        scene.Service.PinResource(scene.Board.Cards.Single(c => c.Title == "Spec sheet").Id);
        scene.Detail.Refresh();
        var order = Visible(scene);
        Assert.Equal("Spec sheet", order[0]);

        scene.Board.ToggleSelection(Card(scene, order[0]));
        scene.Board.ExtendSelection(Card(scene, order[2]));

        Assert.Equal(order.Take(3), Selected(scene));

        // From the same anchor the other way: a range never shrinks what is already selected.
        scene.Board.ToggleSelection(Card(scene, order[4]));
        scene.Board.ExtendSelection(Card(scene, order[3]));

        Assert.Equal(order.Take(5), Selected(scene));
    }

    [Fact]
    public void ShiftClick_WithNothingSelected_SelectsThatCard()
    {
        var scene = Open();

        scene.Board.ExtendSelection(Card(scene, "Joint test"));

        Assert.Equal(["Joint test"], Selected(scene));
    }

    [Fact]
    public void Clear_EmptiesTheSelection_AndASelectionSurvivesAReload()
    {
        var scene = Open();
        scene.Board.ToggleSelection(Card(scene, "Truss notes"));
        scene.Detail.Refresh();

        Assert.Equal(["Truss notes"], Selected(scene));

        scene.Board.ClearSelectionCommand.Execute(null);

        Assert.False(scene.Board.HasSelection);
        Assert.Empty(Selected(scene));
    }

    [Fact]
    public void Escape_ClosesWhatIsOpenAboveTheBoardFirst_ThenClearsTheSelection()
    {
        var scene = Open();
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        scene.Shell.Projects.OpenProject(scene.Project.Id);
        scene.Board.ToggleSelection(Card(scene, "Truss notes"));
        scene.Shell.IsInboxOpen = true;

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.False(scene.Shell.IsInboxOpen);
        Assert.True(scene.Board.HasSelection);

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.False(scene.Board.HasSelection);
    }

    // ---- the cascade ----------------------------------------------------------------------

    [Fact]
    public void TheSelectionsMoveTo_OffersThisProjectsOtherFiles_ThenAnotherProject_ByArea_ThenItsFiles_AndNewFile()
    {
        var scene = Open();
        var others = AddOtherProjects(scene);
        scene.Service.CreateGroup(scene.Reference.Id, "Specs");
        scene.Service.CreateLinkedFile(scene.Project.Id, "Lab Drive", "drive-folder");
        scene.Service.CreateFile(others.ChoirTour.Id, "Programme", null);
        scene.Service.CreateFile(others.ChoirTour.Id, "Venues", null);
        scene.Service.CreateLinkedFile(others.ChoirTour.Id, "Tour Drive", "tour-folder");
        scene.Detail.Refresh();
        scene.Board.ToggleSelection(Card(scene, "Truss notes"));
        scene.Board.ToggleSelection(Card(scene, "Truss calculator"));

        scene.Board.PrepareSelectionMenu();

        // Several cards: no groups (they are one File's), no linked Files (their source owns them).
        var menu = scene.Board.SelectionMoveTargets;
        Assert.Equal(["THIS PROJECT", "Photos", "-", "Another project…"], Lines(menu));
        var another = Entry(menu, "Another project…");
        Assert.Equal(
            ["SCHOOL", "Bird Survey", "-", "PERSONAL", "Choir Tour", "Kite Build PAUSED", "-", "NO AREA", "Garden Plan"],
            Lines(another.Children));
        Assert.Equal(["Programme", "Venues", "-", "New File…"], Lines(Entry(another.Children, "Choir Tour").Children));
        Assert.Equal(["New File…"], Lines(Entry(another.Children, "Garden Plan").Children));
    }

    [Fact]
    public void ACardsMoveTo_StartsWithTheGroupsOfItsFile_ThenTheSameCascade()
    {
        var scene = Open();
        AddOtherProjects(scene);
        scene.Service.CreateGroup(scene.Reference.Id, "Specs");
        scene.Detail.Refresh();
        var card = Card(scene, "Truss notes");

        card.PrepareMenu();

        Assert.Equal(["Specs", "-", "THIS PROJECT", "Photos", "-", "Another project…"], Lines(card.MoveTargets));
    }

    [Fact]
    public void MovingTheSelection_ToAnotherFileHere_SaysSo_ClearsTheSelection_WithOneReloadAndOneAnnouncement()
    {
        var scene = Open();
        scene.Board.ToggleSelection(Card(scene, "Truss notes"));
        scene.Board.ToggleSelection(Card(scene, "Truss calculator"));
        var counts = new Counts(scene);

        scene.Board.PrepareSelectionMenu();
        Entry(scene.Board.SelectionMoveTargets, "Photos").MoveCommand.Execute(null);

        Assert.Equal("Moved 2 cards to Photos in Physics Bridge.", scene.Shell.Failures.Message);
        Assert.All(
            scene.Board.Cards.Where(c => c.Title is "Truss notes" or "Truss calculator"),
            c => Assert.Equal(scene.Photos.Id, c.FileId));
        Assert.False(scene.Board.HasSelection);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void MovingCards_ToAnotherProjectsFile_SaysHowManyDocumentsAreWaiting()
    {
        var scene = Open();
        var others = AddOtherProjects(scene);
        var programme = scene.Service.CreateFile(others.ChoirTour.Id, "Programme", null);
        scene.Detail.Refresh();
        scene.Board.ToggleSelection(Card(scene, "Spec sheet"));
        scene.Board.ToggleSelection(Card(scene, "Truss notes"));

        scene.Board.PrepareSelectionMenu();
        var another = Entry(scene.Board.SelectionMoveTargets, "Another project…");
        Entry(Entry(another.Children, "Choir Tour").Children, "Programme").MoveCommand.Execute(null);

        Assert.Equal(
            "Moved 2 cards to Programme in Choir Tour. 1 document is in use and will move the next time BeBoosted starts.",
            scene.Shell.Failures.Message);
        Assert.Equal(2, scene.Service.GetResources(programme.Id).Count);
        Assert.DoesNotContain(scene.Board.Cards, c => c.Title is "Spec sheet" or "Truss notes");
    }

    // ---- Attachments (Slice D): a move out of the project detaches -------------------------

    /// <summary>A Tracker "Materials" in Physics Bridge with two items; attaches the named Reference cards to them.</summary>
    private static (BeBoosted.Domain.Projects.Sections.SectionItem Balsa, BeBoosted.Domain.Projects.Sections.SectionItem Glue) AttachReferenceCards(
        Scene scene, params (string Card, bool ToBoth)[] cards)
    {
        var sections = TestShell.SectionServiceOf(scene.Shell);
        var materials = sections.CreateSection(
            scene.Project.Id, BeBoosted.Domain.Projects.Sections.SectionKind.Tracker, "Materials", "Qty");
        var balsa = sections.CreateItem(materials.Id, "Balsa strips");
        var glue = sections.CreateItem(materials.Id, "Wood glue");
        foreach (var (title, toBoth) in cards)
        {
            var id = scene.Service.GetResources(scene.Reference.Id).Single(r => r.Title == title).Id;
            sections.AttachCard(balsa.Id, id);
            if (toBoth)
            {
                sections.AttachCard(glue.Id, id);
            }
        }

        return (balsa, glue);
    }

    [Fact]
    public void MoveFileTo_WithCardsAttachedToItems_AsksWithTheAttachmentsLine_AndOnConfirmDetachesThem()
    {
        var scene = Open();
        var others = AddOtherProjects(scene);
        var (balsa, glue) = AttachReferenceCards(scene, ("Truss notes", true), ("Spec sheet", false));
        var chip = scene.Board.Chips.Single(c => c.Title == "Reference");

        chip.PrepareMenu();
        Entry(chip.MoveFileTargets, "Garden Plan").MoveCommand.Execute(null);

        Assert.Equal(
            "Move \"Reference\" to Garden Plan? Its documents move with it. 2 cards attached to items in Physics Bridge will be detached.",
            scene.Detail.Confirmation?.Message);

        scene.Detail.ConfirmPromptCommand.Execute(null);

        var sections = TestShell.SectionServiceOf(scene.Shell);
        Assert.Equal(others.GardenPlan.Id, scene.Service.GetFile(scene.Reference.Id)!.ProjectId);
        Assert.Empty(sections.GetAttachedCards(balsa.Id));
        Assert.Empty(sections.GetAttachedCards(glue.Id));
    }

    [Fact]
    public void Frame06sMoveFileTo_WithOneAttachedCard_SaysSoInTheSingular()
    {
        var scene = Open();
        AddOtherProjects(scene);
        AttachReferenceCards(scene, ("Truss notes", true));
        var file = OpenFrame06(scene, "Reference");

        file.PrepareMoveMenu();
        Entry(file.MoveFileTargets, "Choir Tour").MoveCommand.Execute(null);

        Assert.Equal(
            "Move \"Reference\" to Choir Tour? Its documents move with it. 1 card attached to items in Physics Bridge will be detached.",
            file.Confirmation?.Message);
    }

    [Fact]
    public void MoveFileTo_AFileDeletedSinceTheMenuOpened_SaysSo_AndAsksNothing()
    {
        var scene = Open();
        AddOtherProjects(scene);
        var chip = scene.Board.Chips.Single(c => c.Title == "Reference");
        chip.PrepareMenu();
        scene.Service.DeleteFile(scene.Reference.Id);

        Entry(chip.MoveFileTargets, "Garden Plan").MoveCommand.Execute(null);

        Assert.Null(scene.Detail.Confirmation);
        Assert.Equal("That file no longer exists.", scene.Shell.Failures.Message);
    }

    [Fact]
    public void MovingCardsToAnotherProject_DetachesThemFromThisProjectsItems_AndTheNoticeSaysHowMany()
    {
        var scene = Open();
        var others = AddOtherProjects(scene);
        var programme = scene.Service.CreateFile(others.ChoirTour.Id, "Programme", null);
        var (balsa, _) = AttachReferenceCards(scene, ("Truss notes", true), ("Truss calculator", false));
        scene.Detail.Refresh();
        scene.Board.ToggleSelection(Card(scene, "Truss notes"));
        scene.Board.ToggleSelection(Card(scene, "Truss calculator"));

        scene.Board.PrepareSelectionMenu();
        var another = Entry(scene.Board.SelectionMoveTargets, "Another project…");
        Entry(Entry(another.Children, "Choir Tour").Children, "Programme").MoveCommand.Execute(null);

        Assert.Equal(
            "Moved 2 cards to Programme in Choir Tour. 2 cards were detached from items in Physics Bridge.",
            scene.Shell.Failures.Message);
        Assert.Empty(TestShell.SectionServiceOf(scene.Shell).GetAttachedCards(balsa.Id));
    }

    [Fact]
    public void MovingAWritingSectionsNoteToAnotherProject_IsRefusedInTheCopysWords_AndNothingMoves()
    {
        var scene = Open();
        var others = AddOtherProjects(scene);
        var programme = scene.Service.CreateFile(others.ChoirTour.Id, "Programme", null);
        scene.Service.CreateWritingSection(scene.Project.Id, "Bridge journal");
        scene.Detail.Refresh();
        var note = Card(scene, "Bridge journal");
        var home = note.FileId;
        scene.Board.ToggleSelection(note);

        scene.Board.PrepareSelectionMenu();
        var another = Entry(scene.Board.SelectionMoveTargets, "Another project…");
        Entry(Entry(another.Children, "Choir Tour").Children, "Programme").MoveCommand.Execute(null);

        Assert.Equal(
            "'Bridge journal' is the note for the 'Bridge journal' section, so it can't move to another project.",
            scene.Shell.Failures.Message);
        Assert.Equal(home, Card(scene, "Bridge journal").FileId);
        Assert.Empty(scene.Service.GetResources(programme.Id));
    }

    [Fact]
    public void MovingOneAttachedCardToAnotherProject_SaysSoInTheSingular()
    {
        var scene = Open();
        AddOtherProjects(scene);
        AttachReferenceCards(scene, ("Truss notes", true));
        scene.Board.ToggleSelection(Card(scene, "Truss notes"));
        var counts = new Counts(scene);

        scene.Board.PrepareSelectionMenu();
        var another = Entry(scene.Board.SelectionMoveTargets, "Another project…");
        Entry(Entry(another.Children, "Garden Plan").Children, "New File…").MoveCommand.Execute(null);
        scene.Board.MoveNewFileTitle = "Soil notes";
        Assert.True(scene.Board.TryMoveToNewFile());

        Assert.Equal(
            "Moved 1 card to Soil notes in Garden Plan. 1 card was detached from items in Physics Bridge.",
            scene.Shell.Failures.Message);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void MovingAnAttachedCardToAnotherFileOfThisProject_KeepsItAttached_AndSaysNothingAboutIt()
    {
        var scene = Open();
        var (balsa, _) = AttachReferenceCards(scene, ("Truss notes", false));
        scene.Board.ToggleSelection(Card(scene, "Truss notes"));

        scene.Board.PrepareSelectionMenu();
        Entry(scene.Board.SelectionMoveTargets, "Photos").MoveCommand.Execute(null);

        Assert.Equal("Moved 1 card to Photos in Physics Bridge.", scene.Shell.Failures.Message);
        Assert.Single(TestShell.SectionServiceOf(scene.Shell).GetAttachedCards(balsa.Id));
    }

    [Theory]
    [InlineData(1, "1 document is in use and will move the next time BeBoosted starts.")]
    [InlineData(2, "2 documents are in use and will move the next time BeBoosted starts.")]
    public void TheWaitingTail_IsSingularForOneDocument_AndPluralOtherwise(int waiting, string expected)
        => Assert.Equal(expected, ProjectsViewModel.WaitingText(waiting));

    [Fact]
    public void MovingCards_ToANewFileInAnotherProject_CreatesItThere_AndMovesThem()
    {
        var scene = Open();
        var others = AddOtherProjects(scene);
        scene.Board.ToggleSelection(Card(scene, "Truss notes"));
        var counts = new Counts(scene);

        scene.Board.PrepareSelectionMenu();
        var another = Entry(scene.Board.SelectionMoveTargets, "Another project…");
        Entry(Entry(another.Children, "Garden Plan").Children, "New File…").MoveCommand.Execute(null);

        Assert.True(scene.Board.IsNamingMoveFile);
        scene.Board.MoveNewFileTitle = "Soil notes";
        Assert.True(scene.Board.TryMoveToNewFile());

        Assert.False(scene.Board.IsNamingMoveFile);
        var created = Assert.Single(scene.Service.GetFiles(others.GardenPlan.Id));
        Assert.Equal("Soil notes", created.Title);
        Assert.Equal(["Truss notes"], scene.Service.GetResources(created.Id).Select(r => r.Title));
        Assert.Equal("Moved 1 card to Soil notes in Garden Plan.", scene.Shell.Failures.Message);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void ARefusedMoveToANewFile_LeavesNoFileBehind()
    {
        var scene = Open();
        var others = AddOtherProjects(scene);
        AddDriveFile(scene);
        scene.Board.ToggleSelection(Card(scene, "Truss notes"));
        scene.Board.ToggleSelection(Card(scene, "Load test results"));

        scene.Board.PrepareSelectionMenu();
        var another = Entry(scene.Board.SelectionMoveTargets, "Another project…");
        Entry(Entry(another.Children, "Garden Plan").Children, "New File…").MoveCommand.Execute(null);
        scene.Board.MoveNewFileTitle = "Soil notes";

        Assert.False(scene.Board.TryMoveToNewFile());

        Assert.Equal(
            "\"Load test results\" is synced from Drive, so it can't move. Nothing was moved.",
            scene.Shell.Failures.Message);
        Assert.Empty(scene.Service.GetFiles(others.GardenPlan.Id));
        Assert.True(scene.Board.IsNamingMoveFile);
        Assert.Equal(scene.Reference.Id, Card(scene, "Truss notes").FileId);
    }

    [Fact]
    public void MovingASelectionWithALinkedCard_IsRefusedWhole_InTheCopysWords()
    {
        var scene = Open();
        AddDriveFile(scene);
        scene.Board.ToggleSelection(Card(scene, "Truss notes"));
        scene.Board.ToggleSelection(Card(scene, "Load test results"));

        scene.Board.PrepareSelectionMenu();
        Entry(scene.Board.SelectionMoveTargets, "Photos").MoveCommand.Execute(null);

        Assert.Equal(
            "\"Load test results\" is synced from Drive, so it can't move. Nothing was moved.",
            scene.Shell.Failures.Message);
        Assert.Equal(scene.Reference.Id, Card(scene, "Truss notes").FileId);
        Assert.Equal("2 selected", scene.Board.SelectionText);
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
