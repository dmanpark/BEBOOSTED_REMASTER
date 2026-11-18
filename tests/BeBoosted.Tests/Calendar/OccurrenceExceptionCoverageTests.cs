using BeBoosted.Application.Calendar;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// Coverage counts a repeating session's occurrences as they sit now, on SQLite: a skipped one
/// adds nothing, a moved one adds its own length when its shown date is between today and the
/// deadline (wherever its original date is), and a completed one is read by its original date
/// and counts its own length as done.
/// </summary>
public sealed class OccurrenceExceptionCoverageTests : IDisposable
{
    private static readonly DateOnly Tuesday = OccurrenceExceptionFixture.Tuesday;
    private static readonly TimeOnly Four = new(16, 0);
    private static readonly TimeOnly Five = new(17, 0);
    private static readonly TimeOnly Nine = new(9, 0);

    private readonly OccurrenceExceptionFixture _world = new();
    private readonly CoverageService _coverage;

    public OccurrenceExceptionCoverageTests()
        => _coverage = new CoverageService(_world.Blocks, _world.Completions, _world.Exceptions, _world);

    /// <summary>Ten hours of work due on <paramref name="deadline"/>, on Tuesdays 16:00–17:00 from three weeks ago.</summary>
    private (TaskItem Task, CalendarBlock Series) AddTuesdaysDue(DateOnly deadline)
    {
        var task = TaskItem.Create(
            "Stats HW", _world.Now, estimatedDuration: TimeSpan.FromHours(10), deadline: deadline);
        _world.Tasks.Add(task);
        var series = CalendarBlock.CreateTaskSession(
            task.Id, Tuesday.AddDays(-21), Four, Five, _world.Now, RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        _world.Blocks.Add(series);
        return (task, series);
    }

    private Coverage CoverageOf(TaskItem task) => Assert.IsType<Coverage>(_coverage.For(task));

    [Fact]
    public void ASkippedOccurrence_AddsNothingToPending()
    {
        // Today, next Tuesday and the one after, an hour each.
        var (task, series) = AddTuesdaysDue(Tuesday.AddDays(14));

        _world.Service.SkipOccurrence(series.Id, Tuesday.AddDays(7));

        Assert.Equal(120, CoverageOf(task).PendingMinutes);
    }

    [Fact]
    public void AMovedOccurrence_AddsItsOwnLength()
    {
        var (task, series) = AddTuesdaysDue(Tuesday.AddDays(14));

        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(7), Tuesday.AddDays(8), Nine, new TimeOnly(9, 45));

        Assert.Equal(60 + 45 + 60, CoverageOf(task).PendingMinutes);
    }

    [Fact]
    public void AnOccurrenceMovedPastTheDeadline_IsNotPending()
    {
        var (task, series) = AddTuesdaysDue(Tuesday.AddDays(7));

        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(7), Tuesday.AddDays(8), Nine, new TimeOnly(10, 0));

        Assert.Equal(60, CoverageOf(task).PendingMinutes);
    }

    [Fact]
    public void AnOccurrenceMovedFromPastTheDeadlineToBeforeIt_IsPending()
    {
        var (task, series) = AddTuesdaysDue(Tuesday.AddDays(7));

        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(14), Tuesday.AddDays(6), Nine, new TimeOnly(9, 30));

        Assert.Equal(60 + 30 + 60, CoverageOf(task).PendingMinutes);
    }

    [Fact]
    public void AnOccurrenceMovedAcrossToday_IsPendingOnlyWhereItNowSits()
    {
        var (task, series) = AddTuesdaysDue(Tuesday.AddDays(14));

        // Last Tuesday's, moved from before today to Thursday: pending.
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(-7), Tuesday.AddDays(2), Nine, new TimeOnly(9, 30));
        Assert.Equal(60 + 30 + 60 + 60, CoverageOf(task).PendingMinutes);

        // Next Tuesday's, moved from after today to yesterday: no longer pending.
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(7), Tuesday.AddDays(-1), Nine, new TimeOnly(9, 30));
        Assert.Equal(60 + 30 + 60, CoverageOf(task).PendingMinutes);
    }

    [Fact]
    public void ACompletedMovedOccurrence_IsDoneAtItsOwnLength_AndIsNotPending()
    {
        var (task, series) = AddTuesdaysDue(Tuesday.AddDays(14));
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(7), Tuesday.AddDays(8), Nine, new TimeOnly(9, 45));

        _world.Service.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(7), completed: true);

        var coverage = CoverageOf(task);
        Assert.Equal(600 - 45, coverage.RemainingMinutes);
        Assert.Equal(60 + 60, coverage.PendingMinutes);
    }

    public void Dispose() => _world.Dispose();
}
