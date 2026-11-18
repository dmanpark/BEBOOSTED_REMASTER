using System.Globalization;
using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Infrastructure.Calendar;

public sealed class SqliteSessionOutcomeLedger : ISessionOutcomeLedger
{
    private readonly SqliteConnectionFactory? _connectionFactory;
    private readonly SqliteConnection? _sharedConnection;
    private readonly SqliteTransaction? _transaction;

    public SqliteSessionOutcomeLedger(SqliteConnectionFactory connectionFactory)
        => _connectionFactory = connectionFactory;

    /// <summary>Binds every operation to one shared connection and transaction.</summary>
    internal SqliteSessionOutcomeLedger(SqliteConnection connection, SqliteTransaction transaction)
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
            ?? throw new InvalidOperationException("The outcome ledger has no connection source.");
        return new SqliteSession(connectionFactory.Open(), null, ownsConnection: true);
    }

    private const string Columns =
        "block_id, occurrence_date, task_id, project_id, outcome, planned_minutes, " +
        "remaining_minutes, recorded_at";

    public void Upsert(SessionOutcomeRecord record)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            $"""
            INSERT INTO session_outcomes ({Columns})
            VALUES ($blockId, $occurrenceDate, $taskId, $projectId, $outcome,
                    $plannedMinutes, $remainingMinutes, $recordedAt)
            ON CONFLICT (block_id, occurrence_date) DO UPDATE SET
                task_id = excluded.task_id,
                project_id = excluded.project_id,
                outcome = excluded.outcome,
                planned_minutes = excluded.planned_minutes,
                remaining_minutes = excluded.remaining_minutes,
                recorded_at = excluded.recorded_at;
            """;
        Bind(command, record);
        command.ExecuteNonQuery();
    }

    public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            "DELETE FROM session_outcomes WHERE block_id = $blockId AND occurrence_date = $occurrenceDate;";
        command.Parameters.AddWithValue("$blockId", blockId.ToString());
        command.Parameters.AddWithValue(
            "$occurrenceDate", occurrenceDate.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<SessionOutcomeRecord> GetForTask(TaskId taskId)
        => Query(
            $"SELECT {Columns} FROM session_outcomes WHERE task_id = $taskId ORDER BY occurrence_date;",
            command => command.Parameters.AddWithValue("$taskId", taskId.ToString()));

    public IReadOnlyList<SessionOutcomeRecord> GetForProject(ProjectId? projectId)
        => projectId is { } id
            ? Query(
                $"SELECT {Columns} FROM session_outcomes WHERE project_id = $projectId ORDER BY occurrence_date;",
                command => command.Parameters.AddWithValue("$projectId", id.ToString()))
            : Query(
                $"SELECT {Columns} FROM session_outcomes WHERE project_id IS NULL ORDER BY occurrence_date;",
                _ => { });

    public IReadOnlyList<SessionOutcomeRecord> GetBetween(DateOnly from, DateOnly to)
        => Query(
            $"""
            SELECT {Columns} FROM session_outcomes
            WHERE occurrence_date BETWEEN $from AND $to
            ORDER BY occurrence_date, recorded_at;
            """,
            command =>
            {
                command.Parameters.AddWithValue("$from", from.ToString("O", CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("$to", to.ToString("O", CultureInfo.InvariantCulture));
            });

    private List<SessionOutcomeRecord> Query(string sql, Action<SqliteCommand> configure)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = sql;
        configure(command);
        using var reader = command.ExecuteReader();
        var records = new List<SessionOutcomeRecord>();
        while (reader.Read())
        {
            records.Add(Map(reader));
        }

        return records;
    }

    private static void Bind(SqliteCommand command, SessionOutcomeRecord record)
    {
        command.Parameters.AddWithValue("$blockId", record.BlockId.ToString());
        command.Parameters.AddWithValue(
            "$occurrenceDate", record.OccurrenceDate.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$taskId", record.TaskId.ToString());
        command.Parameters.AddWithValue(
            "$projectId", record.ProjectId is { } projectId ? projectId.ToString() : DBNull.Value);
        command.Parameters.AddWithValue("$outcome", (long)record.Outcome);
        command.Parameters.AddWithValue("$plannedMinutes", record.PlannedMinutes);
        command.Parameters.AddWithValue(
            "$remainingMinutes", record.RemainingMinutes is { } remaining ? remaining : DBNull.Value);
        command.Parameters.AddWithValue(
            "$recordedAt", record.RecordedAt.ToString("O", CultureInfo.InvariantCulture));
    }

    private static SessionOutcomeRecord Map(SqliteDataReader reader)
        => new(
            CalendarBlockId.Parse(reader.GetString(0)),
            DateOnly.Parse(reader.GetString(1), CultureInfo.InvariantCulture),
            TaskId.Parse(reader.GetString(2)),
            reader.IsDBNull(3) ? null : ProjectId.Parse(reader.GetString(3)),
            (BlockOutcome)reader.GetInt64(4),
            checked((int)reader.GetInt64(5)),
            reader.IsDBNull(6) ? null : checked((int)reader.GetInt64(6)),
            DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture));
}
