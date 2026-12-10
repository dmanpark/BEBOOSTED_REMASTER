using BeBoosted.Application.Calendar;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// H3e, on SQLite: an editor's Save with nothing changed writes nothing. The session editor's save
/// and the whole-task editor's save each compare every value they would write with what is
/// stored, and when all are equal they write nothing, so nothing is stamped and the change
/// recorded just before still undoes. A save that changes one value still writes, as before. The
/// clock moves between steps, as the app's does.
/// </summary>
public sealed class SaveThatChangesNothingTests : IDisposable
{
    private static readonly DateOnly Tuesday = UndoFixture.Tuesday;

    private readonly UndoFixture _world = new();

    private static TimeOnly At(int hour) => UndoFixture.At(hour);

    private static RecurrenceRule Tuesdays => RecurrenceRule.Weekly(1, DayOfWeek.Tuesday);

    public void Dispose() => _world.Dispose();

    // ---- The session editor's save ----

    [Fact]
    public void ASessionSavedWithNothingChanged_WritesNothing_AndTheMoveBeforeItStillUndoes()
    {
        var task = _world.AddTask("Stats HW");
        var session = _world.World.AddOneOff(task, Tuesday.AddDays(1), At(9), At(10));
        _world.Later();
        var before = _world.Dump();
        _world.Service.MoveBlock(session.Id, Tuesday.AddDays(2), At(13), out var moved);
        _world.Later();
        var afterTheMove = _world.Dump();

        // The editor sends its blank name field as it is.
        _world.Service.UpdateSessionSchedule(
            task.Id, session.Id, new TaskScheduleRequest(Tuesday.AddDays(2), At(13), At(14), null, Title: ""));

        Assert.Equal(afterTheMove, _world.Dump());

        _world.Service.UndoMove(moved);

        Assert.Equal(before, _world.Dump());
    }

    /// <summary>
    /// A series saved as it is, opened on one of its occurrences: the occurrence's completion
    /// sent as it already is, or its move or restore staged to where it already is, writes nothing
    /// either. (The series: Tuesdays 16:00–17:00 from three weeks ago, last Tuesday completed, the
    /// Tuesday before skipped, today's moved to Thursday 9:00–10:00.)
    /// </summary>
    [Theory]
    [InlineData("today's moved occurrence, nothing staged")]
    [InlineData("last Tuesday's completed occurrence")]
    [InlineData("today's move staged where it already is")]
    [InlineData("a restore of an occurrence that was never moved")]
    public void ASeriesSavedWithNothingChanged_WritesNothing(string opened)
    {
        var task = _world.AddTask("Stats HW");
        var series = _world.AddWorkedSeries(task);
        var unchanged = _world.Dump();
        var (completion, exception) = opened switch
        {
            "last Tuesday's completed occurrence" =>
                (new TaskCompletionRequest(Tuesday.AddDays(-7), Completed: true), (OccurrenceExceptionRequest?)null),
            "today's move staged where it already is" =>
                (new TaskCompletionRequest(Tuesday, Completed: false),
                    OccurrenceExceptionRequest.Move(Tuesday, Tuesday.AddDays(2), At(9), At(10))),
            "a restore of an occurrence that was never moved" =>
                (new TaskCompletionRequest(Tuesday.AddDays(-21), Completed: false),
                    OccurrenceExceptionRequest.Restore(Tuesday.AddDays(-21))),
            _ => (new TaskCompletionRequest(Tuesday, Completed: false), (OccurrenceExceptionRequest?)null),
        };

        _world.Service.UpdateSessionSchedule(
            task.Id, series.Id, new TaskScheduleRequest(Tuesday.AddDays(-21), At(16), At(17), Tuesdays, Title: ""),
            completion, exception);

        Assert.Equal(unchanged, _world.Dump());
    }

