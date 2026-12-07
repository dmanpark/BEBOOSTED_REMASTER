using System.Globalization;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Persistence;

/// <summary>
/// Migration 0025 adds the two section indexes: item attachments by card, and tasks by
/// section item. Seeded at version 24 with raw SQL so the assertions describe the schema.
/// </summary>
public sealed class Migration0025Tests : IDisposable
{
    private const string ProjectIdText = "a1111111-2222-3333-4444-555555555555";
    private const string FileIdText = "a2222222-3333-4444-5555-666666666666";
    private const string SectionIdText = "a3333333-4444-5555-6666-777777777777";
    private const string ItemIdText = "a5555555-6666-7777-8888-999999999999";
    private const string ResourceIdText = "a7777777-8888-9999-aaaa-bbbbbbbbbbbb";
    private const string Stamp = "2026-11-12T09:00:00.0000000-08:00";

    private readonly TempDatabase _database = new();
    private readonly MigrationRunner _runner;

    public Migration0025Tests()
        => _runner = new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance);

    [Fact]
    public void Migration25_OnAFreshDatabase_IndexesAttachmentsByCard()
    {
        _runner.Apply(EmbeddedMigrations.Load());

        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM schema_migrations WHERE version = 25;"));
        Assert.Equal(
            new[] { "resource_id" },
            IndexColumns("item_attachments", "idx_item_attachments_resource"));
    }

    [Fact]
    public void Migration25_OnAFreshDatabase_IndexesTasksBySectionItem()
    {
        _runner.Apply(EmbeddedMigrations.Load());

        Assert.Equal(
            new[] { "section_item_id" },
            IndexColumns("tasks", "idx_tasks_section_item"));
    }

    [Fact]
    public void Migration25_OnADatabaseAtVersion24_KeepsEveryRow()
    {
        _runner.Apply(EmbeddedMigrations.Load().Where(migration => migration.Version <= 24).ToList());
        Execute(
            $"""
            INSERT INTO projects (id, name, accent_color, folder_segment, created_at, modified_at)
            VALUES ('{ProjectIdText}', 'Bridge', '#5A6B7F', 'Bridge', '{Stamp}', '{Stamp}');
            INSERT INTO project_sections (id, project_id, kind, title, number_label, sort_order, created_at, modified_at)
            VALUES ('{SectionIdText}', '{ProjectIdText}', 0, 'Parts', 'Qty', 0, '{Stamp}', '{Stamp}');
            INSERT INTO section_items (id, section_id, title, sort_order, created_at, modified_at)
            VALUES ('{ItemIdText}', '{SectionIdText}', 'Copper wire', 0, '{Stamp}', '{Stamp}');
            INSERT INTO project_files (id, project_id, title, created_at, modified_at)
            VALUES ('{FileIdText}', '{ProjectIdText}', 'Reference', '{Stamp}', '{Stamp}');
            INSERT INTO resources (id, file_id, kind, title, added_at, index_state, modified_at)
            VALUES ('{ResourceIdText}', '{FileIdText}', 3, 'Notes', '{Stamp}', 0, '{Stamp}');
            INSERT INTO item_attachments (item_id, resource_id, sort_order)
            VALUES ('{ItemIdText}', '{ResourceIdText}', 0);
            INSERT INTO tasks (id, title, is_completed, created_at, modified_at, section_item_id)
            VALUES ('a9999999-0000-0000-0000-000000000001', 'Order wire', 0, '{Stamp}', '{Stamp}', '{ItemIdText}');
            """);

        _runner.Apply(EmbeddedMigrations.Load());

        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM item_attachments;"));
        Assert.Equal(1L, Scalar($"SELECT COUNT(*) FROM tasks WHERE section_item_id = '{ItemIdText}';"));
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM section_items;"));
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM resources;"));
    }

    [Fact]
    public void Migration25_RunningTheMigrationsAgain_ChangesNothing()
    {
        _runner.Apply(EmbeddedMigrations.Load());
        _runner.Apply(EmbeddedMigrations.Load());

        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM schema_migrations WHERE version = 25;"));
        Assert.Equal(
            2L,
            Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name IN ('idx_item_attachments_resource', 'idx_tasks_section_item');"));
    }

    private List<string> IndexColumns(string table, string index)
    {
        Assert.Equal(
            1L,
            Scalar($"SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = '{index}' AND tbl_name = '{table}';"));
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT name FROM pragma_index_info('{index}') ORDER BY seqno;";
        using var reader = command.ExecuteReader();
        var columns = new List<string>();
        while (reader.Read())
        {
            columns.Add(reader.GetString(0));
        }

        return columns;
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
