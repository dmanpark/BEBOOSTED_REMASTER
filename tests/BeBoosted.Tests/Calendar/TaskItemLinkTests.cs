using BeBoosted.Application.Calendar;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// The whole-task editor's Item field on the save path: <see cref="CalendarService"/> writes a
/// task's item in the task's own transaction on create and on update, after every check it
/// already makes, against the real SQLite stack.
/// </summary>
public sealed class TaskItemLinkTests : IDisposable
{
    private readonly ResourceGroupFixture _f = new();
    private readonly SqliteProjectSectionRepository _sections;
    private readonly SqliteSectionItemRepository _items;
    private readonly SqliteTaskRepository _tasks;
    private readonly CalendarService _calendar;
    private readonly SectionService _service;

    public TaskItemLinkTests()
    {
        var factory = _f.Database.Factory;
        _sections = new SqliteProjectSectionRepository(factory);
        _items = new SqliteSectionItemRepository(factory);
        _tasks = new SqliteTaskRepository(factory);
        var blocks = new SqliteCalendarBlockRepository(factory);
        _calendar = new CalendarService(
            blocks, new SqliteOccurrenceCompletionRepository(factory), new SqliteCalendarMutations(factory),
            _tasks, _f, new SqliteSessionNoteRepository(factory), new SqliteOccurrenceExceptionRepository(factory),
            sectionItems: _items, sections: _sections);
        _service = new SectionService(
            _f.Projects, _sections, _items, _tasks, blocks, new SqliteSessionOutcomeLedger(factory), _f,
            new SqliteLogEntryRepository(factory), _f.Resources, _f.Files, new SqliteItemAttachmentRepository(factory));
    }

    private SectionItem Item(string title, ProjectId? projectId = null)
    {
        var section = _service.CreateSection(projectId ?? _f.Project.Id, SectionKind.Tracker, "Materials", "Qty");
        return _service.CreateItem(section.Id, title);
    }

    private Project OtherProject()
    {
        var project = Project.Create("Garden Plan", "#5B8DEF", _f.Now);
        _f.Projects.Add(project);
        return project;
    }

    private static TaskDetailsRequest Details(string title, ProjectId? projectId, SectionItemId? itemId)
        => new(title, projectId, null, null, itemId);

    private string TasksTable() => string.Join("\n", DatabaseDump.Rows(_f.Database.Factory, "tasks"));

    [Fact]
    public void CreateTask_WithAnItemOfItsProject_StoresTheLink()
    {
        var balsa = Item("Balsa strips");

        var task = _calendar.CreateTask(Details("Cut balsa strips", _f.Project.Id, balsa.Id));

        Assert.Equal(balsa.Id, task.SectionItemId);
        Assert.Equal(balsa.Id, _tasks.GetById(task.Id)!.SectionItemId);
    }

    [Fact]
    public void UpdateTaskDetails_WithAnItem_StoresTheLink_AndNoneClearsIt()
    {
        var balsa = Item("Balsa strips");
        var task = _calendar.CreateTask(Details("Cut balsa strips", _f.Project.Id, null));

        _calendar.UpdateTaskDetails(task.Id, Details("Cut balsa strips", _f.Project.Id, balsa.Id), null, out var linked);

        Assert.True(linked);
        Assert.Equal(balsa.Id, _tasks.GetById(task.Id)!.SectionItemId);

        _calendar.UpdateTaskDetails(task.Id, Details("Cut balsa strips", _f.Project.Id, null), null, out var unlinked);

        Assert.True(unlinked);
        Assert.Null(_tasks.GetById(task.Id)!.SectionItemId);
    }

    /// <summary>Saving the item the task already has, with nothing else changed, writes nothing (H3e).</summary>
    [Fact]
    public void UpdateTaskDetails_WithTheItemItAlreadyHas_WritesNothing()
    {
        var balsa = Item("Balsa strips");
        var task = _calendar.CreateTask(Details("Cut balsa strips", _f.Project.Id, balsa.Id));
        var before = TasksTable();

        _calendar.UpdateTaskDetails(task.Id, Details("Cut balsa strips", _f.Project.Id, balsa.Id), null, out var changed);

        Assert.False(changed);
        Assert.Equal(before, TasksTable());
    }

    [Fact]
    public void CreateTask_WithAnItemInAnotherProject_IsRefused_AndWritesNothing()
    {
        var balsa = Item("Balsa strips");
        var garden = OtherProject();
        var before = TasksTable();

        var error = Assert.Throws<DomainException>(
            () => _calendar.CreateTask(Details("Weed the beds", garden.Id, balsa.Id)));

        Assert.Equal("A task can link only to an item in its own project.", error.Message);
        Assert.Equal(before, TasksTable());
    }

