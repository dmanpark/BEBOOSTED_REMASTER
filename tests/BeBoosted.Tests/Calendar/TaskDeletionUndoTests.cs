using BeBoosted.Application.Prioritization;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// Undoing a task's deletion, on SQLite. The delete hands back everything it removed, read in
/// its own transaction; the restore puts it all back with the same ids in one transaction:
/// the task, its sessions, their completions, exceptions, ledger rows and notes. Ranks and
/// comparisons are never touched by a delete, so the restore leaves them as they are; plan
/// drafts are not restored. A restore that finds anything taken refuses and changes nothing.
/// </summary>
public sealed class TaskDeletionUndoTests : IDisposable
{
    private static readonly DateOnly Tuesday = UndoFixture.Tuesday;

    private readonly UndoFixture _world = new();

    private static string Stale(string title) => $"“{title}” has changed since, so this can't be undone.";

    /// <summary>The task with every kind of row, beside a second task with its own session, ranks and draft.</summary>
    private (TaskItem Task, TaskItem Other, ProjectId Project) SeedEveryKindOfRow()
    {
        var project = _world.AddProject();
        var task = _world.AddTask("Stats HW", project.Id);
        _world.AddResolvedOneOff(task);
        _world.AddWorkedSeries(task);
        var other = _world.AddTask("Essay draft");
        _world.World.AddOneOff(other, Tuesday.AddDays(1), UndoFixture.At(13), UndoFixture.At(14));
        _world.Rank(task, other);
        return (task, other, project.Id);
    }

    // ---- The owner's dump test ----

    [Fact]
    public void UndoingADelete_PutsBackEveryRowOfEveryTable_ExactlyAsItWas()
    {
        var (task, other, _) = SeedEveryKindOfRow();
        _world.AddDraft(other);
        var before = _world.Dump();

        var deleted = _world.Service.DeleteTask(task.Id);
        Assert.NotEqual(before, _world.Dump());
        _world.Service.RestoreDeletedTask(deleted);

        Assert.Equal(before, _world.Dump());
    }

    /// <summary>The dump test above means something only if the seed fills every table a task's rows live in.</summary>
    [Fact]
    public void TheSeed_FillsEveryTableATasksRowsLiveIn_AndTheDumpListsThemAll()
    {
        var (task, other, _) = SeedEveryKindOfRow();
        _world.AddDraft(other);

        var tables = DatabaseDump.Tables(_world.Factory);

        foreach (var table in new[]
        {
            "tasks", "calendar_blocks", "occurrence_completions", "occurrence_exceptions", "session_outcomes",
            "session_notes", "priority_ranks", "comparisons", "projects", "planning_proposals", "proposed_blocks",
        })
        {
            Assert.Contains(table, tables);
            Assert.NotEmpty(DatabaseDump.Rows(_world.Factory, table));
        }

        Assert.Contains(task.Id.ToString(), _world.Dump());
    }

    [Fact]
    public void UndoingADelete_AfterASortOfOnePeriod_LeavesTheTaskUnrankedThere_AndRankedInTheOther()
    {
        var (task, other, _) = SeedEveryKindOfRow();
        var today = PlanningPeriod.ForToday(Tuesday);
        var week = PlanningPeriod.ForWeek(Tuesday);
        var beforeRanks = DatabaseDump.Rows(_world.Factory, "priority_ranks");
        var before = _world.Dump();
        var deleted = _world.Service.DeleteTask(task.Id);
        var sort = new PrioritySortService(_world.Ranks, _world.World);
        sort.Complete(sort.StartIncrementalSession(today, [other.Id]));

        _world.Service.RestoreDeletedTask(deleted);

        Assert.DoesNotContain(_world.Ranks.GetRanks(today.Key), rank => rank.TaskId == task.Id);
        Assert.Equal(new PriorityRank(task.Id, 2, PlanningTier.CanWait), Assert.Single(_world.Ranks.GetRanks(week.Key), rank => rank.TaskId == task.Id));
        var sorted = DatabaseDump.Rows(_world.Factory, "priority_ranks");
        Assert.Equal(beforeRanks.Count - 1, sorted.Count);
        Assert.Equal(
            before.Replace(string.Join("\n", beforeRanks), string.Join("\n", sorted), StringComparison.Ordinal),
            _world.Dump());
    }

