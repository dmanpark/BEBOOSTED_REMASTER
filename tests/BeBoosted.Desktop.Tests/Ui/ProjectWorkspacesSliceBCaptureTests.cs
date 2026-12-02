#if DEBUG
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// Slice B gate captures: the Projects index (collapsed and with the Done row open), the project
/// page header, Move File to… (menu, picker, confirmation) and multi-selection with the selection
/// bar and its cascade. Runs only when BEBOOSTED_SCREENSHOT_DIR is set. Every name is the seed's
/// own fictional set. A headless ContextMenu or flyout opens at the window's top-left rather than
/// beside its owner; that placement is a headless artifact, not the app's.
/// </summary>
public sealed class ProjectWorkspacesSliceBCaptureTests
{
    private static string? OutputDirectory()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);
        return directory;
    }

    private sealed record Scene(ShellViewModel Shell, MainWindow Window, SeededWorkspace Seeded)
    {
        /// <summary>Where this scene's storage keeps the imported bytes.</summary>
        public required string StorageRoot { get; init; }

        public BoardView Board
            => Assert.Single(Window.GetVisualDescendants().OfType<BoardView>(), v => v.IsEffectivelyVisible);

        public void Close()
        {
            Window.Close();
            try
            {
                Directory.Delete(StorageRoot, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A decoded thumbnail may still hold a file open; a leftover temp folder is harmless.
            }
        }
    }

    /// <summary>The seeded workspace, on the index, or on one project's page.</summary>
    private static Scene Open(int width, int height, Func<SeededWorkspace, BeBoosted.Domain.Projects.Project?> project)
    {
        var storageRoot = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"beboosted-capture-storage-{Guid.NewGuid():N}")).FullName;
        var shell = TestShell.Create(resourceStorage: new FakeResourceStorage(storageRoot));
        var seeded = WorkspaceSeed.Populate(TestShell.ProjectServiceOf(shell));

        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.ReloadList();
        if (project(seeded) is { } opened)
        {
            shell.Projects.OpenProject(opened.Id);
        }

        Render(window);
        return new Scene(shell, window, seeded) { StorageRoot = storageRoot };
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

    private static void Click(Window window, Control control, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left, modifiers);
        window.MouseUp(centre, MouseButton.Left, modifiers);
        Render(window);
    }

    private static List<string> VisibleText(Control root)
        => root.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text!)
            .ToList();

    private static T Visible<T>(Control root, string name)
        where T : Control
        => Assert.Single(root.GetVisualDescendants().OfType<T>(), c => c.Name == name && c.IsEffectivelyVisible);

    private static Button ButtonNamed(Control root, string name)
        => Assert.Single(
            root.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);

    private static Button CardNamed(BoardView board, string title)
        => Assert.Single(
            board.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && b.Classes.Contains("boardCard")
                && ((BoardCardViewModel)b.DataContext!).Title == title);

    /// <summary>The open menu entry for a move target, wherever its popup hosts it.</summary>
    private static MenuItem EntryNamed(Window window, string title)
        => Assert.Single(
            window.GetVisualDescendants().OfType<MenuItem>(),
            m => m.IsEffectivelyVisible
                && m.DataContext is BoardMoveTargetViewModel { IsHeading: false, IsSeparator: false } t
                && t.Title == title);

    private static void AssertIndexGroups(Control index, bool doneOpen)
    {
        var text = VisibleText(index);
        Assert.Contains(text, t => t.Equals("School", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(text, t => t.Equals("Personal", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(text, t => t.Equals("No area", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("PAUSED", text);
        Assert.Contains("Done · 1", text);
        Assert.Contains("Science Notes", text);
        Assert.Contains("Stock Bot", text);
        Assert.Equal(doneOpen, text.Contains("Econ Unit 4 Review"));
        var dimmed = Assert.Single(
            index.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && b.Classes.Contains("projectCard") && b.Classes.Contains("dimmed")
                && VisibleText(b).Contains("Stock Bot"));
        Assert.Contains("PAUSED", VisibleText(dimmed));
    }

    [AvaloniaFact]
    public void CaptureTheProjectsIndex()
    {
        var directory = OutputDirectory();
        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scene = Open(width, height, _ => null);
            var index = Assert.Single(scene.Window.GetVisualDescendants().OfType<ProjectsView>(), v => v.IsEffectivelyVisible);
            Assert.False(scene.Shell.Projects.IsDoneExpanded);
            Assert.Equal("Done · 1", scene.Shell.Projects.DoneRowText);
            AssertIndexGroups(index, doneOpen: false);

            Capture(scene.Window, directory!, $"B1-projects-index-{width}x{height}.png");
            scene.Close();
        }
    }

    [AvaloniaFact]
    public void CaptureTheProjectsIndexWithDoneExpanded()
    {
        var directory = OutputDirectory();
        var scene = Open(1440, 960, _ => null);
        var index = Assert.Single(scene.Window.GetVisualDescendants().OfType<ProjectsView>(), v => v.IsEffectivelyVisible);

        Click(scene.Window, ButtonNamed(index, "Done · 1"));

        Assert.True(scene.Shell.Projects.IsDoneExpanded);
        AssertIndexGroups(index, doneOpen: true);

        Capture(scene.Window, directory!, "B1-projects-index-done-open-1440x960.png");
        scene.Close();
    }

    [AvaloniaFact]
    public void CaptureTheProjectPageHeader()
    {
        var directory = OutputDirectory();
        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scene = Open(width, height, s => s.PhysicsBridge);
            var detail = scene.Shell.Projects.Detail!;
            Assert.True(detail.HasTargetDate);

            var header = Visible<Border>(scene.Window, "ProjectHeader");
            Assert.Contains("School", VisibleText(Visible<Button>(header, "AreaChip")));
            Assert.Contains("Active", string.Concat(VisibleText(Visible<Button>(header, "StatusButton"))));
            Assert.Equal([Assert.IsType<string>(detail.TargetDateText)], VisibleText(Visible<Button>(header, "TargetDateButton")));

            Capture(scene.Window, directory!, $"B1-project-header-{width}x{height}.png");
            scene.Close();
        }
    }

    [AvaloniaFact]
    public void CaptureMoveFileFromTheChipMenu()
    {
        var directory = OutputDirectory();
        var scene = Open(1100, 720, s => s.ScienceNotes);
        var chip = ButtonNamed(scene.Board, "Show cards in Class Notes");
        var menu = Assert.IsType<ContextMenu>(chip.ContextMenu);

        // Asked for as the owner asks, so the menu reads its picker as it opens.
        chip.RaiseEvent(new ContextRequestedEventArgs());
        Render(scene.Window);
        Assert.True(menu.IsOpen);
        Assert.Equal(
            ["Open File", "Rename", "Move File to…", "Delete"],
            menu.Items.OfType<MenuItem>().Where(m => m.IsVisible).Select(m => m.Header as string ?? string.Empty));
        var move = Assert.Single(menu.Items.OfType<MenuItem>(), m => (m.Header as string) == "Move File to…");
        Assert.True(move.IsEffectivelyEnabled);

        Capture(scene.Window, directory!, "B2-move-file-menu-1100x720.png");

        // The picker: the same menu with Move File to… opened.
        move.IsSubMenuOpen = true;
        Render(scene.Window);
        var targets = Assert.IsAssignableFrom<System.Collections.IEnumerable>(move.ItemsSource)
            .OfType<BoardMoveTargetViewModel>().ToList();
        Assert.Equal(
            ["SCHOOL", "Physics Bridge", "PERSONAL", "Overgrome", "Stock Bot"],
            targets.Where(t => !t.IsSeparator).Select(t => t.Title));
        Assert.DoesNotContain(targets, t => t.Title is "Econ Unit 4 Review" or "Science Notes");
        Assert.Equal("PAUSED", Assert.Single(targets, t => t.Title == "Stock Bot").Tag);
        var shown = VisibleText(scene.Window);
        Assert.Contains("PAUSED", shown);
        Assert.All(
            targets.Where(t => !t.IsSeparator),
            t => Assert.Contains(t.Title, shown));

        Capture(scene.Window, directory!, "B2-move-file-picker-1100x720.png");

        // The confirmation: choosing a project asks on the page's card, naming the File and project.
        menu.Close();
        Render(scene.Window);
        Assert.Single(targets, t => t.Title == "Overgrome").MoveCommand.Execute(null);
        Render(scene.Window);
        var card = Visible<Border>(scene.Window, "ProjectConfirmationCard");
        var cardText = VisibleText(card);
        Assert.Contains("Move \"Class Notes\" to Overgrome? Its documents move with it.", cardText);
        Assert.Contains("Move", cardText);
        Assert.Contains("Keep", cardText);

        Capture(scene.Window, directory!, "B2-move-file-confirm-1100x720.png");
        scene.Close();
    }

    private static readonly string[] SelectedTitles =
        ["Titration lab", "Molar mass reminders", "Cell structure", "Protein folding"];

    private static void SelectFourCards(Scene scene)
    {
        foreach (var title in SelectedTitles)
        {
            Click(scene.Window, CardNamed(scene.Board, title), RawInputModifiers.Control);
        }

        var board = scene.Shell.Projects.Detail!.Board;
        Assert.Equal("4 selected", board.SelectionText);
        var text = VisibleText(scene.Board);
        Assert.Contains("4 selected", text);
        Assert.Contains("Move to…", text);
        Assert.Contains("Clear", text);
        Assert.True(ButtonNamed(scene.Board, "Move the selected cards").IsEffectivelyVisible);
        Assert.True(ButtonNamed(scene.Board, "Clear the selection").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void CaptureMultiSelectionWithTheSelectionBar()
    {
        var directory = OutputDirectory();
        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scene = Open(width, height, s => s.ScienceNotes);
            SelectFourCards(scene);

            Capture(scene.Window, directory!, $"B3-selection-bar-{width}x{height}.png");
            scene.Close();
        }
    }

    [AvaloniaFact]
    public void CaptureTheMoveToCascade()
    {
        var directory = OutputDirectory();
        var scene = Open(1100, 720, s => s.ScienceNotes);
        SelectFourCards(scene);
        var move = ButtonNamed(scene.Board, "Move the selected cards");
        Click(scene.Window, move);
        var flyout = Assert.IsType<MenuFlyout>(move.Flyout);
        Assert.True(flyout.IsOpen);

        var first = Assert.IsAssignableFrom<System.Collections.IEnumerable>(flyout.ItemsSource)
            .OfType<BoardMoveTargetViewModel>().ToList();
        // Class Notes is the only File here and the cards are already in it, so only the
        // cross-project entry is left.
        Assert.Equal(["Another project…"], first.Select(t => t.Title));

        var another = EntryNamed(scene.Window, "Another project…");
        another.IsSubMenuOpen = true;
        Render(scene.Window);
        var projects = Assert.Single(first, t => t.Title == "Another project…").Children;
        Assert.DoesNotContain(projects, t => t.Title is "Econ Unit 4 Review" or "Science Notes");
        Assert.Contains(projects, t => t.Title == "Physics Bridge");

        var bridge = EntryNamed(scene.Window, "Physics Bridge");
        bridge.IsSubMenuOpen = true;
        Render(scene.Window);
        var files = Assert.Single(projects, t => t.Title == "Physics Bridge").Children;
        Assert.Contains(files, t => t.Title == "Reference");
        Assert.Contains(files, t => t.Title == "Photos");
        Assert.Contains(files, t => t.Title == "New File…");
        var open = VisibleText(scene.Window);
        Assert.Contains("New File…", open);
        Assert.Contains("Another project…", open);

        Capture(scene.Window, directory!, "B3-move-to-cascade-1100x720.png");
        flyout.Hide();
        scene.Close();
    }
}
#endif
