using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Calendar;

public sealed class SqliteOccurrenceExceptionRepositoryTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 14, 30, 0, TimeSpan.FromHours(-8));

    /// <summary>A Tuesday; every session below repeats on Tuesdays from here.</summary>
    private static readonly DateOnly Tuesday = new(2026, 11, 10);

    private readonly TempDatabase _database = new();
    private readonly SqliteTaskRepository _tasks;
    private readonly SqliteCalendarBlockRepository _blocks;
    private readonly SqliteOccurrenceExceptionRepository _exceptions;

    public SqliteOccurrenceExceptionRepositoryTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _tasks = new SqliteTaskRepository(_database.Factory);
        _blocks = new SqliteCalendarBlockRepository(_database.Factory);
        _exceptions = new SqliteOccurrenceExceptionRepository(_database.Factory);
    }

    [Fact]
    public void Upsert_RoundTripsASkipThroughGetAndGetForBlock()
    {
        var session = AddRepeatingSession();
        var skip = OccurrenceException.Skip(session, Tuesday);

        _exceptions.Upsert(skip);

        Assert.Equal(skip, _exceptions.Get(session.Id, Tuesday));
        Assert.Equal(skip, Assert.Single(_exceptions.GetForBlock(session.Id)));
    }

    [Fact]
    public void Upsert_RoundTripsAMoveThroughGetAndGetForBlock()
    {
        var session = AddRepeatingSession();
        var move = OccurrenceException.Move(
            session, Tuesday, Tuesday.AddDays(2), new TimeOnly(10, 15), new TimeOnly(11, 45));

        _exceptions.Upsert(move);

        Assert.Equal(move, _exceptions.Get(session.Id, Tuesday));
        Assert.Equal(move, Assert.Single(_exceptions.GetForBlock(session.Id)));
    }

    [Fact]
    public void Upsert_StoresTheKindAsOneOrTwo_AndDatesAndTimesAsTheBlockRepositoryDoes()
    {
        var session = AddRepeatingSession();

        _exceptions.Upsert(OccurrenceException.Skip(session, Tuesday));
        _exceptions.Upsert(OccurrenceException.Move(
            session, Tuesday.AddDays(7), Tuesday.AddDays(9), new TimeOnly(10, 15), new TimeOnly(11, 45)));

        Assert.Equal(
            [1L, null, null, null],
            RawRow(session.Id, "2026-11-10"));
        Assert.Equal(
            [2L, "2026-11-19", "10:15:00.0000000", "11:45:00.0000000"],
            RawRow(session.Id, "2026-11-17"));
    }

    [Fact]
    public void Upsert_ASecondTimeForTheSameOccurrence_ReplacesASkipWithAMove()
    {
        var session = AddRepeatingSession();
        _exceptions.Upsert(OccurrenceException.Skip(session, Tuesday));
        var move = OccurrenceException.Move(
            session, Tuesday, Tuesday.AddDays(1), new TimeOnly(9, 0), new TimeOnly(10, 0));

        _exceptions.Upsert(move);

        Assert.Equal(move, Assert.Single(_exceptions.GetForBlock(session.Id)));
    }

    [Fact]
    public void Upsert_ASecondTimeForTheSameOccurrence_ReplacesAMoveWithASkip_AndClearsTheMovedFields()
    {
        var session = AddRepeatingSession();
        _exceptions.Upsert(OccurrenceException.Move(
            session, Tuesday, Tuesday.AddDays(1), new TimeOnly(9, 0), new TimeOnly(10, 0)));
        var skip = OccurrenceException.Skip(session, Tuesday);

        _exceptions.Upsert(skip);

        Assert.Equal(skip, Assert.Single(_exceptions.GetForBlock(session.Id)));
        Assert.Equal([1L, null, null, null], RawRow(session.Id, "2026-11-10"));
    }

    [Fact]
    public void Remove_DeletesOnlyTheRequestedOccurrence()
    {
        var session = AddRepeatingSession();
        var kept = OccurrenceException.Skip(session, Tuesday.AddDays(7));
        _exceptions.Upsert(OccurrenceException.Skip(session, Tuesday));
        _exceptions.Upsert(kept);

        _exceptions.Remove(session.Id, Tuesday);

        Assert.Null(_exceptions.Get(session.Id, Tuesday));
        Assert.Equal(kept, Assert.Single(_exceptions.GetForBlock(session.Id)));
    }

    [Fact]
    public void Remove_WhenThereIsNoException_DoesNothing()
    {
        var session = AddRepeatingSession();

        _exceptions.Remove(session.Id, Tuesday);

        Assert.Empty(_exceptions.GetForBlock(session.Id));
    }

    [Fact]
    public void Get_ReturnsNull_WhenThereIsNoException()
    {
        var session = AddRepeatingSession();

        Assert.Null(_exceptions.Get(session.Id, Tuesday));
    }

    [Fact]
    public void GetForBlock_ReturnsOnlyThatSessionsExceptions_InOriginalDateOrder()
    {
        var mine = AddRepeatingSession("Mine");
        var theirs = AddRepeatingSession("Theirs");
        var later = OccurrenceException.Skip(mine, Tuesday.AddDays(14));
        var earlier = OccurrenceException.Move(
            mine, Tuesday, Tuesday.AddDays(20), new TimeOnly(8, 0), new TimeOnly(9, 0));
        var other = OccurrenceException.Skip(theirs, Tuesday);
        _exceptions.Upsert(later);
        _exceptions.Upsert(other);
        _exceptions.Upsert(earlier);

        Assert.Equal([earlier, later], _exceptions.GetForBlock(mine.Id));
        Assert.Equal(other, Assert.Single(_exceptions.GetForBlock(theirs.Id)));
    }

    [Fact]
    public void GetBetween_FindsAnExceptionWhoseOriginalDateIsInTheRange_EvenWhenItWasMovedOutOfIt()
    {
        var session = AddRepeatingSession();
        var from = Tuesday;
        var to = Tuesday.AddDays(7);
        var skipOnFrom = OccurrenceException.Skip(session, from);
        var movedOutFromTo = OccurrenceException.Move(
            session, to, Tuesday.AddDays(30), new TimeOnly(9, 0), new TimeOnly(10, 0));
        _exceptions.Upsert(skipOnFrom);
        _exceptions.Upsert(movedOutFromTo);

        Assert.Equal([skipOnFrom, movedOutFromTo], _exceptions.GetBetween(from, to));
    }

    [Fact]
    public void GetBetween_FindsAMoveWhoseMovedDateIsInTheRange_WhereverItsOriginalDateIs()
    {
        var session = AddRepeatingSession();
        var from = Tuesday.AddDays(8);
        var to = Tuesday.AddDays(12);
        var movedInOnFrom = OccurrenceException.Move(
            session, Tuesday, from, new TimeOnly(9, 0), new TimeOnly(10, 0));
        var movedInOnTo = OccurrenceException.Move(
            session, Tuesday.AddDays(21), to, new TimeOnly(9, 0), new TimeOnly(10, 0));
        _exceptions.Upsert(movedInOnFrom);
        _exceptions.Upsert(movedInOnTo);

        Assert.Equal([movedInOnFrom, movedInOnTo], _exceptions.GetBetween(from, to));
    }

    [Fact]
    public void GetBetween_LeavesOutAnExceptionWithNeitherDateInTheRange()
    {
        var session = AddRepeatingSession();
        var from = Tuesday.AddDays(8);
        var to = Tuesday.AddDays(12);
        _exceptions.Upsert(OccurrenceException.Skip(session, Tuesday));
        _exceptions.Upsert(OccurrenceException.Move(
            session, Tuesday.AddDays(14), Tuesday.AddDays(13), new TimeOnly(9, 0), new TimeOnly(10, 0)));
        _exceptions.Upsert(OccurrenceException.Move(
            session, Tuesday.AddDays(21), Tuesday.AddDays(7), new TimeOnly(9, 0), new TimeOnly(10, 0)));

        Assert.Empty(_exceptions.GetBetween(from, to));
    }

    [Fact]
    public void DeletingTheSession_RemovesItsExceptions()
    {
        var session = AddRepeatingSession();
        var survivor = AddRepeatingSession("Survivor");
        var kept = OccurrenceException.Skip(survivor, Tuesday);
        _exceptions.Upsert(OccurrenceException.Skip(session, Tuesday));
        _exceptions.Upsert(OccurrenceException.Move(
            session, Tuesday.AddDays(7), Tuesday.AddDays(8), new TimeOnly(9, 0), new TimeOnly(10, 0)));
        _exceptions.Upsert(kept);

        _blocks.Delete(session.Id);

        Assert.Empty(_exceptions.GetForBlock(session.Id));
        Assert.Equal(0L, CountRows(session.Id));
        Assert.Equal(kept, Assert.Single(_exceptions.GetBetween(Tuesday, Tuesday.AddDays(14))));
    }

    [Fact]
    public void Upsert_ForASessionThatDoesNotExist_IsRefusedByTheForeignKey()
    {
        var missing = OccurrenceException.Rehydrate(
            CalendarBlockId.New(), Tuesday, OccurrenceExceptionKind.Skip, null, null, null);

        var refused = Assert.Throws<SqliteException>(() => _exceptions.Upsert(missing));

        Assert.Equal(19, refused.SqliteErrorCode);
        Assert.Contains("FOREIGN KEY", refused.Message, StringComparison.Ordinal);
        Assert.Equal(0L, CountRows(missing.BlockId));
    }

    private CalendarBlock AddRepeatingSession(string title = "Stats HW")
    {
        var task = TaskItem.Create(title, Now);
        _tasks.Add(task);
        var session = CalendarBlock.CreateTaskSession(
            task.Id, Tuesday, new TimeOnly(16, 0), new TimeOnly(17, 0), Now,
            RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        _blocks.Add(session);
        return session;
    }

    /// <summary>kind, moved_date, moved_start, moved_end exactly as stored.</summary>
    private object?[] RawRow(CalendarBlockId blockId, string occurrenceDate)
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT kind, moved_date, moved_start, moved_end FROM occurrence_exceptions
            WHERE block_id = $blockId AND occurrence_date = $occurrenceDate;
            """;
        command.Parameters.AddWithValue("$blockId", blockId.ToString());
        command.Parameters.AddWithValue("$occurrenceDate", occurrenceDate);
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        var values = new object?[reader.FieldCount];
        for (var i = 0; i < reader.FieldCount; i++)
        {
            values[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
        }

        return values;
    }

    private long CountRows(CalendarBlockId blockId)
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM occurrence_exceptions WHERE block_id = $blockId;";
        command.Parameters.AddWithValue("$blockId", blockId.ToString());
        return (long)command.ExecuteScalar()!;
    }

    public void Dispose() => _database.Dispose();
}
