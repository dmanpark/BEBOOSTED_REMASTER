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
    private static Scene Open(Func<SeededWorkspace, ProjectId> project, InMemoryResourceRepository? resources = null)
    {
        var shell = TestShell.Create(resources: resources);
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
    private static Scene OpenStory(InMemoryResourceRepository? resources = null)
    {
        var scene = Open(s => s.Overgrome.Id, resources);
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
            TestShell.ProjectServiceOf(TestShell.Create()),
            () => { },
            new FakeClock(TestShell.DesignDate),
            notices);

        Assert.Equal("Couldn't read that section.", notices.Message);
        Assert.False(writing.IsNoteGone);
        Assert.False(writing.HasNote);
        Assert.True(writing.HasPlainLine);
        Assert.Equal("Couldn't read that section.", writing.PlainLineText);
    }

    // ---- editing (E3) ------------------------------------------------------------------------

    private const string Revised =
        "Character A found the knight asleep at the edge of the Rotwood.\nThe well had gone quiet.";

    /// <summary>Counts the page's announcements and the reader's reloads (one Reset of its rows each).</summary>
    private sealed class Counts
    {
        public Counts(Scene scene)
        {
            scene.Reader.Resources.CollectionChanged += (_, e) =>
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

    private static ResourceId NoteIdOf(Scene scene)
        => scene.Stored("Story").NoteResourceId ?? throw new InvalidOperationException("No note.");

    private static string? StoredText(Scene scene) => scene.Shell.Projects.FindResource(NoteIdOf(scene))?.Content;

    /// <summary>Story in editing mode with <see cref="Revised"/> typed over its Note.</summary>
    private static Scene EditStory(InMemoryResourceRepository? resources = null)
    {
        var scene = OpenStory(resources);
        scene.Writing.ToggleEditingCommand.Execute(null);
        scene.Writing.EditText = Revised;
        return scene;
    }

    [Fact]
    public void Edit_OpensTheEditorOnTheNotesText_AndTheToggleSaysDone()
    {
        var scene = OpenStory();
        Assert.True(scene.Writing.IsReading);
        Assert.False(scene.Writing.IsEditing);
        Assert.True(scene.Writing.CanEdit);
        Assert.Equal("Edit", scene.Writing.ToggleText);
        Assert.Equal("Edit Story", scene.Writing.ToggleName);

        scene.Writing.ToggleEditingCommand.Execute(null);

        Assert.True(scene.Writing.IsEditing);
        Assert.False(scene.Writing.IsReading);
        Assert.Equal(Prose, scene.Writing.EditText);
        Assert.Equal("Done", scene.Writing.ToggleText);
        Assert.Equal("Done editing Story", scene.Writing.ToggleName);
    }

    [Fact]
    public void Done_SavesTheTypedText_WithOneReloadAndOneAnnouncement_AndTheReaderShowsIt()
    {
        var scene = EditStory();
        var counts = new Counts(scene);

        scene.Writing.ToggleEditingCommand.Execute(null);

        Assert.Equal(Revised, StoredText(scene));
        Assert.False(scene.Writing.IsEditing);
        Assert.True(scene.Writing.IsReading);
        Assert.Equal(Revised, string.Concat(scene.Reader.NoteSegments.Select(s => s.Text)));
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void ASaveWhileEditing_TheEditorLosingFocus_KeepsTheEditorAsItWas()
    {
        var scene = EditStory();
        var counts = new Counts(scene);

        Assert.True(scene.Writing.SaveIfDirty());

        Assert.Equal(Revised, StoredText(scene));
        Assert.True(scene.Writing.IsEditing);
        Assert.Equal(Revised, scene.Writing.EditText);
        Assert.Equal("WRITING · EDITED AUG 11", scene.Writing.MetaText);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void SelectingAnotherSection_SavesTheTypedText()
    {
        var scene = EditStory();

        scene.Detail.SelectedRailEntry = scene.Entry("Areas");

        Assert.Equal(Revised, StoredText(scene));
        Assert.True(scene.Detail.IsTrackerSelected);
    }

    [Fact]
    public void SelectingTheBoard_SavesTheTypedText()
    {
        var scene = EditStory();

        scene.Detail.SelectedRailEntry = scene.Detail.RailEntries[0];

        Assert.Equal(Revised, StoredText(scene));
        Assert.True(scene.Detail.IsBoardSelected);
    }

    [Fact]
    public void LeavingProjectsForTheCalendar_SavesTheTypedText()
    {
        var scene = EditStory();
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);

        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);

        Assert.Equal(Revised, StoredText(scene));
    }

    [Fact]
    public void OpeningAnotherProject_SavesTheTypedText()
    {
        var scene = EditStory();
        var noteId = NoteIdOf(scene);

        scene.Shell.Projects.OpenProject(scene.Seeded.PhysicsBridge.Id);

        Assert.Equal(Revised, scene.Shell.Projects.FindResource(noteId)?.Content);
        Assert.Equal(scene.Seeded.PhysicsBridge.Id, scene.Detail.Project.Id);
    }

    [Fact]
    public void GoingBackToTheProjectList_SavesTheTypedText()
    {
        var scene = EditStory();
        var noteId = NoteIdOf(scene);

        scene.Shell.Projects.CloseDetailCommand.Execute(null);

        Assert.Equal(Revised, scene.Shell.Projects.FindResource(noteId)?.Content);
    }

    // ---- fix round 1: the shell's Escape and failed saves on leaving ---------------------------

    /// <summary>Story in editing mode with the Projects section on screen.</summary>
    private static Scene EditStoryOnScreen(InMemoryResourceRepository? resources = null)
    {
        var scene = EditStory(resources);
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        return scene;
    }

    [Fact]
    public void ShellEscape_WithTheInboxOpen_ClosesOnlyTheInbox_ThenLeavesEditingWithTheTextSaved()
    {
        var scene = EditStoryOnScreen();
        scene.Shell.IsInboxOpen = true;

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.False(scene.Shell.IsInboxOpen);
        Assert.True(scene.Writing.IsEditing);
        Assert.Equal(Prose, StoredText(scene));

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.False(scene.Writing.IsEditing);
        Assert.Equal(Revised, StoredText(scene));
    }

    [Fact]
    public void ShellEscape_WhenTheSaveFails_StaysInEditing_WithTheTextAndTheNotice()
    {
        var resources = new InMemoryResourceRepository();
        var scene = EditStoryOnScreen(resources);
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.True(scene.Writing.IsEditing);
        Assert.Equal(Revised, scene.Writing.EditText);
        Assert.Equal("The vault door is jammed.", scene.Shell.Failures.Message);
    }

    [Fact]
    public void LeavingProjects_WhenTheSaveFails_StaysOnProjects_WithTheNoticeAndTheText()
    {
        var resources = new InMemoryResourceRepository();
        var scene = EditStoryOnScreen(resources);
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");

        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);

        Assert.Equal(AppSection.Projects, scene.Shell.ActiveSection);
        Assert.Equal("The vault door is jammed.", scene.Shell.Failures.Message);
        Assert.True(scene.Writing.IsEditing);
        Assert.Equal(Revised, scene.Writing.EditText);
    }

    [Fact]
    public void OpeningAnotherProject_WhenTheSaveFails_StaysOnThePage()
    {
        var resources = new InMemoryResourceRepository();
        var scene = EditStory(resources);
        var detail = scene.Detail;
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");

        scene.Shell.Projects.OpenProject(scene.Seeded.PhysicsBridge.Id);

        Assert.Same(detail, scene.Detail);
        Assert.Equal("The vault door is jammed.", scene.Shell.Failures.Message);
        Assert.Equal(Revised, scene.Writing.EditText);
    }

    [Fact]
    public void GoingBack_WhenTheSaveFails_StaysOnThePage()
    {
        var resources = new InMemoryResourceRepository();
        var scene = EditStory(resources);
        var detail = scene.Detail;
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");

        scene.Shell.Projects.CloseDetailCommand.Execute(null);

        Assert.Same(detail, scene.Shell.Projects.Detail);
        Assert.Equal("The vault door is jammed.", scene.Shell.Failures.Message);
        Assert.Equal(Revised, scene.Writing.EditText);
    }

    // ---- final review: closing the app (I3) and refused navigation (M3) -----------------------

    [Fact]
    public void ClosingTheApp_SavesTheTypedText()
    {
        var scene = EditStoryOnScreen();

        scene.Shell.SaveBeforeClosing();

        Assert.Equal(Revised, StoredText(scene));
    }

    [Fact]
    public void ClosingTheApp_WithNothingChanged_SavesNothing()
    {
        var scene = OpenStory();
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        var before = scene.Shell.Projects.FindResource(NoteIdOf(scene))?.ModifiedAt;
        scene.Writing.ToggleEditingCommand.Execute(null);
        var counts = new Counts(scene);

        scene.Shell.SaveBeforeClosing();

        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
        Assert.Equal(before, scene.Shell.Projects.FindResource(NoteIdOf(scene))?.ModifiedAt);
    }

    [Fact]
    public void PlanningFromChat_WhenLeavingProjectsFails_DraftsNothing_AndStaysOnProjects()
    {
        var resources = new InMemoryResourceRepository();
        var scene = EditStoryOnScreen(resources);
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");

        scene.Shell.Chat.InputText = "plan my week";
        scene.Shell.Chat.SubmitCommand.Execute(null);

        Assert.Equal(AppSection.Projects, scene.Shell.ActiveSection);
        Assert.False(scene.Shell.Calendar.HasDraft);
        var reply = Assert.IsType<ChatAssistantMessageViewModel>(scene.Shell.Chat.Items[^1]);
        Assert.Equal("Planning isn't available right now.", reply.Text);
        Assert.Equal("The vault door is jammed.", scene.Shell.Failures.Message);
    }

    [Fact]
    public void OpenInProjects_WhenLeavingThePageFails_OpensNoFileOverIt()
    {
        var resources = new InMemoryResourceRepository();
        var scene = EditStoryOnScreen(resources);
        var detail = scene.Detail;
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");

        scene.Shell.OpenFileInProjects(scene.Seeded.PhysicsBridge.Id, scene.Seeded.Reference.Id);

        Assert.Same(detail, scene.Shell.Projects.Detail);
        Assert.Null(scene.Shell.Projects.FileDetail);
        Assert.Equal("The vault door is jammed.", scene.Shell.Failures.Message);
    }

    [Fact]
    public void ACitation_WhenLeavingThePageFails_OpensNoFileOverIt()
    {
        var resources = new InMemoryResourceRepository();
        var scene = EditStoryOnScreen(resources);
        var cited = scene.Projects.AddNote(scene.Seeded.Reference.Id, "Load table", "Span 40 cm.");
        var detail = scene.Detail;
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");

        scene.Shell.Projects.ShowResource(cited.Id);

        Assert.Same(detail, scene.Shell.Projects.Detail);
        Assert.Null(scene.Shell.Projects.FileDetail);
        Assert.Equal("The vault door is jammed.", scene.Shell.Failures.Message);
    }

    [Fact]
    public void OpenInProjects_OpensTheProjectAndTheFile()
    {
        var scene = EditStoryOnScreen();

        scene.Shell.OpenFileInProjects(scene.Seeded.PhysicsBridge.Id, scene.Seeded.Reference.Id);

        Assert.Equal(scene.Seeded.PhysicsBridge.Id, scene.Detail.Project.Id);
        Assert.Equal(scene.Seeded.Reference.Id, scene.Shell.Projects.FileDetail?.File.Id);
    }

    [Fact]
    public void SelectingAnotherSection_WhenTheSaveFails_StillMoves_AndSaysWhy()
    {
        var resources = new InMemoryResourceRepository();
        var scene = EditStory(resources);
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");

        scene.Detail.SelectedRailEntry = scene.Entry("Areas");

        Assert.True(scene.Detail.IsTrackerSelected);
        Assert.Equal("The vault door is jammed.", scene.Shell.Failures.Message);
    }

    [Fact]
    public void Escape_SavesAndReturnsToReading()
    {
        var scene = EditStory();

        Assert.True(scene.Writing.FinishEditing());

        Assert.Equal(Revised, StoredText(scene));
        Assert.False(scene.Writing.IsEditing);
    }

    [Fact]
    public void Escape_WithNothingChanged_SavesNothing_NoReloadAndNoAnnouncement()
    {
        var scene = OpenStory();
        var before = scene.Shell.Projects.FindResource(NoteIdOf(scene))?.ModifiedAt;
        scene.Writing.ToggleEditingCommand.Execute(null);
        var counts = new Counts(scene);

        Assert.True(scene.Writing.FinishEditing());

        Assert.False(scene.Writing.IsEditing);
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
        Assert.Equal(before, scene.Shell.Projects.FindResource(NoteIdOf(scene))?.ModifiedAt);
    }

    [Fact]
    public void AFailedSave_OnEscapeOrDone_StaysInEditing_WithTheTypedText_AndSaysWhy()
    {
        var resources = new InMemoryResourceRepository();
        var scene = EditStory(resources);
        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");

        Assert.False(scene.Writing.FinishEditing());

        Assert.Equal("The vault door is jammed.", scene.Shell.Failures.Message);
        Assert.True(scene.Writing.IsEditing);
        Assert.Equal(Revised, scene.Writing.EditText);
        Assert.Equal(Prose, StoredText(scene));

        resources.NextUpdateFailure = new DomainException("The vault door is jammed.");
        scene.Writing.ToggleEditingCommand.Execute(null);

        Assert.True(scene.Writing.IsEditing);
        Assert.Equal(Revised, scene.Writing.EditText);
    }

    [Fact]
    public void TheTimer_SavesOncePerDirtyPeriod_EveryThirtySeconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), WritingSectionViewModel.AutosaveInterval);
        var scene = EditStory();
        var counts = new Counts(scene);

        scene.Writing.SaveOnTick();
        Assert.Equal(1, counts.Announcements);
        Assert.Equal(Revised, StoredText(scene));

        scene.Writing.SaveOnTick();
        Assert.Equal(1, counts.Announcements);

        scene.Writing.EditText = Revised + " The end.";
        scene.Writing.SaveOnTick();
        Assert.Equal(2, counts.Announcements);
        Assert.Equal(Revised + " The end.", StoredText(scene));
        Assert.True(scene.Writing.IsEditing);
    }

    [Fact]
    public void TheTimer_InReadingMode_SavesNothing()
    {
        var scene = OpenStory();
        var counts = new Counts(scene);

        scene.Writing.SaveOnTick();

        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public async Task ASave_FlagsTheNotesMarginAnswers_NeedsReview()
    {
        var scene = OpenStory();
        const string Passage = "The knight guards the well";
        scene.Reader.SetTextSelection(Prose.IndexOf(Passage, StringComparison.Ordinal), Passage.Length);
        scene.Reader.AskAboutThisCommand.Execute(null);
        scene.Reader.QuestionText = "Why does the knight stay?";
        await scene.Reader.SubmitQuestionCommand.ExecuteAsync(null);
        Assert.DoesNotContain("NEEDS REVIEW", Assert.Single(scene.Reader.Annotations).HeaderText, StringComparison.Ordinal);

        scene.Writing.ToggleEditingCommand.Execute(null);
        scene.Writing.EditText = Revised;
        scene.Writing.ToggleEditingCommand.Execute(null);

        Assert.Equal("AUG 11 · NEEDS REVIEW", Assert.Single(scene.Reader.Annotations).HeaderText);
    }

    [Fact]
    public void ANoteDeletedWhileEditing_TheSaveSaysSo_AndTheSectionShowsThePlainLine()
    {
        var scene = EditStory();
        scene.Projects.DeleteResource(NoteIdOf(scene));

        Assert.False(scene.Writing.FinishEditing());

        Assert.Equal("That resource no longer exists.", scene.Shell.Failures.Message);
        Assert.False(scene.Writing.IsEditing);
        Assert.True(scene.Writing.IsNoteGone);
        Assert.True(scene.Writing.HasPlainLine);
        Assert.False(scene.Writing.CanEdit);
    }

    [Fact]
    public void WithNoNote_ThereIsNothingToEdit()
    {
        var scene = OpenStory();
        scene.Projects.DeleteResource(NoteIdOf(scene));
        scene.Detail.Refresh();

        Assert.False(scene.Writing.CanEdit);
        scene.Writing.ToggleEditingCommand.Execute(null);
        Assert.False(scene.Writing.IsEditing);
    }

    // ---- F3: leaving after a save keeps failing ------------------------------------------------

    private const string LeavePrompt = "Leave without saving? Your edits to 'Story' will be lost.";

    private static DomainException Jammed() => new("The vault door is jammed.");

    /// <summary>
    /// Story being edited on screen, after one leave through <paramref name="leave"/> was refused
    /// by a failed save, and a second leave whose save fails again: the page asks.
    /// </summary>
    private static Scene AskedToLeave(InMemoryResourceRepository resources, Action<Scene> leave)
    {
        var scene = EditStoryOnScreen(resources);
        resources.NextUpdateFailure = Jammed();
        leave(scene);
        Assert.Null(scene.Detail.Confirmation);

        resources.NextUpdateFailure = Jammed();
        leave(scene);
        return scene;
    }

    private static void LeaveForTheCalendar(Scene scene) => scene.Shell.NavigateCommand.Execute(AppSection.Calendar);

    [Fact]
    public void TheFirstFailedLeave_StaysWithTheNotice_AndDoesNotAsk()
    {
        var resources = new InMemoryResourceRepository();
        var scene = EditStoryOnScreen(resources);
        resources.NextUpdateFailure = Jammed();

        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);

        Assert.Equal(AppSection.Projects, scene.Shell.ActiveSection);
        Assert.Equal("The vault door is jammed.", scene.Shell.Failures.Message);
        Assert.Null(scene.Detail.Confirmation);
        Assert.Equal(Revised, scene.Writing.EditText);
    }

    [Fact]
    public void ASecondLeave_WhenTheSaveFailsAgain_AsksOnThePageCard_AndStayChangesNothing()
    {
        var resources = new InMemoryResourceRepository();
        var scene = AskedToLeave(resources, LeaveForTheCalendar);

        var prompt = scene.Detail.Confirmation;
        Assert.NotNull(prompt);
        Assert.Equal(LeavePrompt, prompt.Message);
        Assert.Equal("Leave", prompt.ConfirmLabel);
        Assert.Equal("Stay", prompt.KeepLabel);
        Assert.Equal(AppSection.Projects, scene.Shell.ActiveSection);

        scene.Detail.KeepPromptCommand.Execute(null);

        Assert.Null(scene.Detail.Confirmation);
        Assert.Equal(AppSection.Projects, scene.Shell.ActiveSection);
        Assert.True(scene.Writing.IsEditing);
        Assert.Equal(Revised, scene.Writing.EditText);
        Assert.Equal(Prose, StoredText(scene));
    }

    [Fact]
    public void ShellEscape_OnTheLeavePrompt_IsStay()
    {
        var resources = new InMemoryResourceRepository();
        var scene = AskedToLeave(resources, LeaveForTheCalendar);
        Assert.NotNull(scene.Detail.Confirmation);

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Null(scene.Detail.Confirmation);
        Assert.Equal(AppSection.Projects, scene.Shell.ActiveSection);
        Assert.True(scene.Writing.IsEditing);
        Assert.Equal(Revised, scene.Writing.EditText);
        Assert.Equal(Prose, StoredText(scene));
    }

    [Fact]
    public void Leave_OnTheRail_DiscardsTheEdits_AndGoesToTheCalendar_WithNoFurtherSave()
    {
        var resources = new InMemoryResourceRepository();
        var scene = AskedToLeave(resources, LeaveForTheCalendar);
        var writing = scene.Writing;
        resources.NextUpdateFailure = Jammed();

        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal(AppSection.Calendar, scene.Shell.ActiveSection);
        Assert.NotNull(resources.NextUpdateFailure);
        Assert.Equal(Prose, StoredText(scene));
        Assert.False(writing.IsEditing);
        Assert.True(writing.IsReading);
        Assert.Equal(Prose, string.Concat(scene.Reader.NoteSegments.Select(s => s.Text)));
    }

    [Fact]
    public void Leave_WhenOpeningAnotherProject_DiscardsTheEdits_AndOpensIt_WithNoFurtherSave()
    {
        var resources = new InMemoryResourceRepository();
        var scene = AskedToLeave(resources, s => s.Shell.Projects.OpenProject(s.Seeded.PhysicsBridge.Id));
        var noteId = NoteIdOf(scene);
        Assert.Equal(LeavePrompt, scene.Detail.Confirmation?.Message);
        Assert.Equal(scene.Seeded.Overgrome.Id, scene.Detail.Project.Id);
        resources.NextUpdateFailure = Jammed();

        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal(scene.Seeded.PhysicsBridge.Id, scene.Detail.Project.Id);
        Assert.NotNull(resources.NextUpdateFailure);
        Assert.Equal(Prose, scene.Shell.Projects.FindResource(noteId)?.Content);
    }

    [Fact]
    public void Leave_WhenGoingBack_DiscardsTheEdits_AndClosesThePage_WithNoFurtherSave()
    {
        var resources = new InMemoryResourceRepository();
        var scene = AskedToLeave(resources, s => s.Shell.Projects.CloseDetailCommand.Execute(null));
        var noteId = NoteIdOf(scene);
        Assert.Equal(LeavePrompt, scene.Detail.Confirmation?.Message);
        resources.NextUpdateFailure = Jammed();

        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Null(scene.Shell.Projects.Detail);
        Assert.NotNull(resources.NextUpdateFailure);
        Assert.Equal(Prose, scene.Shell.Projects.FindResource(noteId)?.Content);
    }

    [Fact]
    public void Leave_AfterTextWasTypedWhileTheCardWasOpen_KeepsTheText_AndTriesTheSaveAgainAsAFirstFailure()
    {
        var resources = new InMemoryResourceRepository();
        var scene = AskedToLeave(resources, LeaveForTheCalendar);
        Assert.NotNull(scene.Detail.Confirmation);
        scene.Writing.EditText = Revised + " The end.";
        scene.Shell.Failures.Clear();
        resources.NextUpdateFailure = Jammed();

        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Null(resources.NextUpdateFailure);
        Assert.Equal(AppSection.Projects, scene.Shell.ActiveSection);
        Assert.Equal("The vault door is jammed.", scene.Shell.Failures.Message);
        Assert.Null(scene.Detail.Confirmation);
        Assert.True(scene.Writing.IsEditing);
        Assert.Equal(Revised + " The end.", scene.Writing.EditText);
        Assert.Equal(Prose, StoredText(scene));
    }

    [Fact]
    public void ASecondLeave_WhenTheSaveNowSucceeds_LeavesWithNoPrompt()
    {
        var resources = new InMemoryResourceRepository();
        var scene = EditStoryOnScreen(resources);
        resources.NextUpdateFailure = Jammed();
        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);
        Assert.Equal(AppSection.Projects, scene.Shell.ActiveSection);

        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);

        Assert.Equal(AppSection.Calendar, scene.Shell.ActiveSection);
        Assert.Null(scene.Detail.Confirmation);
        Assert.Equal(Revised, StoredText(scene));
    }

    [Fact]
    public void AnEditAfterTheFirstFailure_MakesTheNextFailureAFirstOneAgain()
    {
        var resources = new InMemoryResourceRepository();
        var scene = EditStoryOnScreen(resources);
        resources.NextUpdateFailure = Jammed();
        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);
        scene.Writing.EditText = Revised + " The end.";
        resources.NextUpdateFailure = Jammed();

        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);

        Assert.Equal(AppSection.Projects, scene.Shell.ActiveSection);
        Assert.Null(scene.Detail.Confirmation);
        Assert.Equal(Revised + " The end.", scene.Writing.EditText);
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
