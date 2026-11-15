using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// Undoing a schedule, a move or a resize, on SQLite. Each change hands back the session as it
/// found it and as it left it; the reverse re-reads the session in its own transaction and
/// refuses, writing nothing, unless it is exactly as the change left it. Undoing a schedule
/// removes the session it created; undoing a move or a resize puts the session back at its
/// prior date and times through the path a move takes, so a resolved one-off's ledger row and
/// note follow it back. Every reverse returns every row of the profile to what it was.
/// </summary>
public sealed class ScheduleAndMoveUndoTests : IDisposable
{
    private static readonly DateOnly Tuesday = UndoFixture.Tuesday;

    private readonly UndoFixture _world = new();

    private static string Stale(string title) => $"“{title}” has changed since, so this can't be undone.";

    private TaskItem AddTask() => _world.AddTask("Stats HW");

    /// <summary>A later moment, so a change made now stamps a time no earlier change did.</summary>
    private void Later() => _world.World.Now = _world.World.Now.AddMinutes(1);

    // ---- Schedule ----

    private ScheduledSession Schedule(string how, TaskItem task)
    {
        ScheduledSession scheduled;
        switch (how)
        {
            case "inbox drag":
                _world.Service.ScheduleTask(task.Id, Tuesday.AddDays(1), UndoFixture.At(9), out scheduled);
                break;
            case "today's flyout":
                _world.Service.ScheduleTask(task.Id, Tuesday, UndoFixture.At(15), TimeSpan.FromMinutes(45), out scheduled);
                break;
            default:
                _world.Service.AddSession(
                    task.Id,
                    new TaskScheduleRequest(Tuesday, UndoFixture.At(18), UndoFixture.At(19), RecurrenceRule.Weekly(1, DayOfWeek.Tuesday)),
                    out scheduled);
                break;
        }

        return scheduled;
    }

    [Theory]
    [InlineData("inbox drag")]
    [InlineData("today's flyout")]
    [InlineData("the session editor's new session")]
    public void UndoingASchedule_RemovesTheSessionItCreated_AndNothingElse(string how)
    {
        var task = AddTask();
        _world.AddResolvedOneOff(task);
        var before = _world.Dump();
        var scheduled = Schedule(how, task);
        Assert.NotEqual(before, _world.Dump());
        Assert.Equal("Stats HW", scheduled.Title);

        _world.Service.UndoSchedule(scheduled);

        Assert.Equal(before, _world.Dump());
    }

    [Theory]
    [InlineData("moved")]
    [InlineData("resized")]
    [InlineData("resolved")]
    [InlineData("unscheduled")]
    [InlineData("its occurrence completed")]
    public void UndoingASchedule_IsRefused_WhenTheSessionChangedSince_AndWritesNothing(string change)
    {
        var task = AddTask();
        var scheduled = Schedule(change == "its occurrence completed" ? "the session editor's new session" : "inbox drag", task);
        var id = scheduled.Session.Id;
        Later();
        switch (change)
        {
            case "moved":
                _world.Service.MoveBlock(id, Tuesday.AddDays(2), UndoFixture.At(9));
                break;
            case "resized":
                _world.Service.ResizeBlock(id, UndoFixture.At(11));
                break;
            case "resolved":
                _world.Service.RecordOutcome(id, BlockOutcome.DidntHappen);
                break;
            case "unscheduled":
                _world.Service.UnscheduleSession(id);
                break;
            default:
                _world.Service.CompleteOccurrence(id, Tuesday);
                break;
        }

        var changed = _world.Dump();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.UndoSchedule(scheduled));

