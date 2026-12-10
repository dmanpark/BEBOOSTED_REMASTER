using BeBoosted.Application.Calendar;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Projects;

/// <summary>
/// Sections and items (create, edit, reorder, delete), a task's link to an item, and an item's
/// evidence from the session ledger, through <see cref="SectionService"/> against the real
/// SQLite stack. Outcomes are recorded through the real <see cref="CalendarService"/>.
/// </summary>
public sealed class SectionServiceTests : IDisposable
{
    private static readonly TimeOnly Four = new(16, 0);

    private readonly ResourceGroupFixture _f = new();
    private readonly SqliteProjectSectionRepository _sections;
    private readonly SqliteSectionItemRepository _items;
    private readonly SqliteTaskRepository _tasks;
    private readonly SqliteLogEntryRepository _logs;
    private readonly CalendarService _calendar;
    private readonly SectionService _service;

    public SectionServiceTests()
    {
        var factory = _f.Database.Factory;
        _sections = new SqliteProjectSectionRepository(factory);
        _items = new SqliteSectionItemRepository(factory);
        _tasks = new SqliteTaskRepository(factory);
        _logs = new SqliteLogEntryRepository(factory);
        var blocks = new SqliteCalendarBlockRepository(factory);
        _calendar = new CalendarService(
            blocks, new SqliteOccurrenceCompletionRepository(factory), new SqliteCalendarMutations(factory),
            _tasks, _f, new SqliteSessionNoteRepository(factory), new SqliteOccurrenceExceptionRepository(factory));
        _service = new SectionService(
            _f.Projects, _sections, _items, _tasks, blocks, new SqliteSessionOutcomeLedger(factory), _f, _logs,
            _f.Resources, _f.Files, new SqliteItemAttachmentRepository(factory));
    }

    private ProjectSection Tracker(string title = "Materials", string? label = "Qty")
        => _service.CreateSection(_f.Project.Id, SectionKind.Tracker, title, label);

    private TaskItem NewTask(string title, ProjectId? projectId = null)
        => _calendar.CreateTask(new TaskDetailsRequest(title, projectId ?? _f.Project.Id, null, null, null));

    private TaskItem LinkedTask(string title, SectionItemId itemId)
    {
        var task = NewTask(title);
        return _service.LinkTaskToItem(task.Id, itemId);
    }

    /// <summary>A one-off session <paramref name="daysAgo"/> days before today, resolved with <paramref name="outcome"/>.</summary>
    private CalendarBlock Session(TaskId taskId, int daysAgo, int minutes, BlockOutcome outcome)
    {
        var block = _calendar.AddSession(
            taskId, new TaskScheduleRequest(_f.Today.AddDays(-daysAgo), Four, Four.AddMinutes(minutes), null));
        _calendar.RecordOutcome(block.Id, outcome, outcome == BlockOutcome.NeedsMoreTime ? TimeSpan.FromMinutes(20) : null);
        return block;
    }

    private Project OtherProject()
    {
        var project = Project.Create("Garden Plan", "#5B8DEF", _f.Now);
        _f.Projects.Add(project);
        return project;
    }

    // ---- Sections ----

    [Fact]
    public void CreateSection_AddsItAfterTheLastSection_WithItsKindAndLabel()
    {
        var materials = Tracker();
        var mobs = _service.CreateSection(_f.Project.Id, SectionKind.Tracker, " Mobs ", " HP ");
        var steps = _service.CreateSection(_f.Project.Id, SectionKind.Sequence, "Build procedure", null);

        Assert.Equal(
            [("Materials", "Qty"), ("Mobs", "HP"), ("Build procedure", null)],
            _service.GetSections(_f.Project.Id).Select(s => (s.Title, s.NumberLabel)));
        Assert.Equal(SectionKind.Sequence, _sections.GetById(steps.Id)!.Kind);
        Assert.True(_sections.GetById(mobs.Id)!.SortOrder > _sections.GetById(materials.Id)!.SortOrder);
    }

    [Fact]
    public void CreateSection_InAProjectThatNoLongerExists_SaysSo_AndWritesNothing()
    {
        var error = Assert.Throws<DomainException>(
            () => _service.CreateSection(ProjectId.New(), SectionKind.Tracker, "Materials", "Qty"));

        Assert.Equal("That project no longer exists.", error.Message);
        Assert.Empty(DatabaseDump.Rows(_f.Database.Factory, "project_sections"));
    }

    [Fact]
    public void RenamingASection_AndItsLabel_SavesThem()
    {
        var section = Tracker();
        _f.Now = _f.Now.AddMinutes(3);

        _service.RenameSection(section.Id, " Parts ");
        var relabelled = _service.SetSectionNumberLabel(section.Id, "Count");

        var read = _sections.GetById(section.Id)!;
        Assert.Equal(("Parts", "Count", _f.Now), (read.Title, read.NumberLabel, read.ModifiedAt));
        Assert.Equal("Count", relabelled.NumberLabel);
    }

