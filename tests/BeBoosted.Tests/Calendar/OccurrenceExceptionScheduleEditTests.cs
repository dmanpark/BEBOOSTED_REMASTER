using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// The session editor's save and the opened occurrence's exception, on SQLite: a staged move
/// or restore is applied after everything else in the same transaction, a series edit never
/// touches a moved occurrence, and the exceptions a series edit orphans go with it.
/// </summary>
public sealed class OccurrenceExceptionScheduleEditTests : IDisposable
{
    private static readonly DateOnly Tuesday = OccurrenceExceptionFixture.Tuesday;
    private static readonly DateOnly Anchor = Tuesday.AddDays(-21);
    private static readonly TimeOnly Four = new(16, 0);
    private static readonly TimeOnly Five = new(17, 0);
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly Ten = new(10, 0);

    private readonly OccurrenceExceptionFixture _world = new();

    private static TaskScheduleRequest Weekly(TimeOnly start, TimeOnly end, params DayOfWeek[] days)
        => new(Anchor, start, end, RecurrenceRule.Weekly(1, days));

    private static TaskId TaskOf(CalendarBlock session) => session.TaskId ?? default;

    private List<BlockOccurrence> OccurrencesOf(CalendarBlock session, DateOnly from, DateOnly to)
        => _world.Service.GetOccurrences(from, to).Where(o => o.Block.Id == session.Id).ToList();

    // ---- The staged change ----

    [Fact]
    public void ASave_MovesAndCompletesTheOpenedOccurrence_Together()
    {
        var series = _world.AddSeries(Anchor, Four, Five, DayOfWeek.Tuesday);
        var thursday = Tuesday.AddDays(2);

        _world.Service.UpdateSessionSchedule(
            TaskOf(series), series.Id, Weekly(Four, Five, DayOfWeek.Tuesday),
            new TaskCompletionRequest(Tuesday, Completed: true),
            OccurrenceExceptionRequest.Move(Tuesday, thursday, Nine, new TimeOnly(9, 45)));

        var moved = Assert.Single(OccurrencesOf(series, Tuesday, thursday));
        Assert.Equal(thursday, moved.Date);
        Assert.Equal(Tuesday, moved.OriginalDate);
        Assert.Equal(Nine, moved.StartTime);
        Assert.True(moved.IsCompleted);
        Assert.NotNull(_world.Completions.Get(series.Id, Tuesday));
        var record = Assert.Single(_world.Ledger.GetForTask(TaskOf(series)));
        Assert.Equal(Tuesday, record.OccurrenceDate);
        Assert.Equal(45, record.PlannedMinutes);
    }

    [Fact]
    public void ASaveThatCompletesAnAlreadyMovedOccurrence_RecordsItsMovedLength()
    {
        var series = _world.AddSeries(Anchor, Four, Five, DayOfWeek.Tuesday);
        _world.Service.MoveOccurrence(series.Id, Tuesday, Tuesday.AddDays(2), Nine, new TimeOnly(9, 45));

        _world.Service.UpdateSessionSchedule(
            TaskOf(series), series.Id, Weekly(Four, Five, DayOfWeek.Tuesday),
            new TaskCompletionRequest(Tuesday, Completed: true));

        var record = Assert.Single(_world.Ledger.GetForTask(TaskOf(series)));
        Assert.Equal(Tuesday, record.OccurrenceDate);
        Assert.Equal(45, record.PlannedMinutes);
    }

    [Fact]
    public void ASaveThatRestoresAndCompletesTheOpenedOccurrence_RecordsTheSeriesLength()
    {
        var series = _world.AddSeries(Anchor, Four, Five, DayOfWeek.Tuesday);
        _world.Service.MoveOccurrence(series.Id, Tuesday, Tuesday.AddDays(2), Nine, new TimeOnly(9, 45));

        _world.Service.UpdateSessionSchedule(
            TaskOf(series), series.Id, Weekly(Four, Five, DayOfWeek.Tuesday),
            new TaskCompletionRequest(Tuesday, Completed: true),
            OccurrenceExceptionRequest.Restore(Tuesday));

        var record = Assert.Single(_world.Ledger.GetForTask(TaskOf(series)));
        Assert.Equal(Tuesday, record.OccurrenceDate);
        Assert.Equal(60, record.PlannedMinutes);
    }

