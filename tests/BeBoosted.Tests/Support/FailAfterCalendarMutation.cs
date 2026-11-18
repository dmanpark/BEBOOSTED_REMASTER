using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Planning;
using BeBoosted.Infrastructure.Tasks;

namespace BeBoosted.Tests.Support;

/// <summary>
/// The calendar's counterpart of <see cref="FailAfterMutation"/>: runs the real mutation on a
/// real transaction, against real transaction-bound repositories, and then throws before the
/// commit. Every write the mutation made through its arguments lands and is then discarded,
/// so a write made anywhere else (through a repository outside the transaction) is the only
/// thing that survives — which is what a rollback test is looking for.
/// </summary>
public sealed class FailAfterCalendarMutation(SqliteConnectionFactory factory) : ICalendarMutations
{
    /// <summary>The message of the injected failure, so a test can tell it from any other.</summary>
    public const string Message = "after the calendar mutation, before the commit";

    public void Execute(
        Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository,
            IPlanningProposalRepository, ISessionOutcomeLedger, ISessionNoteRepository,
            IOccurrenceExceptionRepository> mutation)
    {
        using var connection = factory.Open();
        using var transaction = connection.BeginTransaction();
        mutation(
            new SqliteCalendarBlockRepository(connection, transaction),
            new SqliteOccurrenceCompletionRepository(connection, transaction),
            new SqliteTaskRepository(connection, transaction),
            new SqlitePlanningProposalRepository(connection, transaction),
            new SqliteSessionOutcomeLedger(connection, transaction),
            new SqliteSessionNoteRepository(connection, transaction),
            new SqliteOccurrenceExceptionRepository(connection, transaction));
        throw new InvalidOperationException(Message);
    }
}
