using System.Globalization;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Persistence;

/// <summary>
/// Migration 0022 adds the areas table and three project columns. Seeded at version 21
/// with raw SQL so the assertions describe the schema.
/// </summary>
public sealed class Migration0022Tests : IDisposable
{
    private const string FirstProject = "c1111111-2222-3333-4444-555555555555";
    private const string SecondProject = "c2222222-3333-4444-5555-666666666666";
    private const string AreaIdText = "c3333333-4444-5555-6666-777777777777";
    private const string FileIdText = "c4444444-5555-6666-7777-888888888888";
    private const string Stamp = "2026-11-12T09:00:00.0000000-08:00";

    private readonly TempDatabase _database = new();
    private readonly MigrationRunner _runner;

    public Migration0022Tests()
        => _runner = new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance);

    private void SeedAtVersion21()
    {
        _runner.Apply(EmbeddedMigrations.Load().Where(migration => migration.Version <= 21).ToList());
        Execute(
            $"""
            INSERT INTO projects (id, name, accent_color, folder_segment, created_at, modified_at)
            VALUES ('{FirstProject}', 'Bridge', '#5A6B7F', 'Bridge', '{Stamp}', '{Stamp}'),
                   ('{SecondProject}', 'Garden', '#5A6B7F', 'Garden', '{Stamp}', '{Stamp}');
            """);
    }

    [Fact]
    public void Migration22_KeepsEveryProjectActiveWithNoAreaAndNoDate()
    {
        SeedAtVersion21();

        _runner.Apply(EmbeddedMigrations.Load());

        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM schema_migrations WHERE version = 22;"));
        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM projects;"));
        Assert.Equal(
            2L,
            Scalar("SELECT COUNT(*) FROM projects WHERE status = 0 AND area_id IS NULL AND target_date IS NULL;"));
        Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM areas;"));
    }

    [Fact]
    public void Migration22_DeletingAnAreaClearsItsProjectsAndDeletesNothingElse()
    {
        SeedAtVersion21();
        _runner.Apply(EmbeddedMigrations.Load());
        Execute(
            $"""
            INSERT INTO areas (id, name, sort_order, created_at, modified_at)
            VALUES ('{AreaIdText}', 'School', 0, '{Stamp}', '{Stamp}');
            UPDATE projects SET area_id = '{AreaIdText}' WHERE id = '{FirstProject}';
            INSERT INTO project_files (id, project_id, title, description, folder_segment, created_at, modified_at)
            VALUES ('{FileIdText}', '{FirstProject}', 'Reference', NULL, 'Reference', '{Stamp}', '{Stamp}');
            """);

        Execute($"DELETE FROM areas WHERE id = '{AreaIdText}';");

        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM projects;"));
        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM projects WHERE area_id IS NULL;"));
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM project_files;"));
    }

    private void Execute(string sql)
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private long Scalar(string sql)
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void Dispose() => _database.Dispose();
}
