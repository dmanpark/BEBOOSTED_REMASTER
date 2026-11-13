using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// Undoing a swap or a push, on SQLite: every session goes back where it came from in one
/// transaction (an occurrence to the exception it had before, whatever that was), and a
/// session the push created for an Inbox drop is removed. Undo re-reads every session first:
/// if any is gone, has an outcome it did not have, or is no longer where the choice left it,
/// nothing changes and the refusal says so.
/// </summary>
public sealed class SwapOrPushUndoTests : IDisposable
{
    private static readonly DateOnly Monday = OccurrenceExceptionFixture.Tuesday.AddDays(-1);
    private static readonly DateOnly Tuesday = OccurrenceExceptionFixture.Tuesday;
    private static readonly DateOnly Wednesday = Tuesday.AddDays(1);
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);

    private const string Refusal = "Those sessions have changed since, so the move can't be undone.";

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

    /// <summary>Every session, exception, completion, ledger row and note, as text to compare.</summary>
    private string Snapshot()
    {
        var blocks = _world.Blocks.GetAll().OrderBy(b => b.Id.ToString(), StringComparer.Ordinal).ToList();
        var lines = blocks.Select(b => $"{b.Id} {b.Date:O} {b.StartTime} {b.EndTime} {b.Outcome} {b.Recurrence is not null}")
            .Concat(blocks.SelectMany(b => _world.Exceptions.GetForBlock(b.Id)).Select(e => e.ToString()))
            .Concat(blocks.SelectMany(b => _world.Completions.GetForBlock(b.Id)).Select(c => $"{c.BlockId} done {c.OccurrenceDate:O}"))
            .Concat(blocks.SelectMany(b => _world.Notes.GetForBlock(b.Id)).Select(n => $"{n.BlockId} note {n.OccurrenceDate:O}"))
            .Concat(_world.Ledger.GetBetween(DateOnly.MinValue, DateOnly.MaxValue).Select(r => $"{r.BlockId} row {r.OccurrenceDate:O}"));
        return string.Join("\n", lines);
    }

    // ---- Undo puts everything back ----

    [Fact]
    public void UndoingASwap_PutsBothBack_AndTheOccurrencesEarlierExceptionWithIt()
    {
        var series = AddTuesdays();
        _world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, At(9), At(10));
        var before = _world.Exceptions.Get(series.Id, Tuesday);
        var target = _world.AddOneOff(Wednesday, At(14), At(14, 30));
        var record = _world.Service.SwapSessions(new SessionRef(series.Id, Tuesday), Ref(target));
        Assert.Equal(Wednesday, _world.Exceptions.Get(series.Id, Tuesday)?.MovedDate);

        _world.Service.UndoSwapOrPush(record);

        Assert.Equal(before, _world.Exceptions.Get(series.Id, Tuesday));
        Assert.Equal(new SessionPlace(Wednesday, At(14), At(14, 30)), PlaceOf(target));
    }

    [Fact]
    public void UndoingASwapThatRestoredAnOccurrence_PutsItsExceptionBack()
    {
        var series = AddTuesdays();
        _world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, At(9), At(10));
        var before = _world.Exceptions.Get(series.Id, Tuesday);
        var target = _world.AddOneOff(Tuesday, At(16), At(16, 45));
        var record = _world.Service.SwapSessions(new SessionRef(series.Id, Tuesday), Ref(target));
        Assert.Empty(_world.Exceptions.GetForBlock(series.Id));

        _world.Service.UndoSwapOrPush(record);

        Assert.NotNull(before);
        Assert.Equal(before, _world.Exceptions.Get(series.Id, Tuesday));
        Assert.Equal(new SessionPlace(Tuesday, At(16), At(16, 45)), PlaceOf(target));
    }

    [Fact]
    public void UndoingASwapOfAnOrdinaryOccurrence_RemovesTheExceptionTheSwapWrote()
    {
        var series = AddTuesdays();
        var dragged = _world.AddOneOff(Thursday, At(9), At(9, 30));
        var record = _world.Service.SwapSessions(Ref(dragged), new SessionRef(series.Id, Tuesday));
        Assert.Single(_world.Exceptions.GetForBlock(series.Id));

        _world.Service.UndoSwapOrPush(record);

        Assert.Empty(_world.Exceptions.GetForBlock(series.Id));
        Assert.Equal(new SessionPlace(Thursday, At(9), At(9, 30)), PlaceOf(dragged));
    }

    [Fact]
    public void UndoingASwap_TakesTheDraggedSessionsLedgerRowAndNoteBack()
    {
        var dragged = _world.AddOneOff(Monday, At(9), At(10));
        _world.Service.RecordOutcome(dragged.Id, BlockOutcome.Done, handoffNote: "stopped at question 4");
        var target = _world.AddOneOff(Thursday, At(13), At(14));
        var record = _world.Service.SwapSessions(Ref(dragged), Ref(target));

        _world.Service.UndoSwapOrPush(record);

        Assert.Equal(new SessionPlace(Monday, At(9), At(10)), PlaceOf(dragged));
        Assert.Equal(new SessionPlace(Thursday, At(13), At(14)), PlaceOf(target));
        Assert.Equal(Monday, Assert.Single(_world.Ledger.GetForTask(dragged.TaskId ?? default)).OccurrenceDate);
        Assert.Equal(Monday, Assert.Single(_world.Notes.GetForBlock(dragged.Id)).OccurrenceDate);
        Assert.Equal(BlockOutcome.Done, _world.Blocks.GetById(dragged.Id)?.Outcome);
    }

    [Fact]
    public void UndoingAPush_PutsEveryPushedSessionBack_AndTheDraggedOneWhereItCameFrom()
    {
        var (dragged, first, series, record) = PushThree();

        _world.Service.UndoSwapOrPush(record);

        Assert.Equal(new SessionPlace(Monday, At(14), At(15)), PlaceOf(dragged));
        Assert.Equal(new SessionPlace(Tuesday, At(9, 30), At(10, 30)), PlaceOf(first));
        Assert.Empty(_world.Exceptions.GetForBlock(series.Id));
    }

    [Fact]
    public void UndoingAnInboxPush_RemovesTheSessionItCreated_AndPutsThePushedOnesBack()
    {
        var (task, overlapped, record) = PushFromTheInbox();

        _world.Service.UndoSwapOrPush(record);

        Assert.Empty(_world.Blocks.GetForTask(task.Id));
        Assert.Equal(new SessionPlace(Tuesday, At(9), At(10)), PlaceOf(overlapped));
    }

    [Fact]
    public void Undo_WhenItsWriteFails_ChangesNothing()
    {
        var (_, _, _, record) = PushThree();
        var afterThePush = Snapshot();
        var service = _world.CreateService(new FailAfterCalendarMutation(_world.Database.Factory));

        var failure = Assert.Throws<InvalidOperationException>(() => service.UndoSwapOrPush(record));

        Assert.Equal(FailAfterCalendarMutation.Message, failure.Message);
        Assert.Equal(afterThePush, Snapshot());
    }

    // ---- Undo refuses when anything changed since ----

    [Theory]
    [InlineData("dragged")]
    [InlineData("pushed one-off")]
    [InlineData("pushed occurrence")]
    public void Undo_IsRefused_WhenASessionIsGone(string which)
    {
        var (dragged, first, series, record) = PushThree();
        _world.Service.UnscheduleSession(which switch
        {
            "dragged" => dragged.Id,
            "pushed one-off" => first.Id,
            _ => series.Id,
        });
        var changed = Snapshot();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.UndoSwapOrPush(record));

        Assert.Equal(Refusal, refusal.Message);
        Assert.Equal(changed, Snapshot());
    }

    [Fact]
    public void Undo_IsRefused_WhenAnOccurrenceIsGoneFromItsSeries()
    {
        var (_, _, series, record) = PushThree();
        _world.Rewrite(series, RecurrenceRule.Weekly(1, DayOfWeek.Wednesday));
        var changed = Snapshot();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.UndoSwapOrPush(record));

        Assert.Equal(Refusal, refusal.Message);
        Assert.Equal(changed, Snapshot());
    }

    [Theory]
    [InlineData("dragged")]
    [InlineData("pushed one-off")]
    [InlineData("pushed occurrence")]
    public void Undo_IsRefused_WhenASessionHasAnOutcomeItDidNotHave(string which)
    {
        var (dragged, first, series, record) = PushThree();
        switch (which)
        {
            case "dragged":
                _world.Service.RecordOutcome(dragged.Id, BlockOutcome.Done);
                break;
            case "pushed one-off":
                _world.Service.RecordOutcome(first.Id, BlockOutcome.DidntHappen);
                break;
            default:
                _world.Service.CompleteOccurrence(series.Id, Tuesday);
                break;
        }

        var changed = Snapshot();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.UndoSwapOrPush(record));

        Assert.Equal(Refusal, refusal.Message);
        Assert.Equal(changed, Snapshot());
    }

    [Theory]
    [InlineData("dragged moved")]
    [InlineData("pushed one-off resized")]
    [InlineData("pushed occurrence moved")]
    [InlineData("pushed occurrence skipped")]
    [InlineData("pushed occurrence restored")]
    public void Undo_IsRefused_WhenASessionIsNoLongerWhereTheChoiceLeftIt(string which)
    {
        var (dragged, first, series, record) = PushThree();
        switch (which)
        {
            case "dragged moved":
                _world.Service.MoveBlock(dragged.Id, Tuesday, At(8));
                break;
            case "pushed one-off resized":
                _world.Service.ResizeBlock(first.Id, At(11, 15));
                break;
            case "pushed occurrence moved":
                _world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, At(11), At(11, 30));
                break;
            case "pushed occurrence skipped":
                _world.Service.SkipOccurrence(series.Id, Tuesday);
                break;
            default:
                _world.Service.RestoreOccurrence(series.Id, Tuesday);
                break;
        }

        var changed = Snapshot();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.UndoSwapOrPush(record));

        Assert.Equal(Refusal, refusal.Message);
        Assert.Equal(changed, Snapshot());
    }

    [Theory]
    [InlineData("gone")]
    [InlineData("resolved")]
    [InlineData("moved")]
    public void UndoOfAnInboxPush_IsRefused_WhenTheSessionItCreatedChanged(string change)
    {
        var (task, _, record) = PushFromTheInbox();
        var created = Assert.Single(_world.Blocks.GetForTask(task.Id));
        switch (change)
        {
            case "gone":
                _world.Service.UnscheduleSession(created.Id);
                break;
            case "resolved":
                _world.Service.RecordOutcome(created.Id, BlockOutcome.Done);
                break;
            default:
                _world.Service.MoveBlock(created.Id, Thursday, At(9));
                break;
        }

        var changed = Snapshot();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.UndoSwapOrPush(record));

        Assert.Equal(Refusal, refusal.Message);
        Assert.Equal(changed, Snapshot());
    }

    /// <summary>
    /// A one-off dragged from Monday 14:00 to Tuesday 9:00 (until 10:00), pushing a one-off
    /// (9:30–10:30 to 10:00–11:00) and then Tuesday's occurrence of a series (10:30–11:00 to
    /// 11:00–11:30).
    /// </summary>
    private (CalendarBlock Dragged, CalendarBlock First, CalendarBlock Series, SwapOrPushRecord Record) PushThree()
    {
        var dragged = _world.AddOneOff(Monday, At(14), At(15));
        var first = _world.AddOneOff(Tuesday, At(9, 30), At(10, 30));
        var series = _world.AddSeries(Tuesday.AddDays(-21), At(10, 30), At(11), DayOfWeek.Tuesday);
        var record = _world.Service.PushLater(Ref(dragged), Tuesday, At(9));
        Assert.Equal(3, record.Moved.Count);
        Assert.Equal(At(11), _world.Exceptions.Get(series.Id, Tuesday)?.MovedStart);
        return (dragged, first, series, record);
    }

    /// <summary>A 45-minute Inbox task dropped on Tuesday at nine, pushing a 9:00–10:00 session to 9:45.</summary>
    private (TaskItem Task, CalendarBlock Overlapped, SwapOrPushRecord Record) PushFromTheInbox()
    {
        var task = _world.AddTask("Read chapter 3", estimateMinutes: 45);
        var overlapped = _world.AddOneOff(Tuesday, At(9), At(10));
        var record = _world.Service.PushLater(task.Id, Tuesday, At(9));
        Assert.Equal(new SessionPlace(Tuesday, At(9, 45), At(10, 45)), PlaceOf(overlapped));
        return (task, overlapped, record);
    }

    public void Dispose() => _world.Dispose();
}