    [Fact]
    public void ASave_RestoresTheOpenedOccurrence()
    {
        var series = _world.AddSeries(Anchor, Four, Five, DayOfWeek.Tuesday);
        _world.Service.MoveOccurrence(series.Id, Tuesday, Tuesday.AddDays(2), Nine, Ten);

        _world.Service.UpdateSessionSchedule(
            TaskOf(series), series.Id, Weekly(Four, Five, DayOfWeek.Tuesday),
            occurrenceException: OccurrenceExceptionRequest.Restore(Tuesday));

        Assert.Equal(0L, _world.ExceptionRowCount());
        var restored = Assert.Single(OccurrencesOf(series, Tuesday, Tuesday.AddDays(2)));
        Assert.Equal(Tuesday, restored.Date);
        Assert.Equal(Four, restored.StartTime);
    }

    [Fact]
    public void ASavedMoveToTheSavedSeriesOwnPlace_RemovesTheException()
    {
        var series = _world.AddSeries(Anchor, Four, Five, DayOfWeek.Tuesday);
        _world.Service.MoveOccurrence(series.Id, Tuesday, Tuesday.AddDays(2), Nine, Ten);

        // The series moves to 15:00 in the same save, and the occurrence with it.
        _world.Service.UpdateSessionSchedule(
            TaskOf(series), series.Id, Weekly(new TimeOnly(15, 0), Four, DayOfWeek.Tuesday),
            occurrenceException: OccurrenceExceptionRequest.Move(Tuesday, Tuesday, new TimeOnly(15, 0), Four));

        Assert.Equal(0L, _world.ExceptionRowCount());
    }

    [Fact]
    public void ASeriesTimeEdit_LeavesAMovedOccurrenceWhereItIs()
    {
        var series = _world.AddSeries(Anchor, Four, Five, DayOfWeek.Tuesday);
        _world.Service.MoveOccurrence(series.Id, Tuesday, Tuesday.AddDays(1), Nine, Ten);
        var stored = _world.Exceptions.Get(series.Id, Tuesday);

        _world.Service.UpdateSessionSchedule(
            TaskOf(series), series.Id, Weekly(new TimeOnly(13, 0), new TimeOnly(14, 0), DayOfWeek.Tuesday));

        Assert.Equal(stored, _world.Exceptions.Get(series.Id, Tuesday));
        Assert.Equal(
            new[]
            {
                (Tuesday.AddDays(-7), new TimeOnly(13, 0)),
                (Tuesday.AddDays(1), Nine),
                (Tuesday.AddDays(7), new TimeOnly(13, 0)),
            },
            OccurrencesOf(series, Tuesday.AddDays(-7), Tuesday.AddDays(7))
                .Select(o => (o.Date, o.StartTime)).ToArray());
    }

    [Fact]
    public void AFailingSave_WritesNeitherTheScheduleNorTheException()
    {
        var series = _world.AddSeries(Anchor, Four, Five, DayOfWeek.Tuesday);
        var failing = _world.CreateService(new FailAfterCalendarMutation(_world.Database.Factory));

        var error = Assert.Throws<InvalidOperationException>(() => failing.UpdateSessionSchedule(
            TaskOf(series), series.Id, Weekly(new TimeOnly(13, 0), new TimeOnly(14, 0), DayOfWeek.Tuesday),
            new TaskCompletionRequest(Tuesday, Completed: true),
            OccurrenceExceptionRequest.Move(Tuesday, Tuesday.AddDays(1), Nine, Ten)));

        Assert.Equal(FailAfterCalendarMutation.Message, error.Message);
        Assert.Equal(Four, _world.Blocks.GetById(series.Id)?.StartTime);
        Assert.Equal(0L, _world.ExceptionRowCount());
        Assert.Null(_world.Completions.Get(series.Id, Tuesday));
    }

