using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Projects;

/// <summary>
/// Writing sections (D4) through <see cref="ProjectService.CreateWritingSection"/> against the
/// real SQLite stack: the section, its Note and, when the project has no ordinary File, a File
/// called "Notes" are written as one unit; deleting the section keeps the Note.
/// </summary>
public sealed class ProjectServiceWritingSectionTests : IDisposable
{
    private readonly ResourceGroupFixture _f = new();
    private readonly SqliteProjectSectionRepository _sections;
    private readonly ProjectService _service;
    private readonly SectionService _sectionService;

    public ProjectServiceWritingSectionTests()
    {
        var factory = _f.Database.Factory;
        _sections = new SqliteProjectSectionRepository(factory);
        _service = _f.CreateService();
        _sectionService = new SectionService(
            _f.Projects, _sections, new SqliteSectionItemRepository(factory), new SqliteTaskRepository(factory),
            new SqliteCalendarBlockRepository(factory), new SqliteSessionOutcomeLedger(factory), _f,
            new SqliteLogEntryRepository(factory), _f.Resources, _f.Files, new SqliteItemAttachmentRepository(factory));
    }

    /// <summary>A project of its own with no Files at all.</summary>
    private Project EmptyProject() => _service.CreateProject("Bridge build");

    private Resource NoteOf(ProjectSection section)
        => _f.Resources.GetById(section.NoteResourceId ?? throw new InvalidOperationException("No note."))
            ?? throw new InvalidOperationException("The note is gone.");

    [Fact]
    public void CreateWritingSection_PutsAnEmptyNoteTitledLikeTheSectionInTheFirstOrdinaryFile()
    {
        var project = EmptyProject();
        _service.CreateLinkedFile(project.Id, "Shared drive", LinkedSourceKind.Drive, "drive-folder-1");
        var first = _service.CreateFile(project.Id, "Truss notes", null);
        _f.Now = _f.Now.AddMinutes(1);
        _service.CreateFile(project.Id, "Load tables", null);

        var section = _service.CreateWritingSection(project.Id, "  Story ");

        var stored = Assert.Single(_sections.GetForProject(project.Id));
        Assert.Equal(section.Id, stored.Id);
        Assert.Equal(SectionKind.Writing, stored.Kind);
        Assert.Equal("Story", stored.Title);
        var note = NoteOf(stored);
        Assert.Equal(ResourceKind.Note, note.Kind);
        Assert.Equal("Story", note.Title);
        Assert.Equal(string.Empty, note.Content);
        Assert.Equal(first.Id, note.FileId);
        Assert.Equal(3, _service.GetFiles(project.Id).Count);
    }

    [Fact]
    public void CreateWritingSection_InAProjectWithNoFile_CreatesAFileCalledNotesForTheNote()
    {
        var project = EmptyProject();

        var section = _service.CreateWritingSection(project.Id, "Story");

        var notes = Assert.Single(_service.GetFiles(project.Id));
        Assert.Equal("Notes", notes.Title);
        Assert.False(notes.IsLinked);
        // The File-creation path's own reservation: a claimed folder segment, made on disk.
        Assert.Equal("Notes", notes.FolderSegment);
        Assert.True(Directory.Exists(Path.Combine(
            _f.ResourcesDirectory, _f.Projects.GetById(project.Id)!.FolderSegment, notes.FolderSegment)));
        Assert.Equal(notes.Id, NoteOf(_sections.GetById(section.Id)!).FileId);
    }

    [Fact]
    public void CreateWritingSection_InAProjectWithOnlyLinkedFiles_CreatesAFileCalledNotesForTheNote()
    {
        var project = EmptyProject();
        var drive = _service.CreateLinkedFile(project.Id, "Shared drive", LinkedSourceKind.Drive, "drive-folder-1");

        var section = _service.CreateWritingSection(project.Id, "Story");

        var notes = Assert.Single(_service.GetFiles(project.Id), file => file.Id != drive.Id);
        Assert.Equal("Notes", notes.Title);
        Assert.False(notes.IsLinked);
        Assert.Equal(notes.Id, NoteOf(_sections.GetById(section.Id)!).FileId);
        Assert.Empty(_service.GetResources(drive.Id));
    }

