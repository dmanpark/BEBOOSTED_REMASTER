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
