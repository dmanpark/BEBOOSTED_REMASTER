using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Persistence;

public sealed class Migration0015Tests : IDisposable
{
    private const string EstimatedTaskId = "51111111-2222-3333-4444-555555555555";
    private const string UnestimatedTaskId = "52222222-3333-4444-5555-666666666666";
    private const string Stamp = "2026-11-06T09:00:00.0000000-08:00";

    private readonly TempDatabase _database = new();
    private readonly MigrationRunner _runner;

    public Migration0015Tests()
        => _runner = new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance);

    [Fact]
    public void Migration15_BackfillsTheFirstEstimateAndCreatesAnEmptyOutcomeLedger()
    {
        _runner.Apply(EmbeddedMigrations.Load().Where(migration => migration.Version <= 14).ToList());
        Execute(
            $"""
            INSERT INTO tasks (id, title, estimated_minutes, created_at, modified_at)
            VALUES ('{EstimatedTaskId}', 'Estimated', 90, '{Stamp}', '{Stamp}'),
                   ('{UnestimatedTaskId}', 'Unestimated', NULL, '{Stamp}', '{Stamp}');
            """);

        _runner.Apply(EmbeddedMigrations.Load());

        Assert.Equal(1L, Scalar<long>("SELECT COUNT(*) FROM schema_migrations WHERE version = 15;"));
        Assert.Equal(90L, Scalar<long>(
            $"SELECT original_estimate_minutes FROM tasks WHERE id = '{EstimatedTaskId}';"));
        Assert.Null(Scalar<object?>(
            $"SELECT original_estimate_minutes FROM tasks WHERE id = '{UnestimatedTaskId}';"));
        Assert.Equal(0L, Scalar<long>("SELECT COUNT(*) FROM session_outcomes;"));
    }

    [Fact]
    public void Migration15_BackfillsOnlyElapsedDoneOneOffSessionsIntoTheLedger()
    {
        const string projectId = "53333333-4444-5555-6666-777777777777";
        const string pastDoneId = "61111111-2222-3333-4444-555555555555";
        const string futureDoneId = "62222222-3333-4444-5555-666666666666";
        const string pastNeedsMoreId = "63333333-4444-5555-6666-777777777777";
        const string recordedAt = "2020-03-02T11:07:00.0000000-08:00";
        _runner.Apply(EmbeddedMigrations.Load().Where(migration => migration.Version <= 14).ToList());
        Execute(
            $"""
            INSERT INTO projects (id, name, accent_color, folder_segment, created_at, modified_at)
            VALUES ('{projectId}', 'CAPPs', '#5A6B7F', 'CAPPs', '{Stamp}', '{Stamp}');
            INSERT INTO tasks (id, title, project_id, estimated_minutes, created_at, modified_at)
            VALUES ('{EstimatedTaskId}', 'Estimated', '{projectId}', 90, '{Stamp}', '{Stamp}');
            INSERT INTO calendar_blocks
                (id, task_id, date, start_time, end_time, kind, recurrence, provider,
                 outcome, outcome_recorded_at, created_at, modified_at)
            VALUES
                ('{pastDoneId}', '{EstimatedTaskId}', '2020-03-02', '09:15:00.0000000',
                 '10:45:00.0000000', 1, NULL, 'local', 1, '{recordedAt}', '{Stamp}', '{Stamp}'),
                ('{futureDoneId}', '{EstimatedTaskId}', '2099-03-02', '09:00:00.0000000',
                 '10:00:00.0000000', 1, NULL, 'local', 1, '{recordedAt}', '{Stamp}', '{Stamp}'),
                ('{pastNeedsMoreId}', '{EstimatedTaskId}', '2020-03-03', '09:00:00.0000000',
                 '10:00:00.0000000', 1, NULL, 'local', 2, '{recordedAt}', '{Stamp}', '{Stamp}');
            """);

        _runner.Apply(EmbeddedMigrations.Load());

        Assert.Equal(1L, Scalar<long>("SELECT COUNT(*) FROM session_outcomes;"));
        Assert.Equal(pastDoneId, Scalar<string>("SELECT block_id FROM session_outcomes;"));
        Assert.Equal("2020-03-02", Scalar<string>("SELECT occurrence_date FROM session_outcomes;"));
        Assert.Equal(EstimatedTaskId, Scalar<string>("SELECT task_id FROM session_outcomes;"));
        Assert.Equal(projectId, Scalar<string>("SELECT project_id FROM session_outcomes;"));
        Assert.Equal(1L, Scalar<long>("SELECT outcome FROM session_outcomes;"));
        Assert.Equal(90L, Scalar<long>("SELECT planned_minutes FROM session_outcomes;"));
        Assert.Null(Scalar<object?>("SELECT remaining_minutes FROM session_outcomes;"));
        Assert.Equal(recordedAt, Scalar<string>("SELECT recorded_at FROM session_outcomes;"));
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