    [Fact]
    public void CreateWritingSection_GoesAfterTheProjectsLastSection()
    {
        var tracker = _sectionService.CreateSection(_f.Project.Id, SectionKind.Tracker, "Materials", "Qty");

        var writing = _service.CreateWritingSection(_f.Project.Id, "Story");

        Assert.Equal([tracker.Id, writing.Id], _sections.GetForProject(_f.Project.Id).Select(s => s.Id));
        Assert.True(_sections.GetById(writing.Id)!.SortOrder > tracker.SortOrder);
    }

    [Fact]
    public void CreateWritingSection_IndexesTheNote_SoTheProjectsSearchFindsIt()
    {
        var section = _service.CreateWritingSection(_f.Project.Id, "Rotwood story");

        var note = NoteOf(_sections.GetById(section.Id)!);
        Assert.Equal(ResourceIndexState.Indexed, note.IndexState);
        Assert.Contains(_f.Resources.SearchInProject(_f.Project.Id, "Rotwood"), r => r.Id == note.Id);
    }

    [Fact]
    public void CreateWritingSection_WhenTheUnitFails_LeavesNoSectionNoteOrNotesFile()
    {
        var project = EmptyProject();
        var failing = _f.CreateService(mutations: new FailAfterMutation(_f.Database.Factory));

        Assert.Throws<InvalidOperationException>(() => failing.CreateWritingSection(project.Id, "Story"));

        Assert.Empty(DatabaseDump.Rows(_f.Database.Factory, "project_sections"));
        Assert.Empty(_service.GetFiles(project.Id));
        Assert.Empty(DatabaseDump.Rows(_f.Database.Factory, "resources"));
    }

    [Fact]
    public void CreateWritingSection_InAnExistingFile_WhenTheUnitFails_LeavesNoSectionOrNote()
    {
        var failing = _f.CreateService(mutations: new FailAfterMutation(_f.Database.Factory));

        Assert.Throws<InvalidOperationException>(() => failing.CreateWritingSection(_f.Project.Id, "Story"));

        Assert.Empty(DatabaseDump.Rows(_f.Database.Factory, "project_sections"));
        Assert.Empty(_service.GetResources(_f.File.Id));
        Assert.Equal([_f.File.Id], _service.GetFiles(_f.Project.Id).Select(f => f.Id));
    }

    [Fact]
    public void CreateWritingSection_WithABlankName_IsRefused_AndWritesNothing()
    {
        var project = EmptyProject();

        var error = Assert.Throws<DomainException>(() => _service.CreateWritingSection(project.Id, "   "));

        Assert.Equal("A section needs a name.", error.Message);
        Assert.Empty(DatabaseDump.Rows(_f.Database.Factory, "project_sections"));
        Assert.Empty(_service.GetFiles(project.Id));
        Assert.Empty(DatabaseDump.Rows(_f.Database.Factory, "resources"));
    }

    [Fact]
    public void CreateWritingSection_ForAProjectThatNoLongerExists_SaysSo()
    {
        var error = Assert.Throws<DomainException>(() => _service.CreateWritingSection(ProjectId.New(), "Story"));

        Assert.Equal("That project no longer exists.", error.Message);
        Assert.Empty(DatabaseDump.Rows(_f.Database.Factory, "project_sections"));
    }

    [Fact]
    public void DeletingAWritingSection_KeepsItsNoteAndTheNotesFile()
    {
        var project = EmptyProject();
        var section = _service.CreateWritingSection(project.Id, "Story");
        var note = NoteOf(_sections.GetById(section.Id)!);

        _sectionService.DeleteSection(section.Id);

        Assert.Empty(_sections.GetForProject(project.Id));
        Assert.NotNull(_f.Resources.GetById(note.Id));
        Assert.Equal("Notes", Assert.Single(_service.GetFiles(project.Id)).Title);
    }

    [Fact]
    public void DeletingTheNote_KeepsTheWritingSection_WithNoNote()
    {
        var section = _service.CreateWritingSection(_f.Project.Id, "Story");
        var note = NoteOf(_sections.GetById(section.Id)!);

        _service.DeleteResource(note.Id);

        var stored = Assert.Single(_sections.GetForProject(_f.Project.Id));
        Assert.Null(stored.NoteResourceId);
    }

    public void Dispose() => _f.Dispose();
}
