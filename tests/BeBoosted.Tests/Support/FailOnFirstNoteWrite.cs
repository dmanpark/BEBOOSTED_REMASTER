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
/// A real transaction, against real transaction-bound repositories, whose first handoff-note
/// write throws. A restore writes a session's completions, exceptions and ledger rows before its
/// notes, so by then rows of every kind but notes have landed inside the transaction, and the
/// failure must take them all back out. <see cref="RowsWrittenBefore"/> counts the completion,
/// exception and ledger-row writes made before the failure, so a test can show it came late.
/// </summary>
public sealed class FailOnFirstNoteWrite(SqliteConnectionFactory factory) : ICalendarMutations
{
    /// <summary>The message of the injected failure, so a test can tell it from any other.</summary>
    public const string Message = "the first note write";

    /// <summary>Completion, exception and ledger-row writes made before the failure.</summary>
    public int RowsWrittenBefore { get; private set; }

    public void Execute(
        Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository,
            IPlanningProposalRepository, ISessionOutcomeLedger, ISessionNoteRepository,
            IOccurrenceExceptionRepository> mutation)
    {
        using var connection = factory.Open();
        using var transaction = connection.BeginTransaction();
        mutation(
            new SqliteCalendarBlockRepository(connection, transaction),
            new CountedCompletions(new SqliteOccurrenceCompletionRepository(connection, transaction), this),
            new SqliteTaskRepository(connection, transaction),
            new SqlitePlanningProposalRepository(connection, transaction),
            new CountedLedger(new SqliteSessionOutcomeLedger(connection, transaction), this),
            new FailingNotes(new SqliteSessionNoteRepository(connection, transaction)),
            new CountedExceptions(new SqliteOccurrenceExceptionRepository(connection, transaction), this));
        transaction.Commit();
    }

    private void Wrote() => RowsWrittenBefore++;

    private sealed class FailingNotes(ISessionNoteRepository inner) : ISessionNoteRepository
    {
        public void Upsert(SessionNote note) => throw new InvalidOperationException(Message);

        public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate) => inner.Remove(blockId, occurrenceDate);

        public SessionNote? Get(CalendarBlockId blockId, DateOnly occurrenceDate) => inner.Get(blockId, occurrenceDate);

        public IReadOnlyList<SessionNote> GetForBlock(CalendarBlockId blockId) => inner.GetForBlock(blockId);

        public IReadOnlyList<SessionNote> GetForTask(TaskId taskId) => inner.GetForTask(taskId);
    }

    private sealed class CountedCompletions(IOccurrenceCompletionRepository inner, FailOnFirstNoteWrite owner)
        : IOccurrenceCompletionRepository
    {
        public void Add(OccurrenceCompletion completion)
        {
            inner.Add(completion);
            owner.Wrote();
        }

        public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate) => inner.Remove(blockId, occurrenceDate);

        public OccurrenceCompletion? Get(CalendarBlockId blockId, DateOnly occurrenceDate)
            => inner.Get(blockId, occurrenceDate);

        public IReadOnlyList<OccurrenceCompletion> GetForBlock(CalendarBlockId blockId) => inner.GetForBlock(blockId);

        public IReadOnlyList<OccurrenceCompletion> GetBetween(DateOnly from, DateOnly to) => inner.GetBetween(from, to);
    }

    private sealed class CountedExceptions(IOccurrenceExceptionRepository inner, FailOnFirstNoteWrite owner)
        : IOccurrenceExceptionRepository
    {
        public void Upsert(OccurrenceException exception)
        {
            inner.Upsert(exception);
            owner.Wrote();
        }

        public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate) => inner.Remove(blockId, occurrenceDate);

        public OccurrenceException? Get(CalendarBlockId blockId, DateOnly occurrenceDate)
            => inner.Get(blockId, occurrenceDate);

        public IReadOnlyList<OccurrenceException> GetForBlock(CalendarBlockId blockId) => inner.GetForBlock(blockId);

        public IReadOnlyList<OccurrenceException> GetBetween(DateOnly from, DateOnly to) => inner.GetBetween(from, to);
    }

    private sealed class CountedLedger(ISessionOutcomeLedger inner, FailOnFirstNoteWrite owner) : ISessionOutcomeLedger
    {
        public void Upsert(SessionOutcomeRecord record)
        {
            inner.Upsert(record);
            owner.Wrote();
        }

        public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate) => inner.Remove(blockId, occurrenceDate);

        public IReadOnlyList<SessionOutcomeRecord> GetForTask(TaskId taskId) => inner.GetForTask(taskId);

        public IReadOnlyList<SessionOutcomeRecord> GetForProject(ProjectId? projectId) => inner.GetForProject(projectId);

        public IReadOnlyList<SessionOutcomeRecord> GetBetween(DateOnly from, DateOnly to) => inner.GetBetween(from, to);
    }
}
