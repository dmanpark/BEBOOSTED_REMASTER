using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// Swapping two sessions, on SQLite: each takes the other's date and start and keeps its own
/// length, in one transaction. A repeating session moves only that occurrence, through its
/// exception, and the series never changes. A resolved session that changes date takes its
/// ledger row and note with it, as a plain move does.
/// </summary>
public sealed class SwapSessionsTests : IDisposable
{
    private static readonly DateOnly Monday = OccurrenceExceptionFixture.Tuesday.AddDays(-1);
    private static readonly DateOnly Tuesday = OccurrenceExceptionFixture.Tuesday;
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);

    private readonly OccurrenceExceptionFixture _world = new();

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    private static SessionRef Ref(CalendarBlock oneOff) => new(oneOff.Id, oneOff.Date);

    private SessionPlace PlaceOf(CalendarBlock oneOff)
    {
        var stored = _world.Blocks.GetById(oneOff.Id);
        Assert.NotNull(stored);
        return new(stored.Date, stored.StartTime, stored.EndTime);
    }

    /// <summary>Tuesdays 16:00–17:00, from three weeks before today.</summary>
    private CalendarBlock AddTuesdays() => _world.AddSeries(Tuesday.AddDays(-21), At(16), At(17), DayOfWeek.Tuesday);

    /// <summary>The series is stored as it was added: a swap moves one occurrence, never the series.</summary>
    private void AssertSeriesUnchanged(CalendarBlock series)
    {
        var stored = _world.Blocks.GetById(series.Id);
        Assert.NotNull(stored);
        Assert.Equal((series.Date, series.StartTime, series.EndTime), (stored.Date, stored.StartTime, stored.EndTime));
        Assert.NotNull(stored.Recurrence);
        Assert.Equal(series.Recurrence?.DaysOfWeek, stored.Recurrence.DaysOfWeek);
    }

    [Fact]
    public void Swap_ExchangesDateAndStart_AndEachKeepsItsOwnLength()
    {
        var dragged = _world.AddOneOff(Tuesday, At(9), At(10));
        var target = _world.AddOneOff(Tuesday, At(14), At(14, 30));

        var record = _world.Service.SwapSessions(Ref(dragged), Ref(target));

        Assert.Equal(new SessionPlace(Tuesday, At(14), At(15)), PlaceOf(dragged));
        Assert.Equal(new SessionPlace(Tuesday, At(9), At(9, 30)), PlaceOf(target));
        Assert.Null(record.Created);
        Assert.Collection(
            record.Moved,
            first =>
            {
                Assert.Equal(dragged.Id, first.Session.Id);
                Assert.Equal(new SessionPlace(Tuesday, At(9), At(10)), first.From);
                Assert.Equal(new SessionPlace(Tuesday, At(14), At(15)), first.To);
            },
            second =>
            {
                Assert.Equal(target.Id, second.Session.Id);
                Assert.Equal(new SessionPlace(Tuesday, At(14), At(14, 30)), second.From);
                Assert.Equal(new SessionPlace(Tuesday, At(9), At(9, 30)), second.To);
            });
    }

    [Fact]
    public void Swap_AcrossDays_PutsTheDraggedSessionAtTheTargetsStart()
    {
        var dragged = _world.AddOneOff(Monday, At(9), At(10));
        var target = _world.AddOneOff(Thursday, At(15, 30), At(16, 15));

        _world.Service.SwapSessions(Ref(dragged), Ref(target));

        Assert.Equal(new SessionPlace(Thursday, At(15, 30), At(16, 30)), PlaceOf(dragged));
        Assert.Equal(new SessionPlace(Monday, At(9), At(9, 45)), PlaceOf(target));
    }

    [Fact]
    public void Swap_WithARepeatingTarget_WritesOneExceptionForThatOccurrence_AndLeavesTheSeriesAlone()
    {
        var series = AddTuesdays();
        var dragged = _world.AddOneOff(Thursday, At(9), At(9, 30));

        _world.Service.SwapSessions(Ref(dragged), new SessionRef(series.Id, Tuesday));

        Assert.Equal(new SessionPlace(Tuesday, At(16), At(16, 30)), PlaceOf(dragged));
        var exception = Assert.Single(_world.Exceptions.GetForBlock(series.Id));
        Assert.Equal(Tuesday, exception.OccurrenceDate);
        Assert.Equal(OccurrenceExceptionKind.Moved, exception.Kind);
        Assert.Equal(Thursday, exception.MovedDate);
        Assert.Equal(At(9), exception.MovedStart);
        Assert.Equal(At(10), exception.MovedEnd);

        var stored = _world.Blocks.GetById(series.Id);
        Assert.NotNull(stored);
        Assert.Equal(Tuesday.AddDays(-21), stored.Date);
        Assert.Equal(At(16), stored.StartTime);
        Assert.Equal(At(17), stored.EndTime);
        Assert.Equal([DayOfWeek.Tuesday], stored.Recurrence!.DaysOfWeek);
        Assert.Contains(
            _world.Service.GetOccurrences(Tuesday.AddDays(7), Tuesday.AddDays(7)),
            o => o.Block.Id == series.Id && o.StartTime == At(16) && !o.IsMoved);
    }

    [Fact]
    public void Swap_ThatLandsAnOccurrenceOnItsSeriesPlace_RemovesItsException()
    {
        var series = AddTuesdays();
        _world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, At(9), At(10));
        var movedBefore = _world.Exceptions.Get(series.Id, Tuesday);
        var target = _world.AddOneOff(Tuesday, At(16), At(16, 45));

        var record = _world.Service.SwapSessions(new SessionRef(series.Id, Tuesday), Ref(target));

        Assert.Empty(_world.Exceptions.GetForBlock(series.Id));
        Assert.Equal(new SessionPlace(Thursday, At(9), At(9, 45)), PlaceOf(target));
        var occurrence = Assert.Single(
            _world.Service.GetOccurrences(Tuesday, Tuesday), o => o.Block.Id == series.Id);
        Assert.False(occurrence.IsMoved);
        Assert.Equal(movedBefore, record.Moved[0].ExceptionBefore);
        Assert.True(record.Moved[0].IsOccurrence);
    }

    [Fact]
    public void Swap_OfASessionWithAnOutcome_CarriesItsLedgerRowAndNote()
    {
        var dragged = _world.AddOneOff(Monday, At(9), At(10));
        _world.Service.RecordOutcome(dragged.Id, BlockOutcome.Done, handoffNote: "stopped at question 4");
        var target = _world.AddOneOff(Thursday, At(13), At(14));

        var record = _world.Service.SwapSessions(Ref(dragged), Ref(target));

        Assert.Equal(new SessionPlace(Thursday, At(13), At(14)), PlaceOf(dragged));
        var row = Assert.Single(_world.Ledger.GetForTask(dragged.TaskId ?? default));
        Assert.Equal(Thursday, row.OccurrenceDate);
        var note = Assert.Single(_world.Notes.GetForBlock(dragged.Id));
        Assert.Equal(Thursday, note.OccurrenceDate);
        Assert.Equal("stopped at question 4", note.Note);
        Assert.True(record.Moved[0].HadOutcome);
        Assert.False(record.Moved[1].HadOutcome);
    }

    [Theory]
    [InlineData(9, 0, 11, 0, 22, 30, 23, 0)] // the dragged session would end at 00:30
    [InlineData(23, 0, 23, 30, 9, 0, 10, 0)] // the target would end at midnight
    public void Swap_ThatWouldEndAfterMidnight_IsRefused_AndNothingIsWritten(
        int draggedStartHour, int draggedStartMinute, int draggedEndHour, int draggedEndMinute,
        int targetStartHour, int targetStartMinute, int targetEndHour, int targetEndMinute)
    {
        var dragged = _world.AddOneOff(
            Tuesday, At(draggedStartHour, draggedStartMinute), At(draggedEndHour, draggedEndMinute));
        var target = _world.AddOneOff(
            Tuesday, At(targetStartHour, targetStartMinute), At(targetEndHour, targetEndMinute));

        var refusal = Assert.Throws<DomainException>(
            () => _world.Service.SwapSessions(Ref(dragged), Ref(target)));

        Assert.Equal("Not enough room before midnight to swap these sessions.", refusal.Message);
        Assert.Equal(new SessionPlace(dragged.Date, dragged.StartTime, dragged.EndTime), PlaceOf(dragged));
        Assert.Equal(new SessionPlace(target.Date, target.StartTime, target.EndTime), PlaceOf(target));
    }

    [Fact]
    public void Swap_EndingAt2359_Fits()
    {
        var dragged = _world.AddOneOff(Tuesday, At(9), At(10));
        var target = _world.AddOneOff(Tuesday, At(22, 59), At(23, 30));

        _world.Service.SwapSessions(Ref(dragged), Ref(target));

        Assert.Equal(new SessionPlace(Tuesday, At(22, 59), At(23, 59)), PlaceOf(dragged));
    }

    [Fact]
    public void Swap_WhoseTargetEndsAt2359_Fits()
    {
        var dragged = _world.AddOneOff(Tuesday, At(23), At(23, 30));
        var target = _world.AddOneOff(Tuesday, At(9), At(9, 59));

        _world.Service.SwapSessions(Ref(dragged), Ref(target));

        Assert.Equal(new SessionPlace(Tuesday, At(23), At(23, 59)), PlaceOf(target));
        Assert.Equal(new SessionPlace(Tuesday, At(9), At(9, 30)), PlaceOf(dragged));
    }

    [Theory]
    [InlineData("one-off")]
    [InlineData("one-off named by another date")]
    [InlineData("occurrence")]
    public void Swap_OfASessionWithItself_IsRefused(string kind)
    {
        var series = AddTuesdays();
        var oneOff = _world.AddOneOff(Thursday, At(14), At(15));
        var (dragged, target) = kind switch
        {
            "one-off" => (Ref(oneOff), Ref(oneOff)),
            "one-off named by another date" => (Ref(oneOff), new SessionRef(oneOff.Id, Tuesday)),
            _ => (new SessionRef(series.Id, Tuesday), new SessionRef(series.Id, Tuesday)),
        };

        var refusal = Assert.Throws<InvalidOperationException>(() => _world.Service.SwapSessions(dragged, target));

        Assert.Equal("A session cannot be swapped with itself.", refusal.Message);
        Assert.Equal(new SessionPlace(Thursday, At(14), At(15)), PlaceOf(oneOff));
        Assert.Empty(_world.Exceptions.GetForBlock(series.Id));
    }

    [Fact]
    public void Swap_OfTwoOccurrencesOfDifferentSeries_MovesEachThroughItsOwnException()
    {
        var tuesdays = AddTuesdays();
        var thursdays = _world.AddSeries(Thursday.AddDays(-21), At(9), At(9, 45), DayOfWeek.Thursday);

        var record = _world.Service.SwapSessions(
            new SessionRef(tuesdays.Id, Tuesday), new SessionRef(thursdays.Id, Thursday));

        Assert.Equal(
            OccurrenceException.Move(tuesdays, Tuesday, Thursday, At(9), At(10)),
            Assert.Single(_world.Exceptions.GetForBlock(tuesdays.Id)));
        Assert.Equal(
            OccurrenceException.Move(thursdays, Thursday, Tuesday, At(16), At(16, 45)),
            Assert.Single(_world.Exceptions.GetForBlock(thursdays.Id)));
        AssertSeriesUnchanged(tuesdays);
        AssertSeriesUnchanged(thursdays);
        Assert.Equal(
            [new SessionRef(tuesdays.Id, Tuesday), new SessionRef(thursdays.Id, Thursday)],
            record.Moved.Select(m => m.Session));
        Assert.All(record.Moved, m => Assert.True(m.IsOccurrence));
        Assert.All(record.Moved, m => Assert.Null(m.ExceptionBefore));
    }

    /// <summary>
    /// Next Tuesday's occurrence, moved to Thursday 14:00–15:30 (its own 90 minutes against the
    /// series' 60), swapped with this Tuesday's: two exceptions of one session, written in one
    /// transaction. Neither lands where the series puts it, because the first is shown on
    /// another occurrence's date, not on its own.
    /// </summary>
    [Fact]
    public void Swap_OfTwoOccurrencesOfOneSeries_WritesBothExceptions_AndEachKeepsItsOwnLength()
    {
        var series = AddTuesdays();
        var nextTuesday = Tuesday.AddDays(7);
        _world.Service.MoveOccurrence(series.Id, nextTuesday, Thursday, At(14), At(15, 30));
        var movedBefore = _world.Exceptions.Get(series.Id, nextTuesday);

        var record = _world.Service.SwapSessions(
            new SessionRef(series.Id, nextTuesday), new SessionRef(series.Id, Tuesday));

        Assert.Equal(
            [
                OccurrenceException.Move(series, Tuesday, Thursday, At(14), At(15)),
                OccurrenceException.Move(series, nextTuesday, Tuesday, At(16), At(17, 30)),
            ],
            _world.Exceptions.GetForBlock(series.Id).OrderBy(e => e.OccurrenceDate));
        Assert.Equal(
            [(nextTuesday, Tuesday, At(16), At(17, 30)), (Tuesday, Thursday, At(14), At(15))],
            _world.Service.GetOccurrences(Tuesday, nextTuesday)
                .Where(o => o.Block.Id == series.Id)
                .Select(o => (o.OriginalDate, o.Date, o.StartTime, o.EndTime)));
        AssertSeriesUnchanged(series);
        Assert.Collection(
            record.Moved,
            dragged =>
            {
                Assert.Equal(new SessionRef(series.Id, nextTuesday), dragged.Session);
                Assert.Equal(new SessionPlace(Thursday, At(14), At(15, 30)), dragged.From);
                Assert.Equal(new SessionPlace(Tuesday, At(16), At(17, 30)), dragged.To);
                Assert.Equal(movedBefore, dragged.ExceptionBefore);
            },
            target =>
            {
                Assert.Equal(new SessionRef(series.Id, Tuesday), target.Session);
                Assert.Equal(new SessionPlace(Tuesday, At(16), At(17)), target.From);
                Assert.Equal(new SessionPlace(Thursday, At(14), At(15)), target.To);
                Assert.Null(target.ExceptionBefore);
            });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Swap_WhenTheSecondWriteFails_RollsBackTheFirst(bool repeatingTarget)
    {
        var dragged = _world.AddOneOff(Monday, At(9), At(10));
        var series = AddTuesdays();
        var target = repeatingTarget
            ? new SessionRef(series.Id, Tuesday)
            : Ref(_world.AddOneOff(Thursday, At(13), At(14)));
        var service = _world.CreateService(new FailOnSecondCalendarWrite(_world.Database.Factory));

        var failure = Assert.Throws<InvalidOperationException>(() => service.SwapSessions(Ref(dragged), target));

        Assert.Equal(FailOnSecondCalendarWrite.Message, failure.Message);
        Assert.Equal(new SessionPlace(Monday, At(9), At(10)), PlaceOf(dragged));
        Assert.Empty(_world.Exceptions.GetForBlock(series.Id));
        if (!repeatingTarget)
        {
            var stored = _world.Blocks.GetById(target.Id);
            Assert.NotNull(stored);
            Assert.Equal(Thursday, stored.Date);
            Assert.Equal(At(13), stored.StartTime);
        }
    }

    [Fact]
    public void Swap_NeverMovesAnExternalEvent()
    {
        var dragged = _world.AddOneOff(Tuesday, At(14), At(15));
        var external = _world.AddExternal(Tuesday, At(9), At(10));

        var refusal = Assert.Throws<DomainException>(
            () => _world.Service.SwapSessions(Ref(dragged), Ref(external)));

        Assert.Equal("External events are never edited by BeBoosted.", refusal.Message);
        Assert.Equal(new SessionPlace(Tuesday, At(14), At(15)), PlaceOf(dragged));
        Assert.Equal(new SessionPlace(Tuesday, At(9), At(10)), PlaceOf(external));
    }

    [Theory]
    [InlineData("resolved")]
    [InlineData("closed task")]
    [InlineData("completed occurrence")]
    public void Swap_NeverMovesASessionThatCannotBeDisplaced(string kind)
    {
        var dragged = _world.AddOneOff(Thursday, At(14), At(15));
        var series = AddTuesdays();
        SessionRef target;
        switch (kind)
        {
            case "resolved":
                var resolved = _world.AddOneOff(Tuesday, At(9), At(10));
                _world.Service.RecordOutcome(resolved.Id, BlockOutcome.Done);
                target = Ref(resolved);
                break;
            case "closed task":
                var task = _world.AddTask("Closed");
                task.Complete(_world.Now);
                _world.Tasks.Update(task);
                target = Ref(_world.AddOneOff(task, Tuesday, At(9), At(10)));
                break;
            default:
                _world.Service.CompleteOccurrence(series.Id, Tuesday);
                target = new SessionRef(series.Id, Tuesday);
                break;
        }

        var refusal = Assert.Throws<InvalidOperationException>(() => _world.Service.SwapSessions(Ref(dragged), target));

        Assert.Equal("A swap only moves a session that a drop may displace.", refusal.Message);
        Assert.Equal(new SessionPlace(Thursday, At(14), At(15)), PlaceOf(dragged));
        Assert.Empty(_world.Exceptions.GetForBlock(series.Id));
        if (kind != "completed occurrence")
        {
            Assert.Equal(new SessionPlace(Tuesday, At(9), At(10)), PlaceOf(_world.Blocks.GetById(target.Id)!));
        }
    }

    public void Dispose() => _world.Dispose();
}