    [Fact]
    public void UndoingADelete_AfterItsProjectWasDeleted_PutsTheTaskAndItsLedgerRowsBackWithNoProject()
    {
        var (task, _, project) = SeedEveryKindOfRow();
        var before = _world.Dump();
        var deleted = _world.Service.DeleteTask(task.Id);
        _world.Projects.Delete(project);

        _world.Service.RestoreDeletedTask(deleted);

        // The project was the only one, so its table is left empty: its one row's line is blank.
        var expected = string.Join(
            "\n",
            before.Replace($"project_id='{project}'", "project_id=NULL", StringComparison.Ordinal)
                .Split('\n')
                .Select(line => line.StartsWith($"id='{project}'", StringComparison.Ordinal) ? string.Empty : line));
        Assert.Equal(expected, _world.Dump());
        Assert.Null(_world.World.Tasks.GetById(task.Id)?.ProjectId);
        Assert.All(_world.World.Ledger.GetForTask(task.Id), row => Assert.Null(row.ProjectId));
        Assert.Equal(2, _world.World.Ledger.GetForTask(task.Id).Count);
    }

    [Fact]
    public void UndoingADelete_DoesNotPutBackTheTasksPendingProposalBlock_AndPutsBackEverythingElse()
    {
        var (task, other, _) = SeedEveryKindOfRow();
        var draft = _world.AddDraft(task, other);
        var before = _world.Dump();
        var deleted = _world.Service.DeleteTask(task.Id);

        _world.Service.RestoreDeletedTask(deleted);

        foreach (var table in DatabaseDump.Tables(_world.Factory).Where(name => name is not "planning_proposals" and not "proposed_blocks"))
        {
            Assert.Equal(DatabaseDumpOfBefore(before, table), DatabaseDump.Rows(_world.Factory, table));
        }

        var kept = Assert.Single(_world.Proposals.GetById(draft.Id)?.Blocks ?? []);
        Assert.Equal(other.Id, kept.TaskId);
    }

    // ---- A restore refuses when anything changed since ----

    [Fact]
    public void ASecondRestore_IsRefused_AndChangesNothing()
    {
        var (task, _, _) = SeedEveryKindOfRow();
        var deleted = _world.Service.DeleteTask(task.Id);
        _world.Service.RestoreDeletedTask(deleted);
        var restored = _world.Dump();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.RestoreDeletedTask(deleted));

        Assert.Equal(Stale("Stats HW"), refusal.Message);
        Assert.Equal(restored, _world.Dump());
    }

    [Fact]
    public void ARestore_IsRefused_WhenOneOfTheTasksSessionIdsIsTakenSince_AndChangesNothing()
    {
        var (task, other, _) = SeedEveryKindOfRow();
        var deleted = _world.Service.DeleteTask(task.Id);
        var taken = deleted.Sessions[0].Session;
        _world.World.Blocks.Add(CalendarBlock.Rehydrate(
            taken.Id, other.Id, null, Tuesday.AddDays(3), UndoFixture.At(8), UndoFixture.At(9),
            BlockKind.TaskSession, null, CalendarBlock.LocalProvider,
            null, 0, BlockOutcome.None, null, _world.World.Now, _world.World.Now));
        var changed = _world.Dump();

        var refusal = Assert.Throws<DomainException>(() => _world.Service.RestoreDeletedTask(deleted));

        Assert.Equal(Stale("Stats HW"), refusal.Message);
        Assert.Equal(changed, _world.Dump());
    }

    // ---- A failure in the middle takes everything back ----

    /// <summary>
    /// The restore writes the task, then each session; the second session's write fails
    /// (<see cref="FailOnSecondCalendarWrite"/>), after the task and the first session have
    /// landed inside the transaction. Nothing of the restore survives.
    /// </summary>
    [Fact]
    public void ARestoreWhoseSecondSessionWriteFails_LeavesTheProfileAsTheDeleteLeftIt()
    {
        var (task, _, _) = SeedEveryKindOfRow();
        var deleted = _world.Service.DeleteTask(task.Id);
        var afterTheDelete = _world.Dump();
        var service = _world.CreateService(new FailOnSecondCalendarWrite(_world.Factory));

        var failure = Assert.Throws<InvalidOperationException>(() => service.RestoreDeletedTask(deleted));

        Assert.Equal(FailOnSecondCalendarWrite.Message, failure.Message);
        Assert.Equal(afterTheDelete, _world.Dump());
    }

    /// <summary>The rows <paramref name="table"/> had in <paramref name="dump"/>, as <see cref="DatabaseDump.Rows"/> lists them.</summary>
    private static List<string> DatabaseDumpOfBefore(string dump, string table)
    {
        var lines = dump.Split('\n');
        var start = Array.IndexOf(lines, $"[{table}]");
        return lines.Skip(start + 1).TakeWhile(line => !line.StartsWith('[')).Where(line => line.Length > 0).ToList();
    }

    public void Dispose() => _world.Dispose();
}
