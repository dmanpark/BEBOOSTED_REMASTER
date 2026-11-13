using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Calendar;

public sealed class CoverageServiceTests : IDisposable
{
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now { get; } = new(new DateTime(2026, 11, 6, 12, 0, 0));

        public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);
    }

    private static readonly DateOnly Today = new(2026, 11, 6);

    private readonly TempDatabase _database = new();
    private readonly FixedClock _clock = new();
    private readonly SqliteTaskRepository _tasks;
    private readonly SqliteCalendarBlockRepository _blocks;
    private readonly SqliteOccurrenceCompletionRepository _completions;
    private readonly CoverageService _service;

    public CoverageServiceTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _tasks = new SqliteTaskRepository(_database.Factory);
        _blocks = new SqliteCalendarBlockRepository(_database.Factory);
        _completions = new SqliteOccurrenceCompletionRepository(_database.Factory);
        _service = new CoverageService(
            _blocks, _completions, new SqliteOccurrenceExceptionRepository(_database.Factory), _clock);
    }

    [Fact]
    public void TwoPendingSessionsBeforeTheDeadline_CountAsPending()
    {
        var task = AddTask(estimateMinutes: 300, deadlineOffset: 5);
        AddSession(task, 1, 60);
        AddSession(task, 3, 60);

        var coverage = _service.For(task);

        Assert.NotNull(coverage);
        Assert.Equal(120, coverage.PendingMinutes);
        Assert.Equal(300, coverage.RemainingMinutes);
        Assert.Equal(Today.AddDays(5), coverage.Deadline);
        Assert.Equal(180, coverage.ShortfallMinutes);
        Assert.False(coverage.IsCovered);
    }

    [Fact]
    public void ASessionAfterTheDeadline_IsNotPending()
    {
        var task = AddTask(estimateMinutes: 120, deadlineOffset: 5);
        AddSession(task, 5, 60);
        AddSession(task, 6, 60);

        Assert.Equal(60, _service.For(task)?.PendingMinutes);
    }

    [Fact]
    public void ADoneSession_IsSubtractedFromRemainingAndIsNotPending()
    {
        var task = AddTask(estimateMinutes: 180, deadlineOffset: 5);
        AddSession(task, -1, 60, BlockOutcome.Done, recordedAt: 0);
        AddSession(task, 2, 60);

        var coverage = _service.For(task);

        Assert.NotNull(coverage);
        Assert.Equal(60, coverage.PendingMinutes);
        Assert.Equal(120, coverage.RemainingMinutes);
    }

    [Fact]
    public void ADoneSessionRecordedBeforeANeedsMoreTime_IsIgnored()
    {
        var task = AddTask(estimateMinutes: 90, deadlineOffset: 5);
        AddSession(task, -3, 60, BlockOutcome.Done, recordedAt: 1);
        AddSession(task, -2, 30, BlockOutcome.NeedsMoreTime, recordedAt: 2);

        Assert.Equal(90, _service.For(task)?.RemainingMinutes);
    }

    [Fact]
    public void ADoneSessionRecordedAfterANeedsMoreTime_IsSubtracted()
    {
        var task = AddTask(estimateMinutes: 90, deadlineOffset: 5);
        AddSession(task, -3, 60, BlockOutcome.Done, recordedAt: 1);
        AddSession(task, -2, 30, BlockOutcome.NeedsMoreTime, recordedAt: 2);
        AddSession(task, -1, 40, BlockOutcome.Done, recordedAt: 3);

        Assert.Equal(50, _service.For(task)?.RemainingMinutes);
    }

    [Fact]
    public void ADidntHappenSession_CountsAsNeitherPendingNorDone()
    {
        var task = AddTask(estimateMinutes: 60, deadlineOffset: 5);
        AddSession(task, -1, 60, BlockOutcome.DidntHappen, recordedAt: 0);

        var coverage = _service.For(task);

        Assert.NotNull(coverage);
        Assert.Equal(0, coverage.PendingMinutes);
        Assert.Equal(60, coverage.RemainingMinutes);
    }

    [Fact]
    public void FutureRepeatingOccurrencesThroughTheDeadline_CountOnceEachAsPending()
    {
        var task = AddTask(estimateMinutes: 600, deadlineOffset: 3);
        AddSession(task, -10, 30, recurrence: RecurrenceRule.Daily());

        // Today through the deadline is four days of 30 minutes.
        Assert.Equal(120, _service.For(task)?.PendingMinutes);
    }

    [Fact]
    public void ADailySessionDueOnTheLastDate_IsCounted_WithoutBuildingAListOfItsOccurrences()
    {
        var task = AddTask(estimateMinutes: 600, deadlineOffset: DateOnly.MaxValue.DayNumber - Today.DayNumber);
        AddSession(task, -10, 60, recurrence: RecurrenceRule.Daily());

        var before = GC.GetAllocatedBytesForCurrentThread();
        var coverage = _service.For(task);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // An hour every day from today through December 31, 9999: 2,912,134 days.
        Assert.Equal(60 * (DateOnly.MaxValue.DayNumber - Today.DayNumber + 1), coverage?.PendingMinutes);

        // A list of those occurrences, sorted, is about half a gigabyte.
        Assert.True(allocated < 50_000_000, $"Coverage allocated {allocated} bytes.");
    }

    [Fact]
    public void ADailySessionDueOnTheLastDate_WithMorePendingMinutesThanACoverageHolds_ReadsAsTheMost()
    {
        var task = AddTask(estimateMinutes: 600, deadlineOffset: DateOnly.MaxValue.DayNumber - Today.DayNumber);

        // Fourteen hours every day through December 31, 9999: 2,446,192,560 minutes.
        AddSession(task, -10, 14 * 60, recurrence: RecurrenceRule.Daily());

        var coverage = _service.For(task);

        Assert.NotNull(coverage);
        Assert.Equal(int.MaxValue, coverage.PendingMinutes);
        Assert.True(coverage.IsCovered);
    }

    [Fact]
    public void ACompletedRepeatingOccurrence_CountsAsDoneAndIsNotPending()
    {
        var task = AddTask(estimateMinutes: 600, deadlineOffset: 3);
        var block = AddSession(task, -10, 30, recurrence: RecurrenceRule.Daily());
        _completions.Add(OccurrenceCompletion.Create(block, Today, _clock.Now));
        _completions.Add(OccurrenceCompletion.Create(block, Today.AddDays(-4), _clock.Now));

        var coverage = _service.For(task);

        Assert.NotNull(coverage);
        Assert.Equal(90, coverage.PendingMinutes);
        Assert.Equal(540, coverage.RemainingMinutes);
    }

    [Fact]
    public void ACompletedRepeatingOccurrenceRecordedBeforeANeedsMoreTime_IsIgnored()
    {
        var task = AddTask(estimateMinutes: 100, deadlineOffset: 3);
        var block = AddSession(task, -10, 30, recurrence: RecurrenceRule.Daily());
        _completions.Add(OccurrenceCompletion.Create(block, Today.AddDays(-2), _clock.Now.AddDays(-2)));
        AddSession(task, -1, 20, BlockOutcome.NeedsMoreTime, recordedAt: -1);

        Assert.Equal(100, _service.For(task)?.RemainingMinutes);
    }

    [Fact]
    public void ATaskWithAllItsWorkDoneAndNothingPending_IsCovered()
    {
        var task = AddTask(estimateMinutes: 60, deadlineOffset: 5);
        AddSession(task, -1, 60, BlockOutcome.Done, recordedAt: 0);

        var coverage = _service.For(task);

        Assert.NotNull(coverage);
        Assert.Equal(0, coverage.PendingMinutes);
        Assert.Equal(0, coverage.RemainingMinutes);
        Assert.True(coverage.IsCovered);
        Assert.Equal(1d, coverage.Fraction);
    }

    [Fact]
    public void ARemainingOfZeroOrLess_IsCoveredAndNotUnderfunded()
    {
        var task = AddTask(estimateMinutes: 60, deadlineOffset: 2);
        AddSession(task, -2, 90, BlockOutcome.Done, recordedAt: 0);

        var coverage = _service.For(task);

        Assert.NotNull(coverage);
        Assert.Equal(-30, coverage.RemainingMinutes);
        Assert.True(coverage.IsCovered);
        Assert.False(_service.IsUnderfunded(task));
    }

    [Fact]
    public void ATaskWithoutADeadline_HasNoCoverage()
    {
        var task = AddTask(estimateMinutes: 60, deadlineOffset: null);

        Assert.Null(_service.For(task));
    }

    [Fact]
    public void ATaskWithoutAnEstimate_HasNoCoverage()
    {
        var task = AddTask(estimateMinutes: null, deadlineOffset: 3);

        Assert.Null(_service.For(task));
    }

    [Fact]
    public void ACompletedTask_HasNoCoverage()
    {
        var task = AddTask(estimateMinutes: 60, deadlineOffset: 3);
        task.Complete(_clock.Now);

        Assert.Null(_service.For(task));
    }

    [Fact]
    public void IsUnderfunded_IsFalseFifteenDaysOutAndTrueFourteen()
    {
        var far = AddTask(estimateMinutes: 60, deadlineOffset: 15);
        var near = AddTask(estimateMinutes: 60, deadlineOffset: 14);

        Assert.False(_service.IsUnderfunded(far));
        Assert.True(_service.IsUnderfunded(near));
    }

    [Fact]
    public void IsUnderfunded_IsFalseWhenTheTaskIsCovered()
    {
        var task = AddTask(estimateMinutes: 60, deadlineOffset: 3);
        AddSession(task, 1, 60);

        Assert.False(_service.IsUnderfunded(task));
    }

    [Fact]
    public void AnOverdueUncoveredTask_IsUnderfunded()
    {
        var task = AddTask(estimateMinutes: 60, deadlineOffset: -2);

        Assert.True(_service.IsUnderfunded(task));
    }

    [Fact]
    public void ForAll_ReturnsEntriesOnlyForTasksThatHaveCoverage()
    {
        var covered = AddTask(estimateMinutes: 60, deadlineOffset: 3);
        var noDeadline = AddTask(estimateMinutes: 60, deadlineOffset: null);

        var all = _service.ForAll([covered, noDeadline]);

        Assert.Single(all);
        Assert.True(all.ContainsKey(covered.Id));
    }

    private TaskItem AddTask(int? estimateMinutes, int? deadlineOffset)
    {
        var task = TaskItem.Create(
            "Essay",
            _clock.Now,
            estimatedDuration: estimateMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null,
            deadline: deadlineOffset is { } offset ? Today.AddDays(offset) : null);
        _tasks.Add(task);
        return task;
    }

    /// <summary>
    /// A session on today plus the offset. A resolved outcome is recorded at the clock's
    /// now plus recordedAt hours, so tests order outcomes without touching the date.
    /// </summary>
    private CalendarBlock AddSession(
        TaskItem task,
        int dayOffset,
        int minutes,
        BlockOutcome outcome = BlockOutcome.None,
        int recordedAt = 0,
        RecurrenceRule? recurrence = null)
    {
        var start = new TimeOnly(9, 0);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, Today.AddDays(dayOffset), start, start.AddMinutes(minutes), _clock.Now,
            recurrence);
        if (outcome != BlockOutcome.None)
        {
            block.RecordOutcome(outcome, _clock.Now.AddHours(recordedAt));
        }

        _blocks.Add(block);
        return block;
    }

    public void Dispose() => _database.Dispose();
}