    [Fact]
    public void EditingASection_ThatNoLongerExists_SaysSo()
    {
        var gone = ProjectSectionId.New();

        Assert.Equal(
            "That section no longer exists.",
            Assert.Throws<DomainException>(() => _service.RenameSection(gone, "Parts")).Message);
        Assert.Equal(
            "That section no longer exists.",
            Assert.Throws<DomainException>(() => _service.SetSectionNumberLabel(gone, "Qty")).Message);
        Assert.Equal(
            "That section no longer exists.",
            Assert.Throws<DomainException>(() => _service.MoveSection(gone, 0)).Message);
        Assert.Equal(
            "That section no longer exists.",
            Assert.Throws<DomainException>(() => _service.DeleteSection(gone)).Message);
    }

    [Fact]
    public void MoveSection_PutsItAtTheIndex_AndNumbersTheSectionsDensely()
    {
        var materials = Tracker("Materials");
        Tracker("Mobs");
        var areas = Tracker("Areas");

        _service.MoveSection(areas.Id, 0);
        Assert.Equal(["Areas", "Materials", "Mobs"], _service.GetSections(_f.Project.Id).Select(s => s.Title));

        _service.MoveSection(materials.Id, 99);
        Assert.Equal(["Areas", "Mobs", "Materials"], _service.GetSections(_f.Project.Id).Select(s => s.Title));
        Assert.Equal([0, 1, 2], _service.GetSections(_f.Project.Id).Select(s => s.SortOrder));
    }

    [Fact]
    public void DeleteSection_DeletesItsItems_UnlinksTheirTasks_AndLeavesEverythingElse()
    {
        var resource = _f.Document("spec.txt", "spec sheet");
        var doomed = Tracker("Materials");
        var kept = Tracker("Mobs");
        var balsa = _service.CreateItem(doomed.Id, "Balsa strips");
        var crawler = _service.CreateItem(kept.Id, "Spore Crawler");
        var cut = LinkedTask("Cut balsa strips", balsa.Id);
        var sketch = LinkedTask("Sketch the crawler", crawler.Id);
        Session(cut.Id, daysAgo: 2, minutes: 45, BlockOutcome.Done);
        var boardBefore = BoardRows();
        var ledgerBefore = DatabaseDump.Rows(_f.Database.Factory, "session_outcomes");
        var cutBefore = _tasks.GetById(cut.Id)!;
        _f.Now = _f.Now.AddMinutes(5);

        _service.DeleteSection(doomed.Id);

        Assert.Null(_sections.GetById(doomed.Id));
        Assert.Null(_items.GetById(balsa.Id));
        var cutAfter = _tasks.GetById(cut.Id)!;
        Assert.Null(cutAfter.SectionItemId);
        Assert.Equal(
            (cutBefore.Title, cutBefore.ProjectId, cutBefore.IsCompleted, cutBefore.ModifiedAt),
            (cutAfter.Title, cutAfter.ProjectId, cutAfter.IsCompleted, cutAfter.ModifiedAt));
        Assert.Equal(crawler.Id, _tasks.GetById(sketch.Id)!.SectionItemId);
        Assert.NotNull(_items.GetById(crawler.Id));
        Assert.Equal(boardBefore, BoardRows());
        Assert.NotNull(_f.Resources.GetById(resource.Id));
        Assert.Equal(ledgerBefore, DatabaseDump.Rows(_f.Database.Factory, "session_outcomes"));
    }

    // ---- Items ----

    [Fact]
    public void CreateItem_AddsItAfterTheLastItem_AsPlanned()
    {
        var section = Tracker();
        var balsa = _service.CreateItem(section.Id, " Balsa strips ");
        var glue = _service.CreateItem(section.Id, "Wood glue");

        Assert.Equal(["Balsa strips", "Wood glue"], _service.GetItems(section.Id).Select(i => i.Title));
        Assert.Equal(ItemStatus.Planned, _items.GetById(balsa.Id)!.Status);
        Assert.True(_items.GetById(glue.Id)!.SortOrder > _items.GetById(balsa.Id)!.SortOrder);
    }

    [Fact]
    public void CreateItem_InASectionThatNoLongerExists_SaysSo()
    {
        var error = Assert.Throws<DomainException>(() => _service.CreateItem(ProjectSectionId.New(), "Balsa strips"));

        Assert.Equal("That section no longer exists.", error.Message);
        Assert.Empty(DatabaseDump.Rows(_f.Database.Factory, "section_items"));
    }

    [Theory]
    [InlineData(SectionKind.Log)]
    [InlineData(SectionKind.Writing)]
    public void CreateItem_InASectionThatHoldsNoItems_IsRefused_AndWritesNothing(SectionKind kind)
    {
        var section = _service.CreateSection(_f.Project.Id, kind, "Load tests", null);

        var error = Assert.Throws<DomainException>(() => _service.CreateItem(section.Id, "Balsa strips"));

        Assert.Equal("Only a Tracker or a Sequence holds items.", error.Message);
        Assert.Empty(DatabaseDump.Rows(_f.Database.Factory, "section_items"));
    }

