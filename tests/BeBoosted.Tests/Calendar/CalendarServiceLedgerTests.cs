using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Planning;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Calendar;

public sealed class CalendarServiceLedgerTests : IDisposable
{
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 6, 14, 10, 0, TimeSpan.FromHours(-8));

        public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);
    }

    private static readonly DateOnly Date = new(2026, 11, 6);

    private readonly TempDatabase _database = new();
    private readonly FixedClock _clock = new();
    private readonly SqliteTaskRepository _tasks;
    private readonly SqliteCalendarBlockRepository _blocks;
    private readonly SqliteOccurrenceCompletionRepository _completions;
    private readonly SqliteSessionOutcomeLedger _ledger;
    private readonly SqliteProjectRepository _projects;
    private readonly CalendarService _service;

    public CalendarServiceLedgerTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _tasks = new SqliteTaskRepository(_database.Factory);
        _blocks = new SqliteCalendarBlockRepository(_database.Factory);
        _completions = new SqliteOccurrenceCompletionRepository(_database.Factory);
        _ledger = new SqliteSessionOutcomeLedger(_database.Factory);
        _projects = new SqliteProjectRepository(_database.Factory);
        _service = CreateService(new SqliteCalendarMutations(_database.Factory));
    }

    [Theory]
    [InlineData(BlockOutcome.Done, null)]
    [InlineData(BlockOutcome.NeedsMoreTime, 25)]
    [InlineData(BlockOutcome.DidntHappen, null)]
    public void RecordOutcome_WritesTheSessionEvidenceWithTheBlockChange(
        BlockOutcome outcome,
        int? remainingMinutes)
    {
        var project = AddProject();
        var (task, block) = AddOneOffSession(project.Id);

        _service.RecordOutcome(
            block.Id, outcome,
            remainingMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null);

        var record = Assert.Single(_ledger.GetForTask(task.Id));
        Assert.Equal(block.Id, record.BlockId);
        Assert.Equal(Date, record.OccurrenceDate);
        Assert.Equal(project.Id, record.ProjectId);
        Assert.Equal(outcome, record.Outcome);
        Assert.Equal(60, record.PlannedMinutes);
        Assert.Equal(remainingMinutes, record.RemainingMinutes);
        Assert.Equal(_clock.Now, record.RecordedAt);
    }

    [Fact]
    public void ClearSessionOutcome_RemovesTheSessionEvidenceWithTheBlockChange()
    {
        var (task, block) = AddOneOffSession();
        _service.RecordOutcome(block.Id, BlockOutcome.Done);

        var changed = _service.ClearSessionOutcome(block.Id);

        Assert.True(changed);
        Assert.Empty(_ledger.GetForTask(task.Id));
        Assert.Equal(BlockOutcome.None, _blocks.GetById(block.Id)!.Outcome);
    }

    [Fact]
    public void CompleteAndReopenOccurrence_WriteAndRemoveDoneEvidence()
    {
        var (task, block) = AddRepeatingSession();

        Assert.True(_service.CompleteOccurrence(block.Id, Date));

        var record = Assert.Single(_ledger.GetForTask(task.Id));
        Assert.Equal(block.Id, record.BlockId);
        Assert.Equal(Date, record.OccurrenceDate);
        Assert.Equal(BlockOutcome.Done, record.Outcome);
        Assert.Equal(60, record.PlannedMinutes);
        Assert.Null(record.RemainingMinutes);

        Assert.True(_service.ReopenOccurrence(block.Id, Date));
        Assert.Empty(_ledger.GetForTask(task.Id));
    }

    [Fact]
    public void SetOccurrenceCompletion_FollowsTheSameLedgerPath()
    {
        var (task, block) = AddRepeatingSession();

        Assert.True(_service.SetOccurrenceCompletion(block.Id, Date, completed: true));
        Assert.Single(_ledger.GetForTask(task.Id));

        Assert.True(_service.SetOccurrenceCompletion(block.Id, Date, completed: false));
        Assert.Empty(_ledger.GetForTask(task.Id));
    }

    [Fact]
    public void CompleteAndReopenTask_WriteAndRemoveEveryNewlyDoneSessionThatHasEnded()
    {
        var (task, first) = AddOneOffSession();
        var second = CalendarBlock.CreateTaskSession(
            task.Id, Date.AddDays(-1), new TimeOnly(13, 0), new TimeOnly(13, 45), _clock.Now);
        _blocks.Add(second);

        Assert.True(_service.CompleteTask(task.Id));

        var records = _ledger.GetForTask(task.Id);
        Assert.Equal(2, records.Count);
        Assert.Contains(records, record => record.BlockId == first.Id && record.PlannedMinutes == 60);
        Assert.Contains(records, record => record.BlockId == second.Id && record.PlannedMinutes == 45);
        Assert.All(records, record => Assert.Equal(BlockOutcome.Done, record.Outcome));

        Assert.True(_service.ReopenTask(task.Id));
        Assert.Empty(_ledger.GetForTask(task.Id));
    }

    [Fact]
    public void UpdateTaskDetails_UsesTheSameAggregateLedgerPath()
    {
        var (task, _) = AddOneOffSession();
        var details = new TaskDetailsRequest(
            task.Title, task.ProjectId, task.Deadline, task.EstimatedDuration, task.SectionItemId);

        _service.UpdateTaskDetails(
            task.Id, details, new TaskCompletionRequest(Date, Completed: true));
        Assert.Single(_ledger.GetForTask(task.Id));

        _service.UpdateTaskDetails(
            task.Id, details, new TaskCompletionRequest(Date, Completed: false));
        Assert.Empty(_ledger.GetForTask(task.Id));
    }

    [Fact]
    public void UpdateSessionSchedule_UsesTheSameOccurrenceLedgerPath()
    {
        var (task, block) = AddRepeatingSession();
        var schedule = new TaskScheduleRequest(
            block.Date, block.StartTime, block.EndTime, block.Recurrence, block.Title);

        _service.UpdateSessionSchedule(
            task.Id, block.Id, schedule,
            new TaskCompletionRequest(Date, Completed: true));
        Assert.Single(_ledger.GetForTask(task.Id));

        _service.UpdateSessionSchedule(
            task.Id, block.Id, schedule,
            new TaskCompletionRequest(Date, Completed: false));
        Assert.Empty(_ledger.GetForTask(task.Id));
    }

    [Fact]
    public void RecordOutcome_WhenTheLedgerWriteFails_RollsBackTheBlockOutcome()
    {
        var (_, block) = AddOneOffSession();
        var service = CreateService(new FailingLedgerMutations(_database.Factory));

        Assert.Throws<InvalidOperationException>(
            () => service.RecordOutcome(block.Id, BlockOutcome.Done));

        Assert.Equal(BlockOutcome.None, _blocks.GetById(block.Id)!.Outcome);
    }

    // ---- A resolved one-off session's ledger row follows the block ----

    [Fact]
    public void MovingAResolvedSession_ThenClearingItsOutcome_LeavesNoLedgerRow()
    {
        var (task, block) = AddOneOffSession();
        _service.RecordOutcome(block.Id, BlockOutcome.Done);
        _service.MoveBlock(block.Id, Date.AddDays(2), new TimeOnly(13, 0));

        Assert.True(_service.ClearSessionOutcome(block.Id));

        Assert.Empty(_ledger.GetForTask(task.Id));
    }

    [Fact]
    public void MovingAResolvedSession_ThenRecordingAgain_LeavesExactlyOneRowOnTheNewDate()
    {
        var (task, block) = AddOneOffSession();
        _service.RecordOutcome(block.Id, BlockOutcome.Done);
        _service.MoveBlock(block.Id, Date.AddDays(1), new TimeOnly(9, 0));

        _service.RecordOutcome(
            block.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(30));

        var record = Assert.Single(_ledger.GetForTask(task.Id));
        Assert.Equal(Date.AddDays(1), record.OccurrenceDate);
        Assert.Equal(BlockOutcome.NeedsMoreTime, record.Outcome);
        Assert.Equal(30, record.RemainingMinutes);
    }

    [Fact]
    public void ReschedulingAResolvedSession_MovesItsRowToTheNewDate_KeepingItsPlannedMinutesAndRecordingTime()
    {
        var project = AddProject();
        var (task, block) = AddOneOffSession(project.Id);
        _service.RecordOutcome(block.Id, BlockOutcome.Done);
        var recordedAt = _clock.Now;
        _clock.Now = _clock.Now.AddHours(3);

        _service.RescheduleSession(
            block.Id, Date.AddDays(3), new TimeOnly(15, 0), TimeSpan.FromMinutes(90));

        var record = Assert.Single(_ledger.GetForTask(task.Id));
        Assert.Equal(block.Id, record.BlockId);
        Assert.Equal(Date.AddDays(3), record.OccurrenceDate);
        Assert.Equal(60, record.PlannedMinutes);
        Assert.Equal(recordedAt, record.RecordedAt);
        Assert.Equal(BlockOutcome.Done, record.Outcome);
        Assert.Equal(task.Id, record.TaskId);
        Assert.Equal(project.Id, record.ProjectId);
        Assert.Null(record.RemainingMinutes);
    }

    [Fact]
    public void MovingANeedsMoreTimeSession_KeepsItsOutcomeAndRemainingMinutes()
    {
        var (task, block) = AddOneOffSession();
        _service.RecordOutcome(
            block.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(25));

        _service.MoveBlock(block.Id, Date.AddDays(1), new TimeOnly(11, 0));

        var record = Assert.Single(_ledger.GetForTask(task.Id));
        Assert.Equal(Date.AddDays(1), record.OccurrenceDate);
        Assert.Equal(BlockOutcome.NeedsMoreTime, record.Outcome);
        Assert.Equal(25, record.RemainingMinutes);
    }

    [Fact]
    public void ResizingAResolvedSession_LeavesItsPlannedMinutesAsRecorded_UntilTheOutcomeIsRecordedAgain()
    {
        var (task, block) = AddOneOffSession();
        _service.RecordOutcome(block.Id, BlockOutcome.Done);

        _service.ResizeBlock(block.Id, new TimeOnly(10, 30));

        Assert.Equal(60, Assert.Single(_ledger.GetForTask(task.Id)).PlannedMinutes);

        Assert.True(_service.ClearSessionOutcome(block.Id));
        _service.RecordOutcome(block.Id, BlockOutcome.Done);

        var record = Assert.Single(_ledger.GetForTask(task.Id));
        Assert.Equal(Date, record.OccurrenceDate);
        Assert.Equal(90, record.PlannedMinutes);
    }

    [Fact]
    public void EditingAResolvedOneOffsSchedule_MovesItsRowToTheNewDate()
    {
        var (task, block) = AddOneOffSession();
        _service.RecordOutcome(block.Id, BlockOutcome.Done);

        _service.UpdateSessionSchedule(
            task.Id, block.Id,
            new TaskScheduleRequest(Date.AddDays(2), new TimeOnly(9, 0), new TimeOnly(10, 30), null));

        var record = Assert.Single(_ledger.GetForTask(task.Id));
        Assert.Equal(Date.AddDays(2), record.OccurrenceDate);
        Assert.Equal(60, record.PlannedMinutes);
    }

    [Fact]
    public void MovingAResolvedSession_ThenReopeningTheCompletedTask_LeavesNoStaleRow()
    {
        var (task, block) = AddOneOffSession();
        _service.RecordOutcome(block.Id, BlockOutcome.Done);
        _service.MoveBlock(block.Id, Date.AddDays(1), new TimeOnly(9, 0));
        Assert.True(_service.CompleteTask(task.Id));

        Assert.True(_service.ReopenTask(task.Id));

        Assert.Empty(_ledger.GetForTask(task.Id));
        Assert.Equal(BlockOutcome.None, _blocks.GetById(block.Id)!.Outcome);
    }

    [Fact]
    public void MovingAResolvedSession_WhenTheLedgerWriteFails_KeepsTheBlockWhereItWas()
    {
        var (task, block) = AddOneOffSession();
        _service.RecordOutcome(block.Id, BlockOutcome.Done);
        var service = CreateService(new FailingLedgerMutations(_database.Factory));

        Assert.Throws<InvalidOperationException>(
            () => service.MoveBlock(block.Id, Date.AddDays(1), new TimeOnly(11, 0)));

        var stored = _blocks.GetById(block.Id)!;
        Assert.Equal(Date, stored.Date);
        Assert.Equal(new TimeOnly(9, 0), stored.StartTime);
        Assert.Equal(Date, Assert.Single(_ledger.GetForTask(task.Id)).OccurrenceDate);
    }

    [Fact]
    public void ReschedulingAResolvedSession_WhenTheLedgerWriteFails_KeepsTheBlockWhereItWas()
    {
        var (task, block) = AddOneOffSession();
        _service.RecordOutcome(block.Id, BlockOutcome.Done);
        var service = CreateService(new FailingLedgerMutations(_database.Factory));

        Assert.Throws<InvalidOperationException>(
            () => service.RescheduleSession(
                block.Id, Date.AddDays(3), new TimeOnly(15, 0), TimeSpan.FromMinutes(90)));

        var stored = _blocks.GetById(block.Id)!;
        Assert.Equal(Date, stored.Date);
        Assert.Equal(new TimeOnly(9, 0), stored.StartTime);
        Assert.Equal(new TimeOnly(10, 0), stored.EndTime);
        Assert.Equal(Date, Assert.Single(_ledger.GetForTask(task.Id)).OccurrenceDate);
    }

    [Fact]
    public void MovingASessionWithNoOutcome_WritesNoLedgerRow()
    {
        var (task, block) = AddOneOffSession();

        _service.MoveBlock(block.Id, Date.AddDays(1), new TimeOnly(11, 0));

        Assert.Empty(_ledger.GetForTask(task.Id));
        Assert.Equal(Date.AddDays(1), _blocks.GetById(block.Id)!.Date);
    }

    [Fact]
    public void ConvertingAResolvedOneOffToRepeating_RemovesItsLedgerRow()
    {
        var (task, block) = AddOneOffSession();
        _service.RecordOutcome(block.Id, BlockOutcome.Done);

        // A new anchor date too, so the row must be found under the date it was recorded on.
        _service.UpdateSessionSchedule(
            task.Id, block.Id,
            new TaskScheduleRequest(
                Date.AddDays(7), new TimeOnly(9, 0), new TimeOnly(10, 0),
                RecurrenceRule.Weekly(1, DayOfWeek.Friday)));

        Assert.Empty(_ledger.GetForTask(task.Id));
        Assert.Equal(BlockOutcome.None, _blocks.GetById(block.Id)!.Outcome);
    }

    [Fact]
    public void ARepeatingScheduleEdit_RemovesTheLedgerRowsOfOccurrencesThatNoLongerExist()
    {
        var (task, block) = AddRepeatingSession();
        Assert.True(_service.CompleteOccurrence(block.Id, Date));
        Assert.Single(_ledger.GetForTask(task.Id));

        // Fridays become Mondays: the completed Friday occurrence no longer exists.
        _service.UpdateSessionSchedule(
            task.Id, block.Id,
            new TaskScheduleRequest(
                Date.AddDays(-4), new TimeOnly(9, 0), new TimeOnly(10, 0),
                RecurrenceRule.Weekly(1, DayOfWeek.Monday)));

        Assert.Empty(_completions.GetForBlock(block.Id));
        Assert.Empty(_ledger.GetForTask(task.Id));
    }

    // ---- Whole-task completion ledgers only sessions that have ended ----

    [Fact]
    public void CompleteTask_LedgersOnlyTheSessionThatHasEnded_WhileResolvingBoth()
    {
        var (task, ended, upcoming) = AddEndedAndUpcomingSessions();

        Assert.True(_service.CompleteTask(task.Id));

        var record = Assert.Single(_ledger.GetForTask(task.Id));
        Assert.Equal(ended.Id, record.BlockId);
        Assert.Equal(BlockOutcome.Done, record.Outcome);
        Assert.Equal(BlockOutcome.Done, _blocks.GetById(ended.Id)!.Outcome);
        Assert.Equal(BlockOutcome.Done, _blocks.GetById(upcoming.Id)!.Outcome);
    }

    [Fact]
    public void CompleteTask_LeavesTheUpcomingSessionOutOfItsWeekdayRealization()
    {
        // Three earlier Fridays were done. The task has a session that ended yesterday
        // (Thursday) and one this Friday afternoon, which has not ended at completion time.
        foreach (var weeksBack in new[] { 1, 2, 3 })
        {
            var historyTask = AddTask("Friday reading");
            var history = AddSession(
                historyTask, Date.AddDays(-7 * weeksBack), new TimeOnly(13, 0), new TimeOnly(14, 0));
            _service.RecordOutcome(history.Id, BlockOutcome.Done);
        }

        var task = AddTask("Lab report");
        AddSession(task, Date.AddDays(-1), new TimeOnly(9, 0), new TimeOnly(10, 0));
        var upcoming = AddSession(task, Date, new TimeOnly(13, 0), new TimeOnly(14, 0));
        var calibration = new CalibrationService(
            _ledger, _blocks, _completions, new SqliteOccurrenceExceptionRepository(_database.Factory), _clock);

        SetLocalNow(Date, new TimeOnly(12, 0));
        Assert.True(_service.CompleteTask(task.Id));
        Assert.DoesNotContain(_ledger.GetForTask(task.Id), record => record.BlockId == upcoming.Id);

        // A week on, this Friday sits inside the weekday window. The session completed
        // ahead of time counts on neither side: the figure is what it would be without it.
        SetLocalNow(Date.AddDays(8), new TimeOnly(12, 0));
        var after = calibration.ForWeekday(DayOfWeek.Friday);
        _blocks.Delete(upcoming.Id);

        Assert.NotNull(after);
        Assert.Equal(3, after.WeeksSampled);
        Assert.Equal(60, after.AverageRealizedMinutes);
        Assert.Equal(calibration.ForWeekday(DayOfWeek.Friday), after);
    }

    [Fact]
    public void ReopenTask_RemovesTheEndedSessionsRow_AndClearsBothOutcomes()
    {
        var (task, ended, upcoming) = AddEndedAndUpcomingSessions();
        Assert.True(_service.CompleteTask(task.Id));

        Assert.True(_service.ReopenTask(task.Id));

        Assert.Empty(_ledger.GetForTask(task.Id));
        Assert.Equal(BlockOutcome.None, _blocks.GetById(ended.Id)!.Outcome);
        Assert.Equal(BlockOutcome.None, _blocks.GetById(upcoming.Id)!.Outcome);
    }

    /// <summary>
    /// One task with a session that ended at 10:00 and one that ends at 14:00 the same
    /// day, with the clock pinned at noon between them.
    /// </summary>
    private (TaskItem Task, CalendarBlock Ended, CalendarBlock Upcoming) AddEndedAndUpcomingSessions()
    {
        SetLocalNow(Date, new TimeOnly(12, 0));
        var task = AddTask("Lab report");
        var ended = AddSession(task, Date, new TimeOnly(9, 0), new TimeOnly(10, 0));
        var upcoming = AddSession(task, Date, new TimeOnly(13, 0), new TimeOnly(14, 0));
        return (task, ended, upcoming);
    }

    /// <summary>Pins the clock to a local wall-clock time, so Today is that date in any zone.</summary>
    private void SetLocalNow(DateOnly date, TimeOnly time)
        => _clock.Now = new DateTimeOffset(date.ToDateTime(time));

    private TaskItem AddTask(string title)
    {
        var task = TaskItem.Create(title, _clock.Now, estimatedDuration: TimeSpan.FromMinutes(60));
        _tasks.Add(task);
        return task;
    }

    private CalendarBlock AddSession(TaskItem task, DateOnly date, TimeOnly start, TimeOnly end)
    {
        var block = CalendarBlock.CreateTaskSession(task.Id, date, start, end, _clock.Now);
        _blocks.Add(block);
        return block;
    }

    private Project AddProject()
    {
        var project = Project.Create("Schoolwork", ProjectPalette.ColorFor(0), _clock.Now);
        _projects.Add(project);
        return project;
    }

    private (TaskItem Task, CalendarBlock Block) AddOneOffSession(ProjectId? projectId = null)
    {
        var task = TaskItem.Create(
            "Research notes", _clock.Now,
            estimatedDuration: TimeSpan.FromMinutes(60), projectId: projectId);
        _tasks.Add(task);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, Date, new TimeOnly(9, 0), new TimeOnly(10, 0), _clock.Now);
        _blocks.Add(block);
        return (task, block);
    }

    private (TaskItem Task, CalendarBlock Block) AddRepeatingSession()
    {
        var task = TaskItem.Create("Morning run", _clock.Now);
        _tasks.Add(task);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, Date.AddDays(-7), new TimeOnly(9, 0), new TimeOnly(10, 0), _clock.Now,
            RecurrenceRule.Weekly(1, DayOfWeek.Friday));
        _blocks.Add(block);
        return (task, block);
    }

    private CalendarService CreateService(ICalendarMutations mutations)
        => new(
            _blocks, _completions, mutations, _tasks, _clock,
            new SqliteSessionNoteRepository(_database.Factory),
            new SqliteOccurrenceExceptionRepository(_database.Factory));

    private sealed class FailingLedgerMutations(SqliteConnectionFactory factory) : ICalendarMutations
    {
        public void Execute(
            Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository,
                IPlanningProposalRepository, ISessionOutcomeLedger, ISessionNoteRepository,
                IOccurrenceExceptionRepository> mutation)
        {
            using var connection = factory.Open();
            using var transaction = connection.BeginTransaction();
            mutation(
                new SqliteCalendarBlockRepository(connection, transaction),
                new SqliteOccurrenceCompletionRepository(connection, transaction),
                new SqliteTaskRepository(connection, transaction),
                new SqlitePlanningProposalRepository(connection, transaction),
                new ThrowingLedger(new SqliteSessionOutcomeLedger(connection, transaction)),
                new SqliteSessionNoteRepository(connection, transaction),
                new SqliteOccurrenceExceptionRepository(connection, transaction));
            transaction.Commit();
        }
    }

    private sealed class ThrowingLedger(ISessionOutcomeLedger inner) : ISessionOutcomeLedger
    {
        public void Upsert(SessionOutcomeRecord record)
            => throw new InvalidOperationException("injected ledger failure");

        public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate)
            => inner.Remove(blockId, occurrenceDate);

        public IReadOnlyList<SessionOutcomeRecord> GetForTask(TaskId taskId)
            => inner.GetForTask(taskId);

        public IReadOnlyList<SessionOutcomeRecord> GetForProject(ProjectId? projectId)
            => inner.GetForProject(projectId);

        public IReadOnlyList<SessionOutcomeRecord> GetBetween(DateOnly from, DateOnly to)
            => inner.GetBetween(from, to);
    }

    public void Dispose() => _database.Dispose();
}
