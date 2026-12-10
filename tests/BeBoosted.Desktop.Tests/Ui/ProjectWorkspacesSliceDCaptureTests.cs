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
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// Slice D gate captures: the Sequence, the Log and the Writing section, the item panel with
/// attached cards, the Move File confirmation's attachments line and the + Section flyout. Runs
/// only when BEBOOSTED_SCREENSHOT_DIR is set. The data is the whole <c>bb seed</c> sample set;
/// every name is the seed's own fictional set. A headless ContextMenu or flyout opens at the
/// window's top-left rather than beside its owner; that placement is a headless artifact, not the app's.
/// </summary>
public sealed class ProjectWorkspacesSliceDCaptureTests
{
    private static string OutputDirectory()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);
        return directory!;
    }

    private sealed record Scene(MainWindow Window, ShellViewModel Shell, SeededWorkspace Seeded, string StorageRoot)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");

        public SeededSliceD SliceD => Seeded.SliceD ?? throw new InvalidOperationException("The seed stopped at Slice C.");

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

    /// <summary>The whole sample set, on <paramref name="project"/>'s page at the named rail entry.</summary>
    private static Scene Open(
        int width, int height, Func<SeededWorkspace, Project> project, string? railEntry,
        InMemoryResourceRepository? resources = null)
    {
        var storageRoot = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"beboosted-capture-storage-{Guid.NewGuid():N}")).FullName;
        var shell = TestShell.Create(
            tasks: new InMemoryTaskRepository(), resourceStorage: new FakeResourceStorage(storageRoot),
            resources: resources);
        var seeded = TestShell.SeedWorkspaces(shell);
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(project(seeded).Id);
        Render(window);
        if (railEntry is not null)
        {
            shell.Projects.Detail!.SelectedRailEntry = shell.Projects.Detail.RailEntries.Single(e => e.Title == railEntry);
            Render(window);
        }

        return new Scene(window, shell, seeded, storageRoot);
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

    private static T Visible<T>(Visual root, string name)
        where T : Control
        => Assert.Single(root.GetVisualDescendants().OfType<T>(), c => c.Name == name && c.IsEffectivelyVisible);

    private static Button VisibleButton(Visual root, string automationName)
        => Assert.Single(
            root.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == automationName);

    private static List<Control> StepRows(Window window)
        => [.. Named<SequenceSectionView>(Workspace(window), "SequenceCenter").GetVisualDescendants().OfType<Control>()
            .Where(c => c.Name == "SequenceRow" && c.IsEffectivelyVisible)
            .OrderBy(c => c.TranslatePoint(default, window)!.Value.Y)];

    private static Control StepRow(Window window, string title)
        => Assert.Single(StepRows(window), r => ((SequenceStepViewModel)r.DataContext!).Title == title);

    private static List<string> FlyoutTexts(Window window)
        => [.. window.GetVisualDescendants().OfType<FlyoutPresenter>().Where(p => p.IsEffectivelyVisible)
            .SelectMany(p => p.GetVisualDescendants().OfType<TextBlock>())
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!)];

    [AvaloniaFact]
    public void CaptureTheSequence()
    {
        var directory = OutputDirectory();
        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scene = Open(width, height, s => s.PhysicsBridge, "Build procedure");
            Click(scene.Window, VisibleButton(
                StepRow(scene.Window, "Write up the lab report"), "Show details of Write up the lab report"));

            var rows = StepRows(scene.Window);
            Assert.Equal(
                ["01", "02", "03", "04", "05", "06", "07", "08"],
                rows.Select(r => Named<TextBlock>(r, "StepNumber").Text));
            Assert.Equal(
                [true, true, true, false, false, false, false, false],
                rows.Select(r => Named<TextBlock>(r, "StepTitle").Classes.Contains("secondary")));

            var expanded = VisibleText(StepRow(scene.Window, "Write up the lab report"));
            Assert.Contains("Intro, method, a results table, then one paragraph on how it failed.", expanded);
            Assert.Contains("Write the lab report intro", expanded);
            Assert.Contains("THU 3:00 – 4:30 PM", expanded);

            var chip = Visible<Border>(StepRow(scene.Window, "Cut gussets from the template"), "StepAttachedChip");
            Assert.Contains("Gusset template", VisibleText(chip));
            Assert.Contains("PDF", VisibleText(chip));

            Capture(scene.Window, directory, $"D1-sequence-{width}x{height}.png");
            scene.Close();
        }
    }

    [AvaloniaFact]
    public void CaptureTheLog()
    {
        var directory = OutputDirectory();
        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scene = Open(width, height, s => s.PhysicsBridge, "Load tests");
            var log = Named<LogSectionView>(Workspace(scene.Window), "LogCenter");
            Assert.True(log.IsEffectivelyVisible);

            Assert.Equal("LATEST 28 kg · BEST 31 kg", Named<TextBlock>(log, "LogSummary").Text);
            Assert.Contains("AUG 11", VisibleText(Named<Button>(log, "EntryDateButton")));
            Assert.Equal("kg", Named<TextBox>(log, "AddEntryResult").PlaceholderText);

            var rows = log.GetVisualDescendants().OfType<Control>()
                .Where(c => c.Name == "LogRow" && c.IsEffectivelyVisible)
                .OrderBy(c => c.TranslatePoint(default, scene.Window)!.Value.Y)
                .ToList();
            Assert.Equal(
                ["Test 4 · full bridge v2", "Test 3 · full bridge v1", "Test 2 · single truss", "Test 1 · prototype"],
                rows.Select(r => Named<TextBlock>(r, "EntryTitle").Text));
            Assert.Equal(
                ["28 kg", "31 kg", "19 kg", "12 kg"],
                rows.Select(r => Named<TextBlock>(r, "EntryResult").Text));
            Assert.Single(rows, r => Named<TextBlock>(r, "EntryNote").IsEffectivelyVisible);
            Assert.Contains(
                "Snapped at the left gusset. The glue joint failed, not the wood.",
                VisibleText(rows[0]));

            Capture(scene.Window, directory, $"D2-log-{width}x{height}.png");
            scene.Close();
        }
    }

    [AvaloniaFact]
    public void CaptureTheWritingSection()
    {
        var directory = OutputDirectory();
        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scene = Open(width, height, s => s.Overgrome, "Story");
            var writing = Named<WritingSectionView>(Workspace(scene.Window), "WritingCenter");
            Assert.True(writing.IsEffectivelyVisible);
            Assert.Equal("Story", Named<TextBlock>(writing, "WritingTitle").Text);
            Assert.Equal("WRITING · EDITED AUG 11", Named<TextBlock>(writing, "WritingMeta").Text);
            var reader = Named<NoteReaderView>(writing, "WritingReader");
            Assert.True(reader.IsEffectivelyVisible);
            Assert.StartsWith(
                "Placeholder story text.", Named<SelectableTextBlock>(reader, "NoteText").Inlines?.Text, StringComparison.Ordinal);
            Assert.Equal(["Board", "Areas", "Mobs", "Story"], scene.Detail.RailEntries.Select(e => e.Title));

            Capture(scene.Window, directory, $"D3-writing-{width}x{height}.png");
            scene.Close();
        }
    }

    [AvaloniaFact]
    public void CaptureTheItemPanelWithAttachedCards()
    {
        var directory = OutputDirectory();
        var scene = Open(1440, 960, s => s.Overgrome, "Mobs");
        Click(scene.Window, VisibleButton(Workspace(scene.Window), "Open Mycelium Knight"));

        var panel = Named<ItemPanelView>(Workspace(scene.Window), "ItemPanelHost");
        Assert.True(panel.IsEffectivelyVisible);
        Assert.Equal("Mycelium Knight", Named<TextBox>(panel, "ItemTitleField").Text);
        var text = VisibleText(panel);
        foreach (var expected in new[] { "ATTACHED", "Knight silhouette", "Knight armor study", "IMAGE", "Attach card" })
        {
            Assert.Contains(expected, text);
        }

        Assert.DoesNotContain("No cards attached.", text);
        Assert.True(VisibleButton(panel, "Attach card").IsEffectivelyEnabled);

        Capture(scene.Window, directory, "D4-item-attached-1440x960.png");
        scene.Close();
    }

    [AvaloniaFact]
    public void CaptureTheMoveFileConfirmationWithAttachments()
    {
        var directory = OutputDirectory();
        var scene = Open(1100, 720, s => s.Overgrome, null);
        var board = Assert.Single(scene.Window.GetVisualDescendants().OfType<BoardView>(), v => v.IsEffectivelyVisible);
        var chip = VisibleButton(board, $"Show cards in {scene.SliceD.ConceptArt.Title}");
        var menu = Assert.IsType<ContextMenu>(chip.ContextMenu);
        chip.RaiseEvent(new ContextRequestedEventArgs());
        Render(scene.Window);
        var move = Assert.Single(menu.Items.OfType<MenuItem>(), m => (m.Header as string) == "Move File to…");
        var targets = Assert.IsAssignableFrom<System.Collections.IEnumerable>(move.ItemsSource)
            .OfType<BoardMoveTargetViewModel>().ToList();
        menu.Close();
        Render(scene.Window);

        Assert.Single(targets, t => t.Title == "Physics Bridge").MoveCommand.Execute(null);
        Render(scene.Window);

        var card = Visible<Border>(scene.Window, "ProjectConfirmationCard");
        var cardText = VisibleText(card);
        Assert.Contains(
            "Move \"Concept art\" to Physics Bridge? Its documents move with it. "
                + "2 cards attached to items in Overgrome will be detached.",
            cardText);
        Assert.Contains("Move", cardText);
        Assert.Contains("Keep", cardText);

        Capture(scene.Window, directory, "D5-move-file-attachments-1100x720.png");
        scene.Close();
    }

    [AvaloniaFact]
    public void CaptureTheSectionFlyout()
    {
        var directory = OutputDirectory();
        var scene = Open(1100, 720, s => s.PhysicsBridge, null);
        Click(scene.Window, VisibleButton(Named<Border>(Workspace(scene.Window), "SectionRail"), "Add a section"));

        var texts = FlyoutTexts(scene.Window);
        foreach (var kind in new[]
                 {
                     "Tracker · Named items with a status", "Sequence · Steps in order",
                     "Log · Dated entries with a result", "Writing · One long note",
                 })
        {
            Assert.Contains(kind, texts);
        }

        Capture(scene.Window, directory, "D6-section-flyout-1100x720.png");
        scene.Close();
    }

    private static Control LogRow(Window window, string title)
        => Assert.Single(
            Named<LogSectionView>(Workspace(window), "LogCenter").GetVisualDescendants().OfType<Control>(),
            c => c.Name == "LogRow" && c.IsEffectivelyVisible && c.DataContext is LogEntryRowViewModel { Title: var shown } && shown == title);

    private static Control TrackerRow(Window window, string title)
        => Assert.Single(
            Named<TrackerSectionView>(Workspace(window), "TrackerCenter").GetVisualDescendants().OfType<Control>(),
            c => c.Name == "TrackerRow" && c.IsEffectivelyVisible && c.DataContext is TrackerRowViewModel { Title: var shown } && shown == title);

    /// <summary>Opens a row's context menu and runs the named item, as the menu would.</summary>
    private static void RunRowMenuItem(Window window, Control row, string header)
    {
        var menu = Assert.IsType<ContextMenu>(row.ContextMenu);
        row.RaiseEvent(new ContextRequestedEventArgs());
        Render(window);
        Assert.True(menu.IsOpen);
        var item = Assert.Single(menu.Items.OfType<MenuItem>(), m => (m.Header as string) == header);
        item.Command!.Execute(item.CommandParameter);
        menu.Close();
        Render(window);
    }

    private const string Typed = "Character A found the knight asleep.";

    /// <summary>Story in editing mode through its Edit button, a sentence typed after the seeded prose.</summary>
    private static Scene EditStory(int width, int height, InMemoryResourceRepository? resources = null)
    {
        var scene = Open(width, height, s => s.Overgrome, "Story", resources);
        Click(scene.Window, VisibleButton(Workspace(scene.Window), "Edit Story"));
        var editor = Named<TextBox>(Workspace(scene.Window), "WritingEditor");
        Assert.True(editor.IsFocused);
        editor.CaretIndex = editor.Text?.Length ?? 0;
        scene.Window.KeyTextInput(" " + Typed);
        Render(scene.Window);
        return scene;
    }

    [AvaloniaFact]
    public void CaptureTheWritingSectionInEditing()
    {
        var directory = OutputDirectory();
        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scene = EditStory(width, height);
            var writing = Named<WritingSectionView>(Workspace(scene.Window), "WritingCenter");
            var editor = Named<TextBox>(writing, "WritingEditor");
            Assert.True(editor.IsEffectivelyVisible);
            Assert.StartsWith("Placeholder story text.", editor.Text, StringComparison.Ordinal);
            Assert.EndsWith(Typed, editor.Text, StringComparison.Ordinal);
            Assert.Equal("Done", VisibleButton(writing, "Done editing Story").Content);
            Assert.Equal("WRITING · EDITED AUG 11", Named<TextBlock>(writing, "WritingMeta").Text);
            Assert.False(Named<NoteReaderView>(writing, "WritingReader").IsEffectivelyVisible);

            Capture(scene.Window, directory, $"D7-writing-editing-{width}x{height}.png");
            scene.Close();
        }
    }

    [AvaloniaFact]
    public void CaptureTheLogNoteField()
    {
        var directory = OutputDirectory();
        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scene = Open(width, height, s => s.PhysicsBridge, "Load tests");
            var log = Named<LogSectionView>(Workspace(scene.Window), "LogCenter");
            var note = Named<TextBox>(log, "AddEntryNote");
            Assert.True(note.IsEffectivelyVisible);
            Assert.Equal("Note", note.PlaceholderText);
            Named<TextBox>(log, "AddEntryTitle").Text = "Test 5 · full bridge v3";
            Click(scene.Window, note);
            scene.Window.KeyTextInput("Held until the clamp slipped.");
            Render(scene.Window);
            Assert.Equal("Held until the clamp slipped.", note.Text);

            var titles = log.GetVisualDescendants().OfType<Control>()
                .Where(c => c.Name == "LogRow" && c.IsEffectivelyVisible)
                .OrderBy(c => c.TranslatePoint(default, scene.Window)!.Value.Y)
                .Select(c => ((LogEntryRowViewModel)c.DataContext!).Title);
            Assert.Equal(
                ["Test 4 · full bridge v2", "Test 3 · full bridge v1", "Test 2 · single truss", "Test 1 · prototype"],
                titles);

            Capture(scene.Window, directory, $"D8-log-note-field-{width}x{height}.png");
            scene.Close();
        }
    }

    [AvaloniaFact]
    public void CaptureALogEntryInEditMode()
    {
        var directory = OutputDirectory();
        var scene = Open(1440, 960, s => s.PhysicsBridge, "Load tests");
        RunRowMenuItem(scene.Window, LogRow(scene.Window, "Test 3 · full bridge v1"), "Edit");

        var edit = Named<Grid>(LogRow(scene.Window, "Test 3 · full bridge v1"), "LogEditRow");
        Assert.True(edit.IsEffectivelyVisible);
        var names = edit.GetVisualDescendants().OfType<TextBox>().Where(t => t.IsEffectivelyVisible)
            .Select(t => AutomationProperties.GetName(t));
        Assert.Equal(["Entry title", "Result", "Entry note"], names);
        Assert.Single(edit.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Entry date AUG 4");

        Capture(scene.Window, directory, "D9-log-entry-editing-1440x960.png");
        scene.Close();
    }

    [AvaloniaFact]
    public void CaptureTheDeleteItemConfirmation()
    {
        var directory = OutputDirectory();
        var scene = Open(1100, 720, s => s.Overgrome, "Mobs");
        RunRowMenuItem(scene.Window, TrackerRow(scene.Window, "Mycelium Knight"), "Delete");

        var card = Visible<Border>(scene.Window, "ProjectConfirmationCard");
        var cardText = VisibleText(card);
        Assert.Contains(
            "Delete 'Mycelium Knight'? Tasks linked to it stay, unlinked. Attached cards stay on the Board.", cardText);
        Assert.Contains("Delete", cardText);
        Assert.Contains("Keep", cardText);

        Capture(scene.Window, directory, "D10-delete-item-confirmation-1100x720.png");
        scene.Close();
    }

    [AvaloniaFact]
    public void CaptureTheLeaveWithoutSavingPrompt()
    {
        var directory = OutputDirectory();
        var resources = new InMemoryResourceRepository();
        var scene = EditStory(1100, 720, resources);
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");
        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");
        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);
        Render(scene.Window);

        var card = Visible<Border>(scene.Window, "ProjectConfirmationCard");
        Assert.Contains("Leave without saving? Your edits to 'Story' will be lost.", VisibleText(card));
        Assert.Equal("Leave", Named<Button>(card, "ProjectPromptConfirmButton").Content);
        Assert.Equal("Stay", Named<Button>(card, "ProjectPromptKeepButton").Content);

        Capture(scene.Window, directory, "D11-leave-without-saving-1100x720.png");
        scene.Close();
    }

    [AvaloniaFact]
    public void CaptureTheRemoveWritingNoteConfirmation()
    {
        var directory = OutputDirectory();
        var scene = Open(1100, 720, s => s.Overgrome, null);
        scene.Detail.Board.Cards.Single(c => c.Title == "Story").RemoveCommand.Execute(null);
        Render(scene.Window);

        var card = Visible<Border>(scene.Window, "ProjectConfirmationCard");
        var cardText = VisibleText(card);
        Assert.Contains(
            "Remove 'Story' from this File? It's the note for the 'Story' section, which will be empty.", cardText);

        Capture(scene.Window, directory, "D12-remove-writing-note-1100x720.png");
        scene.Close();
    }
}
#endif
