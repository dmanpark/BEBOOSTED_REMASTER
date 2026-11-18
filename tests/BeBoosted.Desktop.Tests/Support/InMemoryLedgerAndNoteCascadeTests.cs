using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Support;

/// <summary>
/// The in-memory ledger and note stores cascade as SQLite's tables do: a session's ledger rows
/// and notes go when the session is deleted, and a task's ledger rows when the task is, for
/// good, so a session put back with the same id does not bring them back with it.
/// </summary>
public sealed class InMemoryLedgerAndNoteCascadeTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 14, 10, 0, TimeSpan.FromHours(-8));
    private static readonly DateOnly Monday = new(2026, 11, 9);

    private readonly InMemoryCalendarBlockRepository _blocks = new();
    private readonly InMemoryTaskRepository _tasks = new();

    private (TaskItem Task, CalendarBlock Session) AddResolvedSession()
    {
        var task = TaskItem.Create("Stats HW", Now);
        _tasks.Add(task);
        var session = CalendarBlock.CreateTaskSession(task.Id, Monday, new TimeOnly(9, 0), new TimeOnly(10, 0), Now);
        session.RecordOutcome(BlockOutcome.Done, Now);
        _blocks.Add(session);
        return (task, session);
    }

    private static SessionOutcomeRecord RowOf(TaskItem task, CalendarBlock session)
        => new(session.Id, session.Date, task.Id, null, BlockOutcome.Done, 60, null, Now);

    [Fact]
    public void DeletingASession_RemovesItsLedgerRowsForGood()
    {
        var ledger = new InMemorySessionOutcomeLedger(_blocks, _tasks);
        var (task, session) = AddResolvedSession();
        ledger.Upsert(RowOf(task, session));

        _blocks.Delete(session.Id);
        _blocks.Add(session);

        Assert.Empty(ledger.GetForTask(task.Id));
        Assert.Empty(ledger.GetBetween(Monday, Monday));
        Assert.Empty(ledger.GetForProject(null));
    }

    [Fact]
    public void DeletingATask_RemovesItsLedgerRowsForGood()
    {
        var ledger = new InMemorySessionOutcomeLedger(_blocks, _tasks);
        var (task, session) = AddResolvedSession();
        ledger.Upsert(RowOf(task, session));

        _tasks.Delete(task.Id);
        _tasks.Add(task);

        Assert.Empty(ledger.GetForTask(task.Id));
        Assert.Empty(ledger.GetBetween(Monday, Monday));
    }

    [Fact]
    public void ALedgerGivenToTheMutationUnit_CascadesFromItsSessionsAndTasks()
    {
        var ledger = new InMemorySessionOutcomeLedger();
        ICalendarMutations mutations = new InMemoryCalendarMutations(
            _blocks, new InMemoryOccurrenceCompletionRepository(), _tasks, ledger: ledger);
        var (task, session) = AddResolvedSession();
        var (other, otherSession) = AddResolvedSession();
        ledger.Upsert(RowOf(task, session));
        ledger.Upsert(RowOf(other, otherSession));

        mutations.Execute((blockRepo, _, taskRepo) =>
        {
            blockRepo.Delete(session.Id);
            taskRepo.Delete(other.Id);
        });

        Assert.Empty(ledger.GetBetween(Monday, Monday));
    }

    [Fact]
    public void DeletingASession_RemovesItsNotesForGood()
    {
        var notes = new InMemorySessionNoteRepository(_blocks);
        var (task, session) = AddResolvedSession();
        notes.Upsert(new SessionNote(session.Id, session.Date, "stopped at question 4", Now));

        _blocks.Delete(session.Id);
        _blocks.Add(session);

        Assert.Null(notes.Get(session.Id, session.Date));
        Assert.Empty(notes.GetForBlock(session.Id));
        Assert.Empty(notes.GetForTask(task.Id));
    }

    [Fact]
    public void DeletingASessionThroughAWrappingRepository_RemovesItsNotesAtTheNextUse_ForGood()
    {
        var wrapper = new DelegatingBlocks(_blocks);
        var notes = new InMemorySessionNoteRepository(wrapper);
        var (task, session) = AddResolvedSession();
        notes.Upsert(new SessionNote(session.Id, session.Date, "stopped at question 4", Now));

        wrapper.Delete(session.Id);

        Assert.Null(notes.Get(session.Id, session.Date));
        wrapper.Add(session);
        Assert.Null(notes.Get(session.Id, session.Date));
        Assert.Empty(notes.GetForBlock(session.Id));
        Assert.Empty(notes.GetForTask(task.Id));
    }

    /// <summary>A block repository that wraps the in-memory one and announces no deletions, as the editor rigs' do.</summary>
    private sealed class DelegatingBlocks(InMemoryCalendarBlockRepository inner) : ICalendarBlockRepository
    {
        public void Add(CalendarBlock block) => inner.Add(block);

        public void Update(CalendarBlock block) => inner.Update(block);

        public void Delete(CalendarBlockId id) => inner.Delete(id);

        public CalendarBlock? GetById(CalendarBlockId id) => inner.GetById(id);

        public IReadOnlyList<CalendarBlock> GetAll() => inner.GetAll();

        public IReadOnlyList<CalendarBlock> GetCandidatesBetween(DateOnly from, DateOnly to)
            => inner.GetCandidatesBetween(from, to);

        public IReadOnlyList<CalendarBlock> GetForTask(TaskId taskId) => inner.GetForTask(taskId);

        public IReadOnlyList<CalendarBlock> GetElapsedWithoutOutcome(DateOnly today, TimeOnly now)
            => inner.GetElapsedWithoutOutcome(today, now);

        public IReadOnlySet<TaskId> GetTaskIdsWithPendingBlocks() => inner.GetTaskIdsWithPendingBlocks();
    }
}