    [Fact]
    public void UpdateTaskDetails_WithAnItemInAnotherProject_IsRefused_AndWritesNothing()
    {
        var balsa = Item("Balsa strips");
        var task = _calendar.CreateTask(Details("Weed the beds", OtherProject().Id, null));
        var before = TasksTable();

        var error = Assert.Throws<DomainException>(
            () => _calendar.UpdateTaskDetails(task.Id, Details("Weed the beds, renamed", task.ProjectId, balsa.Id)));

        Assert.Equal("A task can link only to an item in its own project.", error.Message);
        Assert.Equal(before, TasksTable());
    }

    [Fact]
    public void UpdateTaskDetails_WithAnItemButNoProject_IsRefused_AndWritesNothing()
    {
        var balsa = Item("Balsa strips");
        var task = _calendar.CreateTask(Details("Cut balsa strips", _f.Project.Id, null));
        var before = TasksTable();

        var error = Assert.Throws<DomainException>(
            () => _calendar.UpdateTaskDetails(task.Id, Details("Cut balsa strips", null, balsa.Id)));

        Assert.Equal("A task can link only to an item in its own project.", error.Message);
        Assert.Equal(before, TasksTable());
    }

    /// <summary>The item was deleted while the editor was open: the save fails whole.</summary>
    [Fact]
    public void UpdateTaskDetails_WithAnItemThatIsGone_SaysSo_AndWritesNothing()
    {
        var balsa = Item("Balsa strips");
        var task = _calendar.CreateTask(Details("Cut balsa strips", _f.Project.Id, null));
        _service.DeleteItem(balsa.Id);
        var before = TasksTable();

        var error = Assert.Throws<DomainException>(
            () => _calendar.UpdateTaskDetails(task.Id, Details("Cut balsa strips, renamed", _f.Project.Id, balsa.Id)));

        Assert.Equal("That item no longer exists.", error.Message);
        Assert.Equal(before, TasksTable());
    }

    [Fact]
    public void CreateTask_WithAnItemThatIsGone_SaysSo_AndWritesNothing()
    {
        var balsa = Item("Balsa strips");
        _service.DeleteItem(balsa.Id);
        var before = TasksTable();

        var error = Assert.Throws<DomainException>(
            () => _calendar.CreateTask(Details("Cut balsa strips", _f.Project.Id, balsa.Id)));

        Assert.Equal("That item no longer exists.", error.Message);
        Assert.Equal(before, TasksTable());
    }

    /// <summary>
    /// An item only a Tracker or a Sequence holds. The service never makes one elsewhere, so the
    /// stray row is written straight through the repository.
    /// </summary>
    [Fact]
    public void UpdateTaskDetails_WithAnItemOutsideATrackerOrSequence_IsRefused_AndWritesNothing()
    {
        var log = _service.CreateSection(_f.Project.Id, SectionKind.Log, "Build log", null);
        var stray = SectionItem.Create(log.Id, "Stray entry", 0, _f.Now);
        _items.Add(stray);
        var task = _calendar.CreateTask(Details("Cut balsa strips", _f.Project.Id, null));
        var before = TasksTable();

        var error = Assert.Throws<DomainException>(
            () => _calendar.UpdateTaskDetails(task.Id, Details("Cut balsa strips", _f.Project.Id, stray.Id)));

        Assert.Equal("Only a Tracker or a Sequence holds items.", error.Message);
        Assert.Equal(before, TasksTable());
    }

    /// <summary>
    /// A service built without the item and section lookups cannot check a task's item, so a save
    /// that carries one is refused rather than written unchecked (owner ruling, 2026-12-04).
    /// </summary>
    [Fact]
    public void ASaveCarryingAnItem_OnAServiceWithoutTheLookups_IsRefused_AndWritesNothing()
    {
        var factory = _f.Database.Factory;
        var blind = new CalendarService(
            new SqliteCalendarBlockRepository(factory), new SqliteOccurrenceCompletionRepository(factory),
            new SqliteCalendarMutations(factory), _tasks, _f, new SqliteSessionNoteRepository(factory),
            new SqliteOccurrenceExceptionRepository(factory));
        var balsa = Item("Balsa strips");
        var task = _calendar.CreateTask(Details("Cut balsa strips", _f.Project.Id, null));
        var before = TasksTable();

        Assert.Throws<InvalidOperationException>(
            () => blind.CreateTask(Details("Glue the gussets", _f.Project.Id, balsa.Id)));
        Assert.Throws<InvalidOperationException>(
            () => blind.UpdateTaskDetails(task.Id, Details("Cut balsa strips", _f.Project.Id, balsa.Id)));

        Assert.Equal(before, TasksTable());
    }

    public void Dispose() => _f.Dispose();
}