    /// <summary>
    /// Rows an older version of the app left on dates a series no longer has are cleared by any
    /// save of it, one that keeps its schedule as it is included: that is a write the save makes,
    /// so the save is made.
    /// </summary>
    [Fact]
    public void ASeriesSavedAsItIs_StillClearsTheRowsItsScheduleNoLongerHas()
    {
        var task = _world.AddTask("Stats HW");
        var series = _world.AddWorkedSeries(task);
        var wednesdays = RecurrenceRule.Weekly(1, DayOfWeek.Wednesday);
        _world.World.Rewrite(series, wednesdays);
        Assert.NotEmpty(_world.World.Completions.GetForBlock(series.Id));
        Assert.NotEmpty(_world.World.Exceptions.GetForBlock(series.Id));

        _world.Service.UpdateSessionSchedule(
            task.Id, series.Id, new TaskScheduleRequest(Tuesday.AddDays(-21), At(16), At(17), wednesdays, Title: ""));

        Assert.Empty(_world.World.Completions.GetForBlock(series.Id));
        Assert.Empty(_world.World.Exceptions.GetForBlock(series.Id));
    }

    // ---- The whole-task editor's save ----

    /// <summary>
    /// The editor's fields saved as the task already has them, after Needs more time. With no
    /// estimate before it, the estimate the task now holds came from Needs more time; saving it
    /// again is not the user supplying a first estimate, so that is not a change either.
    /// </summary>
    [Theory]
    [InlineData(60)]
    [InlineData(null)]
    public void ATaskSavedWithNothingChanged_WritesNothing_AndNeedsMoreTimeBeforeItStillUndoes(int? estimate)
    {
        var task = _world.World.AddTask("Stats HW", estimate);
        var session = _world.World.AddOneOff(task, Tuesday, At(9), At(10));
        _world.Later();
        var before = _world.Dump();
        var recorded = _world.Service.RecordOutcome(session.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(40));
        _world.Later();
        var afterNeedsMoreTime = _world.Dump();

        _world.Service.UpdateTaskDetails(
            task.Id, new TaskDetailsRequest("Stats HW", null, null, TimeSpan.FromMinutes(40), null),
            new TaskCompletionRequest(Tuesday, Completed: false));

        Assert.Equal(afterNeedsMoreTime, _world.Dump());

        _world.Service.UndoOutcome(recorded);

        Assert.Equal(before, _world.Dump());
    }

    // ---- Each save says whether it wrote ----

    /// <summary>
    /// What the domain would store is what is compared: a blank session name is no name, and a
    /// title is stored trimmed. One changed value is a change, and is written.
    /// </summary>
    [Fact]
    public void EachSave_SaysWhetherItWroteAnything()
    {
        var task = _world.AddTask("Stats HW");
        var session = _world.World.AddOneOff(task, Tuesday.AddDays(1), At(9), At(10));
        _world.Later();
        var schedule = new TaskScheduleRequest(Tuesday.AddDays(1), At(9), At(10), null, Title: "  ");
        var details = new TaskDetailsRequest("  Stats HW ", null, Tuesday.AddDays(10), TimeSpan.FromMinutes(60), null);
        var unchanged = _world.Dump();

        _world.Service.UpdateSessionSchedule(task.Id, session.Id, schedule, null, null, out var sessionChanged);
        _world.Service.UpdateTaskDetails(
            task.Id, details, new TaskCompletionRequest(Tuesday, Completed: false), out var taskChanged);

        Assert.Equal((false, false), (sessionChanged, taskChanged));
        Assert.Equal(unchanged, _world.Dump());

        _world.Service.UpdateSessionSchedule(
            task.Id, session.Id, schedule with { Title = "Chapter 3" }, null, null, out sessionChanged);
        _world.Service.UpdateTaskDetails(
            task.Id, details with { EstimatedDuration = TimeSpan.FromMinutes(90) }, null, out taskChanged);

        Assert.Equal((true, true), (sessionChanged, taskChanged));
        Assert.Equal("Chapter 3", _world.World.Blocks.GetById(session.Id)?.Title);
        Assert.Equal(TimeSpan.FromMinutes(90), _world.World.Tasks.GetById(task.Id)?.EstimatedDuration);
    }
}
