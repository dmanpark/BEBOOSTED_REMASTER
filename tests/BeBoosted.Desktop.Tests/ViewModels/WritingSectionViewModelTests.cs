using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Writing sections (Slice D, Task D4; frame D3): + Section offers all four kinds, and Writing asks
/// for a name only; creating one makes its Note in the project's first ordinary File, or in a new
/// File called "Notes"; selecting it opens the existing note reader at that Note, margin questions
/// included; a Note deleted elsewhere leaves a plain line; deleting the section keeps the Note.
/// </summary>
public sealed class WritingSectionViewModelTests
{
    private const string Prose =
        "Character A found the knight at the edge of the Rotwood. The knight guards the well, not because it gives water.";

    private sealed record Scene(ShellViewModel Shell, SeededWorkspace Seeded)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");

        public WritingSectionViewModel Writing => Detail.Writing ?? throw new InvalidOperationException("No Writing.");

        public FileDetailViewModel Reader => Writing.Reader ?? throw new InvalidOperationException("No reader.");

        public ProjectService Projects => TestShell.ProjectServiceOf(Shell);

        public SectionService Sections => TestShell.SectionServiceOf(Shell);

        public ProjectRailEntryViewModel Entry(string title) => Detail.RailEntries.Single(e => e.Title == title);

