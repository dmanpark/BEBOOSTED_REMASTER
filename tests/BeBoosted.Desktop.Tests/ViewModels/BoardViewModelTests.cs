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
        ProjectFile Photos)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");

        public BoardViewModel Board => Detail.Board;
    }

    private static Scene Open(bool withCards = true)
    {
        var shell = TestShell.Create();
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
        return new Scene(shell, service, delay, project, reference, photos);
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
}
