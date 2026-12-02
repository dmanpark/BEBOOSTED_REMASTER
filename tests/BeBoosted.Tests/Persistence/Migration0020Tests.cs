using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Persistence;

/// <summary>
/// Migration 0020 adds the occurrence_exceptions table and nothing else. Seeded with raw SQL
/// (a repeating session with one completed occurrence) so the assertions describe the schema.
/// </summary>
public sealed class Migration0020Tests : IDisposable
{
    private const string TaskId = "a1111111-2222-3333-4444-555555555555";
    private const string BlockId = "a2222222-3333-4444-5555-666666666666";
    private const string Stamp = "2026-11-12T09:00:00.0000000-08:00";

    private readonly TempDatabase _database = new();
    private readonly MigrationRunner _runner;

    public Migration0020Tests()
        => _runner = new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance);

    [Fact]
    public void Migration20_CreatesAnEmptyOccurrenceExceptionsTableAndLeavesExistingRowsUntouched()
    {
        _runner.Apply(EmbeddedMigrations.Load().Where(migration => migration.Version <= 19).ToList());
        Execute(
            $"""
            INSERT INTO tasks (id, title, estimated_minutes, created_at, modified_at)
            VALUES ('{TaskId}', 'Seeded', 60, '{Stamp}', '{Stamp}');
            INSERT INTO calendar_blocks
                (id, task_id, date, start_time, end_time, kind, recurrence, provider,
                 outcome, outcome_recorded_at, created_at, modified_at)
            VALUES ('{BlockId}', '{TaskId}', '2026-11-03', '16:00:00.0000000',
                    '17:00:00.0000000', 1, 'W:1:TU', 'local', 0, NULL, '{Stamp}', '{Stamp}');
            INSERT INTO occurrence_completions (block_id, occurrence_date, completed_at)
            VALUES ('{BlockId}', '2026-11-10', '{Stamp}');
            """);
        var taskBefore = Row("tasks", TaskId);
        var blockBefore = Row("calendar_blocks", BlockId);

        _runner.Apply(EmbeddedMigrations.Load());

        Assert.Equal(1L, Scalar<long>("SELECT COUNT(*) FROM schema_migrations WHERE version = 20;"));
        Assert.Equal(
            ["block_id", "occurrence_date", "kind", "moved_date", "moved_start", "moved_end"],
            Columns("occurrence_exceptions"));
        Assert.Equal(0L, Scalar<long>("SELECT COUNT(*) FROM occurrence_exceptions;"));
        // Later migrations append columns to tasks; the columns that existed must be unchanged.
        Assert.Equal(taskBefore, Row("tasks", TaskId).Take(taskBefore.Length));
        Assert.Equal(blockBefore, Row("calendar_blocks", BlockId));
        Assert.Equal(1L, Scalar<long>("SELECT COUNT(*) FROM occurrence_completions;"));
        Assert.Equal(
            Stamp,
            Scalar<string>(
                $"SELECT completed_at FROM occurrence_completions WHERE block_id = '{BlockId}' AND occurrence_date = '2026-11-10';"));
    }

    private object?[] Row(string table, string id)
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT * FROM {table} WHERE id = '{id}';";
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        var values = new object?[reader.FieldCount];
        for (var i = 0; i < reader.FieldCount; i++)
        {
            values[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
        }

        return values;
    }

    private List<string> Columns(string table)
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT name FROM pragma_table_info('{table}') ORDER BY cid;";
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    private void Execute(string sql)
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private T? Scalar<T>(string sql)
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = command.ExecuteScalar();
        return value is null or DBNull ? default : (T)value;
    }

    public void Dispose() => _database.Dispose();
}
