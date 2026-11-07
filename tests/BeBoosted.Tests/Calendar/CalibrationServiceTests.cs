using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Calendar;

public sealed class CalibrationServiceTests : IDisposable
{
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now { get; } = new(2026, 11, 6, 14, 10, 0, TimeSpan.FromHours(-8));

        public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);
    }

    private static readonly DateOnly Friday = new(2026, 11, 6);

    private readonly TempDatabase _database = new();
    private readonly FixedClock _clock = new();
    private readonly SqliteTaskRepository _tasks;
    private readonly SqliteCalendarBlockRepository _blocks;
    private readonly SqliteOccurrenceCompletionRepository _completions;
    private readonly SqliteSessionOutcomeLedger _ledger;
    private readonly SqliteProjectRepository _projects;
    private readonly CalibrationService _service;

    public CalibrationServiceTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _tasks = new SqliteTaskRepository(_database.Factory);
        _blocks = new SqliteCalendarBlockRepository(_database.Factory);
        _completions = new SqliteOccurrenceCompletionRepository(_database.Factory);
        _ledger = new SqliteSessionOutcomeLedger(_database.Factory);
        _projects = new SqliteProjectRepository(_database.Factory);
        _service = new CalibrationService(_ledger, _blocks, _completions, _clock);
    }

    [Fact]
    public void ForProject_UsesResolvedDemandAcrossThreeSessions()
    {
        var project = AddProject("Schoolwork");
        AddOutcome(project.Id, BlockOutcome.Done, 60);
        AddOutcome(project.Id, BlockOutcome.Done, 60, dateOffset: -1);
        AddOutcome(project.Id, BlockOutcome.NeedsMoreTime, 60, remainingMinutes: 30, dateOffset: -2);

        var calibration = _service.ForProject(project.Id);

        Assert.NotNull(calibration);
        Assert.Equal(7d / 6d, calibration.Ratio, precision: 6);
        Assert.Equal(3, calibration.SampleSize);
    }

    [Fact]
    public void ForProject_ReturnsNothingBelowTheMinimumSample()
    {
        var project = AddProject("DECA");
        AddOutcome(project.Id, BlockOutcome.Done, 60);
        AddOutcome(project.Id, BlockOutcome.Done, 60, dateOffset: -1);

        Assert.Null(_service.ForProject(project.Id));
    }

    [Fact]
    public void RatiosAndTaskHistory_IgnoreDidntHappenSessions()
    {
        var project = AddProject("Applications");
        var task = AddTask(project.Id);
        AddOutcome(task, BlockOutcome.Done, 45, dateOffset: -1);
        AddOutcome(task, BlockOutcome.NeedsMoreTime, 60, remainingMinutes: 30, dateOffset: -2);
        AddOutcome(task, BlockOutcome.DidntHappen, 120, dateOffset: -3);

        var history = _service.ForTask(task.Id);

        Assert.NotNull(history);
        Assert.Equal(105, history.PlannedMinutes);
        Assert.Equal(135, history.DemandedMinutes);
        Assert.Equal(2, history.Sessions);
        Assert.Null(_service.ForProject(project.Id));
    }

    [Fact]
    public void Overall_CombinesResolvedSessionsAcrossProjectBuckets()
    {
        var project = AddProject("Schoolwork");
        AddOutcome(project.Id, BlockOutcome.Done, 60);
        AddOutcome((ProjectId?)null, BlockOutcome.NeedsMoreTime, 60, remainingMinutes: 30, dateOffset: -1);
        AddOutcome((ProjectId?)null, BlockOutcome.Done, 30, dateOffset: -2);

        var calibration = _service.Overall();

        Assert.NotNull(calibration);
        Assert.Equal(180d / 150d, calibration.Ratio, precision: 6);
        Assert.Equal(3, calibration.SampleSize);
    }

    [Fact]
    public void RatioLookup_OmitsSmallProjectsAndIncludesTheNullProjectBucket()
    {
        var enough = AddProject("Schoolwork");
        var tooSmall = AddProject("DECA");
        for (var index = 0; index < 3; index++)
        {
            AddOutcome(enough.Id, BlockOutcome.Done, 60, dateOffset: -index);
            AddOutcome((ProjectId?)null, BlockOutcome.NeedsMoreTime, 60, 30, dateOffset: -(index + 3));
        }

        AddOutcome(tooSmall.Id, BlockOutcome.Done, 60, dateOffset: -6);
        AddOutcome(tooSmall.Id, BlockOutcome.Done, 60, dateOffset: -7);

        var lookup = _service.RatioLookup();

        Assert.True(lookup.ContainsKey(enough.Id));
        Assert.False(lookup.ContainsKey(tooSmall.Id));
        Assert.True(lookup.ContainsKey(null));
        Assert.Equal(1.5, lookup[null], precision: 6);
    }

    [Fact]
    public void ForWeekday_AveragesOnlyScheduledWeeksAndDeduplicatesCompletionEvidence()
    {
        var task = AddTask();
        var block = CalendarBlock.CreateTaskSession(
            task.Id, Friday.AddDays(-14), new TimeOnly(9, 0), new TimeOnly(10, 0), _clock.Now,
            RecurrenceRule.Weekly(1, DayOfWeek.Friday));
        _blocks.Add(block);
        _completions.Add(new OccurrenceCompletion(block.Id, Friday.AddDays(-14), _clock.Now));
        _completions.Add(new OccurrenceCompletion(block.Id, Friday.AddDays(-7), _clock.Now));
        _ledger.Upsert(new SessionOutcomeRecord(
            block.Id, Friday.AddDays(-14), task.Id, null, BlockOutcome.Done,
            60, null, _clock.Now));

        var realization = _service.ForWeekday(DayOfWeek.Friday);

        Assert.NotNull(realization);
        Assert.Equal(3, realization.WeeksSampled);
        Assert.Equal(60, realization.AveragePlannedMinutes);
        Assert.Equal(40, realization.AverageRealizedMinutes);
    }

    [Fact]
    public void ForWeekday_ReturnsNothingWhenFewerThanThreeWeeksHadScheduledWork()
    {
        AddOneOffSession(Friday.AddDays(-8), 30);
        AddOneOffSession(Friday.AddDays(-15), 30);

        Assert.Null(_service.ForWeekday(DayOfWeek.Thursday));
    }

    [Fact]
    public void ForWeeks_ReturnsAveragePlannedAndRealizedMinutesAcrossSampledWeeks()
    {
        var task = AddTask();
        var block = CalendarBlock.CreateTaskSession(
            task.Id, Friday.AddDays(-14), new TimeOnly(9, 0), new TimeOnly(10, 0), _clock.Now,
            RecurrenceRule.Weekly(1, DayOfWeek.Friday));
        _blocks.Add(block);
        _completions.Add(new OccurrenceCompletion(block.Id, Friday.AddDays(-14), _clock.Now));
        _completions.Add(new OccurrenceCompletion(block.Id, Friday.AddDays(-7), _clock.Now));

        var realization = _service.ForWeeks();

        Assert.NotNull(realization);
        Assert.Equal(60, realization.Value.PlannedMinutes);
        Assert.Equal(40, realization.Value.RealizedMinutes);
        Assert.Equal(3, realization.Value.Weeks);
    }

    private Project AddProject(string name)
    {
        var project = Project.Create(name, ProjectPalette.ColorFor(_projects.GetAll().Count), _clock.Now);
        _projects.Add(project);
        return project;
    }

    private TaskItem AddTask(ProjectId? projectId = null)
    {
        var task = TaskItem.Create("Research notes", _clock.Now, projectId: projectId);
        _tasks.Add(task);
        return task;
    }

    private void AddOutcome(
        ProjectId? projectId,
        BlockOutcome outcome,
        int plannedMinutes,
        int? remainingMinutes = null,
        int dateOffset = 0)
        => AddOutcome(
            AddTask(projectId), outcome, plannedMinutes, remainingMinutes, dateOffset);

    private void AddOutcome(
        TaskItem task,
        BlockOutcome outcome,
        int plannedMinutes,
        int? remainingMinutes = null,
        int dateOffset = 0)
    {
        var date = Friday.AddDays(dateOffset);
        var start = new TimeOnly(9, 0);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, date, start, start.AddMinutes(plannedMinutes), _clock.Now);
        _blocks.Add(block);
        _ledger.Upsert(new SessionOutcomeRecord(
            block.Id, date, task.Id, task.ProjectId, outcome,
            plannedMinutes, remainingMinutes, _clock.Now));
    }

    private void AddOneOffSession(DateOnly date, int minutes)
    {
        var task = AddTask();
        var start = new TimeOnly(9, 0);
        _blocks.Add(CalendarBlock.CreateTaskSession(
            task.Id, date, start, start.AddMinutes(minutes), _clock.Now));
    }

    public void Dispose() => _database.Dispose();
}
