using System.Globalization;
using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Infrastructure.Calendar;

public sealed class SqliteOccurrenceExceptionRepository : IOccurrenceExceptionRepository
{
    private const string Columns =
        "block_id, occurrence_date, kind, moved_date, moved_start, moved_end";

    private readonly SqliteConnectionFactory? _connectionFactory;
    private readonly SqliteConnection? _sharedConnection;
    private readonly SqliteTransaction? _transaction;

    public SqliteOccurrenceExceptionRepository(SqliteConnectionFactory connectionFactory)
        => _connectionFactory = connectionFactory;

    /// <summary>Binds every operation to one shared connection and transaction.</summary>
    internal SqliteOccurrenceExceptionRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _sharedConnection = connection;
        _transaction = transaction;
    }

    private SqliteSession OpenSession()
    {
        if (_sharedConnection is not null)
        {
            return new SqliteSession(_sharedConnection, _transaction, ownsConnection: false);
        }

        var connectionFactory = _connectionFactory
            ?? throw new InvalidOperationException("The occurrence exception repository has no connection source.");
        return new SqliteSession(connectionFactory.Open(), null, ownsConnection: true);
    }

    public void Upsert(OccurrenceException exception)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            $"""
            INSERT INTO occurrence_exceptions ({Columns})
            VALUES ($blockId, $occurrenceDate, $kind, $movedDate, $movedStart, $movedEnd)
            ON CONFLICT (block_id, occurrence_date) DO UPDATE SET
                kind = excluded.kind,
                moved_date = excluded.moved_date,
                moved_start = excluded.moved_start,
                moved_end = excluded.moved_end;
            """;
        command.Parameters.AddWithValue("$blockId", exception.BlockId.ToString());
        command.Parameters.AddWithValue("$occurrenceDate", FormatDate(exception.OccurrenceDate));
        command.Parameters.AddWithValue("$kind", (long)exception.Kind);
        command.Parameters.AddWithValue(
            "$movedDate", exception.MovedDate is { } movedDate ? FormatDate(movedDate) : DBNull.Value);
        command.Parameters.AddWithValue(
            "$movedStart", exception.MovedStart is { } movedStart ? FormatTime(movedStart) : DBNull.Value);
        command.Parameters.AddWithValue(
            "$movedEnd", exception.MovedEnd is { } movedEnd ? FormatTime(movedEnd) : DBNull.Value);
        command.ExecuteNonQuery();
    }

    public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            "DELETE FROM occurrence_exceptions WHERE block_id = $blockId AND occurrence_date = $occurrenceDate;";
        command.Parameters.AddWithValue("$blockId", blockId.ToString());
        command.Parameters.AddWithValue("$occurrenceDate", FormatDate(occurrenceDate));
        command.ExecuteNonQuery();
    }

    public OccurrenceException? Get(CalendarBlockId blockId, DateOnly occurrenceDate)
        => Query(
            $"SELECT {Columns} FROM occurrence_exceptions WHERE block_id = $blockId AND occurrence_date = $occurrenceDate;",
            command =>
            {
                command.Parameters.AddWithValue("$blockId", blockId.ToString());
                command.Parameters.AddWithValue("$occurrenceDate", FormatDate(occurrenceDate));
            }).FirstOrDefault();

    public IReadOnlyList<OccurrenceException> GetForBlock(CalendarBlockId blockId)
        => Query(
            $"SELECT {Columns} FROM occurrence_exceptions WHERE block_id = $blockId ORDER BY occurrence_date;",
            command => command.Parameters.AddWithValue("$blockId", blockId.ToString()));

    public IReadOnlyList<OccurrenceException> GetBetween(DateOnly from, DateOnly to)
        => Query(
            $"""
            SELECT {Columns} FROM occurrence_exceptions
            WHERE (occurrence_date BETWEEN $from AND $to)
               OR (moved_date BETWEEN $from AND $to)
            ORDER BY occurrence_date, block_id;
            """,
            command =>
            {
                command.Parameters.AddWithValue("$from", FormatDate(from));
                command.Parameters.AddWithValue("$to", FormatDate(to));
            });

    private List<OccurrenceException> Query(string sql, Action<SqliteCommand> configure)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = sql;
        configure(command);
        using var reader = command.ExecuteReader();
        var exceptions = new List<OccurrenceException>();
        while (reader.Read())
        {
            exceptions.Add(Map(reader));
        }

        return exceptions;
    }

    private static string FormatDate(DateOnly date) => date.ToString("O", CultureInfo.InvariantCulture);

    private static string FormatTime(TimeOnly time) => time.ToString("O", CultureInfo.InvariantCulture);

    private static OccurrenceException Map(SqliteDataReader reader)
        => OccurrenceException.Rehydrate(
            CalendarBlockId.Parse(reader.GetString(0)),
            DateOnly.Parse(reader.GetString(1), CultureInfo.InvariantCulture),
            (OccurrenceExceptionKind)reader.GetInt64(2),
            reader.IsDBNull(3) ? null : DateOnly.Parse(reader.GetString(3), CultureInfo.InvariantCulture),
            reader.IsDBNull(4) ? null : TimeOnly.Parse(reader.GetString(4), CultureInfo.InvariantCulture),
            reader.IsDBNull(5) ? null : TimeOnly.Parse(reader.GetString(5), CultureInfo.InvariantCulture));
}
