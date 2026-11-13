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

        Assert.Throws<InvalidOperationException>(() => _world.Service.SwapSessions(Ref(dragged), target));

        Assert.Equal(new SessionPlace(Thursday, At(14), At(15)), PlaceOf(dragged));
        Assert.Empty(_world.Exceptions.GetForBlock(series.Id));
        if (kind != "completed occurrence")
        {
            Assert.Equal(new SessionPlace(Tuesday, At(9), At(10)), PlaceOf(_world.Blocks.GetById(target.Id)!));
        }
    }

    public void Dispose() => _world.Dispose();
}
