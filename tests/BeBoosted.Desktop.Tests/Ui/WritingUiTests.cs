using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;
using BoardView = BeBoosted.Desktop.Views.BoardView;
using Path = Avalonia.Controls.Shapes.Path;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The Writing view (Slice D, Task D4; frame D3), rendered at 1440 on the <c>bb seed</c> sample set
/// with a Writing section "Story" made through + Section in Overgrome: the serif title, the mono
/// <c>WRITING · EDITED</c> line, and the Note in the same note reading surface Frame 06 shows.
/// </summary>
public sealed class WritingUiTests
{
    private const string Prose = "Character A found the knight at the edge of the Rotwood.";

    private sealed record Scene(MainWindow Window, ShellViewModel Shell, SeededWorkspace Seeded)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");
    }

    private static Scene Show(InMemoryResourceRepository? resources = null)
    {
        var shell = TestShell.Create(resources: resources);
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(seeded.Overgrome.Id);
        Render(window);
        return new Scene(window, shell, seeded);
    }

    /// <summary>Creates "Story" through the + Section flyout, choosing Writing.</summary>
    private static Scene ShowStory(InMemoryResourceRepository? resources = null)
    {
        var scene = Show(resources);
        var window = scene.Window;
        Click(window, VisibleButton(Named<Border>(Workspace(window), "SectionRail"), "Add a section"));
        Click(window, PopupButton(window, "Writing · One long note"));
        PopupTextBox(window, "Section name").Text = "Story";
        Click(window, PopupButton(window, "Create section"));
        var noteId = TestShell.SectionServiceOf(scene.Shell).GetSections(scene.Seeded.Overgrome.Id)
            .Single(s => s.Title == "Story").NoteResourceId ?? throw new InvalidOperationException("No note.");
        TestShell.ProjectServiceOf(scene.Shell).UpdateNote(noteId, Prose);
        scene.Detail.Refresh();
        Render(window);
        return scene;
    }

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

    private static ProjectWorkspaceView Workspace(Window window)
        => Assert.Single(window.GetVisualDescendants().OfType<ProjectWorkspaceView>(), v => v.IsEffectivelyVisible);

    private static T Named<T>(Visual root, string name)
        where T : Control
        => Assert.Single(root.GetVisualDescendants().OfType<T>(), c => c.Name == name);

    private static Button VisibleButton(Visual root, string automationName)
        => Assert.Single(
            root.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == automationName);

    private static List<string> VisibleTexts(Visual root)
        => [.. root.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!)];

    private static Control RailEntry(Window window, string title)
        => Assert.Single(
            Workspace(window).GetVisualDescendants().OfType<Control>(),
            c => c.Name == "RailEntry" && c.DataContext is ProjectRailEntryViewModel { Title: var shown } && shown == title);

    private static WritingSectionView Writing(Window window) => Named<WritingSectionView>(Workspace(window), "WritingCenter");

    private static IEnumerable<FlyoutPresenter> FlyoutPresenters(Window window)
        => window.GetVisualDescendants().OfType<FlyoutPresenter>().Where(p => p.IsEffectivelyVisible);

    private static List<string> PopupTexts(Window window)
        => [.. FlyoutPresenters(window).SelectMany(p => p.GetVisualDescendants().OfType<TextBlock>())
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!)];

    private static TextBox PopupTextBox(Window window, string name)
        => Assert.Single(
            FlyoutPresenters(window).SelectMany(p => p.GetVisualDescendants().OfType<TextBox>()),
            t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == name);

    private static Button PopupButton(Window window, string name)
        => Assert.Single(
            FlyoutPresenters(window).SelectMany(p => p.GetVisualDescendants().OfType<Button>()),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);

    [AvaloniaFact]
    public void PlusSection_ListsAllFourKinds_AndWritingHasNoLabelFields()
    {
        var scene = Show();
        var window = scene.Window;
        Click(window, VisibleButton(Named<Border>(Workspace(window), "SectionRail"), "Add a section"));

        var kinds = PopupTexts(window);
        Assert.Contains("Tracker · Named items with a status", kinds);
        Assert.Contains("Sequence · Steps in order", kinds);
        Assert.Contains("Log · Dated entries with a result", kinds);
        Assert.Contains("Writing · One long note", kinds);

        Click(window, PopupButton(window, "Writing · One long note"));

        var texts = PopupTexts(window);
        Assert.Contains("Section name", texts);
        Assert.DoesNotContain("Number label", texts);
        Assert.DoesNotContain("Unit", texts);
        window.Close();
    }

    [AvaloniaFact]
    public void CreatingStory_ShowsItsNoteInTheNoteReader_InPlaceOfTheBoard_WithItsOwnGlyph()
    {
        var scene = ShowStory();
        var window = scene.Window;

        Assert.Empty(PopupTexts(window));
        Assert.True(Writing(window).IsEffectivelyVisible);
        Assert.False(Named<BoardView>(Workspace(window), "ProjectCenter").IsEffectivelyVisible);
        var texts = VisibleTexts(Writing(window));
        Assert.Contains("Story", texts);
        Assert.Contains("WRITING · EDITED AUG 11", texts);

        // The reader is the note reading surface Frame 06 shows, with the note's text in it.
        var reader = Named<NoteReaderView>(Writing(window), "WritingReader");
        Assert.True(reader.IsEffectivelyVisible);
        var note = Named<SelectableTextBlock>(reader, "NoteText");
        Assert.True(note.IsEffectivelyVisible);
        Assert.Equal(Prose, note.Inlines?.Text);
        Assert.False(Named<Control>(reader, "AnnotationColumn").IsEffectivelyVisible);
        Assert.True(VisibleButton(Writing(window), "Ask about this").IsEffectivelyVisible);

        var title = Named<TextBlock>(Writing(window), "WritingTitle");
        Assert.Contains("Newsreader", title.FontFamily.Name, StringComparison.Ordinal);
        Assert.Contains("Mono", Named<TextBlock>(Writing(window), "WritingMeta").FontFamily.Name, StringComparison.Ordinal);

        var glyph = Assert.Single(
            RailEntry(window, "Story").GetVisualDescendants().OfType<Path>(), p => p.IsEffectivelyVisible);
        var trackerGlyph = Assert.Single(
            RailEntry(window, "Mobs").GetVisualDescendants().OfType<Path>(), p => p.IsEffectivelyVisible);
        Assert.NotEqual(trackerGlyph.Data, glyph.Data);
        window.Close();
    }

    [AvaloniaFact]
    public void PinningAPassage_OpensTheMarginColumnBesideTheNote()
    {
        var scene = ShowStory();
        var window = scene.Window;
        var reader = scene.Detail.Writing?.Reader ?? throw new InvalidOperationException("No reader.");

        reader.SetTextSelection(0, 11);
        reader.AskAboutThisCommand.Execute(null);
        Render(window);

        var view = Named<NoteReaderView>(Writing(window), "WritingReader");
        Assert.True(Named<Control>(view, "AnnotationColumn").IsEffectivelyVisible);
        Assert.True(Named<TextBox>(view, "QuestionField").IsEffectivelyVisible);
        window.Close();
    }

    // ---- editing (E3) ------------------------------------------------------------------------

    private const string Typed = "Character A found the knight asleep.";

    private static TextBox Editor(Window window) => Named<TextBox>(Writing(window), "WritingEditor");

    private static string? StoredText(Scene scene)
    {
        var noteId = TestShell.SectionServiceOf(scene.Shell).GetSections(scene.Seeded.Overgrome.Id)
            .Single(s => s.Title == "Story").NoteResourceId ?? throw new InvalidOperationException("No note.");
        return scene.Shell.Projects.FindResource(noteId)?.Content;
    }

    /// <summary>Story in editing mode through its Edit button, with <see cref="Typed"/> typed over the Note.</summary>
    private static Scene TypeIntoStory(InMemoryResourceRepository? resources = null)
    {
        var scene = ShowStory(resources);
        var window = scene.Window;
        Click(window, VisibleButton(Writing(window), "Edit Story"));
        var editor = Editor(window);
        Assert.True(editor.IsFocused);
        editor.SelectAll();
        window.KeyTextInput(Typed);
        Render(window);
        return scene;
    }

    [AvaloniaFact]
    public void Edit_ShowsTheSerifEditor_InPlaceOfTheReader_AndDoneSavesWhatWasTyped()
    {
        var scene = ShowStory();
        var window = scene.Window;
        var edit = VisibleButton(Writing(window), "Edit Story");
        Assert.Equal("Edit", edit.Content);
        Assert.False(Editor(window).IsEffectivelyVisible);

        Click(window, edit);

        var editor = Editor(window);
        Assert.True(editor.IsEffectivelyVisible);
        Assert.Equal("Note text", AutomationProperties.GetName(editor));
        Assert.True(editor.AcceptsReturn);
        Assert.Equal(TextWrapping.Wrap, editor.TextWrapping);
        Assert.Contains("Newsreader", editor.FontFamily.Name, StringComparison.Ordinal);
        Assert.Equal(Prose, editor.Text);
        Assert.False(Named<NoteReaderView>(Writing(window), "WritingReader").IsEffectivelyVisible);
        Assert.DoesNotContain(
            Writing(window).GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Ask about this");
        var done = VisibleButton(Writing(window), "Done editing Story");
        Assert.Equal("Done", done.Content);

        editor.SelectAll();
        window.KeyTextInput(Typed);
        Click(window, done);

        Assert.Equal(Typed, StoredText(scene));
        Assert.False(Editor(window).IsEffectivelyVisible);
        var reader = Named<NoteReaderView>(Writing(window), "WritingReader");
        Assert.True(reader.IsEffectivelyVisible);
        Assert.Equal(Typed, Named<SelectableTextBlock>(reader, "NoteText").Inlines?.Text);
        Assert.True(VisibleButton(Writing(window), "Edit Story").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void FocusLeavingTheEditor_SavesWhatWasTyped_AndKeepsEditing()
    {
        var scene = TypeIntoStory();
        var window = scene.Window;

        VisibleButton(Writing(window), "Done editing Story").Focus();
        Render(window);

        Assert.Equal(Typed, StoredText(scene));
        Assert.True(Editor(window).IsEffectivelyVisible);
        Assert.Equal(Typed, Editor(window).Text);
        window.Close();
    }

    [AvaloniaFact]
    public void Escape_InTheEditor_SavesWhatWasTyped_AndReturnsToReading()
    {
        var scene = TypeIntoStory();
        var window = scene.Window;

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Render(window);

        Assert.Equal(Typed, StoredText(scene));
        Assert.False(Editor(window).IsEffectivelyVisible);
        Assert.True(Named<NoteReaderView>(Writing(window), "WritingReader").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Escape_WithTheInboxOpen_ClosesOnlyTheInbox_AndTheNextEscapeLeavesEditing()
    {
        var scene = TypeIntoStory();
        var window = scene.Window;
        scene.Shell.IsInboxOpen = true;
        Render(window);

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Render(window);

        Assert.False(scene.Shell.IsInboxOpen);
        Assert.True(Editor(window).IsEffectivelyVisible);
        Assert.Equal(Typed, Editor(window).Text);

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Render(window);

        Assert.Equal(Typed, StoredText(scene));
        Assert.False(Editor(window).IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void TheAutosaveTimer_RunsOnlyWhileEditing()
    {
        var scene = ShowStory();
        var window = scene.Window;
        Assert.False(Writing(window).IsAutosaveRunning);

        Click(window, VisibleButton(Writing(window), "Edit Story"));
        Assert.True(Writing(window).IsAutosaveRunning);

        Click(window, VisibleButton(Writing(window), "Done editing Story"));
        Assert.False(Writing(window).IsAutosaveRunning);
        window.Close();
    }

    [AvaloniaFact]
    public void ClickingAnotherSection_SavesWhatWasTyped()
    {
        var scene = TypeIntoStory();
        var window = scene.Window;

        Click(window, RailEntry(window, "Mobs"));

        Assert.Equal(Typed, StoredText(scene));
        window.Close();
    }

    [AvaloniaFact]
    public void WithNoNote_TheEditButtonIsHidden()
    {
        var scene = ShowStory();
        var window = scene.Window;
        var noteId = TestShell.SectionServiceOf(scene.Shell).GetSections(scene.Seeded.Overgrome.Id)
            .Single(s => s.Title == "Story").NoteResourceId ?? throw new InvalidOperationException("No note.");

        TestShell.ProjectServiceOf(scene.Shell).DeleteResource(noteId);
        scene.Detail.Refresh();
        Render(window);

        Assert.DoesNotContain(
            Writing(window).GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) is "Edit Story" or "Done editing Story");
        Assert.False(Editor(window).IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void ADeletedNote_ShowsThePlainLine()
    {
        var scene = ShowStory();
        var window = scene.Window;
        var noteId = TestShell.SectionServiceOf(scene.Shell).GetSections(scene.Seeded.Overgrome.Id)
            .Single(s => s.Title == "Story").NoteResourceId ?? throw new InvalidOperationException("No note.");

        TestShell.ProjectServiceOf(scene.Shell).DeleteResource(noteId);
        scene.Detail.Refresh();
        Render(window);

        var texts = VisibleTexts(Writing(window));
        Assert.Contains("This section's note was deleted.", texts);
        Assert.Contains("WRITING", texts);
        Assert.False(Named<NoteReaderView>(Writing(window), "WritingReader").IsEffectivelyVisible);
        window.Close();
    }

    // ---- F3: leaving after a save keeps failing ------------------------------------------------

    [AvaloniaFact]
    public void ASecondFailedLeave_ShowsTheLeavePromptOnThePageCard_WithLeaveAndStay()
    {
        var resources = new InMemoryResourceRepository();
        var scene = TypeIntoStory(resources);
        var window = scene.Window;
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");
        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");
        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);
        Render(window);

        var card = Named<Border>(Workspace(window), "ProjectConfirmationCard");
        Assert.True(card.IsEffectivelyVisible);
        Assert.Contains("Leave without saving? Your edits to 'Story' will be lost.", VisibleTexts(card));
        Assert.Equal("Stay", Named<Button>(card, "ProjectPromptKeepButton").Content);
        Assert.Equal("Leave", Named<Button>(card, "ProjectPromptConfirmButton").Content);

        Click(window, Named<Button>(card, "ProjectPromptKeepButton"));

        Assert.False(card.IsEffectivelyVisible);
        Assert.True(Editor(window).IsEffectivelyVisible);
        Assert.Equal(Typed, Editor(window).Text);
        window.Close();
    }

    [AvaloniaFact]
    public void EnterPressedAsTheLeavePromptOpens_Stays()
    {
        var resources = new InMemoryResourceRepository();
        var scene = TypeIntoStory(resources);
        var window = scene.Window;
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");
        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");
        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);
        Render(window);

        var card = Named<Border>(Workspace(window), "ProjectConfirmationCard");
        Assert.True(card.IsEffectivelyVisible);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, keySymbol: null);
        Render(window);

        Assert.Equal(AppSection.Projects, scene.Shell.ActiveSection);
        Assert.Null(scene.Detail.Confirmation);
        Assert.False(card.IsEffectivelyVisible);
        Assert.Equal(Typed, Editor(window).Text);
        window.Close();
    }
}