    [Fact]
    public void EditingAnItem_SavesTitleStatusNumberAndSpec()
    {
        var item = _service.CreateItem(Tracker().Id, "Balsa strips");
        _f.Now = _f.Now.AddMinutes(4);

        _service.RenameItem(item.Id, "Balsa sheets");
        _service.SetItemStatus(item.Id, ItemStatus.Done);
        _service.SetItemNumber(item.Id, 12);
        var last = _service.SetItemSpec(item.Id, " 3 mm, 36 in ");

        var read = _items.GetById(item.Id)!;
        Assert.Equal(
            ("Balsa sheets", ItemStatus.Done, (double?)12, "3 mm, 36 in", (DateTimeOffset?)_f.Now, _f.Now),
            (read.Title, read.Status, read.Number, read.Spec, read.DoneAt, read.ModifiedAt));
        Assert.Equal("3 mm, 36 in", last.Spec);
    }

    [Fact]
    public void EditingAnItem_ThatNoLongerExists_SaysSo()
    {
        var gone = SectionItemId.New();
        Action[] edits =
        [
            () => _service.RenameItem(gone, "Balsa"),
            () => _service.SetItemStatus(gone, ItemStatus.Done),
            () => _service.SetItemNumber(gone, 1),
            () => _service.SetItemSpec(gone, "spec"),
            () => _service.MoveItem(gone, 0),
            () => _service.DeleteItem(gone),
            () => _service.GetEvidence(gone),
        ];

        Assert.All(edits, edit => Assert.Equal(
            "That item no longer exists.", Assert.Throws<DomainException>(edit).Message));
    }

    [Fact]
    public void MoveItem_PutsItAtTheIndex_AndNumbersTheItemsDensely()
    {
        var section = Tracker();
        var balsa = _service.CreateItem(section.Id, "Balsa strips");
        _service.CreateItem(section.Id, "Wood glue");
        var pins = _service.CreateItem(section.Id, "Pins");

        _service.MoveItem(pins.Id, 0);
        Assert.Equal(["Pins", "Balsa strips", "Wood glue"], _service.GetItems(section.Id).Select(i => i.Title));

        _service.MoveItem(balsa.Id, 2);
        Assert.Equal(["Pins", "Wood glue", "Balsa strips"], _service.GetItems(section.Id).Select(i => i.Title));
        Assert.Equal([0, 1, 2], _service.GetItems(section.Id).Select(i => i.SortOrder));
    }

    [Fact]
    public void DeleteItem_UnlinksItsTasks_AndKeepsThem()
    {
        var item = _service.CreateItem(Tracker().Id, "Balsa strips");
        var task = LinkedTask("Cut balsa strips", item.Id);

        _service.DeleteItem(item.Id);

        Assert.Null(_items.GetById(item.Id));
        Assert.Null(_tasks.GetById(task.Id)!.SectionItemId);
        Assert.Equal("Cut balsa strips", _tasks.GetById(task.Id)!.Title);
    }

    // ---- A task's item ----

    [Fact]
    public void LinkTaskToItem_StoresTheLink()
    {
        var item = _service.CreateItem(Tracker().Id, "Balsa strips");
        var task = NewTask("Cut balsa strips");

        var linked = _service.LinkTaskToItem(task.Id, item.Id);

        Assert.Equal(item.Id, linked.SectionItemId);
        Assert.Equal(item.Id, _tasks.GetById(task.Id)!.SectionItemId);
    }

    [Fact]
    public void LinkTaskToItem_InAnotherProject_IsRefused_AndWritesNothing()
    {
        var item = _service.CreateItem(Tracker().Id, "Balsa strips");
        var task = NewTask("Weed the beds", OtherProject().Id);
        var before = DatabaseDump.Rows(_f.Database.Factory, "tasks");

        var error = Assert.Throws<DomainException>(() => _service.LinkTaskToItem(task.Id, item.Id));

        Assert.Equal("A task can link only to an item in its own project.", error.Message);
        Assert.Equal(before, DatabaseDump.Rows(_f.Database.Factory, "tasks"));
    }

    [Fact]
    public void LinkTaskToItem_ForATaskWithNoProject_IsRefused_AndWritesNothing()
    {
        var item = _service.CreateItem(Tracker().Id, "Balsa strips");
        var task = _calendar.CreateTask(new TaskDetailsRequest("Cut balsa strips", null, null, null, null));
        var before = DatabaseDump.Rows(_f.Database.Factory, "tasks");

        var error = Assert.Throws<DomainException>(() => _service.LinkTaskToItem(task.Id, item.Id));

        Assert.Equal("A task can link only to an item in its own project.", error.Message);
        Assert.Equal(before, DatabaseDump.Rows(_f.Database.Factory, "tasks"));
    }

    [Fact]
    public void LinkTaskToItem_WhenTheTaskOrTheItemIsGone_SaysSo()
    {
        var item = _service.CreateItem(Tracker().Id, "Balsa strips");
        var task = NewTask("Cut balsa strips");

        Assert.Equal(
            "That task no longer exists.",
            Assert.Throws<DomainException>(() => _service.LinkTaskToItem(TaskId.New(), item.Id)).Message);
        Assert.Equal(
            "That item no longer exists.",
            Assert.Throws<DomainException>(() => _service.LinkTaskToItem(task.Id, SectionItemId.New())).Message);
        Assert.Equal(
            "That task no longer exists.",
            Assert.Throws<DomainException>(() => _service.UnlinkTask(TaskId.New())).Message);
        Assert.Null(_tasks.GetById(task.Id)!.SectionItemId);
    }

