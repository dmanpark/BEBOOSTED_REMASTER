using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// An undo never puts open work back on a task completed since, on SQLite. The service forbids
/// that state elsewhere (a completed task takes no new session, and a repeating task never
/// completes as a whole), and the state never existed: when the change was made the task was
/// open. Restoring a removed repeating schedule or pending session, or taking back the outcome
/// that resolved a session, is refused with "That task is already complete — reopen it before
/// scheduling more work." as an <see cref="UndoBlockedException"/> (the refusal clears when the
/// task is reopened), before anything is written. A resolved session may come back.
/// </summary>
public sealed class CompletedTaskUndoTests : IDisposable
{
    private const string AlreadyComplete = "That task is already complete — reopen it before scheduling more work.";

    private static readonly DateOnly Tuesday = UndoFixture.Tuesday;

    private static readonly string[] SessionTables =
        ["calendar_blocks", "occurrence_completions", "occurrence_exceptions", "session_outcomes", "session_notes"];

    private readonly UndoFixture _world = new();

    private List<string> SessionRows()
        => [.. SessionTables.SelectMany(table => DatabaseDump.Rows(_world.Factory, table))];

    private CalendarBlock AddSession(TaskItem task, string which)
        => which switch
        {
            "the repeating schedule" => _world.AddWorkedSeries(task),
            "a pending one-off" => _world.World.AddOneOff(task, Tuesday.AddDays(2), UndoFixture.At(9), UndoFixture.At(10)),
            _ => _world.AddResolvedOneOff(task),
        };

    // ---- A removal's restore ----

    [Theory]
    [InlineData("the repeating schedule")]
    [InlineData("a pending one-off")]
    public void RestoringOpenWork_OntoATaskCompletedSince_IsBlocked_AndWritesNothing(string which)
    {
        var task = _world.AddTask("Stats HW");
        var session = AddSession(task, which);
        var removed = _world.Service.UnscheduleSession(session.Id);
        _world.Later();
        Assert.True(_world.Service.CompleteTask(task.Id));
        var completed = _world.Dump();

        var refusal = Assert.Throws<UndoBlockedException>(() => _world.Service.RestoreSessions(removed));

        Assert.Equal(AlreadyComplete, refusal.Message);
        Assert.Equal(completed, _world.Dump());
    }

    [Theory]
    [InlineData("the repeating schedule")]
    [InlineData("a pending one-off")]
    public void RestoringOpenWork_AfterTheTaskIsReopened_GoesAhead(string which)
    {
        var task = _world.AddTask("Stats HW");
        var session = AddSession(task, which);
        var before = SessionRows();
        var removed = _world.Service.UnscheduleSession(session.Id);
        _world.Later();
        _world.Service.CompleteTask(task.Id);
        Assert.Throws<UndoBlockedException>(() => _world.Service.RestoreSessions(removed));
        _world.Later();
        Assert.True(_world.Service.ReopenTask(task.Id));

        _world.Service.RestoreSessions(removed);

        Assert.Equal(before, SessionRows());
    }

    [Fact]
    public void RestoringAResolvedSession_OntoATaskCompletedSince_GoesAhead()
    {
        var task = _world.AddTask("Stats HW");
        var session = AddSession(task, "a resolved one-off");
        var before = SessionRows();
        var removed = _world.Service.UnscheduleSession(session.Id);
        _world.Later();
        _world.Service.CompleteTask(task.Id);

        _world.Service.RestoreSessions(removed);

        Assert.Equal(before, SessionRows());
        Assert.True(_world.World.Tasks.GetById(task.Id)?.IsCompleted);
    }

    // ---- An outcome's undo ----

    [Theory]
    [InlineData(BlockOutcome.Done)]
    [InlineData(BlockOutcome.DidntHappen)]
    public void TakingBackTheOutcomeOfASession_OfATaskCompletedSince_IsBlocked_AndWritesNothing(BlockOutcome outcome)
    {
        var task = _world.AddTask("Stats HW");
        var session = AddSession(task, "a pending one-off");
        _world.Later();
        var recorded = _world.Service.RecordOutcome(session.Id, outcome, handoffNote: "stopped at question 4");
        _world.Later();
        Assert.True(_world.Service.CompleteTask(task.Id));
        var completed = _world.Dump();

        var refusal = Assert.Throws<UndoBlockedException>(() => _world.Service.UndoOutcome(recorded));

        Assert.Equal(AlreadyComplete, refusal.Message);
        Assert.Equal(completed, _world.Dump());
    }

    [Fact]
    public void TakingBackDidntHappen_AfterTheTaskIsReopened_GoesAhead()
    {
        var task = _world.AddTask("Stats HW");
        var session = AddSession(task, "a pending one-off");
        var before = SessionRows();
        _world.Later();
        var recorded = _world.Service.RecordOutcome(session.Id, BlockOutcome.DidntHappen, handoffNote: "phone died");
        _world.Later();
        _world.Service.CompleteTask(task.Id);
        _world.Later();
        _world.Service.ReopenTask(task.Id);

        _world.Service.UndoOutcome(recorded);

        Assert.Equal(before, SessionRows());
    }

    /// <summary>
    /// Reopening the task takes back every Done outcome of its one-off sessions itself (with the
    /// ledger row and the note), so a Done's own undo then finds the session changed since: it is
    /// refused as stale, and the session is already open, as the undo would have left it.
    /// </summary>
    [Fact]
    public void TakingBackDone_AfterTheTaskIsReopened_IsRefusedAsChangedSince_BecauseTheReopenTookItBack()
    {
        var task = _world.AddTask("Stats HW");
        var session = AddSession(task, "a pending one-off");
        _world.Later();
        var recorded = _world.Service.RecordOutcome(session.Id, BlockOutcome.Done, handoffNote: "stopped at question 4");
        _world.Later();
        _world.Service.CompleteTask(task.Id);
        _world.Later();
        _world.Service.ReopenTask(task.Id);
        var reopened = _world.Dump();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.UndoOutcome(recorded));

        Assert.Equal("“Stats HW” has changed since, so this can't be undone.", refusal.Message);
        Assert.Equal(reopened, _world.Dump());
        Assert.Equal(BlockOutcome.None, _world.World.Blocks.GetById(session.Id)?.Outcome);
    }

    public void Dispose() => _world.Dispose();
}
