using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// Undoing an outcome, on SQLite: Marked done, Didn't happen and Needs more time on a one-off
/// session, and one occurrence marked done. The reverse puts back exactly what the outcome
/// replaced (the session's outcome fields or the occurrence's completion, its ledger row, its
/// note), and for Needs more time the task's estimate and the re-slot draft: the draft is
/// discarded only while it is still the active draft and untouched, and otherwise the whole
/// reverse is refused. Every refusal writes nothing.
/// </summary>
public sealed class OutcomeUndoTests : IDisposable
{
    private static readonly DateOnly Tuesday = UndoFixture.Tuesday;

    private readonly UndoFixture _world = new();

    private static string Stale(string title) => $"“{title}” has changed since, so this can't be undone.";

    private void Later() => _world.World.Now = _world.World.Now.AddMinutes(1);

    private PlanningService Planning()
        => new(
            _world.Proposals, new InboxQueryService(_world.World.Tasks, _world.World.Blocks), _world.Ranks,
            _world.Service, new SqliteCalendarMutations(_world.Factory), _world.World);

    /// <summary>"Stats HW" (60 minutes), with a one-off session this morning, 9:00–10:00, and nothing recorded.</summary>
    private (TaskItem Task, CalendarBlock Session) AddSession()
    {
        var task = _world.AddTask("Stats HW");
        var session = _world.World.AddOneOff(task, Tuesday, UndoFixture.At(9), UndoFixture.At(10));
        Later();
        return (task, session);
    }

    // ---- The reverse returns the exact prior state ----

    [Theory]
    [InlineData("done", "stopped at question 4")]
    [InlineData("done", null)]
    [InlineData("didn't happen", "phone died")]
    [InlineData("needs more time", "half the proof left")]
    public void UndoingAOneOffsOutcome_PutsEveryRowBack_ExactlyAsItWas(string outcome, string? note)
    {
        var (_, session) = AddSession();
        var before = _world.Dump();
        var recorded = _world.Service.RecordOutcome(
            session.Id,
            outcome switch
            {
                "done" => BlockOutcome.Done,
                "didn't happen" => BlockOutcome.DidntHappen,
                _ => BlockOutcome.NeedsMoreTime,
            },
            outcome == "needs more time" ? TimeSpan.FromMinutes(40) : null,
            note);
        Assert.NotEqual(before, _world.Dump());
        Assert.Equal("Stats HW", recorded.Title);

        _world.Service.UndoOutcome(recorded);

        Assert.Equal(before, _world.Dump());
    }

    /// <summary>
    /// A session marked Didn't happen with a note is then marked Done: a blank note leaves the
    /// earlier note where it is, a written one replaces it. Either way the reverse puts back
    /// the Didn't-happen outcome, its ledger row and its note.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("finished it after all")]
    public void UndoingAnOutcomeOverAnEarlierOne_PutsTheEarlierOneBack_WithItsNote(string? note)
    {
        var (_, session) = AddSession();
        _world.Service.RecordOutcome(session.Id, BlockOutcome.DidntHappen, handoffNote: "phone died");
        Later();
        var before = _world.Dump();
        var recorded = _world.Service.RecordOutcome(session.Id, BlockOutcome.Done, handoffNote: note);

        _world.Service.UndoOutcome(recorded);

        Assert.Equal(before, _world.Dump());
        Assert.Equal("phone died", _world.World.Notes.Get(session.Id, Tuesday)?.Note);
    }

    /// <summary>
    /// Didn't happen, then Done, on a task in a project; the project is deleted, which clears
    /// the project of the Done row (ON DELETE SET NULL). That row is still the one Done wrote,
    /// so the reverse goes ahead, and the Didn't-happen row comes back with no project.
    /// </summary>
    [Fact]
    public void UndoingAnOutcome_AfterTheProjectOfItsLedgerRowsWasDeleted_PutsTheEarlierRowBackWithNoProject()
    {
        var project = _world.AddProject();
        var task = _world.AddTask("Stats HW", project.Id);
        var session = _world.World.AddOneOff(task, Tuesday, UndoFixture.At(9), UndoFixture.At(10));
        _world.Service.RecordOutcome(session.Id, BlockOutcome.DidntHappen, handoffNote: "phone died");
        Later();
        var before = _world.Dump();
        var recorded = _world.Service.RecordOutcome(session.Id, BlockOutcome.Done);
        _world.Projects.Delete(project.Id);

        _world.Service.UndoOutcome(recorded);

        // The project's row is gone (it was the only one, so its table's one line is blank) and
        // the ledger row names no project. (The repository's delete does not unlink the task.)
        var expected = string.Join(
            "\n",
            before.Split('\n')
                .Select(line => line.StartsWith($"id='{project.Id}'", StringComparison.Ordinal) ? string.Empty : line)
                .Select(line => line.StartsWith("block_id=", StringComparison.Ordinal)
                    ? line.Replace($"project_id='{project.Id}'", "project_id=NULL", StringComparison.Ordinal)
                    : line));
        Assert.Equal(expected, _world.Dump());
        Assert.Null(Assert.Single(_world.World.Ledger.GetForTask(task.Id)).ProjectId);
    }