    [Fact]
    public void UnlinkTask_ClearsTheLink_AndKeepsTheTask()
    {
        var item = _service.CreateItem(Tracker().Id, "Balsa strips");
        var task = LinkedTask("Cut balsa strips", item.Id);

        var unlinked = _service.UnlinkTask(task.Id);

        Assert.Null(unlinked.SectionItemId);
        Assert.Null(_tasks.GetById(task.Id)!.SectionItemId);
        Assert.Equal(_f.Project.Id, _tasks.GetById(task.Id)!.ProjectId);
    }

    // ---- Evidence ----

    [Fact]
    public void GetEvidence_CountsTheDoneSessionsOfTheLinkedTasks_TheirMinutes_AndTheLatestDate()
    {
        var item = _service.CreateItem(Tracker().Id, "Balsa strips");
        var cut = LinkedTask("Cut balsa strips", item.Id);
        var sand = LinkedTask("Sand the strips", item.Id);
        Session(cut.Id, daysAgo: 9, minutes: 90, BlockOutcome.Done);
        Session(cut.Id, daysAgo: 6, minutes: 60, BlockOutcome.Done);
        Session(sand.Id, daysAgo: 3, minutes: 45, BlockOutcome.Done);
        Session(sand.Id, daysAgo: 8, minutes: 135, BlockOutcome.Done);

        var evidence = _service.GetEvidence(item.Id);

        Assert.Equal((4, 330, (DateOnly?)_f.Today.AddDays(-3)), (evidence.Sessions, evidence.Minutes, evidence.LastWorked));
    }

    [Fact]
    public void GetEvidence_IgnoresNeedsMoreTimeAndDidntHappen()
    {
        var item = _service.CreateItem(Tracker().Id, "Balsa strips");
        var cut = LinkedTask("Cut balsa strips", item.Id);
        Session(cut.Id, daysAgo: 5, minutes: 60, BlockOutcome.Done);
        Session(cut.Id, daysAgo: 2, minutes: 30, BlockOutcome.NeedsMoreTime);
        Session(cut.Id, daysAgo: 1, minutes: 45, BlockOutcome.DidntHappen);

        var evidence = _service.GetEvidence(item.Id);

        Assert.Equal((1, 60, (DateOnly?)_f.Today.AddDays(-5)), (evidence.Sessions, evidence.Minutes, evidence.LastWorked));
        Assert.Equal(1, Assert.Single(evidence.LinkedTasks).SessionsDone);
    }

    [Fact]
    public void GetEvidence_IgnoresTasksNotLinkedToTheItem()
    {
        var section = Tracker();
        var item = _service.CreateItem(section.Id, "Balsa strips");
        var other = _service.CreateItem(section.Id, "Wood glue");
        var glue = LinkedTask("Buy glue", other.Id);
        var loose = NewTask("Read the rubric");
        Session(glue.Id, daysAgo: 2, minutes: 30, BlockOutcome.Done);
        Session(loose.Id, daysAgo: 2, minutes: 30, BlockOutcome.Done);

        var evidence = _service.GetEvidence(item.Id);

        Assert.Equal((0, 0, (DateOnly?)null), (evidence.Sessions, evidence.Minutes, evidence.LastWorked));
        Assert.Empty(evidence.LinkedTasks);
    }

    [Fact]
    public void GetEvidence_CountsEachLinkedTasksSessionsDoneOfPlanned()
    {
        var item = _service.CreateItem(Tracker().Id, "Balsa strips");
        var cut = LinkedTask("Cut balsa strips", item.Id);
        var sand = LinkedTask("Sand the strips", item.Id);
        var weekly = LinkedTask("Weekly build night", item.Id);
        Session(cut.Id, daysAgo: 4, minutes: 60, BlockOutcome.Done);
        Session(cut.Id, daysAgo: 3, minutes: 60, BlockOutcome.DidntHappen);
        _calendar.AddSession(cut.Id, new TaskScheduleRequest(_f.Today.AddDays(2), Four, Four.AddHours(1), null));
        var series = _calendar.AddSession(
            weekly.Id,
            new TaskScheduleRequest(
                _f.Today.AddDays(-14), Four, Four.AddHours(2), RecurrenceRule.Weekly(1, _f.Today.DayOfWeek)));
        _calendar.CompleteOccurrence(series.Id, _f.Today.AddDays(-7));

        var evidence = _service.GetEvidence(item.Id);

        Assert.Equal(
            [
                ("Cut balsa strips", 1, (int?)3),
                ("Sand the strips", 0, (int?)0),
                ("Weekly build night", 1, (int?)null),
            ],
            evidence.LinkedTasks.Select(t => (t.Title, t.SessionsDone, t.SessionsPlanned)));
        Assert.Equal((2, 180), (evidence.Sessions, evidence.Minutes));
        Assert.All(evidence.LinkedTasks, t => Assert.False(t.IsCompleted));
    }

