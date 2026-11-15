using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// Undoing the removal of sessions, on SQLite: unscheduling one session, the editor's
/// "Remove a session" and "Remove the repeating schedule" (both unschedule one session), and
/// "Unschedule all". Each removal hands back every session it removed with every row keyed
/// to it, read in its own transaction; the restore puts them back exactly, with the same ids,
/// in one transaction. It refuses, changing nothing, when the task is gone or an id is taken.
/// </summary>
public sealed class SessionRemovalUndoTests : IDisposable
{
    private static readonly DateOnly Tuesday = UndoFixture.Tuesday;

    private readonly UndoFixture _world = new();

    private static string Stale(string title) => $"“{title}” has changed since, so this can't be undone.";

    private (TaskItem Task, CalendarBlock OneOff, CalendarBlock Series, ProjectId Project) Seed()
    {
        var project = _world.AddProject();
        var task = _world.AddTask("Stats HW", project.Id);
        var oneOff = _world.AddResolvedOneOff(task);
        var series = _world.AddWorkedSeries(task);
        var other = _world.AddTask("Essay draft");
        _world.World.AddOneOff(other, Tuesday, UndoFixture.At(16), UndoFixture.At(17));
        return (task, oneOff, series, project.Id);
    }

    /// <summary>Unschedules one session a minute later than the seed, and moves the clock on again for the restore.</summary>
    private RemovedSessions Unschedule(CalendarBlock session)
    {
        _world.Later();
        var removed = _world.Service.UnscheduleSession(session.Id);
        _world.Later();
        return removed;
    }

    /// <summary>Unschedule all, a minute later than the seed, with the clock moved on again for the restore.</summary>
    private RemovedSessions UnscheduleAll(TaskItem task)
    {
        _world.Later();
        var removed = _world.Service.UnscheduleAllSessions(task.Id);
        _world.Later();
        return removed;
    }

    // ---- Each removal comes back exactly ----

    [Fact]
    public void UndoingTheUnscheduleOfAResolvedOneOff_PutsBackItsOutcomeLedgerRowAndNote_Exactly()
    {
        var (_, oneOff, _, _) = Seed();
        var before = _world.Dump();

        var removed = Unschedule(oneOff);
        Assert.Null(_world.World.Blocks.GetById(oneOff.Id));
        _world.Service.RestoreSessions(removed);

        Assert.Equal(before, _world.Dump());
    }

    [Fact]
    public void UndoingTheRemovalOfARepeatingSchedule_PutsBackItsCompletionSkipMoveLedgerRowAndNote_Exactly()
    {
        var (_, _, series, _) = Seed();
        var before = _world.Dump();

        var removed = Unschedule(series);
        Assert.Empty(_world.World.Exceptions.GetForBlock(series.Id));
        _world.Service.RestoreSessions(removed);

        Assert.Equal(before, _world.Dump());
    }

    [Fact]
    public void UndoingUnscheduleAll_PutsBackEverySession_Exactly()
    {
        var (task, _, _, _) = Seed();
        var before = _world.Dump();

        var removed = UnscheduleAll(task);
        Assert.Empty(_world.World.Blocks.GetForTask(task.Id));
        Assert.Equal(2, removed.Sessions.Count);
        _world.Service.RestoreSessions(removed);

        Assert.Equal(before, _world.Dump());
    }

    [Fact]
    public void ARemoval_HoldsTheTasksTitleAtTheRemoval()
    {
        var (task, oneOff, _, _) = Seed();

        var removed = Unschedule(oneOff);

        Assert.Equal("Stats HW", removed.Title);
        var session = Assert.Single(removed.Sessions).Session;
        Assert.Equal((oneOff.Id, task.Id, oneOff.Date), (session.Id, session.TaskId, session.Date));
    }

    [Fact]
    public void UndoingARemoval_AfterTheProjectOfItsLedgerRowsWasDeleted_PutsTheRowsBackWithNoProject()
    {
        var (task, _, series, project) = Seed();
        var before = _world.Dump();
        var removed = Unschedule(series);
        _world.Projects.Delete(project);

        _world.Service.RestoreSessions(removed);

        // The project's row is gone (it was the only one, so its table's one line is blank), and
        // every ledger row that named it names none, as ON DELETE SET NULL leaves the rows that
        // stayed. (The repository's delete does not unlink the task itself; tasks.project_id has
        // no foreign key.)
        var expected = string.Join(
            "\n",
            before.Split('\n')
                .Select(line => line.StartsWith($"id='{project}'", StringComparison.Ordinal) ? string.Empty : line)
                .Select(line => line.StartsWith("block_id=", StringComparison.Ordinal)
                    ? line.Replace($"project_id='{project}'", "project_id=NULL", StringComparison.Ordinal)
                    : line));
        Assert.Equal(expected, _world.Dump());
        var row = Assert.Single(_world.World.Ledger.GetForTask(task.Id), r => r.BlockId == series.Id);
        Assert.Null(row.ProjectId);
    }

    // ---- A restore refuses when anything changed since ----

    [Fact]
    public void ASecondRestore_IsRefused_AndChangesNothing()
    {
        var (_, oneOff, _, _) = Seed();
        var removed = Unschedule(oneOff);
        _world.Service.RestoreSessions(removed);
        var restored = _world.Dump();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.RestoreSessions(removed));

        Assert.Equal(Stale("Stats HW"), refusal.Message);
        Assert.Equal(restored, _world.Dump());
    }

    [Theory]
    [InlineData("one")]
    [InlineData("all")]
    public void ARestore_IsRefused_WhenTheTaskWasDeletedSince_AndChangesNothing(string which)
    {
        var (task, oneOff, _, _) = Seed();
        var removed = which == "one"
            ? Unschedule(oneOff)
            : UnscheduleAll(task);
        _world.Service.DeleteTask(task.Id);
        var changed = _world.Dump();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.RestoreSessions(removed));

        Assert.Equal(Stale("Stats HW"), refusal.Message);
        Assert.Equal(changed, _world.Dump());
    }

    // ---- A failure in the middle takes everything back ----

    /// <summary>
    /// Unschedule all removed two sessions; restoring them, the second session's write fails
    /// (<see cref="FailOnSecondCalendarWrite"/>) after the first has landed in the transaction.
    /// </summary>
    [Fact]
    public void ARestoreWhoseSecondSessionWriteFails_LeavesTheProfileAsTheRemovalLeftIt()
    {
        var (task, _, _, _) = Seed();
        var removed = UnscheduleAll(task);
        var afterTheRemoval = _world.Dump();
        var service = _world.CreateService(new FailOnSecondCalendarWrite(_world.Factory));

        var failure = Assert.Throws<InvalidOperationException>(() => service.RestoreSessions(removed));

        Assert.Equal(FailOnSecondCalendarWrite.Message, failure.Message);
        Assert.Equal(afterTheRemoval, _world.Dump());
    }

    public void Dispose() => _world.Dispose();
}