    [Fact]
    public void UndoingAnOccurrencesDone_RemovesItsCompletionLedgerRowAndNote_AndNothingElse()
    {
        var task = _world.AddTask("Stats HW");
        var series = _world.AddWorkedSeries(task);
        Later();
        var before = _world.Dump();

        Assert.True(_world.Service.CompleteOccurrence(series.Id, Tuesday.AddDays(-21), "did the reading", out var recorded));
        Assert.NotEqual(before, _world.Dump());
        _world.Service.UndoOutcome(Assert.IsType<RecordedOutcome>(recorded));

        Assert.Equal(before, _world.Dump());
    }

    [Fact]
    public void CompletingAnOccurrenceAlreadyComplete_HandsBackNoOutcome()
    {
        var series = _world.AddWorkedSeries(_world.AddTask("Stats HW"));

        Assert.False(_world.Service.CompleteOccurrence(series.Id, Tuesday.AddDays(-7), "again", out var recorded));
        Assert.Null(recorded);
    }

    // ---- Needs more time and its re-slot draft ----

    private (RecordedOutcome Recorded, PlanningProposal Draft, string Before) NeedsMoreTimeWithADraft()
    {
        var (task, session) = AddSession();
        var before = _world.Dump();
        var recorded = _world.Service.RecordOutcome(session.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(40));
        var draft = Planning().CreateRemainderDraft(task.Id, TimeSpan.FromMinutes(40), Tuesday);
        Assert.Equal(RemainderDraftStatus.Created, draft.Status);
        return (recorded, Assert.IsType<PlanningProposal>(draft.Proposal), before);
    }

    [Fact]
    public void UndoingNeedsMoreTime_WithItsDraftUntouched_DiscardsTheDraft_AndPutsEveryRowBack()
    {
        var (recorded, draft, before) = NeedsMoreTimeWithADraft();

        _world.Service.UndoOutcome(recorded, draft.Id);

        Assert.Equal(before, _world.Dump());
        Assert.Null(_world.Proposals.GetActiveDraft());
    }

    [Fact]
    public void UndoingNeedsMoreTime_WithNoDraftMade_PutsTheEstimateBack_AndEveryRow()
    {
        var (task, session) = AddSession();
        var before = _world.Dump();
        var recorded = _world.Service.RecordOutcome(session.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(40));
        Assert.Equal(TimeSpan.FromMinutes(40), _world.World.Tasks.GetById(task.Id)?.EstimatedDuration);

        _world.Service.UndoOutcome(recorded);

        Assert.Equal(before, _world.Dump());
        Assert.Equal(TimeSpan.FromMinutes(60), _world.World.Tasks.GetById(task.Id)?.EstimatedDuration);
    }

    /// <summary>
    /// The app deletes a project through <see cref="ProjectService.DeleteProject"/>, which unlinks
    /// its tasks and stamps them. That is not a change to the task the reverse cares about: the
    /// estimate and the rest of the task come back as they were, with no project (ruling 8), and
    /// the ledger row the deletion cleared is still the one Needs more time wrote.
    /// </summary>
    [Fact]
    public void UndoingNeedsMoreTime_AfterTheAppDeletedTheTasksProject_PutsTheTaskBackWithNoProject()
    {
        var project = _world.AddProject();
        var task = _world.AddTask("Stats HW", project.Id);
        var session = _world.World.AddOneOff(task, Tuesday, UndoFixture.At(9), UndoFixture.At(10));
        Later();
        var before = _world.Dump();
        var recorded = _world.Service.RecordOutcome(
            session.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(40), "half the proof left");
        Later();
        _world.CreateProjectService().DeleteProject(project.Id);
        Assert.Null(_world.World.Tasks.GetById(task.Id)?.ProjectId);
        Later();

        _world.Service.UndoOutcome(recorded);

        // The project's row is gone (it was the only one, so its table's one line is blank) and
        // the task names no project; everything else, the task's estimate and stamps included,
        // is as it was before Needs more time.
        var expected = string.Join(
            "\n",
            before.Replace($"project_id='{project.Id}'", "project_id=NULL", StringComparison.Ordinal)
                .Split('\n')
                .Select(line => line.StartsWith($"id='{project.Id}'", StringComparison.Ordinal) ? string.Empty : line));
        Assert.Equal(expected, _world.Dump());
        Assert.Equal(TimeSpan.FromMinutes(60), _world.World.Tasks.GetById(task.Id)?.EstimatedDuration);
    }