    [Fact]
    public void GetEvidence_PlansATaskMixingOneOffsAndARepeatingSchedule_AsItsOneOffs_AsTheEditorCountsThem()
    {
        var item = _service.CreateItem(Tracker().Id, "Balsa strips");
        var cut = LinkedTask("Cut balsa strips", item.Id);
        Session(cut.Id, daysAgo: 4, minutes: 60, BlockOutcome.Done);
        _calendar.AddSession(cut.Id, new TaskScheduleRequest(_f.Today.AddDays(2), Four, Four.AddHours(1), null));
        var weekly = _calendar.AddSession(
            cut.Id,
            new TaskScheduleRequest(
                _f.Today.AddDays(-14), Four, Four.AddHours(2), RecurrenceRule.Weekly(1, _f.Today.DayOfWeek)));
        _calendar.CompleteOccurrence(weekly.Id, _f.Today.AddDays(-7));

        var evidence = _service.GetEvidence(item.Id);
        var linked = Assert.Single(evidence.LinkedTasks);

        // The whole-task editor numbers this task's sessions "SESSION 1 OF 2" and "SESSION 2 OF 2":
        // the one-offs alone, the repeating schedule beside them with no number. Done counts
        // against those same one-offs, so the weekly occurrence never makes it "2 of 2".
        Assert.Equal((1, (int?)2), (linked.SessionsDone, linked.SessionsPlanned));

        // The item's evidence line still counts every Done session, the weekly one included.
        Assert.Equal((2, 180), (evidence.Sessions, evidence.Minutes));
    }

    [Fact]
    public void GetLastWorked_GivesEachItemWithDoneSessionsItsLatestDate()
    {
        var section = Tracker();
        var balsa = _service.CreateItem(section.Id, "Balsa strips");
        var glue = _service.CreateItem(section.Id, "Wood glue");
        var pins = _service.CreateItem(section.Id, "Pins");
        var elsewhere = _service.CreateItem(Tracker("Mobs").Id, "Spore Crawler");
        var cut = LinkedTask("Cut balsa strips", balsa.Id);
        var buy = LinkedTask("Buy glue", glue.Id);
        var sketch = LinkedTask("Sketch the crawler", elsewhere.Id);
        Session(cut.Id, daysAgo: 10, minutes: 60, BlockOutcome.Done);
        Session(cut.Id, daysAgo: 4, minutes: 60, BlockOutcome.Done);
        Session(buy.Id, daysAgo: 1, minutes: 30, BlockOutcome.DidntHappen);
        Session(sketch.Id, daysAgo: 1, minutes: 30, BlockOutcome.Done);

        var lastWorked = _service.GetLastWorked(section.Id);

        Assert.Equal(_f.Today.AddDays(-4), Assert.Single(lastWorked, pair => pair.Key == balsa.Id).Value);
        Assert.Single(lastWorked);
        Assert.False(lastWorked.ContainsKey(pins.Id));
    }

    [Fact]
    public void GetLastWorked_ForASectionThatNoLongerExists_SaysSo()
    {
        var error = Assert.Throws<DomainException>(() => _service.GetLastWorked(ProjectSectionId.New()));

        Assert.Equal("That section no longer exists.", error.Message);
    }

    // ---- Logs (Task D3) ----

    private ProjectSection Log(string? unit = "kg", bool higherIsBetter = true)
        => _service.CreateSection(_f.Project.Id, SectionKind.Log, "Load tests", "Failure load", unit, higherIsBetter);

    [Fact]
    public void CreateSection_ForALog_StoresItsLabelUnitAndDirection()
    {
        var log = Log(unit: " kg ", higherIsBetter: false);

        var stored = Assert.Single(_sections.GetForProject(_f.Project.Id));
        Assert.Equal(log.Id, stored.Id);
        Assert.Equal(
            (SectionKind.Log, "Load tests", "Failure load", "kg", false),
            (stored.Kind, stored.Title, stored.NumberLabel, stored.ResultUnit, stored.HigherIsBetter));
    }

    [Fact]
    public void CreateSection_WithoutAUnitOrDirection_HasNoUnit_AndHigherIsBetter()
    {
        _service.CreateSection(_f.Project.Id, SectionKind.Log, "Backtests", "Sharpe");

        var stored = Assert.Single(_sections.GetForProject(_f.Project.Id));
        Assert.Equal(((string?)null, true), (stored.ResultUnit, stored.HigherIsBetter));
    }

    [Fact]
    public void AddLogEntry_StoresIt_AndTheEntriesComeNewestFirst()
    {
        var log = Log();

        _service.AddLogEntry(log.Id, new DateOnly(2026, 11, 5), "Test 1 · prototype", 12, "No gussets yet.");
        _service.AddLogEntry(log.Id, new DateOnly(2026, 11, 26), "Test 4 · full bridge v2", 28, null);
        _service.AddLogEntry(log.Id, new DateOnly(2026, 11, 19), "Test 3 · full bridge v1", null, null);

        var entries = _service.GetLogEntries(log.Id);
        Assert.Equal(
            ["Test 4 · full bridge v2", "Test 3 · full bridge v1", "Test 1 · prototype"],
            entries.Select(e => e.Title));
        Assert.Equal([28, null, 12], entries.Select(e => e.Result));
        Assert.Equal("No gussets yet.", entries[^1].Note);
    }

