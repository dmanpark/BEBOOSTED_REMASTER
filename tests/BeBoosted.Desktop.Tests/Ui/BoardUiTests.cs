using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Controls;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The Board rendered (Slice A, Task A5): its stretching grid, the seeded Physics Bridge at
/// 1440×960, and a card's round trip through the File that keeps the Board where it was.
/// </summary>
public sealed class BoardUiTests
{
    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Render(window);
    }

    private static BoardView Board(Window window)
        => Assert.Single(window.GetVisualDescendants().OfType<BoardView>(), v => v.IsEffectivelyVisible);

    private static T Named<T>(Control root, string name)
        where T : Control
        => Assert.Single(root.GetVisualDescendants().OfType<T>(), c => c.Name == name);

    /// <summary>The card buttons inside one of the Board's two regions, as laid out.</summary>
    private static List<Button> CardsIn(ItemsControl region)
        => region.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.Classes.Contains("boardCard"))
            .ToList();

    private static string TitleOf(Button card) => ((BoardCardViewModel)card.DataContext!).Title;

    // ---- StretchGridPanel ----------------------------------------------------------------

    /// <summary>Lays out <paramref name="count"/> children at <paramref name="width"/>, the panel's outer width.</summary>
    private static StretchGridPanel LaidOut(double width, int count = 9)
    {
        var panel = new StretchGridPanel();
        for (var i = 0; i < count; i++)
        {
            panel.Children.Add(new Border());
        }

        panel.Measure(new Size(width, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
        return panel;
    }

    [AvaloniaTheory]
    [InlineData(888, 4, 198)]
    [InlineData(728, 3, 216)]
    [InlineData(400, 1, 352)]
    public void TheGrid_FitsAsManyColumnsAsItCan_AndStretchesThem(double width, int columns, double cardWidth)
    {
        var panel = LaidOut(width);
        var bounds = panel.Children.Select(c => c.Bounds).ToList();

        Assert.Equal(columns, bounds.Select(b => b.X).Distinct().Count());
        Assert.All(bounds, b => Assert.Equal(cardWidth, b.Width, precision: 1));
        Assert.All(bounds, b => Assert.Equal(176, b.Height));

        // 24px on each side, 16px between columns and between rows.
        Assert.Equal(24, bounds.Min(b => b.X), precision: 1);
        Assert.Equal(width - 24, bounds.Max(b => b.Right), precision: 1);
        var rows = bounds.Select(b => b.Y).Distinct().Order().ToList();
        Assert.Equal(0, rows[0]);
        Assert.Equal(176 + 16, rows[1]);
        Assert.Equal((rows.Count * 176) + ((rows.Count - 1) * 16), panel.DesiredSize.Height);
    }

    [AvaloniaFact]
    public void TheGrid_WithNoChildren_TakesNoHeight()
    {
        var panel = LaidOut(888, count: 0);

        Assert.Equal(0, panel.DesiredSize.Height);
    }

    // ---- the seeded Board ----------------------------------------------------------------
#if DEBUG

    [AvaloniaFact]
    public void TheSeededPhysicsBridge_ShowsTwoPinnedCards_AndTheRestInTheGrid()
    {
        var shell = TestShell.Create();
        var seeded = BeBoosted.Desktop.Seeding.WorkspaceSeed.Populate(TestShell.ProjectServiceOf(shell));
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(seeded.PhysicsBridge.Id);
        Render(window);
        var board = Board(window);

        var pinnedRegion = Named<ItemsControl>(board, "PinnedCards");
        var gridRegion = Named<ItemsControl>(board, "BoardCards");
        Assert.Contains(
            board.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == "PINNED");

        // As a set: the seed pins twice in a row, and the order between two equal clocks is not
        // what this test is about.
        var pinned = CardsIn(pinnedRegion);
        Assert.Equal(
            ["Final truss design", "Spec sheet v2"],
            pinned.Select(TitleOf).Order(StringComparer.Ordinal));
        var grid = CardsIn(gridRegion);
        Assert.Equal(
            ["Balsa supplier", "Glue cure times", "Grading rubric", "Gusset template", "Joint test",
                "Lab report outline", "Truss calculator"],
            grid.Select(TitleOf).Order(StringComparer.Ordinal));

        // The 888px center: four columns of about 198px, every card 176px tall.
        Assert.Equal(4, grid.Select(c => Math.Round(c.TranslatePoint(default, board)!.Value.X)).Distinct().Count());
        Assert.All(pinned.Concat(grid), c => Assert.Equal(198, c.Bounds.Width, precision: 0));
        Assert.All(pinned.Concat(grid), c => Assert.Equal(176, c.Bounds.Height, precision: 0));

        // The chips: All, then each File; the linked one keeps its badge.
        Assert.Contains(
            board.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == "DRIVE");
        Assert.Contains(
            board.GetVisualDescendants().OfType<TextBox>(),
            t => t.IsEffectivelyVisible && t.PlaceholderText == "Search this project");
        window.Close();
    }
#endif

    // ---- open and back -------------------------------------------------------------------

    [AvaloniaFact]
    public void ACardOpensItsFile_AndBack_KeepsTheBoardsScrollChipAndQuery()
    {
        var shell = TestShell.Create();
        var service = TestShell.ProjectServiceOf(shell);
        shell.Projects.BoardSearchDelay = _ => Task.CompletedTask;
        var project = service.CreateProject("Physics Bridge");
        var reference = service.CreateFile(project.Id, "Reference", null);
        service.CreateFile(project.Id, "Photos", null);
        for (var i = 1; i <= 24; i++)
        {
            service.AddNote(reference.Id, $"Truss note {i}", $"Load case {i}.");
        }

        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(project.Id);
        Render(window);
        var board = Board(window);
        var vm = shell.Projects.Detail!.Board;
        vm.Chips.Single(c => c.Title == "Reference").SelectCommand.Execute(null);
        vm.SearchText = "truss";
        Render(window);
        var scroll = Named<ScrollViewer>(board, "BoardScroll");
        scroll.Offset = new Vector(0, 400);
        Render(window);
        Assert.Equal(400, scroll.Offset.Y);

        var card = CardsIn(Named<ItemsControl>(board, "BoardCards"))
            .First(c => c.TranslatePoint(default, scroll)!.Value.Y is >= 0 and < 400);
        var title = TitleOf(card);
        Click(window, card);

        Assert.True(shell.Projects.IsFileVisible);
        Assert.Equal(title, shell.Projects.FileDetail?.Selected?.Title);

        shell.Projects.CloseFileCommand.Execute(null);
        Render(window);

        Assert.Same(board, Board(window));
        Assert.Equal(400, Named<ScrollViewer>(board, "BoardScroll").Offset.Y);
        Assert.Equal("truss", vm.SearchText);
        Assert.True(vm.Chips.Single(c => c.Title == "Reference").IsSelected);
        Assert.Contains(
            board.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == "24 CARDS MATCH");
        window.Close();
    }

    [AvaloniaFact]
    public void AFileWithNoCards_StaysReachable_FromItsChip()
    {
        var shell = TestShell.Create();
        var service = TestShell.ProjectServiceOf(shell);
        var project = service.CreateProject("Physics Bridge");
        service.CreateFile(project.Id, "Lab notes", null);
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(project.Id);
        Render(window);
        var board = Board(window);

        Assert.Contains(
            board.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == "Nothing here yet. Add a document, link, note, or image.");
        var chip = Assert.Single(
            board.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Show cards in Lab notes");
        var menu = Assert.IsType<ContextMenu>(chip.ContextMenu);
        menu.Open(chip);
        Render(window);
        var open = Assert.Single(
            menu.Items.OfType<MenuItem>(),
            m => (m.Header as string) == "Open File");
        open.Command!.Execute(open.CommandParameter);

        Assert.Equal("Lab notes", shell.Projects.FileDetail?.Title);
        window.Close();
    }
}
