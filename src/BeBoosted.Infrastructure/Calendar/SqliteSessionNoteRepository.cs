using System.Globalization;
using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Infrastructure.Calendar;

public sealed class SqliteSessionNoteRepository : ISessionNoteRepository
{
    private const string Columns = "n.block_id, n.occurrence_date, n.note, n.written_at";

    private readonly SqliteConnectionFactory? _connectionFactory;
    private readonly SqliteConnection? _sharedConnection;
    private readonly SqliteTransaction? _transaction;

    public SqliteSessionNoteRepository(SqliteConnectionFactory connectionFactory)
        => _connectionFactory = connectionFactory;

    /// <summary>Binds every operation to one shared connection and transaction.</summary>
    internal SqliteSessionNoteRepository(SqliteConnection connection, SqliteTransaction transaction)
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
            ?? throw new InvalidOperationException("The session note repository has no connection source.");
        return new SqliteSession(connectionFactory.Open(), null, ownsConnection: true);
    }

    public void Upsert(SessionNote note)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            """
            INSERT INTO session_notes (block_id, occurrence_date, note, written_at)
            VALUES ($blockId, $occurrenceDate, $note, $writtenAt)
            ON CONFLICT (block_id, occurrence_date) DO UPDATE SET
                note = excluded.note,
                written_at = excluded.written_at;
            """;
        command.Parameters.AddWithValue("$blockId", note.BlockId.ToString());
        command.Parameters.AddWithValue("$occurrenceDate", FormatDate(note.OccurrenceDate));
        command.Parameters.AddWithValue("$note", note.Note);
        command.Parameters.AddWithValue(
            "$writtenAt", note.WrittenAt.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            "DELETE FROM session_notes WHERE block_id = $blockId AND occurrence_date = $occurrenceDate;";
        command.Parameters.AddWithValue("$blockId", blockId.ToString());
        command.Parameters.AddWithValue("$occurrenceDate", FormatDate(occurrenceDate));
        command.ExecuteNonQuery();
    }

    public SessionNote? Get(CalendarBlockId blockId, DateOnly occurrenceDate)
        => Query(
            $"SELECT {Columns} FROM session_notes n WHERE n.block_id = $blockId AND n.occurrence_date = $occurrenceDate;",
            command =>
            {
                command.Parameters.AddWithValue("$blockId", blockId.ToString());
                command.Parameters.AddWithValue("$occurrenceDate", FormatDate(occurrenceDate));
            }).FirstOrDefault();

    public IReadOnlyList<SessionNote> GetForBlock(CalendarBlockId blockId)
        => Query(
            $"SELECT {Columns} FROM session_notes n WHERE n.block_id = $blockId ORDER BY n.occurrence_date;",
            command => command.Parameters.AddWithValue("$blockId", blockId.ToString()));

    public IReadOnlyList<SessionNote> GetForTask(TaskId taskId)
        => Query(
            $"""
            SELECT {Columns} FROM session_notes n
            JOIN calendar_blocks b ON b.id = n.block_id
            WHERE b.task_id = $taskId
            ORDER BY n.occurrence_date, n.block_id;
            """,
            command => command.Parameters.AddWithValue("$taskId", taskId.ToString()));

    private List<SessionNote> Query(string sql, Action<SqliteCommand> configure)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = sql;
        configure(command);
        using var reader = command.ExecuteReader();
        var notes = new List<SessionNote>();
        while (reader.Read())
        {
            notes.Add(Map(reader));
        }

        return notes;
    }

    private static string FormatDate(DateOnly date) => date.ToString("O", CultureInfo.InvariantCulture);

    private static SessionNote Map(SqliteDataReader reader)
        => new(
            CalendarBlockId.Parse(reader.GetString(0)),
            DateOnly.Parse(reader.GetString(1), CultureInfo.InvariantCulture),
            reader.GetString(2),
            DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture));
}