    [Fact]
    public void AddLogEntry_WithABlankTitle_IsRefused_AndWritesNothing()
    {
        var log = Log();

        var error = Assert.Throws<DomainException>(
            () => _service.AddLogEntry(log.Id, _f.Today, "  ", 28, null));

        Assert.Equal("A log entry needs a title.", error.Message);
        Assert.Empty(_service.GetLogEntries(log.Id));
    }

    [Fact]
    public void AddLogEntry_ToATracker_IsRefused()
    {
        var tracker = Tracker();

        var error = Assert.Throws<DomainException>(
            () => _service.AddLogEntry(tracker.Id, _f.Today, "Test 1", 12, null));

        Assert.Equal("Only a Log holds entries.", error.Message);
        Assert.Empty(_logs.GetForSection(tracker.Id));
    }

    [Fact]
    public void AddLogEntry_ToASectionThatNoLongerExists_SaysSo()
    {
        var log = Log();
        _service.DeleteSection(log.Id);

        var error = Assert.Throws<DomainException>(
            () => _service.AddLogEntry(log.Id, _f.Today, "Test 1", 12, null));

        Assert.Equal("That section no longer exists.", error.Message);
    }

    [Fact]
    public void UpdateLogEntry_SavesItsDateTitleResultAndNote()
    {
        var log = Log();
        var entry = _service.AddLogEntry(log.Id, new DateOnly(2026, 11, 5), "Test 1 · prototype", 12, "No gussets yet.");
        _f.Now = _f.Now.AddMinutes(4);

        var updated = _service.UpdateLogEntry(
            entry.Id, new DateOnly(2026, 11, 6), " Test 1 · prototype B ", 14.5, "  ");

        var stored = _logs.GetById(entry.Id);
        Assert.NotNull(stored);
        Assert.Equal(
            (new DateOnly(2026, 11, 6), "Test 1 · prototype B", (double?)14.5, (string?)null, _f.Now),
            (stored.LoggedOn, stored.Title, stored.Result, stored.Note, stored.ModifiedAt));
        Assert.Equal(stored.Title, updated.Title);
        Assert.Equal(log.Id, stored.SectionId);
    }

    [Fact]
    public void UpdateLogEntry_ClearsTheResult_AndKeepsANote()
    {
        var log = Log();
        var entry = _service.AddLogEntry(log.Id, _f.Today, "Test 2 · single truss", 19, null);

        _service.UpdateLogEntry(entry.Id, _f.Today, "Test 2 · single truss", null, " Held at 19 kg. ");

        var stored = _logs.GetById(entry.Id);
        Assert.NotNull(stored);
        Assert.Equal(((double?)null, "Held at 19 kg."), (stored.Result, stored.Note));
    }

    [Fact]
    public void UpdateLogEntry_WithABlankTitle_IsRefused_AndChangesNothing()
    {
        var log = Log();
        var entry = _service.AddLogEntry(log.Id, _f.Today, "Test 1 · prototype", 12, null);

        var error = Assert.Throws<DomainException>(
            () => _service.UpdateLogEntry(entry.Id, _f.Today.AddDays(-1), "  ", 30, "note"));

        Assert.Equal("A log entry needs a title.", error.Message);
        var stored = _logs.GetById(entry.Id);
        Assert.NotNull(stored);
        Assert.Equal((_f.Today, "Test 1 · prototype", (double?)12, (string?)null), (stored.LoggedOn, stored.Title, stored.Result, stored.Note));
    }

    [Fact]
    public void UpdateLogEntry_WithAResultThatIsNotFinite_IsRefused()
    {
        var log = Log();
        var entry = _service.AddLogEntry(log.Id, _f.Today, "Test 1 · prototype", 12, null);

        var error = Assert.Throws<DomainException>(
            () => _service.UpdateLogEntry(entry.Id, _f.Today, "Test 1 · prototype", double.PositiveInfinity, null));

        Assert.Equal("A number must be a finite value.", error.Message);
        Assert.Equal(12, _logs.GetById(entry.Id)?.Result);
    }

    [Fact]
    public void DeleteLogEntry_DeletesOnlyThatEntry()
    {
        var log = Log();
        var first = _service.AddLogEntry(log.Id, _f.Today.AddDays(-2), "Test 1 · prototype", 12, null);
        _service.AddLogEntry(log.Id, _f.Today, "Test 2 · single truss", 19, null);

        _service.DeleteLogEntry(first.Id);

        Assert.Null(_logs.GetById(first.Id));
        Assert.Equal(["Test 2 · single truss"], _service.GetLogEntries(log.Id).Select(e => e.Title));
        Assert.Single(_service.GetSections(_f.Project.Id));
    }

    [Fact]
    public void EditingOrDeletingALogEntry_ThatNoLongerExists_SaysSo()
    {
        var gone = LogEntryId.New();
        Action[] edits =
        [
            () => _service.UpdateLogEntry(gone, _f.Today, "Test 1", 12, null),
            () => _service.DeleteLogEntry(gone),
        ];

        Assert.All(edits, edit => Assert.Equal(
            "That entry no longer exists.", Assert.Throws<DomainException>(edit).Message));
    }

