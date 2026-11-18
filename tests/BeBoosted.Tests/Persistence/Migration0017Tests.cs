using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Persistence;

public sealed class Migration0017Tests : IDisposable
{
    private const string ProjectId = "91111111-2222-3333-4444-555555555555";
    private const string TaskId = "92222222-3333-4444-5555-666666666666";
    private const string Stamp = "2026-11-10T09:00:00.0000000-08:00";

    private readonly TempDatabase _database = new();
    private readonly MigrationRunner _runner;

    public Migration0017Tests()
        => _runner = new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance);

    [Fact]
    public void Migration17_CreatesEmptyProjectSortTablesAndLeavesExistingRowsUntouched()
    {
        _runner.Apply(EmbeddedMigrations.Load().Where(migration => migration.Version <= 16).ToList());
        Execute(
            $"""
            INSERT INTO projects (id, name, accent_color, created_at, modified_at)
            VALUES ('{ProjectId}', 'DECA', '#3366FF', '{Stamp}', '{Stamp}');
            INSERT INTO tasks (id, title, estimated_minutes, created_at, modified_at)
            VALUES ('{TaskId}', 'Seeded', 60, '{Stamp}', '{Stamp}');
            INSERT INTO priority_ranks (period_key, task_id, rank, tier)
            VALUES ('week:2026-11-09', '{TaskId}', 1, 0);
            """);

        _runner.Apply(EmbeddedMigrations.Load());

        Assert.Equal(1L, Scalar<long>("SELECT COUNT(*) FROM schema_migrations WHERE version = 17;"));
        Assert.Equal(
            ["period_key", "left_project_id", "right_project_id", "result", "decided_at"],
            Columns("project_comparisons"));
        Assert.Equal(["period_key", "project_id", "rank", "tier"], Columns("project_ranks"));
        Assert.Equal(0L, Scalar<long>("SELECT COUNT(*) FROM project_comparisons;"));
        Assert.Equal(0L, Scalar<long>("SELECT COUNT(*) FROM project_ranks;"));
        Assert.Equal("DECA", Scalar<string>($"SELECT name FROM projects WHERE id = '{ProjectId}';"));
        Assert.Equal(Stamp, Scalar<string>($"SELECT modified_at FROM projects WHERE id = '{ProjectId}';"));
        Assert.Equal(1L, Scalar<long>("SELECT COUNT(*) FROM priority_ranks;"));
    }

    [Fact]
    public void Migration17_ProjectRanksAreKeyedByPeriodAndProject()
    {
        _runner.Apply(EmbeddedMigrations.Load());
        Execute(
            $"""
            INSERT INTO projects (id, name, accent_color, created_at, modified_at)
            VALUES ('{ProjectId}', 'DECA', '#3366FF', '{Stamp}', '{Stamp}');
            INSERT INTO project_ranks (period_key, project_id, rank, tier)
            VALUES ('week:2026-11-09', '{ProjectId}', 1, 0);
            """);

        Assert.Throws<SqliteException>(() => Execute(
            $"""
            INSERT INTO project_ranks (period_key, project_id, rank, tier)
            VALUES ('week:2026-11-09', '{ProjectId}', 2, 1);
            """));
        Assert.Throws<SqliteException>(() => Execute(
            """
            INSERT INTO project_ranks (period_key, project_id, rank, tier)
            VALUES ('week:2026-11-09', '00000000-0000-0000-0000-000000000000', 1, 0);
            """));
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
