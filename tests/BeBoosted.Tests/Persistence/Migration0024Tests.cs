using System.Globalization;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Persistence;

/// <summary>
/// Migration 0024 adds log entries, the section note and result columns, and item
/// attachments. Seeded at version 23 with raw SQL so the assertions describe the schema,
/// not the repositories.
/// </summary>
public sealed class Migration0024Tests : IDisposable
{
    private const string ProjectIdText = "e1111111-2222-3333-4444-555555555555";
    private const string FileIdText = "e2222222-3333-4444-5555-666666666666";
    private const string SectionIdText = "e3333333-4444-5555-6666-777777777777";
    private const string OtherSectionText = "e4444444-5555-6666-7777-888888888888";
    private const string ItemIdText = "e5555555-6666-7777-8888-999999999999";
    private const string OtherItemText = "e6666666-7777-8888-9999-aaaaaaaaaaaa";
    private const string ResourceIdText = "e7777777-8888-9999-aaaa-bbbbbbbbbbbb";
    private const string OtherResourceText = "e8888888-9999-aaaa-bbbb-cccccccccccc";
    private const string Stamp = "2026-11-12T09:00:00.0000000-08:00";

    private readonly TempDatabase _database = new();
    private readonly MigrationRunner _runner;

    public Migration0024Tests()
        => _runner = new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance);

    private void SeedAtVersion23()
    {
        _runner.Apply(EmbeddedMigrations.Load().Where(migration => migration.Version <= 23).ToList());
        Execute(
            $"""
            INSERT INTO projects (id, name, accent_color, folder_segment, created_at, modified_at)
            VALUES ('{ProjectIdText}', 'Bridge', '#5A6B7F', 'Bridge', '{Stamp}', '{Stamp}');
            INSERT INTO project_sections (id, project_id, kind, title, number_label, sort_order, created_at, modified_at)
            VALUES ('{SectionIdText}', '{ProjectIdText}', 2, 'Load tests', NULL, 0, '{Stamp}', '{Stamp}'),
                   ('{OtherSectionText}', '{ProjectIdText}', 0, 'Parts', 'Qty', 1, '{Stamp}', '{Stamp}');
            INSERT INTO section_items (id, section_id, title, sort_order, created_at, modified_at)
            VALUES ('{ItemIdText}', '{OtherSectionText}', 'Copper wire', 0, '{Stamp}', '{Stamp}'),
                   ('{OtherItemText}', '{OtherSectionText}', 'Pliers', 1, '{Stamp}', '{Stamp}');
            """);
        InsertResources();
    }

    private void InsertResources()
    {
        Execute(
            $"""
            INSERT INTO project_files (id, project_id, title, created_at, modified_at)
            VALUES ('{FileIdText}', '{ProjectIdText}', 'Reference', '{Stamp}', '{Stamp}');
            INSERT INTO resources (id, file_id, kind, title, added_at, index_state, modified_at)
            VALUES ('{ResourceIdText}', '{FileIdText}', 3, 'Notes', '{Stamp}', 0, '{Stamp}'),
                   ('{OtherResourceText}', '{FileIdText}', 3, 'Photos', '{Stamp}', 0, '{Stamp}');
            """);
    }

    private void SeedLogsAndAttachments()
    {
        Execute(
            $"""
            INSERT INTO log_entries (id, section_id, logged_on, title, result, note, created_at, modified_at)
            VALUES ('f1111111-0000-0000-0000-000000000001', '{SectionIdText}', '2026-11-20', 'Run 1', 28.5, NULL, '{Stamp}', '{Stamp}'),
                   ('f1111111-0000-0000-0000-000000000002', '{OtherSectionText}', '2026-11-21', 'Run 2', NULL, 'Cracked', '{Stamp}', '{Stamp}');
            INSERT INTO item_attachments (item_id, resource_id, sort_order)
            VALUES ('{ItemIdText}', '{ResourceIdText}', 0),
                   ('{ItemIdText}', '{OtherResourceText}', 1),
                   ('{OtherItemText}', '{ResourceIdText}', 0);
            UPDATE project_sections SET note_resource_id = '{ResourceIdText}' WHERE id = '{SectionIdText}';
            """);
    }

    [Fact]
    public void Migration24_KeepsEverySection_DefaultsTheNewColumns_AndStartsEmpty()
    {
        SeedAtVersion23();

        _runner.Apply(EmbeddedMigrations.Load());

        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM schema_migrations WHERE version = 24;"));
        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM project_sections;"));
        Assert.Equal(
            2L,
            Scalar("SELECT COUNT(*) FROM project_sections WHERE note_resource_id IS NULL AND result_unit IS NULL AND higher_is_better = 1;"));
        Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM log_entries;"));
        Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM item_attachments;"));
        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM section_items;"));
    }

    [Fact]
    public void Migration24_DeletingASection_DeletesItsLogEntriesOnly()
    {
        SeedAtVersion23();
        _runner.Apply(EmbeddedMigrations.Load());
        SeedLogsAndAttachments();

        Execute($"DELETE FROM project_sections WHERE id = '{SectionIdText}';");

        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM log_entries;"));
        Assert.Equal(1L, Scalar($"SELECT COUNT(*) FROM log_entries WHERE section_id = '{OtherSectionText}';"));
        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM resources;"));
    }

    [Fact]
    public void Migration24_DeletingAnItem_DeletesItsAttachmentRowsNotTheCards()
    {
        SeedAtVersion23();
        _runner.Apply(EmbeddedMigrations.Load());
        SeedLogsAndAttachments();

        Execute($"DELETE FROM section_items WHERE id = '{ItemIdText}';");

        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM item_attachments;"));
        Assert.Equal(1L, Scalar($"SELECT COUNT(*) FROM item_attachments WHERE item_id = '{OtherItemText}';"));
        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM resources;"));
    }

    [Fact]
    public void Migration24_DeletingACard_DeletesItsAttachmentRows_AndClearsASectionsNote()
    {
        SeedAtVersion23();
        _runner.Apply(EmbeddedMigrations.Load());
        SeedLogsAndAttachments();

        Execute($"DELETE FROM resources WHERE id = '{ResourceIdText}';");

        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM item_attachments;"));
        Assert.Equal(1L, Scalar($"SELECT COUNT(*) FROM item_attachments WHERE resource_id = '{OtherResourceText}';"));
        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM project_sections;"));
        Assert.Equal(1L, Scalar($"SELECT COUNT(*) FROM project_sections WHERE id = '{SectionIdText}' AND note_resource_id IS NULL;"));
    }

    [Fact]
    public void Migration24_AnItemCannotHaveTheSameCardAttachedTwice()
    {
        SeedAtVersion23();
        _runner.Apply(EmbeddedMigrations.Load());
        SeedLogsAndAttachments();

        Assert.ThrowsAny<Exception>(() => Execute(
            $"INSERT INTO item_attachments (item_id, resource_id, sort_order) VALUES ('{ItemIdText}', '{ResourceIdText}', 5);"));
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
