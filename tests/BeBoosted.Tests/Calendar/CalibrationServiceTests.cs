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
        public DateTimeOffset Now { get; set; } = new(2026, 11, 6, 14, 10, 0, TimeSpan.FromHours(-8));

        public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);

        /// <summary>Midday on the given local date, so Today is that date in any time zone.</summary>
        public void SetToday(DateOnly date) => Now = new DateTimeOffset(date.ToDateTime(new TimeOnly(12, 0)));
    }

    private static readonly DateOnly Friday = new(2026, 11, 6);

    /// <summary>The Wednesday of the week that starts Monday, November 2, 2026.</summary>
    private static readonly DateOnly Wednesday = new(2026, 11, 4);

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
    public void ForProject_NeverReportsARatioBelowOne()
    {
        // No app path records a negative remaining time; it is the only row shape whose
        // demand falls short of its plan, so it is what proves the floor.
        var project = AddProject("Schoolwork");
        AddOutcome(project.Id, BlockOutcome.Done, 60);
        AddOutcome(project.Id, BlockOutcome.Done, 60, dateOffset: -1);
        AddOutcome(project.Id, BlockOutcome.NeedsMoreTime, 60, remainingMinutes: -90, dateOffset: -2);

        var calibration = _service.ForProject(project.Id);

        Assert.NotNull(calibration);
        Assert.Equal(1d, calibration.Ratio);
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
        // Three past Fridays scheduled; the first two done (the first recorded in both
        // stores), the third not. Today's Friday occurrence is outside the window.
        _clock.SetToday(Friday);
        var task = AddTask();
        var block = CalendarBlock.CreateTaskSession(
            task.Id, Friday.AddDays(-21), new TimeOnly(9, 0), new TimeOnly(10, 0), _clock.Now,
            RecurrenceRule.Weekly(1, DayOfWeek.Friday));
        _blocks.Add(block);
        _completions.Add(new OccurrenceCompletion(block.Id, Friday.AddDays(-21), _clock.Now));
        _completions.Add(new OccurrenceCompletion(block.Id, Friday.AddDays(-14), _clock.Now));
        _ledger.Upsert(new SessionOutcomeRecord(
            block.Id, Friday.AddDays(-21), task.Id, null, BlockOutcome.Done,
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
        // Three past weeks scheduled, two of them done; the current week is outside the window.
        _clock.SetToday(Friday);
        var task = AddTask();
        var block = CalendarBlock.CreateTaskSession(
            task.Id, Friday.AddDays(-21), new TimeOnly(9, 0), new TimeOnly(10, 0), _clock.Now,
            RecurrenceRule.Weekly(1, DayOfWeek.Friday));
        _blocks.Add(block);
        _completions.Add(new OccurrenceCompletion(block.Id, Friday.AddDays(-21), _clock.Now));
        _completions.Add(new OccurrenceCompletion(block.Id, Friday.AddDays(-14), _clock.Now));

        var realization = _service.ForWeeks();

        Assert.NotNull(realization);
        Assert.Equal(60, realization.Value.PlannedMinutes);
        Assert.Equal(40, realization.Value.RealizedMinutes);
        Assert.Equal(3, realization.Value.Weeks);
    }

    [Fact]
    public void ForWeeks_OnAWednesday_AveragesTheEightPreviousFullWeeks()
    {
        _clock.SetToday(Wednesday);

        // Two hours every weekday — a steady 10 h a week — since well before the window,
        // and done in each of the eight full weeks before this one.
        var task = AddTask();
        var block = CalendarBlock.CreateTaskSession(
            task.Id, new DateOnly(2026, 8, 3), new TimeOnly(10, 0), new TimeOnly(12, 0), _clock.Now,
            RecurrenceRule.Weekly(
                1, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
                DayOfWeek.Thursday, DayOfWeek.Friday));
        _blocks.Add(block);
        var firstMonday = new DateOnly(2026, 9, 7);
        for (var date = firstMonday; date < firstMonday.AddDays(56); date = date.AddDays(1))
        {
            if (block.OccursOn(date))
            {
                _completions.Add(new OccurrenceCompletion(block.Id, date, _clock.Now));
            }
        }

        var realization = _service.ForWeeks();

        Assert.NotNull(realization);
        Assert.Equal(600, realization.Value.PlannedMinutes);
        Assert.Equal(600, realization.Value.RealizedMinutes);
        Assert.Equal(8, realization.Value.Weeks);
    }

    [Fact]
    public void ForWeeks_IsUnchangedBySessionsInTheCurrentWeek()
    {
        _clock.SetToday(Wednesday);
        foreach (var weeksBack in new[] { 1, 2, 3 })
        {
            AddDoneSession(Wednesday.AddDays(-7 * weeksBack), 60);
        }

        var before = _service.ForWeeks();

        AddDoneSession(Wednesday.AddDays(-2), 90); // Monday of this week, done
        AddOneOffSession(Wednesday, 45);           // today, not yet resolved
        AddOneOffSession(Wednesday.AddDays(2), 30); // Friday of this week, ahead

        Assert.NotNull(before);
        Assert.Equal(before, _service.ForWeeks());
    }

    [Fact]
    public void ForWeekday_IsNotLoweredByASessionScheduledTodayThatIsNotYetResolved()
    {
        _clock.SetToday(Wednesday);

        // Nine past Wednesdays done; only the eight inside the 56 days before today count.
        for (var weeksBack = 1; weeksBack <= 9; weeksBack++)
        {
            AddDoneSession(Wednesday.AddDays(-7 * weeksBack), 60);
        }

        AddOneOffSession(Wednesday, 60);

        var realization = _service.ForWeekday(DayOfWeek.Wednesday);

        Assert.NotNull(realization);
        Assert.Equal(60, realization.AveragePlannedMinutes);
        Assert.Equal(60, realization.AverageRealizedMinutes);
        Assert.Equal(8, realization.WeeksSampled);
    }

    [Fact]
    public void ForWeeks_ReturnsNothingWhenFewerThanThreeFullWeeksHadScheduledWork()
    {
        _clock.SetToday(Wednesday);
        AddDoneSession(Wednesday.AddDays(-7), 60);
        AddDoneSession(Wednesday.AddDays(-14), 60);

        // The current week is never a sampled week, so it cannot make up the third.
        AddDoneSession(Wednesday.AddDays(-2), 60);

        Assert.Null(_service.ForWeeks());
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

    /// <summary>A one-off session on the given date, resolved Done with its ledger row.</summary>
    private void AddDoneSession(DateOnly date, int minutes)
    {
        var task = AddTask();
        var start = new TimeOnly(9, 0);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, date, start, start.AddMinutes(minutes), _clock.Now);
        block.RecordOutcome(BlockOutcome.Done, _clock.Now);
        _blocks.Add(block);
        _ledger.Upsert(new SessionOutcomeRecord(
            block.Id, date, task.Id, null, BlockOutcome.Done, minutes, null, _clock.Now));
    }

    public void Dispose() => _database.Dispose();
}
