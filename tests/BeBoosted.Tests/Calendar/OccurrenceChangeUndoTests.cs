using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// Undoing one occurrence's skip, move or restore, on SQLite: the reverse puts back exactly the
/// exception the occurrence had before (a skip, a move with its times, or none), and refuses,
/// writing nothing, unless the occurrence still has exactly the exception the change left.
/// </summary>
public sealed class OccurrenceChangeUndoTests : IDisposable
{
    private static readonly DateOnly Tuesday = UndoFixture.Tuesday;
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);

    private readonly UndoFixture _world = new();

    private static string Stale(string title) => $"“{title}” has changed since, so this can't be undone.";

    /// <summary>Tuesdays 16:00–17:00 from three weeks ago, on "Stats HW", with a completed and noted earlier occurrence.</summary>
    private CalendarBlock AddSeries()
    {
        var task = _world.AddTask("Stats HW");
        var series = CalendarBlock.CreateTaskSession(
            task.Id, Tuesday.AddDays(-21), UndoFixture.At(16), UndoFixture.At(17), _world.World.Now,
            RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        _world.World.Blocks.Add(series);
        _world.Service.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(-7), completed: true, handoffNote: "read chapter 3");
        return series;
    }

    /// <summary>Puts today's occurrence in the state named by <paramref name="state"/> first.</summary>
    private void Prepare(CalendarBlock series, string state)
    {
        switch (state)
        {
            case "skipped":
                _world.Service.SkipOccurrence(series.Id, Tuesday);
                break;
            case "moved":
                _world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, UndoFixture.At(9), UndoFixture.At(10));
                break;
        }
    }

    private OccurrenceChange Change(CalendarBlock series, string change)
    {
        OccurrenceChange? made = null;
        var changed = change switch
        {
            "skip" => _world.Service.SkipOccurrence(series.Id, Tuesday, out made),
            "move" => _world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, UndoFixture.At(11), UndoFixture.At(12, 30), out made),
            "move back onto its series' place" => _world.Service.MoveOccurrence(
                series.Id, Tuesday, Tuesday, UndoFixture.At(16), UndoFixture.At(17), out made),
            _ => _world.Service.RestoreOccurrence(series.Id, Tuesday, out made),
        };
        Assert.True(changed);
        return Assert.IsType<OccurrenceChange>(made);
    }

    [Theory]
    [InlineData("none", "skip")]
    [InlineData("moved", "skip")]
    [InlineData("none", "move")]
    [InlineData("skipped", "move")]
    [InlineData("moved", "move")]
    [InlineData("moved", "move back onto its series' place")]
    [InlineData("skipped", "restore")]
    [InlineData("moved", "restore")]
    public void UndoingAnOccurrenceChange_PutsBackItsEarlierException_AndEveryOtherRowAsItWas(string state, string change)
    {
        var series = AddSeries();
        Prepare(series, state);
        var before = _world.Dump();
        var made = Change(series, change);
        Assert.NotEqual(before, _world.Dump());
        Assert.Equal(("Stats HW", series.Id, Tuesday), (made.Title, made.BlockId, made.OccurrenceDate));

        _world.Service.UndoOccurrenceChange(made);

        Assert.Equal(before, _world.Dump());
    }

    [Fact]
    public void AnOccurrenceChangeThatChangesNothing_HandsBackNoChange()
    {
        var series = AddSeries();
        _world.Service.SkipOccurrence(series.Id, Tuesday);

        Assert.False(_world.Service.SkipOccurrence(series.Id, Tuesday, out var skipped));
        Assert.Null(skipped);
        Assert.False(_world.Service.RestoreOccurrence(series.Id, Tuesday.AddDays(-7), out var restored));
        Assert.Null(restored);
    }

    [Theory]
    [InlineData("skip", "restored")]
    [InlineData("skip", "moved")]
    [InlineData("move", "moved again")]
    [InlineData("move", "skipped")]
    [InlineData("restore", "skipped")]
    [InlineData("skip", "taken off the series")]
    [InlineData("restore", "taken off the series")]
    public void UndoingAnOccurrenceChange_IsRefused_WhenItsExceptionIsNotTheOneTheChangeLeft_AndWritesNothing(
        string change, string since)
    {
        var series = AddSeries();
        Prepare(series, change == "restore" ? "moved" : "none");
        var made = Change(series, change);
        switch (since)
        {
            case "restored":
                _world.Service.RestoreOccurrence(series.Id, Tuesday);
                break;
            case "moved":
            case "moved again":
                _world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, UndoFixture.At(14), UndoFixture.At(15));
                break;
            case "skipped":
                _world.Service.SkipOccurrence(series.Id, Tuesday);
                break;
            default:
                _world.Service.UpdateSessionSchedule(
                    series.TaskId ?? default, series.Id,
                    new TaskScheduleRequest(series.Date, UndoFixture.At(16), UndoFixture.At(17), RecurrenceRule.Weekly(1, DayOfWeek.Wednesday)));
                break;
        }

        var changed = _world.Dump();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.UndoOccurrenceChange(made));

        Assert.Equal(Stale("Stats HW"), refusal.Message);
        Assert.Equal(changed, _world.Dump());
    }

    [Fact]
    public void UndoingAnOccurrenceChange_WhenItsWriteFails_ChangesNothing()
    {
        var series = AddSeries();
        Prepare(series, "moved");
        var made = Change(series, "skip");
        var afterTheSkip = _world.Dump();
        var service = _world.CreateService(new FailAfterCalendarMutation(_world.Factory));

        var failure = Assert.Throws<InvalidOperationException>(() => service.UndoOccurrenceChange(made));

        Assert.Equal(FailAfterCalendarMutation.Message, failure.Message);
        Assert.Equal(afterTheSkip, _world.Dump());
    }

    public void Dispose() => _world.Dispose();
}