        Assert.Equal(Stale("Stats HW"), refusal.Message);
        Assert.Equal(changed, _world.Dump());
    }

    // ---- Move and resize ----

    private RescheduledSession Move(string how, CalendarBlock oneOff, CalendarBlock series)
    {
        RescheduledSession moved;
        switch (how)
        {
            case "a resolved one-off to another day":
                _world.Service.MoveBlock(oneOff.Id, Tuesday.AddDays(2), UndoFixture.At(13), out moved);
                break;
            case "a whole series' time":
                _world.Service.MoveBlock(series.Id, series.Date, UndoFixture.At(18), out moved);
                break;
            case "a resize":
                _world.Service.ResizeBlock(oneOff.Id, UndoFixture.At(11), out moved);
                break;
            default:
                _world.Service.RescheduleSession(oneOff.Id, Tuesday.AddDays(3), UndoFixture.At(7), TimeSpan.FromMinutes(20), out moved);
                break;
        }

        return moved;
    }

    [Theory]
    [InlineData("a resolved one-off to another day")]
    [InlineData("a whole series' time")]
    [InlineData("a resize")]
    [InlineData("today's change time")]
    public void UndoingAMove_PutsEveryRowBack_ExactlyAsItWas(string how)
    {
        var task = AddTask();
        var oneOff = _world.AddResolvedOneOff(task);
        var series = _world.AddWorkedSeries(task);
        Later();
        var before = _world.Dump();
        var moved = Move(how, oneOff, series);
        Assert.NotEqual(before, _world.Dump());

        _world.Service.UndoMove(moved);

        Assert.Equal(before, _world.Dump());
    }

    [Theory]
    [InlineData("a resolved one-off to another day", "moved again")]
    [InlineData("a resolved one-off to another day", "outcome taken back")]
    [InlineData("a whole series' time", "repeats differently")]
    [InlineData("a resize", "resized again")]
    [InlineData("today's change time", "retitled")]
    public void UndoingAMove_IsRefused_WhenTheSessionIsNoLongerExactlyWhereTheChangeLeftIt_AndWritesNothing(
        string how, string change)
    {
        var task = AddTask();
        var oneOff = _world.AddResolvedOneOff(task);
        var series = _world.AddWorkedSeries(task);
        var moved = Move(how, oneOff, series);
        Later();
        switch (change)
        {
            case "moved again":
                _world.Service.MoveBlock(oneOff.Id, Tuesday.AddDays(4), UndoFixture.At(13));
                break;
            case "outcome taken back":
                _world.Service.ClearSessionOutcome(oneOff.Id);
                break;
            case "repeats differently":
                _world.Service.UpdateSessionSchedule(
                    task.Id, series.Id,
                    new TaskScheduleRequest(series.Date, UndoFixture.At(18), UndoFixture.At(19), RecurrenceRule.Weekly(1, DayOfWeek.Tuesday, DayOfWeek.Thursday)));
                break;
            case "resized again":
                _world.Service.ResizeBlock(oneOff.Id, UndoFixture.At(10, 30));
                break;
            default:
                _world.Service.UpdateSessionSchedule(
                    task.Id, oneOff.Id,
                    new TaskScheduleRequest(Tuesday.AddDays(3), UndoFixture.At(7), UndoFixture.At(7, 20), null, "Problem set 4"));
                break;
        }

        var changed = _world.Dump();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.UndoMove(moved));

        Assert.Equal(Stale("Stats HW"), refusal.Message);
        Assert.Equal(changed, _world.Dump());
    }

    [Fact]
    public void UndoingAMove_WhenItsWriteFails_ChangesNothing()
    {
        var task = AddTask();
        var oneOff = _world.AddResolvedOneOff(task);
        var moved = Move("a resolved one-off to another day", oneOff, oneOff);
        var afterTheMove = _world.Dump();
        var service = _world.CreateService(new FailAfterCalendarMutation(_world.Factory));

        var failure = Assert.Throws<InvalidOperationException>(() => service.UndoMove(moved));

        Assert.Equal(FailAfterCalendarMutation.Message, failure.Message);
        Assert.Equal(afterTheMove, _world.Dump());
    }

    [Fact]
    public void UndoingASchedule_WhenItsWriteFails_ChangesNothing()
    {
        var scheduled = Schedule("inbox drag", AddTask());
        var afterTheSchedule = _world.Dump();
        var service = _world.CreateService(new FailAfterCalendarMutation(_world.Factory));

        var failure = Assert.Throws<InvalidOperationException>(() => service.UndoSchedule(scheduled));

        Assert.Equal(FailAfterCalendarMutation.Message, failure.Message);
        Assert.Equal(afterTheSchedule, _world.Dump());
    }

    public void Dispose() => _world.Dispose();
}
