#if DEBUG
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// Slice A gate captures: the seeded Physics Bridge Board in its default state, with a search and
/// a card menu open, and with the Add flyout open. Runs only when BEBOOSTED_SCREENSHOT_DIR is set.
/// </summary>
public sealed class ProjectWorkspacesSliceACaptureTests
{
    /// <summary>Matches exactly three seeded cards (Final truss design, Joint test, Glue cure times by title).</summary>
    private const string ThreeCardQuery = "es";

    private static string? OutputDirectory()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);
        return directory;
    }

    private sealed record Scene(ShellViewModel Shell, MainWindow Window, BoardView Board, SeededWorkspace Seeded);

    private static Scene OpenPhysicsBridge(int width, int height)
    {
        var shell = TestShell.Create();
        // The injectable debounce: the search runs as soon as the text changes.
        shell.Projects.BoardSearchDelay = _ => Task.CompletedTask;
        var seeded = WorkspaceSeed.Populate(TestShell.ProjectServiceOf(shell));
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(seeded.PhysicsBridge.Id);
        Render(window);
        var board = Assert.Single(window.GetVisualDescendants().OfType<BoardView>(), v => v.IsEffectivelyVisible);
        return new Scene(shell, window, board, seeded);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Capture(Window window, string directory, string fileName)
    {
        Render(window);
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, fileName), new PngBitmapEncoderOptions());
    }

    private static List<string> VisibleText(Control root)
        => root.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && t.Text is not null)
            .Select(t => t.Text!)
            .ToList();

    private static Button CardsOf(Control board, string region, string title)
        => Assert.Single(
            board.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == region)
                .GetVisualDescendants().OfType<Button>()
                .Where(b => b.IsEffectivelyVisible && b.Classes.Contains("boardCard")),
            b => ((BoardCardViewModel)b.DataContext!).Title == title);

    [AvaloniaFact]
    public void CaptureTheBoardInItsDefaultState()
    {
        var directory = OutputDirectory();
        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scene = OpenPhysicsBridge(width, height);
            var board = scene.Shell.Projects.Detail!.Board;

            Assert.True(board.Chips.Single(c => c.Title == "All").IsSelected);
            Assert.True(board.HasPinned);
            Assert.Equal(
                ["Final truss design", "Spec sheet v2"],
                board.Pinned.Select(c => c.Title).Order(StringComparer.Ordinal));
            Assert.Equal(7, board.Cards.Count);
            Assert.Contains("PINNED", VisibleText(scene.Board));

            Capture(scene.Window, directory!, $"A1-board-{width}x{height}.png");
            scene.Window.Close();
        }
    }

    [AvaloniaFact]
    public void CaptureSearchWithACardMenuOpen()
    {
        var directory = OutputDirectory();
        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scene = OpenPhysicsBridge(width, height);
            var board = scene.Shell.Projects.Detail!.Board;

            board.SearchText = ThreeCardQuery;
            Render(scene.Window);

            Assert.Equal("3 CARDS MATCH", board.ResultText);
            Assert.Contains("3 CARDS MATCH", VisibleText(scene.Board));
            Assert.False(board.HasPinned);
            Assert.DoesNotContain("PINNED", VisibleText(scene.Board));

            // An ordinary image card: Joint test is an image and never pinned.
            var card = CardsOf(scene.Board, "BoardCards", "Joint test");
            Assert.True(((BoardCardViewModel)card.DataContext!).IsImage);
            var menu = Assert.IsType<ContextMenu>(card.ContextMenu);
            menu.Open(card);
            Render(scene.Window);

            var headers = menu.Items.OfType<MenuItem>()
                .Where(m => m.IsVisible)
                .Select(m => m.Header as string ?? string.Empty)
                .ToList();
            Assert.Equal(["Rename", "Pin", "Move to…", "Remove"], headers);

            Capture(scene.Window, directory!, $"A2-search-card-menu-{width}x{height}.png");
            menu.Close();
            scene.Window.Close();
        }
    }

    [AvaloniaFact]
    public void CaptureTheAddFlyoutOnAll()
    {
        var directory = OutputDirectory();
        var scene = OpenPhysicsBridge(1100, 720);
        var add = Assert.Single(
            scene.Board.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Add to this project");
        Assert.True(scene.Shell.Projects.Detail!.Board.Chips.Single(c => c.Title == "All").IsSelected);

        var centre = add.TranslatePoint(new Point(add.Bounds.Width / 2, add.Bounds.Height / 2), scene.Window)!.Value;
        scene.Window.MouseDown(centre, MouseButton.Left);
        scene.Window.MouseUp(centre, MouseButton.Left);
        Render(scene.Window);

        var flyout = Assert.IsType<Flyout>(add.Flyout);
        Assert.True(flyout.IsOpen);
        var content = Assert.IsAssignableFrom<Control>(flyout.Content);
        Render(scene.Window);

        var text = VisibleText(content);
        Assert.Contains("Add to which File?", text);
        Assert.Contains("Synced from Drive. Add files there.", text);
        Assert.Contains("New File…", text);
        var radios = content.GetVisualDescendants().OfType<RadioButton>()
            .ToDictionary(r => AutomationProperties.GetName(r) ?? string.Empty);
        Assert.True(radios["Add to Reference"].IsChecked);
        Assert.False(radios["Add to Lab Drive"].IsEnabled);
        Assert.Equal(
            ["Add a document", "Add a link", "Add a note", "Add an image"],
            content.GetVisualDescendants().OfType<Button>()
                .Where(b => b.IsEffectivelyVisible && b.Classes.Contains("addAction"))
                .Select(b => AutomationProperties.GetName(b)));

        Capture(scene.Window, directory!, "A3-add-flyout-1100x720.png");
        flyout.Hide();
        scene.Window.Close();
    }
}
#endif