        public ProjectSection Stored(string title)
            => Sections.GetSections(Detail.Project.Id).Single(s => s.Title == title);
    }

    /// <summary>The <c>bb seed</c> sample set with <paramref name="project"/>'s page open.</summary>
    private static Scene Open(Func<SeededWorkspace, ProjectId> project)
    {
        var shell = TestShell.Create();
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        shell.Projects.OpenProject(project(seeded));
        return new Scene(shell, seeded);
    }

    /// <summary>Creates "Story" through + Section, as the flyout does.</summary>
    private static bool CreateStory(Scene scene, string name = "Story")
    {
        scene.Detail.BeginNewSection();
        scene.Detail.NewSectionKind = SectionKind.Writing;
        scene.Detail.NewSectionName = name;
        return scene.Detail.TryCreateSection();
    }

    /// <summary>Overgrome (which has no File) with a Writing section "Story" holding <see cref="Prose"/>, selected.</summary>
    private static Scene OpenStory()
    {
        var scene = Open(s => s.Overgrome.Id);
        Assert.True(CreateStory(scene));
        var noteId = scene.Stored("Story").NoteResourceId ?? throw new InvalidOperationException("No note.");
        scene.Projects.UpdateNote(noteId, Prose);
        scene.Detail.Refresh();
        return scene;
    }

    // ---- + Section ---------------------------------------------------------------------------

    [Fact]
    public void PlusSection_OffersAllFourKinds_AndWritingAsksForANameOnly()
    {
        var scene = Open(s => s.Overgrome.Id);

        Assert.Equal(
            [
                "Tracker · Named items with a status", "Sequence · Steps in order",
                "Log · Dated entries with a result", "Writing · One long note",
            ],
            scene.Detail.NewSectionKinds.Select(k => k.Label));

        scene.Detail.NewSectionKind = SectionKind.Writing;

        Assert.False(scene.Detail.ShowsNewSectionLabel);
        Assert.False(scene.Detail.ShowsNewSectionLogFields);
        Assert.True(scene.Detail.NewSectionKinds.Single(k => k.Kind == SectionKind.Writing).IsSelected);
    }

    [Fact]
    public void CreatingAWritingSection_InAProjectWithNoFile_MakesANotesFile_AndShowsTheNote()
    {
        var scene = Open(s => s.Overgrome.Id);
        var announcements = 0;
        scene.Shell.Calendar.DataChanged += () => announcements++;
        scene.Detail.NewSectionLabel = "typed before choosing Writing";

        Assert.True(CreateStory(scene));

        Assert.Equal(1, announcements);
        Assert.Equal(["Board", "Areas", "Mobs", "Story"], scene.Detail.RailEntries.Select(e => e.Title));
        var entry = scene.Entry("Story");
        Assert.True(entry.IsWriting);
        Assert.False(entry.HasLabels);
        Assert.Same(entry, scene.Detail.SelectedRailEntry);
        Assert.True(scene.Detail.IsWritingSelected);
        Assert.False(scene.Detail.IsBoardSelected);
        Assert.Null(scene.Stored("Story").NumberLabel);

        var notes = Assert.Single(scene.Projects.GetFiles(scene.Seeded.Overgrome.Id));
        Assert.Equal("Notes", notes.Title);
        Assert.Equal(notes.Id, scene.Reader.File.Id);
        Assert.Equal("Story", scene.Reader.Selected?.Title);
        Assert.Equal(scene.Stored("Story").NoteResourceId, scene.Reader.Selected?.Resource.Id);
        Assert.Equal("Story", scene.Writing.Title);
        Assert.Equal("WRITING · EDITED AUG 11", scene.Writing.MetaText);
        Assert.True(scene.Writing.HasNote);
        Assert.False(scene.Writing.IsNoteGone);
        // The Board shows the new note card and the new File's chip.
        Assert.Contains(scene.Detail.Files, f => f.Title == "Notes");
    }

    [Fact]
    public void CreatingAWritingSection_PutsTheNoteInTheProjectsFirstOrdinaryFile()
    {
        var scene = Open(s => s.PhysicsBridge.Id);

        Assert.True(CreateStory(scene, "Design notes"));

        Assert.Equal(scene.Seeded.Reference.Id, scene.Reader.File.Id);
        Assert.Equal("Design notes", scene.Reader.Selected?.Title);
        Assert.Equal(3, scene.Projects.GetFiles(scene.Seeded.PhysicsBridge.Id).Count);
    }

    [Fact]
    public void CreatingAWritingSection_WhenTheUnitFails_SaysSo_AndLeavesNoSectionFileOrNote()
    {
        var shell = TestShell.Create(projectMutations: new FailingProjectMutations());
        var project = TestShell.ProjectServiceOf(shell).CreateProject("Bridge build");
        shell.Projects.OpenProject(project.Id);
        var scene = new Scene(shell, null!);

        Assert.False(CreateStory(scene));

        Assert.Equal("The database is busy.", shell.Failures.Message);
        Assert.Empty(scene.Sections.GetSections(project.Id));
        Assert.Empty(scene.Projects.GetFiles(project.Id));
        Assert.Equal(["Board"], scene.Detail.RailEntries.Select(e => e.Title));
        Assert.Equal("Story", scene.Detail.NewSectionName);
        Assert.Null(scene.Detail.Writing);
    }

    [Fact]
    public void CreatingAWritingSection_WithABlankName_IsRefused_AndWritesNothing()
    {
        var scene = Open(s => s.Overgrome.Id);

        Assert.False(CreateStory(scene, "  "));

        Assert.Equal("A section needs a name.", scene.Shell.Failures.Message);
        Assert.Empty(scene.Projects.GetFiles(scene.Seeded.Overgrome.Id));
        Assert.DoesNotContain(scene.Sections.GetSections(scene.Seeded.Overgrome.Id), s => s.Kind == SectionKind.Writing);
    }

    // ---- the reader --------------------------------------------------------------------------

    [Fact]
    public void TheWritingSection_ReadsItsNoteThroughTheNoteReader_MarginQuestionsIncluded()
    {
        var scene = OpenStory();
        var reader = scene.Reader;
        Assert.Equal(Prose, string.Concat(reader.NoteSegments.Select(s => s.Text)));
        const string Passage = "The knight guards the well";

        reader.SetTextSelection(Prose.IndexOf(Passage, StringComparison.Ordinal), Passage.Length);
        reader.AskAboutThisCommand.Execute(null);

        Assert.Equal(Passage, reader.PinnedPassage?.Text);
        Assert.True(reader.HasAnnotationColumn);
        Assert.Equal([Passage], reader.NoteSegments.Where(s => s.IsHighlighted).Select(s => s.Text));
    }

    [Fact]
    public void ARefreshOfThePage_KeepsTheReader_AndItsPinnedPassage()
    {
        var scene = OpenStory();
        var reader = scene.Reader;
        reader.SetTextSelection(0, 11);
        reader.AskAboutThisCommand.Execute(null);

        scene.Detail.Refresh();

        Assert.Same(reader, scene.Reader);
        Assert.Equal("Character A", scene.Reader.PinnedPassage?.Text);
    }

    [Fact]
    public void ANoteDeletedElsewhere_LeavesThePlainLine_AndTheSectionStays()
    {
        var scene = OpenStory();
        var noteId = scene.Stored("Story").NoteResourceId ?? throw new InvalidOperationException("No note.");

        scene.Projects.DeleteResource(noteId);
        scene.Detail.Refresh();

        Assert.Null(scene.Stored("Story").NoteResourceId);
        Assert.True(scene.Detail.IsWritingSelected);
        Assert.Null(scene.Writing.Reader);
        Assert.True(scene.Writing.IsNoteGone);
        Assert.False(scene.Writing.HasNote);
        Assert.Equal("This section's note was deleted.", scene.Writing.PlainLineText);
        Assert.True(scene.Writing.HasPlainLine);
        Assert.Equal("WRITING", scene.Writing.MetaText);
        Assert.Contains(scene.Detail.RailEntries, e => e.Title == "Story");
    }

    [Fact]
    public void SelectingAWritingSectionWhoseNoteIsGone_ShowsThePlainLine()
    {
        var scene = OpenStory();
        var noteId = scene.Stored("Story").NoteResourceId ?? throw new InvalidOperationException("No note.");
        scene.Detail.SelectedRailEntry = scene.Detail.RailEntries[0];
        scene.Projects.DeleteResource(noteId);
        scene.Detail.Refresh();

        scene.Detail.SelectedRailEntry = scene.Entry("Story");

        Assert.True(scene.Writing.IsNoteGone);
        Assert.Null(scene.Writing.Reader);
    }

    [Fact]
    public void ANoteThatCannotBeRead_SaysTheSectionCouldNotBeRead_NotThatTheNoteWasDeleted()
    {
        var section = ProjectSection.Create(ProjectId.New(), SectionKind.Writing, "Story", null, 0, DateTimeOffset.Now);
        section.SetNoteResource(ResourceId.New(), DateTimeOffset.Now);
        var notices = new FailureNotice();

        var writing = new WritingSectionViewModel(
            section,
            _ => throw new Microsoft.Data.Sqlite.SqliteException("SQLite Error 10: 'disk I/O error'.", 10),
            _ => throw new InvalidOperationException("The reader is never opened when the note cannot be read."),
            new FakeClock(TestShell.DesignDate),
            notices);

        Assert.Equal("Couldn't read that section.", notices.Message);
        Assert.False(writing.IsNoteGone);
        Assert.False(writing.HasNote);
        Assert.True(writing.HasPlainLine);
        Assert.Equal("Couldn't read that section.", writing.PlainLineText);
    }

    // ---- delete ------------------------------------------------------------------------------

    [Fact]
    public void DeletingAWritingSection_SaysItsNoteStays_AndKeepsTheNoteAndItsFile()
    {
        var scene = OpenStory();
        var noteId = scene.Stored("Story").NoteResourceId ?? throw new InvalidOperationException("No note.");

        scene.Entry("Story").RequestDeleteCommand.Execute(null);

        Assert.Equal("Delete 'Story'? Its note stays in Notes.", scene.Detail.Confirmation?.Message);
        Assert.Equal("Delete section", scene.Detail.Confirmation?.ConfirmLabel);
        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.DoesNotContain(scene.Sections.GetSections(scene.Seeded.Overgrome.Id), s => s.Title == "Story");
        Assert.True(scene.Detail.IsBoardSelected);
        Assert.Null(scene.Detail.Writing);
        var notes = Assert.Single(scene.Projects.GetFiles(scene.Seeded.Overgrome.Id));
        Assert.Contains(scene.Projects.GetResources(notes.Id), r => r.Id == noteId);
    }

    [Fact]
    public void DeletingAWritingSectionWhoseNoteIsGone_SaysNothingElseIsDeleted()
    {
        var scene = OpenStory();
        var noteId = scene.Stored("Story").NoteResourceId ?? throw new InvalidOperationException("No note.");
        scene.Projects.DeleteResource(noteId);
        scene.Detail.Refresh();

        scene.Entry("Story").RequestDeleteCommand.Execute(null);

        Assert.Equal("Delete 'Story'? Nothing else is deleted.", scene.Detail.Confirmation?.Message);
    }
}
