using System.Globalization;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Persistence;

/// <summary>
/// Migration 0023 adds the section tables and tasks.section_item_id. Seeded at version 22
/// with raw SQL so the assertions describe the schema, not the repositories.
/// </summary>
public sealed class Migration0023Tests : IDisposable
{
    private const string ProjectIdText = "d1111111-2222-3333-4444-555555555555";
    private const string SectionIdText = "d2222222-3333-4444-5555-666666666666";
    private const string OtherSectionText = "d3333333-4444-5555-6666-777777777777";
    private const string ItemIdText = "d4444444-5555-6666-7777-888888888888";
    private const string OtherItemText = "d5555555-6666-7777-8888-999999999999";
    private const string TaskIdText = "d6666666-7777-8888-9999-aaaaaaaaaaaa";
    private const string OtherTaskText = "d7777777-8888-9999-aaaa-bbbbbbbbbbbb";
    private const string Stamp = "2026-11-12T09:00:00.0000000-08:00";

    private readonly TempDatabase _database = new();
    private readonly MigrationRunner _runner;

    public Migration0023Tests()
        => _runner = new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance);

    private void SeedAtVersion22()
    {
        _runner.Apply(EmbeddedMigrations.Load().Where(migration => migration.Version <= 22).ToList());
        Execute(
            $"""
            INSERT INTO projects (id, name, accent_color, folder_segment, created_at, modified_at)
            VALUES ('{ProjectIdText}', 'Bridge', '#5A6B7F', 'Bridge', '{Stamp}', '{Stamp}');
            INSERT INTO tasks (id, title, origin, is_completed, created_at, modified_at)
            VALUES ('{TaskIdText}', 'Order parts', 0, 0, '{Stamp}', '{Stamp}'),
                   ('{OtherTaskText}', 'Cut wire', 0, 0, '{Stamp}', '{Stamp}');
            """);
    }

    private void SeedSectionsAndItems()
    {
        Execute(
            $"""
            INSERT INTO project_sections (id, project_id, kind, title, number_label, sort_order, created_at, modified_at)
            VALUES ('{SectionIdText}', '{ProjectIdText}', 0, 'Parts', 'Qty', 0, '{Stamp}', '{Stamp}'),
                   ('{OtherSectionText}', '{ProjectIdText}', 0, 'Tools', NULL, 1, '{Stamp}', '{Stamp}');
            INSERT INTO section_items (id, section_id, title, sort_order, created_at, modified_at)
            VALUES ('{ItemIdText}', '{SectionIdText}', 'Copper wire', 0, '{Stamp}', '{Stamp}'),
                   ('{OtherItemText}', '{OtherSectionText}', 'Pliers', 0, '{Stamp}', '{Stamp}');
            UPDATE tasks SET section_item_id = '{ItemIdText}' WHERE id = '{TaskIdText}';
            UPDATE tasks SET section_item_id = '{OtherItemText}' WHERE id = '{OtherTaskText}';
            """);
    }

    [Fact]
    public void Migration23_KeepsEveryTaskUnlinked_AndStartsWithNoSections()
    {
        SeedAtVersion22();

        _runner.Apply(EmbeddedMigrations.Load());

        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM schema_migrations WHERE version = 23;"));
        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM tasks WHERE section_item_id IS NULL;"));
        Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM project_sections;"));
        Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM section_items;"));
    }

    [Fact]
    public void Migration23_ANewItemDefaultsToPlanned()
    {
        SeedAtVersion22();
        _runner.Apply(EmbeddedMigrations.Load());

        SeedSectionsAndItems();

        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM section_items WHERE status = 0 AND done_at IS NULL;"));
    }

    [Fact]
    public void Migration23_DeletingAProject_DeletesItsSectionsAndItems_AndUnlinksTheTasks()
    {
        SeedAtVersion22();
        _runner.Apply(EmbeddedMigrations.Load());
        SeedSectionsAndItems();

        Execute($"DELETE FROM projects WHERE id = '{ProjectIdText}';");

        Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM project_sections;"));
        Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM section_items;"));
        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM tasks;"));
        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM tasks WHERE section_item_id IS NULL;"));
    }

    [Fact]
    public void Migration23_DeletingASection_DeletesItsItemsOnly()
    {
        SeedAtVersion22();
        _runner.Apply(EmbeddedMigrations.Load());
        SeedSectionsAndItems();

        Execute($"DELETE FROM project_sections WHERE id = '{SectionIdText}';");

        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM project_sections;"));
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM section_items;"));
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM projects;"));
        Assert.Equal(1L, Scalar($"SELECT COUNT(*) FROM tasks WHERE id = '{OtherTaskText}' AND section_item_id IS NOT NULL;"));
        Assert.Equal(1L, Scalar($"SELECT COUNT(*) FROM tasks WHERE id = '{TaskIdText}' AND section_item_id IS NULL;"));
    }

    [Fact]
    public void Migration23_DeletingAnItem_UnlinksItsTasksAndDeletesNone()
    {
        SeedAtVersion22();
        _runner.Apply(EmbeddedMigrations.Load());
        SeedSectionsAndItems();

        Execute($"DELETE FROM section_items WHERE id = '{ItemIdText}';");

        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM tasks;"));
        Assert.Equal(1L, Scalar($"SELECT COUNT(*) FROM tasks WHERE id = '{TaskIdText}' AND section_item_id IS NULL;"));
        Assert.Equal(1L, Scalar($"SELECT COUNT(*) FROM tasks WHERE section_item_id = '{OtherItemText}';"));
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
