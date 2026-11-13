using BeBoosted.Application.Calendar;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// Occurrence exceptions are written inside the calendar's one real SQLite transaction:
/// they commit with everything else, and a failure mid-mutation leaves them exactly as
/// they were.
/// </summary>
public sealed class OccurrenceExceptionMutationTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 14, 30, 0, TimeSpan.FromHours(-8));

    /// <summary>A Tuesday; the session repeats on Tuesdays from here.</summary>
    private static readonly DateOnly Tuesday = new(2026, 11, 10);

    private readonly TempDatabase _database = new();
    private readonly SqliteCalendarBlockRepository _blocks;
    private readonly SqliteOccurrenceExceptionRepository _exceptions;
    private readonly CalendarBlock _session;

    public OccurrenceExceptionMutationTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _blocks = new SqliteCalendarBlockRepository(_database.Factory);
        _exceptions = new SqliteOccurrenceExceptionRepository(_database.Factory);
        var task = TaskItem.Create("Stats HW", Now);
        new SqliteTaskRepository(_database.Factory).Add(task);
        _session = CalendarBlock.CreateTaskSession(
            task.Id, Tuesday, new TimeOnly(16, 0), new TimeOnly(17, 0), Now,
            RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        _blocks.Add(_session);
    }

    [Fact]
    public void SqliteCalendarMutations_CommitsTheExceptionWritesWithTheRest()
    {
        _exceptions.Upsert(OccurrenceException.Skip(_session, Tuesday));
        var move = OccurrenceException.Move(
            _session, Tuesday.AddDays(7), Tuesday.AddDays(8), new TimeOnly(9, 0), new TimeOnly(10, 0));
        ICalendarMutations mutations = new SqliteCalendarMutations(_database.Factory);

        mutations.Execute((blocks, _, _, _, _, _, exceptions) =>
        {
            _session.Retitle("Stats homework", Now);
            blocks.Update(_session);
            exceptions.Remove(_session.Id, Tuesday);
            exceptions.Upsert(move);
        });

        Assert.Equal("Stats homework", _blocks.GetById(_session.Id)?.Title);
        Assert.Equal(move, Assert.Single(_exceptions.GetForBlock(_session.Id)));
    }

    [Fact]
    public void SqliteCalendarMutations_RollsBackTheExceptionWrites_WhenTheMutationThrows()
    {
        var skip = OccurrenceException.Skip(_session, Tuesday);
        _exceptions.Upsert(skip);
        var move = OccurrenceException.Move(
            _session, Tuesday.AddDays(7), Tuesday.AddDays(8), new TimeOnly(9, 0), new TimeOnly(10, 0));
        ICalendarMutations mutations = new SqliteCalendarMutations(_database.Factory);

        var error = Assert.Throws<InvalidOperationException>(() => mutations.Execute((blocks, _, _, _, _, _, exceptions) =>
        {
            exceptions.Remove(_session.Id, Tuesday);
            exceptions.Upsert(move);
            _session.Retitle("Stats homework", Now);
            blocks.Update(_session);
            throw new InvalidOperationException("injected failure");
        }));

        // The injected failure, not a write that never took part in the transaction.
        Assert.Equal("injected failure", error.Message);

        // Every write inside the transaction is gone, the exceptions with the rest.
        Assert.Null(_blocks.GetById(_session.Id)?.Title);
        Assert.Equal(skip, Assert.Single(_exceptions.GetForBlock(_session.Id)));
    }

    public void Dispose() => _database.Dispose();
}