    [Fact]
    public void ASaveThatRemovesTheOccurrencesWeekday_RefusesTheMove_AndWritesNothing()
    {
        var series = _world.AddSeries(Anchor, Four, Five, DayOfWeek.Tuesday, DayOfWeek.Thursday);
        _world.Service.SkipOccurrence(series.Id, Tuesday.AddDays(7));

        var error = Assert.Throws<DomainException>(() => _world.Service.UpdateSessionSchedule(
            TaskOf(series), series.Id, Weekly(Four, Five, DayOfWeek.Thursday),
            occurrenceException: OccurrenceExceptionRequest.Move(Tuesday, Tuesday.AddDays(1), Nine, Ten)));

        Assert.Equal("That repeating task has no occurrence on that date.", error.Message);
        var unchanged = _world.Blocks.GetById(series.Id);
        Assert.NotNull(unchanged);
        Assert.Equal(
            new[] { DayOfWeek.Tuesday, DayOfWeek.Thursday },
            unchanged.Recurrence!.DaysOfWeek.Order().ToArray());
        var kept = Assert.Single(_world.Exceptions.GetForBlock(series.Id));
        Assert.Equal(Tuesday.AddDays(7), kept.OccurrenceDate);
    }

    [Fact]
    public void ASaveThatTurnsRepeatsOff_RefusesTheMove_AndWritesNothing()
    {
        var series = _world.AddSeries(Anchor, Four, Five, DayOfWeek.Tuesday);

        var error = Assert.Throws<DomainException>(() => _world.Service.UpdateSessionSchedule(
            TaskOf(series), series.Id, new TaskScheduleRequest(Tuesday, Four, Five, null),
            occurrenceException: OccurrenceExceptionRequest.Move(Tuesday, Tuesday.AddDays(1), Nine, Ten)));

        Assert.Equal("That repeating task has no occurrence on that date.", error.Message);
        Assert.NotNull(_world.Blocks.GetById(series.Id)?.Recurrence);
        Assert.Equal(0L, _world.ExceptionRowCount());
    }

    [Fact]
    public void ASavedMoveThatDoesNotEndAfterItStarts_IsRefused_AndWritesNothing()
    {
        var series = _world.AddSeries(Anchor, Four, Five, DayOfWeek.Tuesday);

        var error = Assert.Throws<DomainException>(() => _world.Service.UpdateSessionSchedule(
            TaskOf(series), series.Id, Weekly(new TimeOnly(13, 0), new TimeOnly(14, 0), DayOfWeek.Tuesday),
            occurrenceException: OccurrenceExceptionRequest.Move(Tuesday, Tuesday.AddDays(1), Ten, Nine)));

        Assert.Equal("A session must end after it starts.", error.Message);
        Assert.Equal(Four, _world.Blocks.GetById(series.Id)?.StartTime);
        Assert.Equal(0L, _world.ExceptionRowCount());
    }

    // ---- Orphans go with the series edit that makes them ----

    [Fact]
    public void RemovingAWeekday_DeletesThatWeekdaysExceptions_AndKeepsTheOthers()
    {
        var series = _world.AddSeries(Anchor, Four, Five, DayOfWeek.Tuesday, DayOfWeek.Thursday);
        _world.Service.SkipOccurrence(series.Id, Tuesday);
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(7), Tuesday.AddDays(8), Nine, Ten);
        _world.Service.SkipOccurrence(series.Id, Tuesday.AddDays(2));
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(9), Tuesday.AddDays(10), Nine, Ten);

        _world.Service.UpdateSessionSchedule(
            TaskOf(series), series.Id, Weekly(Four, Five, DayOfWeek.Thursday));

        Assert.Equal(
            new[] { Tuesday.AddDays(2), Tuesday.AddDays(9) },
            _world.Exceptions.GetForBlock(series.Id).Select(e => e.OccurrenceDate).ToArray());
    }

    [Fact]
    public void TurningRepeatsOff_DeletesEveryException()
    {
        var series = _world.AddSeries(Anchor, Four, Five, DayOfWeek.Tuesday, DayOfWeek.Thursday);
        _world.Service.SkipOccurrence(series.Id, Tuesday);
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(2), Tuesday.AddDays(3), Nine, Ten);

        _world.Service.UpdateSessionSchedule(
            TaskOf(series), series.Id, new TaskScheduleRequest(Tuesday, Four, Five, null));

        Assert.Equal(0L, _world.ExceptionRowCount());
    }

    public void Dispose() => _world.Dispose();
}