    /// <summary>
    /// A project the user took the task out of, while the project still exists, is a change to
    /// the task: the reverse is refused and writes nothing.
    /// </summary>
    [Fact]
    public void UndoingNeedsMoreTime_IsRefused_WhenTheUserTookTheTaskOutOfItsProject_AndWritesNothing()
    {
        var project = _world.AddProject();
        var task = _world.AddTask("Stats HW", project.Id);
        var session = _world.World.AddOneOff(task, Tuesday, UndoFixture.At(9), UndoFixture.At(10));
        Later();
        var recorded = _world.Service.RecordOutcome(session.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(40));
        Later();
        _world.Service.UpdateTaskDetails(
            task.Id, new TaskDetailsRequest("Stats HW", null, task.Deadline, TimeSpan.FromMinutes(40), null));
        var changed = _world.Dump();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.UndoOutcome(recorded));

        Assert.Equal(Stale("Stats HW"), refusal.Message);
        Assert.Equal(changed, _world.Dump());
    }

    [Theory]
    [InlineData("a block moved")]
    [InlineData("a block approved")]
    [InlineData("discarded")]
    [InlineData("replaced by a new plan")]
    public void UndoingNeedsMoreTime_IsRefused_WhenItsDraftIsTouchedOrNoLongerActive_AndWritesNothing(string what)
    {
        var (recorded, draft, _) = NeedsMoreTimeWithADraft();
        var planning = Planning();
        var block = draft.Blocks[0];
        Later();
        switch (what)
        {
            case "a block moved":
                planning.MoveBlock(draft.Id, block.Id, block.Date, block.StartTime.AddMinutes(30));
                break;
            case "a block approved":
                planning.ApproveBlock(draft.Id, block.Id);
                break;
            case "discarded":
                planning.DiscardDraft(draft.Id);
                break;
            default:
                planning.CreateDraft(PlanningPeriod.ForWeek(Tuesday));
                break;
        }

        var changed = _world.Dump();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.UndoOutcome(recorded, draft.Id));

        Assert.Equal(Stale("Stats HW"), refusal.Message);
        Assert.Equal(changed, _world.Dump());
    }

    // ---- The reverse refuses when what the outcome wrote is no longer there ----

    [Theory]
    [InlineData("taken back")]
    [InlineData("recorded again")]
    [InlineData("moved")]
    [InlineData("task renamed")]
    public void UndoingAOneOffsOutcome_IsRefused_WhenWhatItWroteChangedSince_AndWritesNothing(string change)
    {
        var (task, session) = AddSession();
        var recorded = _world.Service.RecordOutcome(
            session.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(40), "half the proof left");
        Later();
        switch (change)
        {
            case "taken back":
                _world.Service.ClearSessionOutcome(session.Id);
                break;
            case "recorded again":
                _world.Service.RecordOutcome(session.Id, BlockOutcome.Done);
                break;
            case "moved":
                _world.Service.MoveBlock(session.Id, Tuesday.AddDays(1), UndoFixture.At(9));
                break;
            default:
                _world.Service.UpdateTaskDetails(
                    task.Id, new TaskDetailsRequest("Stats HW, part 2", null, task.Deadline, TimeSpan.FromMinutes(40), null));
                break;
        }

        var changed = _world.Dump();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.UndoOutcome(recorded));

        Assert.Equal(Stale("Stats HW"), refusal.Message);
        Assert.Equal(changed, _world.Dump());
    }

    [Theory]
    [InlineData("reopened")]
    [InlineData("reopened and completed again")]
    public void UndoingAnOccurrencesDone_IsRefused_WhenWhatItWroteChangedSince_AndWritesNothing(string change)
    {
        var task = _world.AddTask("Stats HW");
        var series = _world.AddWorkedSeries(task);
        _world.Service.CompleteOccurrence(series.Id, Tuesday.AddDays(-21), "did the reading", out var recorded);
        Later();
        _world.Service.ReopenOccurrence(series.Id, Tuesday.AddDays(-21));
        if (change != "reopened")
        {
            _world.Service.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(-21), completed: true, handoffNote: "did the reading");
        }

        var changed = _world.Dump();

        var refusal = Assert.Throws<DomainException>(
            () => _world.Service.UndoOutcome(Assert.IsType<RecordedOutcome>(recorded)));

        Assert.Equal(Stale("Stats HW"), refusal.Message);
        Assert.Equal(changed, _world.Dump());
    }

    [Fact]
    public void UndoingNeedsMoreTime_WhenItsWriteFails_ChangesNothing_AndKeepsTheDraft()
    {
        var (recorded, draft, _) = NeedsMoreTimeWithADraft();
        var afterTheDraft = _world.Dump();
        var service = _world.CreateService(new FailAfterCalendarMutation(_world.Factory));

        var failure = Assert.Throws<InvalidOperationException>(() => service.UndoOutcome(recorded, draft.Id));

        Assert.Equal(FailAfterCalendarMutation.Message, failure.Message);
        Assert.Equal(afterTheDraft, _world.Dump());
    }

    public void Dispose() => _world.Dispose();
}
