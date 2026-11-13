using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Planning;
using BeBoosted.Infrastructure.Tasks;

namespace BeBoosted.Tests.Support;

/// <summary>
/// A real transaction, against real transaction-bound repositories, whose second write of a
/// session or an occurrence exception throws: the first write lands inside the transaction
/// and the failure must take it back out. For a mutation that moves several sessions at
/// once, this is the test that the first move cannot survive the second's failure.
/// </summary>
public sealed class FailOnSecondCalendarWrite(SqliteConnectionFactory factory) : ICalendarMutations
{
    /// <summary>The message of the injected failure, so a test can tell it from any other.</summary>
    public const string Message = "the second calendar write";

    public void Execute(
        Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository,
            IPlanningProposalRepository, ISessionOutcomeLedger, ISessionNoteRepository,
            IOccurrenceExceptionRepository> mutation)
    {
        using var connection = factory.Open();
        using var transaction = connection.BeginTransaction();
        var writes = new WriteCount();
        mutation(
            new CountedBlocks(new SqliteCalendarBlockRepository(connection, transaction), writes),
            new SqliteOccurrenceCompletionRepository(connection, transaction),
            new SqliteTaskRepository(connection, transaction),
            new SqlitePlanningProposalRepository(connection, transaction),
            new SqliteSessionOutcomeLedger(connection, transaction),
            new SqliteSessionNoteRepository(connection, transaction),
            new CountedExceptions(new SqliteOccurrenceExceptionRepository(connection, transaction), writes));
        transaction.Commit();
    }

    private sealed class WriteCount
    {
        private int _count;

        public void Next()
        {
            _count++;
            if (_count == 2)
            {
                throw new InvalidOperationException(Message);
            }
        }
    }

    private sealed class CountedBlocks(ICalendarBlockRepository inner, WriteCount writes) : ICalendarBlockRepository
    {
        public void Add(CalendarBlock block)
        {
            writes.Next();
            inner.Add(block);
        }

        public void Update(CalendarBlock block)
        {
            writes.Next();
            inner.Update(block);
        }

        public void Delete(CalendarBlockId id)
        {
            writes.Next();
            inner.Delete(id);
        }

        public CalendarBlock? GetById(CalendarBlockId id) => inner.GetById(id);

        public IReadOnlyList<CalendarBlock> GetAll() => inner.GetAll();

        public IReadOnlyList<CalendarBlock> GetCandidatesBetween(DateOnly from, DateOnly to)
            => inner.GetCandidatesBetween(from, to);

        public IReadOnlyList<CalendarBlock> GetForTask(TaskId taskId) => inner.GetForTask(taskId);

        public IReadOnlyList<CalendarBlock> GetElapsedWithoutOutcome(DateOnly today, TimeOnly now)
            => inner.GetElapsedWithoutOutcome(today, now);

        public IReadOnlySet<TaskId> GetTaskIdsWithPendingBlocks() => inner.GetTaskIdsWithPendingBlocks();
    }

    private sealed class CountedExceptions(IOccurrenceExceptionRepository inner, WriteCount writes)
        : IOccurrenceExceptionRepository
    {
        public void Upsert(OccurrenceException exception)
        {
            writes.Next();
            inner.Upsert(exception);
        }

        public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate)
        {
            writes.Next();
            inner.Remove(blockId, occurrenceDate);
        }

        public OccurrenceException? Get(CalendarBlockId blockId, DateOnly occurrenceDate)
            => inner.Get(blockId, occurrenceDate);

        public IReadOnlyList<OccurrenceException> GetForBlock(CalendarBlockId blockId) => inner.GetForBlock(blockId);

        public IReadOnlyList<OccurrenceException> GetBetween(DateOnly from, DateOnly to) => inner.GetBetween(from, to);
    }
}
