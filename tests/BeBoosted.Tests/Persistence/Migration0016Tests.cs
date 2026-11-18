using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Persistence;

public sealed class Migration0016Tests : IDisposable
{
    private const string TaskId = "81111111-2222-3333-4444-555555555555";
    private const string BlockId = "82222222-3333-4444-5555-666666666666";
    private const string Stamp = "2026-11-06T09:00:00.0000000-08:00";

    private readonly TempDatabase _database = new();
    private readonly MigrationRunner _runner;

    public Migration0016Tests()
        => _runner = new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance);

    [Fact]
    public void Migration16_CreatesAnEmptySessionNotesTableAndLeavesExistingRowsUntouched()
    {
        _runner.Apply(EmbeddedMigrations.Load().Where(migration => migration.Version <= 15).ToList());
        Execute(
            $"""
            INSERT INTO tasks (id, title, estimated_minutes, created_at, modified_at)
            VALUES ('{TaskId}', 'Seeded', 60, '{Stamp}', '{Stamp}');
            INSERT INTO calendar_blocks
                (id, task_id, date, start_time, end_time, kind, recurrence, provider,
                 outcome, outcome_recorded_at, created_at, modified_at)
            VALUES ('{BlockId}', '{TaskId}', '2026-11-06', '09:00:00.0000000',
                    '10:00:00.0000000', 1, NULL, 'local', 0, NULL, '{Stamp}', '{Stamp}');
            """);

        _runner.Apply(EmbeddedMigrations.Load());

        Assert.Equal(1L, Scalar<long>("SELECT COUNT(*) FROM schema_migrations WHERE version = 16;"));
        Assert.Equal(["block_id", "occurrence_date", "note", "written_at"], Columns("session_notes"));
        Assert.Equal(0L, Scalar<long>("SELECT COUNT(*) FROM session_notes;"));
        Assert.Equal(1L, Scalar<long>("SELECT COUNT(*) FROM calendar_blocks;"));
        Assert.Equal(TaskId, Scalar<string>($"SELECT task_id FROM calendar_blocks WHERE id = '{BlockId}';"));
        Assert.Equal("2026-11-06", Scalar<string>($"SELECT date FROM calendar_blocks WHERE id = '{BlockId}';"));
        Assert.Equal(Stamp, Scalar<string>($"SELECT modified_at FROM calendar_blocks WHERE id = '{BlockId}';"));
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