    [Fact]
    public void SetSectionLogFormat_ChangesTheLabelUnitAndDirection()
    {
        var log = Log();

        _service.SetSectionLogFormat(log.Id, "Deflection", " mm ", higherIsBetter: false);

        var stored = Assert.Single(_sections.GetForProject(_f.Project.Id));
        Assert.Equal(("Deflection", "mm", false), (stored.NumberLabel, stored.ResultUnit, stored.HigherIsBetter));
    }

    [Fact]
    public void SetSectionLogFormat_WithBlanks_ClearsTheLabelAndUnit()
    {
        var log = Log();

        _service.SetSectionLogFormat(log.Id, " ", "", higherIsBetter: true);

        var stored = Assert.Single(_sections.GetForProject(_f.Project.Id));
        Assert.Equal(((string?)null, (string?)null, true), (stored.NumberLabel, stored.ResultUnit, stored.HigherIsBetter));
    }

    [Fact]
    public void SetSectionLogFormat_ForASectionThatNoLongerExists_SaysSo()
    {
        var error = Assert.Throws<DomainException>(
            () => _service.SetSectionLogFormat(ProjectSectionId.New(), "Sharpe", null, higherIsBetter: true));

        Assert.Equal("That section no longer exists.", error.Message);
    }

    // ---- Attached cards (Slice D) ----

    /// <summary>A note on the fixture project's Board, a minute after the last one so the Board's order is fixed.</summary>
    private Resource Card(string title, ProjectFileId? fileId = null)
    {
        _f.Now = _f.Now.AddMinutes(1);
        return _f.CreateService().AddNote(fileId ?? _f.File.Id, title, "Body.");
    }

    private Resource PdfCard(string title)
    {
        _f.Now = _f.Now.AddMinutes(1);
        return _f.CreateService().ImportFile(
            _f.File.Id, ResourceKind.Document, _f.SourceFile("gusset_template.pdf", "%PDF-1.4"), title);
    }

    private SectionItem Item(string title = "Balsa strips") => _service.CreateItem(Tracker().Id, title);

    private int AttachmentRows() => DatabaseDump.Rows(_f.Database.Factory, "item_attachments").Count();

    [Fact]
    public void AttachCard_AttachesCardsInTheOrderAttached_WithTheirKindAndExtension()
    {
        var item = Item();
        var glue = Card("Glue cure times");
        var template = PdfCard("Gusset template");

        _service.AttachCard(item.Id, template.Id);
        _service.AttachCard(item.Id, glue.Id);

        Assert.Equal(
            [
                new AttachedCard(template.Id, _f.File.Id, ResourceKind.Document, "Gusset template", "PDF"),
                new AttachedCard(glue.Id, _f.File.Id, ResourceKind.Note, "Glue cure times", null),
            ],
            _service.GetAttachedCards(item.Id));
    }

    [Fact]
    public void AttachCard_TheSameCardTwice_WritesItOnce()
    {
        var item = Item();
        var glue = Card("Glue cure times");
        _service.AttachCard(item.Id, glue.Id);

        _service.AttachCard(item.Id, glue.Id);

        Assert.Single(_service.GetAttachedCards(item.Id));
        Assert.Equal(1, AttachmentRows());
    }

    [Fact]
    public void AttachCard_FromAnotherProjectsBoard_IsRefused_AndWritesNothing()
    {
        var item = Item();
        var garden = OtherProject();
        var beds = _f.CreateService().CreateFile(garden.Id, "Beds", null);
        var seeds = Card("Seed list", beds.Id);

        var error = Assert.Throws<DomainException>(() => _service.AttachCard(item.Id, seeds.Id));

        Assert.Equal("A card can attach only to an item in its own project.", error.Message);
        Assert.Equal(0, AttachmentRows());
    }

    [Fact]
    public void AttachCard_ACardThatNoLongerExists_SaysSo()
    {
        var item = Item();

        var error = Assert.Throws<DomainException>(() => _service.AttachCard(item.Id, ResourceId.New()));

        Assert.Equal("That resource no longer exists.", error.Message);
        Assert.Equal(0, AttachmentRows());
    }

    [Fact]
    public void AttachCard_ToAnItemThatNoLongerExists_SaysSo()
    {
        var glue = Card("Glue cure times");

        var error = Assert.Throws<DomainException>(() => _service.AttachCard(SectionItemId.New(), glue.Id));

        Assert.Equal("That item no longer exists.", error.Message);
        Assert.Equal(0, AttachmentRows());
    }

    [Fact]
    public void GetAttachableCards_OffersEveryFilesCards_InBoardOrder_LeavingOutAttachedOnesAndOtherProjects()
    {
        var item = Item();
        var photos = _f.CreateService().CreateFile(_f.Project.Id, "Photos", null);
        Card("Glue cure times");
        Card("Joint test", photos.Id);
        var rubric = Card("Grading rubric");
        var pinned = Card("Spec sheet");
        _f.CreateService().PinResource(pinned.Id);
        var garden = OtherProject();
        Card("Seed list", _f.CreateService().CreateFile(garden.Id, "Beds", null).Id);
        _service.AttachCard(item.Id, rubric.Id);

        var offered = _service.GetAttachableCards(item.Id);

        // Pinned first, then newest first, as the Board lists them; the attached rubric is left out.
        Assert.Equal(["Spec sheet", "Joint test", "Glue cure times"], offered.Select(c => c.Title));
        Assert.Equal(photos.Id, offered[1].FileId);
        Assert.DoesNotContain(offered, c => c.Id == rubric.Id);
    }

