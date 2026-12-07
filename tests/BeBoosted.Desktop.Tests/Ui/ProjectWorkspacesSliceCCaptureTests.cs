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
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// Slice C gate captures: the Tracker section (and with dropped items shown), the item panel, the
/// task editor's Item picker and the completion offer (toast and inline). Runs only when
/// BEBOOSTED_SCREENSHOT_DIR is set. Every name is the seed's own fictional set. A headless popup
/// opens at the window's top-left rather than beside its owner; that placement is a headless
/// artifact, not the app's.
/// </summary>
public sealed class ProjectWorkspacesSliceCCaptureTests
{
    private static string OutputDirectory()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);
        return directory!;
    }

    private sealed record Scene(MainWindow Window, ShellViewModel Shell, SeededWorkspace Seeded)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");
    }

    /// <summary>Overgrome's page, on the named rail entry.</summary>
    private static Scene OpenOvergrome(int width, int height, string? railEntry)
    {
        var shell = TestShell.Create(tasks: new InMemoryTaskRepository());
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(seeded.Overgrome.Id);
        Render(window);
        if (railEntry is not null)
        {
            shell.Projects.Detail!.SelectedRailEntry = shell.Projects.Detail.RailEntries.Single(e => e.Title == railEntry);
            Render(window);
        }

        return new Scene(window, shell, seeded);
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
        Directory.CreateDirectory(directory);
        frame.Save(Path.Combine(directory, fileName), new PngBitmapEncoderOptions());
    }

    private static void Click(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Render(window);
    }

    private static List<string> VisibleText(Visual root)
        => [.. root.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text!)];

    private static ProjectWorkspaceView Workspace(Window window)
        => Assert.Single(window.GetVisualDescendants().OfType<ProjectWorkspaceView>(), v => v.IsEffectivelyVisible);

    private static T Named<T>(Visual root, string name)
        where T : Control
        => Assert.Single(root.GetVisualDescendants().OfType<T>(), c => c.Name == name);

    private static Button VisibleButton(Visual root, string automationName)
        => Assert.Single(
            root.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == automationName);

    [AvaloniaFact]
    public void CaptureTheTrackerSection()
    {
        var directory = OutputDirectory();
        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scene = OpenOvergrome(width, height, "Mobs");
            var workspace = Workspace(scene.Window);
            var tracker = Named<TrackerSectionView>(workspace, "TrackerCenter");
            var text = VisibleText(tracker);
            foreach (var expected in new[] { "TRACKER", "NAME", "HP", "LAST WORKED", "CARDS", "NOT YET", "Show dropped" })
            {
                Assert.Contains(expected, text);
            }

            Assert.Contains("Add item", tracker.GetVisualDescendants().OfType<TextBox>().Select(t => t.PlaceholderText));
            Assert.Equal(
                ["Board", "Areas", "Mobs"],
                scene.Detail.RailEntries.Select(e => e.Title));
            Assert.Contains("Section", VisibleText(VisibleButton(workspace, "Add a section")));

            Capture(scene.Window, directory, $"C1-tracker-{width}x{height}.png");
            scene.Window.Close();
        }
    }

    [AvaloniaFact]
    public void CaptureTheTrackerWithDroppedShown()
    {
        var directory = OutputDirectory();
        var scene = OpenOvergrome(1440, 960, "Mobs");
        var sections = TestShell.SectionServiceOf(scene.Shell);
        var puffcap = sections.GetItems(scene.Seeded.Mobs.Id).Single(i => i.Title == "Puffcap");
        sections.SetItemStatus(puffcap.Id, ItemStatus.Dropped);
        scene.Detail.Refresh();
        Render(scene.Window);

        Click(scene.Window, VisibleButton(Named<TrackerSectionView>(Workspace(scene.Window), "TrackerCenter"), "Show dropped"));

        var row = Assert.Single(
            Workspace(scene.Window).GetVisualDescendants().OfType<Control>(),
            c => c.Name == "TrackerRow" && c.IsEffectivelyVisible
                && c.DataContext is TrackerRowViewModel { Title: "Puffcap" });
        Assert.False(Named<Button>(row, "StatusGlyph").IsEffectivelyEnabled);

        Capture(scene.Window, directory, "C1-tracker-dropped-1440x960.png");
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void CaptureTheItemPanel()
    {
        var directory = OutputDirectory();
        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scene = OpenOvergrome(width, height, "Mobs");
            Click(scene.Window, VisibleButton(Workspace(scene.Window), "Open Spore Crawler"));

            var panel = Named<ItemPanelView>(Workspace(scene.Window), "ItemPanelHost");
            Assert.True(panel.IsEffectivelyVisible);
            var text = VisibleText(panel);
            foreach (var expected in new[]
                     {
                         "HP", "SPEC", "SESSIONS",
                         "LINKED TASKS",
                         "Sketch the Spore Crawler", "2 of 2 sessions done", "ATTACHED", "No cards attached.",
                     })
            {
                Assert.Contains(expected, text);
            }

            Assert.Equal("Spore Crawler", Named<TextBox>(panel, "ItemTitleField").Text);
            var evidence = Named<TextBlock>(panel, "ItemEvidenceLine").Text;
            Assert.StartsWith("2 sessions", evidence);
            Assert.Contains("last ", evidence);

            Capture(scene.Window, directory, $"C2-item-panel-{width}x{height}.png");
            scene.Window.Close();
        }
    }

    private static Scene ShowToday()
    {
        var shell = TestShell.Create(tasks: new InMemoryTaskRepository());
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        shell.Calendar.UndoToastTime = UndoToastTimes.Held;
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Calendar);
        shell.Calendar.ViewKind = CalendarViewKind.Today;
        shell.Calendar.Reload();
        Render(window);
        return new Scene(window, shell, seeded);
    }

    [AvaloniaFact]
    public void CaptureTheTaskEditorItemPicker()
    {
        var directory = OutputDirectory();
        var scene = ShowToday();
        scene.Window.Width = 1100;
        scene.Window.Height = 720;
        var daily = scene.Shell.Calendar.Daily;
        var row = daily.ScheduledRows.Concat(daily.UnscheduledRows).Single(r => r.Title == "Sketch the Spore Crawler");
        // The frame sits on the Week view; the editor opens over whichever view is current.
        scene.Shell.Calendar.OpenWholeTaskEditor(row.TaskId!.Value);
        scene.Shell.Calendar.ViewKind = CalendarViewKind.Week;
        Render(scene.Window);

        var picker = Assert.Single(
            scene.Window.GetVisualDescendants().OfType<ComboBox>(), c => c.Name == "TaskItemSelector");
        Assert.Equal("Spore Crawler", Assert.IsType<ItemOptionViewModel>(picker.SelectedItem).Text);
        picker.IsDropDownOpen = true;
        Render(scene.Window);
        var options = Enumerable.Range(0, picker.ItemCount)
            .Select(index => Assert.IsType<ComboBoxItem>(picker.ContainerFromIndex(index)))
            .Select(item => Assert.IsType<ItemOptionViewModel>(item.DataContext).Text)
            .ToList();
        Assert.Equal("None", options[0]);
        Assert.Equal("DONE", options[^2]);
        Assert.Equal("Puffcap", options[^1]);

        Capture(scene.Window, directory, "C3-task-editor-item-1100x720.png");
        picker.IsDropDownOpen = false;
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void CaptureTheCompletionOfferToast()
    {
        var directory = OutputDirectory();
        var scene = ShowToday();
        var daily = scene.Shell.Calendar.Daily;
        daily.ScheduledRows.Concat(daily.UnscheduledRows)
            .Single(r => r.Title == "Sketch the Spore Crawler").ToggleDoneCommand.Execute(null);
        Render(scene.Window);

        var toast = Assert.Single(
            scene.Window.GetVisualDescendants().OfType<Border>(), b => b.Name == "UndoToast");
        Assert.True(toast.IsEffectivelyVisible);
        var text = VisibleText(toast);
        Assert.Contains("Completed \"Sketch the Spore Crawler\".", text);
        Assert.Contains("Mark \"Spore Crawler\" done", text);

        Capture(scene.Window, directory, "C4-completion-offer-1440x960.png");
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void CaptureTheInlineCompletionOffer()
    {
        var directory = OutputDirectory();
        var scene = OpenOvergrome(1440, 960, null);
        scene.Detail.Tasks.Single(r => r.Title == "Sketch the Spore Crawler").ToggleDoneCommand.Execute(null);
        Render(scene.Window);

        var offer = Assert.Single(
            Workspace(scene.Window).GetVisualDescendants().OfType<Button>(),
            b => b.Name == "CompletionOfferButton" && b.IsEffectivelyVisible);
        Assert.Contains("Mark \"Spore Crawler\" done", VisibleText(offer));

        Capture(scene.Window, directory, "C4-completion-offer-inline-1440x960.png");
        scene.Window.Close();
    }
}
#endif
