using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Calendar;

public sealed class SqliteSessionOutcomeLedgerTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 14, 30, 0, TimeSpan.FromHours(-8));
    private static readonly DateOnly Date = new(2026, 11, 6);

    private readonly TempDatabase _database = new();
    private readonly SqliteTaskRepository _tasks;
    private readonly SqliteCalendarBlockRepository _blocks;
    private readonly SqliteProjectRepository _projects;
    private readonly SqliteSessionOutcomeLedger _ledger;

    public SqliteSessionOutcomeLedgerTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _tasks = new SqliteTaskRepository(_database.Factory);
        _blocks = new SqliteCalendarBlockRepository(_database.Factory);
        _projects = new SqliteProjectRepository(_database.Factory);
        _ledger = new SqliteSessionOutcomeLedger(_database.Factory);
    }

    [Fact]
    public void Upsert_RoundTripsEveryColumnThroughEachReadShape()
    {
        var project = AddProject();
        var (task, block) = AddSession(project.Id);
        var record = new SessionOutcomeRecord(
            block.Id, Date, task.Id, project.Id, BlockOutcome.NeedsMoreTime,
            PlannedMinutes: 75, RemainingMinutes: 20, RecordedAt: Now.AddHours(2));

        _ledger.Upsert(record);

        Assert.Equal(record, Assert.Single(_ledger.GetForTask(task.Id)));
        Assert.Equal(record, Assert.Single(_ledger.GetForProject(project.Id)));
        Assert.Equal(record, Assert.Single(_ledger.GetBetween(Date, Date)));
        Assert.Empty(_ledger.GetBetween(Date.AddDays(1), Date.AddDays(2)));
    }

    [Fact]
    public void Upsert_ReplacesTheExistingRowForTheSameBlockAndOccurrence()
    {
        var (task, block) = AddSession();
        _ledger.Upsert(new SessionOutcomeRecord(
            block.Id, Date, task.Id, null, BlockOutcome.Done, 60, null, Now));
        var replacement = new SessionOutcomeRecord(
            block.Id, Date, task.Id, null, BlockOutcome.NeedsMoreTime, 90, 30, Now.AddHours(1));

        _ledger.Upsert(replacement);

        Assert.Equal(replacement, Assert.Single(_ledger.GetForTask(task.Id)));
    }

    [Fact]
    public void Remove_DeletesOnlyTheRequestedOccurrence()
    {
        var (task, block) = AddSession();
        var otherDate = Date.AddDays(7);
        _ledger.Upsert(new SessionOutcomeRecord(
            block.Id, Date, task.Id, null, BlockOutcome.Done, 60, null, Now));
        _ledger.Upsert(new SessionOutcomeRecord(
            block.Id, otherDate, task.Id, null, BlockOutcome.Done, 60, null, Now));

        _ledger.Remove(block.Id, Date);

        var remaining = Assert.Single(_ledger.GetForTask(task.Id));
        Assert.Equal(otherDate, remaining.OccurrenceDate);
    }

    [Fact]
    public void GetForProject_WithNull_ReturnsOnlyTasksWithoutAProject()
    {
        var project = AddProject();
        var (projectTask, projectBlock) = AddSession(project.Id, "Project task");
        var (plainTask, plainBlock) = AddSession(title: "Plain task");
        _ledger.Upsert(new SessionOutcomeRecord(
            projectBlock.Id, Date, projectTask.Id, project.Id, BlockOutcome.Done, 60, null, Now));
        var plain = new SessionOutcomeRecord(
            plainBlock.Id, Date, plainTask.Id, null, BlockOutcome.Done, 45, null, Now);
        _ledger.Upsert(plain);

        Assert.Equal(plain, Assert.Single(_ledger.GetForProject(null)));
    }

    [Fact]
    public void DeletingTheBlock_CascadesItsLedgerRows()
    {
        var (task, block) = AddSession();
        _ledger.Upsert(new SessionOutcomeRecord(
            block.Id, Date, task.Id, null, BlockOutcome.Done, 60, null, Now));

        _blocks.Delete(block.Id);

        Assert.Empty(_ledger.GetForTask(task.Id));
    }

    [Fact]
    public void DeletingTheTask_CascadesItsLedgerRows()
    {
        var (task, block) = AddSession();
        _ledger.Upsert(new SessionOutcomeRecord(
            block.Id, Date, task.Id, null, BlockOutcome.Done, 60, null, Now));

        _tasks.Delete(task.Id);

        Assert.Empty(_ledger.GetForTask(task.Id));
    }

    private Project AddProject()
    {
        var project = Project.Create("Schoolwork", ProjectPalette.ColorFor(0), Now);
        _projects.Add(project);
        return project;
    }

    private (TaskItem Task, CalendarBlock Block) AddSession(
        ProjectId? projectId = null,
        string title = "Research notes")
    {
        var task = TaskItem.Create(title, Now, projectId: projectId);
        _tasks.Add(task);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, Date, new TimeOnly(9, 0), new TimeOnly(10, 0), Now);
        _blocks.Add(block);
        return (task, block);
    }

    public void Dispose() => _database.Dispose();
}