    [Fact]
    public void DetachCard_RemovesOnlyThatCard()
    {
        var item = Item();
        var glue = Card("Glue cure times");
        var rubric = Card("Grading rubric");
        _service.AttachCard(item.Id, glue.Id);
        _service.AttachCard(item.Id, rubric.Id);

        _service.DetachCard(item.Id, glue.Id);

        Assert.Equal([rubric.Id], _service.GetAttachedCards(item.Id).Select(c => c.Id));
    }

    [Fact]
    public void DetachCard_FromAnItemThatNoLongerExists_SaysSo()
    {
        var error = Assert.Throws<DomainException>(() => _service.DetachCard(SectionItemId.New(), ResourceId.New()));

        Assert.Equal("That item no longer exists.", error.Message);
    }

    [Fact]
    public void GetAttachedCounts_CountsEachItemsCards_AndLeavesOutItemsWithNone()
    {
        var tracker = Tracker();
        var balsa = _service.CreateItem(tracker.Id, "Balsa strips");
        var glue = _service.CreateItem(tracker.Id, "Wood glue");
        _service.CreateItem(tracker.Id, "Pins");
        var times = Card("Glue cure times");
        var rubric = Card("Grading rubric");
        _service.AttachCard(balsa.Id, times.Id);
        _service.AttachCard(balsa.Id, rubric.Id);
        _service.AttachCard(glue.Id, times.Id);

        var counts = _service.GetAttachedCounts(tracker.Id);

        Assert.Equal(2, counts.Count);
        Assert.Equal(2, counts[balsa.Id]);
        Assert.Equal(1, counts[glue.Id]);
    }

    [Fact]
    public void CountAttachedCards_CountsTheFilesCardsAttachedInItsProject_EachOnce()
    {
        var tracker = Tracker();
        var balsa = _service.CreateItem(tracker.Id, "Balsa strips");
        var glue = _service.CreateItem(tracker.Id, "Wood glue");
        var photos = _f.CreateService().CreateFile(_f.Project.Id, "Photos", null);
        var times = Card("Glue cure times");
        var rubric = Card("Grading rubric");
        Card("Unattached");
        var joint = Card("Joint test", photos.Id);
        _service.AttachCard(balsa.Id, times.Id);
        _service.AttachCard(glue.Id, times.Id);
        _service.AttachCard(glue.Id, rubric.Id);
        _service.AttachCard(glue.Id, joint.Id);

        Assert.Equal(2, _service.CountAttachedCards(_f.File.Id));
        Assert.Equal(1, _service.CountAttachedCards(photos.Id));
    }

    [Fact]
    public void DeletingACardOrAnItem_TakesItsAttachments()
    {
        var tracker = Tracker();
        var balsa = _service.CreateItem(tracker.Id, "Balsa strips");
        var glue = _service.CreateItem(tracker.Id, "Wood glue");
        var times = Card("Glue cure times");
        var rubric = Card("Grading rubric");
        _service.AttachCard(balsa.Id, times.Id);
        _service.AttachCard(balsa.Id, rubric.Id);
        _service.AttachCard(glue.Id, rubric.Id);

        _f.CreateService().DeleteResource(rubric.Id);
        _service.DeleteItem(glue.Id);

        Assert.Equal([times.Id], _service.GetAttachedCards(balsa.Id).Select(c => c.Id));
        Assert.Equal(1, AttachmentRows());
    }

    [Fact]
    public void DeleteItem_KeepsItsLinkedTasksUnlinked_TakesItsAttachmentRows_AndLeavesItsCardsOnTheBoard()
    {
        var tracker = Tracker();
        var glue = _service.CreateItem(tracker.Id, "Wood glue");
        var task = LinkedTask("Buy wood glue", glue.Id);
        var times = Card("Glue cure times");
        var rubric = Card("Grading rubric");
        _service.AttachCard(glue.Id, times.Id);
        _service.AttachCard(glue.Id, rubric.Id);
        var board = BoardRows();

        _service.DeleteItem(glue.Id);

        Assert.Null(_items.GetById(glue.Id));
        var kept = _tasks.GetById(task.Id);
        Assert.NotNull(kept);
        Assert.Null(kept.SectionItemId);
        Assert.Equal("Buy wood glue", kept.Title);
        Assert.Equal(0, AttachmentRows());
        Assert.NotNull(_f.Resources.GetById(times.Id));
        Assert.NotNull(_f.Resources.GetById(rubric.Id));
        Assert.Equal(board, BoardRows());
    }

    /// <summary>Every row a Board is built from: Files, groups and resources (cards).</summary>
    private string BoardRows()
        => string.Join(
            "\n",
            new[] { "project_files", "resource_groups", "resources", "projects" }
                .SelectMany(table => DatabaseDump.Rows(_f.Database.Factory, table)));

    public void Dispose() => _f.Dispose();
}
