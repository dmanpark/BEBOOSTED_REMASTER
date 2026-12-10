using System.Globalization;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Infrastructure.Tasks;

public sealed class SqliteTaskRepository : ITaskRepository
{
    private readonly SqliteConnectionFactory? _connectionFactory;
    private readonly SqliteConnection? _sharedConnection;
    private readonly SqliteTransaction? _transaction;

    public SqliteTaskRepository(SqliteConnectionFactory connectionFactory)
        => _connectionFactory = connectionFactory;

    /// <summary>Binds every operation to one shared connection and transaction.</summary>
    internal SqliteTaskRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _sharedConnection = connection;
        _transaction = transaction;
    }

    private SqliteSession OpenSession() => _sharedConnection is not null
        ? new SqliteSession(_sharedConnection, _transaction, ownsConnection: false)
        : new SqliteSession(_connectionFactory!.Open(), null, ownsConnection: true);

    private const string Columns =
        "id, title, estimated_minutes, original_estimate_minutes, deadline, project_id, " +
        "not_before, earliest_time, latest_time, " +
        "recurrence, origin, provenance_id, is_completed, completed_at, created_at, modified_at, section_item_id";

    public void Add(TaskItem task)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            $"""
            INSERT INTO tasks ({Columns})
            VALUES ($id, $title, $estimatedMinutes, $originalEstimateMinutes, $deadline, $projectId,
                    $notBefore, $earliestTime, $latestTime, $recurrence, $origin, $provenanceId,
                    $isCompleted, $completedAt, $createdAt, $modifiedAt, $sectionItemId);
            """;
        BindParameters(command, task);
        command.ExecuteNonQuery();
    }

    public void Update(TaskItem task)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            """
            UPDATE tasks SET
                title = $title, estimated_minutes = $estimatedMinutes,
                original_estimate_minutes = $originalEstimateMinutes, deadline = $deadline,
                project_id = $projectId, not_before = $notBefore, earliest_time = $earliestTime,
                latest_time = $latestTime, recurrence = $recurrence, origin = $origin,
                provenance_id = $provenanceId, is_completed = $isCompleted,
                completed_at = $completedAt, created_at = $createdAt, modified_at = $modifiedAt,
                section_item_id = $sectionItemId
            WHERE id = $id;
            """;
        BindParameters(command, task);
        var rows = command.ExecuteNonQuery();
        if (rows == 0)
        {
            throw new DomainException($"Task {task.Id} no longer exists.");
        }
    }

    public void Delete(TaskId id)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = "DELETE FROM tasks WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        command.ExecuteNonQuery();
    }

    public TaskItem? GetById(TaskId id)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM tasks WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public IReadOnlyList<TaskItem> GetAll() => Query($"SELECT {Columns} FROM tasks ORDER BY created_at;");

    public IReadOnlyList<TaskItem> GetOpen()
        => Query($"SELECT {Columns} FROM tasks WHERE is_completed = 0 ORDER BY created_at;");

    private List<TaskItem> Query(string sql)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var tasks = new List<TaskItem>();
        while (reader.Read())
        {
            tasks.Add(Map(reader));
        }

        return tasks;
    }

    private static void BindParameters(SqliteCommand command, TaskItem task)
    {
        command.Parameters.AddWithValue("$id", task.Id.ToString());
        command.Parameters.AddWithValue("$title", task.Title);
        command.Parameters.AddWithValue(
            "$estimatedMinutes",
            task.EstimatedDuration is { } duration ? (object)(long)duration.TotalMinutes : DBNull.Value);
        command.Parameters.AddWithValue(
            "$originalEstimateMinutes",
            task.OriginalEstimate is { } original ? (object)(long)original.TotalMinutes : DBNull.Value);
        command.Parameters.AddWithValue(
            "$deadline",
            task.Deadline is { } deadline ? deadline.ToString("O", CultureInfo.InvariantCulture) : DBNull.Value);
        command.Parameters.AddWithValue(
            "$projectId",
            task.ProjectId is { } projectId ? projectId.ToString() : DBNull.Value);
        command.Parameters.AddWithValue(
            "$notBefore",
            task.Constraints?.NotBefore is { } notBefore
                ? notBefore.ToString("O", CultureInfo.InvariantCulture)
                : DBNull.Value);
        command.Parameters.AddWithValue(
            "$earliestTime",
            task.Constraints?.EarliestTime is { } earliest
                ? earliest.ToString("O", CultureInfo.InvariantCulture)
                : DBNull.Value);
        command.Parameters.AddWithValue(
            "$latestTime",
            task.Constraints?.LatestTime is { } latest
                ? latest.ToString("O", CultureInfo.InvariantCulture)
                : DBNull.Value);
        command.Parameters.AddWithValue(
            "$recurrence",
            task.Recurrence is { } recurrence ? RecurrenceSerializer.Serialize(recurrence) : DBNull.Value);
        command.Parameters.AddWithValue("$origin", (long)task.Origin);
        command.Parameters.AddWithValue(
            "$provenanceId",
            task.ProvenanceId is { } provenanceId ? provenanceId.ToString() : DBNull.Value);
        command.Parameters.AddWithValue("$isCompleted", task.IsCompleted ? 1L : 0L);
        command.Parameters.AddWithValue(
            "$completedAt",
            task.CompletedAt is { } completedAt
                ? completedAt.ToString("O", CultureInfo.InvariantCulture)
                : DBNull.Value);
        command.Parameters.AddWithValue("$createdAt", task.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$modifiedAt", task.ModifiedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue(
            "$sectionItemId",
            task.SectionItemId is { } sectionItemId ? sectionItemId.ToString() : DBNull.Value);
    }

    private static TaskItem Map(SqliteDataReader reader)
    {
        var estimatedDuration = reader.IsDBNull(2)
            ? (TimeSpan?)null
            : TimeSpan.FromMinutes(reader.GetInt64(2));
        var originalEstimate = reader.IsDBNull(3)
            ? (TimeSpan?)null
            : TimeSpan.FromMinutes(reader.GetInt64(3));
        var earliestTime = reader.IsDBNull(7)
            ? (TimeOnly?)null
            : TimeOnly.Parse(reader.GetString(7), CultureInfo.InvariantCulture);
        var latestTime = reader.IsDBNull(8)
            ? (TimeOnly?)null
            : TimeOnly.Parse(reader.GetString(8), CultureInfo.InvariantCulture);
        var notBefore = reader.IsDBNull(6)
            ? (DateOnly?)null
            : DateOnly.Parse(reader.GetString(6), CultureInfo.InvariantCulture);
        var constraints = notBefore is null && earliestTime is null && latestTime is null
            ? null
            : new SchedulingConstraints(notBefore, earliestTime, latestTime);

        return TaskItem.Rehydrate(
            TaskId.Parse(reader.GetString(0)),
            reader.GetString(1),
            estimatedDuration,
            originalEstimate,
            reader.IsDBNull(4) ? null : DateOnly.Parse(reader.GetString(4), CultureInfo.InvariantCulture),
            reader.IsDBNull(5) ? null : ProjectId.Parse(reader.GetString(5)),
            constraints,
            reader.IsDBNull(9) ? null : RecurrenceSerializer.Deserialize(reader.GetString(9)),
            (TaskOrigin)reader.GetInt64(10),
            reader.IsDBNull(11) ? null : AiProvenanceId.Parse(reader.GetString(11)),
            reader.GetInt64(12) == 1,
            reader.IsDBNull(13) ? null : DateTimeOffset.Parse(reader.GetString(13), CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(reader.GetString(14), CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(reader.GetString(15), CultureInfo.InvariantCulture),
            reader.IsDBNull(16) ? null : SectionItemId.Parse(reader.GetString(16)));
    }
}
