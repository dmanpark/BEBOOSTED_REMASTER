using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// Skipping, moving and restoring one occurrence of a repeating session, on SQLite. Each is
/// one transaction that writes only that occurrence's exception, keyed by its original date;
/// the series itself never changes, and whatever is stored about the occurrence (completion,
/// ledger row, note) stays keyed by the original date.
/// </summary>
public sealed class OccurrenceExceptionServiceTests : IDisposable
{
    private static readonly DateOnly Tuesday = OccurrenceExceptionFixture.Tuesday;
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);
    private static readonly TimeOnly Four = new(16, 0);
    private static readonly TimeOnly Five = new(17, 0);
    private static readonly TimeOnly Nine = new(9, 0);

    private readonly OccurrenceExceptionFixture _world = new();

    /// <summary>Tuesdays 16:00–17:00, from three weeks before today.</summary>
    private CalendarBlock AddTuesdays()
        => _world.AddSeries(Tuesday.AddDays(-21), Four, Five, DayOfWeek.Tuesday);

    private List<BlockOccurrence> OccurrencesOf(CalendarBlock session, DateOnly from, DateOnly to)
        => _world.Service.GetOccurrences(from, to).Where(o => o.Block.Id == session.Id).ToList();

    /// <summary>One of the three writes, each aimed at a different date than the occurrence's own.</summary>
    private static bool Run(CalendarService service, string operation, CalendarBlockId id, DateOnly date)
        => operation switch
        {
            "skip" => service.SkipOccurrence(id, date),
            "move" => service.MoveOccurrence(id, date, date.AddDays(1), Nine, new TimeOnly(10, 0)),
            "restore" => service.RestoreOccurrence(id, date),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null),
        };

    // ---- Skip, move, restore ----

    [Fact]
    public void SkipOccurrence_HidesExactlyThatDate_AndKeepsTheOccurrencesBeforeAndAfter()
    {
        var series = AddTuesdays();

        Assert.True(_world.Service.SkipOccurrence(series.Id, Tuesday));

        var dates = OccurrencesOf(series, Tuesday.AddDays(-7), Tuesday.AddDays(7)).Select(o => o.Date);
        Assert.Equal(new[] { Tuesday.AddDays(-7), Tuesday.AddDays(7) }, dates.ToArray());
        var stored = Assert.Single(_world.Exceptions.GetForBlock(series.Id));
        Assert.Equal(OccurrenceExceptionKind.Skip, stored.Kind);
        Assert.Equal(Tuesday, stored.OccurrenceDate);
    }

    [Fact]
    public void MoveOccurrence_RelocatesThatOccurrence_WithItsOwnTimesAndOriginalDate_AndTheSeriesIsUnchanged()
    {
        var series = AddTuesdays();

        Assert.True(_world.Service.MoveOccurrence(
            series.Id, Tuesday, Thursday, Nine, new TimeOnly(9, 45)));

        var occurrences = OccurrencesOf(series, Tuesday.AddDays(-7), Tuesday.AddDays(13));
        Assert.Equal(
            new[] { Tuesday.AddDays(-7), Thursday, Tuesday.AddDays(7) },
            occurrences.Select(o => o.Date).ToArray());
        var moved = occurrences[1];
        Assert.Equal(Tuesday, moved.OriginalDate);
        Assert.Equal(Nine, moved.StartTime);
        Assert.Equal(new TimeOnly(9, 45), moved.EndTime);
        Assert.True(moved.IsMoved);
        Assert.All(new[] { occurrences[0], occurrences[2] }, ordinary =>
        {
            Assert.Equal(ordinary.Date, ordinary.OriginalDate);
            Assert.Equal(Four, ordinary.StartTime);
            Assert.Equal(Five, ordinary.EndTime);
            Assert.False(ordinary.IsMoved);
        });

        var stored = _world.Blocks.GetById(series.Id);
        Assert.NotNull(stored);
        Assert.Equal(Tuesday.AddDays(-21), stored.Date);
        Assert.Equal(Four, stored.StartTime);
        Assert.Equal(Five, stored.EndTime);
        Assert.Equal(new[] { DayOfWeek.Tuesday }, stored.Recurrence!.DaysOfWeek);
    }

    [Fact]
    public void CompletingAMovedOccurrence_KeysItsCompletionLedgerRowAndNoteByTheOriginalDate()
    {
        var series = AddTuesdays();
        _world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, Nine, new TimeOnly(9, 45));

        Assert.True(_world.Service.SetOccurrenceCompletion(
            series.Id, Tuesday, completed: true, "stopped at question 4"));

        Assert.NotNull(_world.Completions.Get(series.Id, Tuesday));
        Assert.Null(_world.Completions.Get(series.Id, Thursday));
        var record = Assert.Single(_world.Ledger.GetForTask(series.TaskId ?? default));
        Assert.Equal(Tuesday, record.OccurrenceDate);
        Assert.Equal(45, record.PlannedMinutes);
        var note = Assert.Single(_world.Notes.GetForBlock(series.Id));
        Assert.Equal(Tuesday, note.OccurrenceDate);
        Assert.Equal("stopped at question 4", note.Note);

        var shown = Assert.Single(OccurrencesOf(series, Thursday, Thursday));
        Assert.True(shown.IsCompleted);
        Assert.Equal(Tuesday, shown.OriginalDate);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeletingTheSession_RemovesItsExceptions(bool byDeletingTheTask)
    {
        var series = AddTuesdays();
        var other = AddTuesdays();
        _world.Service.SkipOccurrence(series.Id, Tuesday);
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(7), Thursday, Nine, new TimeOnly(10, 0));
        _world.Service.SkipOccurrence(other.Id, Tuesday);

        if (byDeletingTheTask)
        {
            _world.Service.DeleteTask(series.TaskId ?? default);
        }
        else
        {
            _world.Service.UnscheduleSession(series.Id);
        }

        Assert.Equal(1L, _world.ExceptionRowCount());
        Assert.Single(_world.Exceptions.GetForBlock(other.Id));
    }

    [Fact]
    public void MovingAnOccurrenceBackToItsOwnPlace_RemovesItsException()
    {
        var series = AddTuesdays();
        _world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, Nine, new TimeOnly(10, 0));

        Assert.True(_world.Service.MoveOccurrence(series.Id, Tuesday, Tuesday, Four, Five));

        Assert.Equal(0L, _world.ExceptionRowCount());
        var back = Assert.Single(OccurrencesOf(series, Tuesday, Thursday));
        Assert.Equal(Tuesday, back.Date);
        Assert.False(back.IsMoved);

        // Already where the series puts it: nothing to change.
        Assert.False(_world.Service.MoveOccurrence(series.Id, Tuesday, Tuesday, Four, Five));
    }

    [Fact]
    public void MovingAnOccurrenceWhereItAlreadyIs_ChangesNothing()
    {
        var series = AddTuesdays();
        Assert.True(_world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, Nine, new TimeOnly(10, 0)));

        Assert.False(_world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, Nine, new TimeOnly(10, 0)));
        Assert.True(_world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, Nine, new TimeOnly(10, 30)));

        var stored = Assert.Single(_world.Exceptions.GetForBlock(series.Id));
        Assert.Equal(new TimeOnly(10, 30), stored.MovedEnd);
    }

    [Fact]
    public void SkippingAMovedOccurrence_ReplacesTheMove()
    {
        var series = AddTuesdays();
        _world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, Nine, new TimeOnly(10, 0));

        Assert.True(_world.Service.SkipOccurrence(series.Id, Tuesday));

        var stored = Assert.Single(_world.Exceptions.GetForBlock(series.Id));
        Assert.Equal(OccurrenceExceptionKind.Skip, stored.Kind);
        Assert.Null(stored.MovedDate);
        Assert.Null(stored.MovedStart);
        Assert.Null(stored.MovedEnd);
        Assert.Empty(OccurrencesOf(series, Tuesday, Thursday));

        // Skipped already: nothing to change.
        Assert.False(_world.Service.SkipOccurrence(series.Id, Tuesday));
    }

    [Fact]
    public void RestoreOccurrence_RemovesTheException_AndReturnsFalseWhenThereIsNothingToRestore()
    {
        var series = AddTuesdays();
        Assert.False(_world.Service.RestoreOccurrence(series.Id, Tuesday));

        _world.Service.SkipOccurrence(series.Id, Tuesday);
        Assert.True(_world.Service.RestoreOccurrence(series.Id, Tuesday));

        Assert.Equal(0L, _world.ExceptionRowCount());
        var restored = Assert.Single(OccurrencesOf(series, Tuesday, Tuesday));
        Assert.Equal(Four, restored.StartTime);
        Assert.False(_world.Service.RestoreOccurrence(series.Id, Tuesday));
    }

    // ---- Refusals: ruling 2's sentences, and nothing written ----

    [Theory]
    [InlineData("skip")]
    [InlineData("move")]
    [InlineData("restore")]
    public void AnExternalEvent_IsRefused_AndNothingIsWritten(string operation)
    {
        var external = _world.AddExternal(Tuesday, RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));

        var error = Assert.Throws<DomainException>(
            () => Run(_world.Service, operation, external.Id, Tuesday));

        Assert.Equal("External events are never edited by BeBoosted.", error.Message);
        Assert.Equal(0L, _world.ExceptionRowCount());
    }

    [Theory]
    [InlineData("skip")]
    [InlineData("move")]
    [InlineData("restore")]
    public void AOneOffSession_IsRefused_AndNothingIsWritten(string operation)
    {
        var oneOff = _world.AddOneOff(Tuesday, Four, Five);

        var error = Assert.Throws<DomainException>(
            () => Run(_world.Service, operation, oneOff.Id, Tuesday));

        Assert.Equal("That repeating task has no occurrence on that date.", error.Message);
        Assert.Equal(0L, _world.ExceptionRowCount());
    }

    [Theory]
    [InlineData("skip")]
    [InlineData("move")]
    [InlineData("restore")]
    public void ADateTheSeriesDoesNotOccurOn_IsRefused_AndNothingIsWritten(string operation)
    {
        var series = AddTuesdays();
        _world.Service.SkipOccurrence(series.Id, Tuesday.AddDays(7));

        var wednesday = Assert.Throws<DomainException>(
            () => Run(_world.Service, operation, series.Id, Tuesday.AddDays(1)));
        var beforeTheSeries = Assert.Throws<DomainException>(
            () => Run(_world.Service, operation, series.Id, Tuesday.AddDays(-28)));

        Assert.Equal("That repeating task has no occurrence on that date.", wednesday.Message);
        Assert.Equal("That repeating task has no occurrence on that date.", beforeTheSeries.Message);
        var untouched = Assert.Single(_world.Exceptions.GetForBlock(series.Id));
        Assert.Equal(Tuesday.AddDays(7), untouched.OccurrenceDate);
        Assert.Equal(OccurrenceExceptionKind.Skip, untouched.Kind);
    }

    [Theory]
    [InlineData(10, 0, 10, 0)]
    [InlineData(10, 0, 9, 30)]
    public void AMoveThatDoesNotEndAfterItStarts_IsRefused_AndNothingIsWritten(
        int startHour, int startMinute, int endHour, int endMinute)
    {
        var series = AddTuesdays();

        var error = Assert.Throws<DomainException>(() => _world.Service.MoveOccurrence(
            series.Id, Tuesday, Thursday,
            new TimeOnly(startHour, startMinute), new TimeOnly(endHour, endMinute)));

        Assert.Equal("A session must end after it starts.", error.Message);
        Assert.Equal(0L, _world.ExceptionRowCount());
    }

    [Theory]
    [InlineData("skip")]
    [InlineData("move")]
    [InlineData("restore")]
    public void ASessionThatNoLongerExists_IsReportedTheWayEveryOtherWriteReportsIt(string operation)
    {
        var missing = CalendarBlockId.New();

        var error = Assert.Throws<DomainException>(
            () => Run(_world.Service, operation, missing, Tuesday));

        Assert.Equal($"Calendar session {missing} no longer exists.", error.Message);
        Assert.Equal(0L, _world.ExceptionRowCount());
    }

    // ---- One transaction ----

    [Theory]
    [InlineData("skip")]
    [InlineData("move")]
    [InlineData("move back")]
    [InlineData("restore")]
    public void AStorageFailureInside_RollsTheWriteBack(string operation)
    {
        var series = AddTuesdays();
        _world.Service.MoveOccurrence(series.Id, Tuesday, Tuesday.AddDays(3), new TimeOnly(8, 0), new TimeOnly(8, 30));
        var before = _world.Exceptions.Get(series.Id, Tuesday);
        var failing = _world.CreateService(new FailAfterCalendarMutation(_world.Database.Factory));

        var error = Assert.Throws<InvalidOperationException>(() => operation == "move back"
            ? failing.MoveOccurrence(series.Id, Tuesday, Tuesday, Four, Five)
            : Run(failing, operation, series.Id, Tuesday));

        Assert.Equal(FailAfterCalendarMutation.Message, error.Message);
        Assert.NotNull(before);
        Assert.Equal(before, _world.Exceptions.Get(series.Id, Tuesday));
        Assert.Equal(1L, _world.ExceptionRowCount());
    }

    // ---- Reads ----

    [Fact]
    public void GetOccurrenceException_ReturnsTheStoredException_ByTheOriginalDate()
    {
        var series = AddTuesdays();
        Assert.Null(_world.Service.GetOccurrenceException(series.Id, Tuesday));

        _world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, Nine, new TimeOnly(9, 45));

        var exception = _world.Service.GetOccurrenceException(series.Id, Tuesday);
        Assert.NotNull(exception);
        Assert.Equal(OccurrenceExceptionKind.Moved, exception.Kind);
        Assert.Equal(Thursday, exception.MovedDate);
        Assert.Equal(Nine, exception.MovedStart);
        Assert.Equal(new TimeOnly(9, 45), exception.MovedEnd);
        Assert.Null(_world.Service.GetOccurrenceException(series.Id, Thursday));
    }

    [Fact]
    public void GetOccurrenceException_IgnoresAnExceptionThatNoLongerApplies()
    {
        var series = AddTuesdays();
        _world.Service.SkipOccurrence(series.Id, Tuesday);

        _world.Rewrite(series, RecurrenceRule.Weekly(1, DayOfWeek.Wednesday));

        Assert.Null(_world.Service.GetOccurrenceException(series.Id, Tuesday));
    }

    [Fact]
    public void GetSkippedOccurrences_ReturnsOnlyValidSkips_AtTheirSeriesDateAndTimes()
    {
        var series = AddTuesdays();
        var thursdays = _world.AddSeries(Tuesday.AddDays(-19), Nine, new TimeOnly(10, 0), DayOfWeek.Thursday);
        var stopped = _world.AddSeries(
            Tuesday.AddDays(-20), new TimeOnly(12, 0), new TimeOnly(13, 0), DayOfWeek.Wednesday);
        var external = _world.AddExternal(Tuesday, RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        _world.Service.SkipOccurrence(series.Id, Tuesday);
        _world.Service.SkipOccurrence(series.Id, Tuesday.AddDays(14));
        _world.Service.MoveOccurrence(thursdays.Id, Thursday, Thursday.AddDays(1), Nine, new TimeOnly(10, 0));
        _world.Service.SkipOccurrence(stopped.Id, Tuesday.AddDays(1));
        _world.Rewrite(stopped, recurrence: null);
        _world.Exceptions.Upsert(OccurrenceException.Rehydrate(
            external.Id, Tuesday, OccurrenceExceptionKind.Skip, null, null, null));

        var skipped = _world.Service.GetSkippedOccurrences(Tuesday, Tuesday.AddDays(6));

        var only = Assert.Single(skipped);
        Assert.Equal(series.Id, only.Block.Id);
        Assert.Equal(Tuesday, only.Date);
        Assert.Equal(Tuesday, only.OriginalDate);
        Assert.Equal(Four, only.StartTime);
        Assert.Equal(Five, only.EndTime);
        Assert.False(only.IsMoved);
    }

    [Fact]
    public void GetSkippedOccurrences_ReportsASkippedOccurrenceThatWasCompleted_AsCompleted()
    {
        var series = AddTuesdays();
        _world.Service.SetOccurrenceCompletion(series.Id, Tuesday, completed: true);
        _world.Service.SkipOccurrence(series.Id, Tuesday);
        _world.Service.SkipOccurrence(series.Id, Tuesday.AddDays(7));

        var skipped = _world.Service.GetSkippedOccurrences(Tuesday, Tuesday.AddDays(7));

        Assert.Equal(
            new[] { (Tuesday, true), (Tuesday.AddDays(7), false) },
            skipped.Select(o => (o.Date, o.IsCompleted)).ToArray());
    }

    public void Dispose() => _world.Dispose();
}
