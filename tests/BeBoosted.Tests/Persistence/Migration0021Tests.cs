using System.Globalization;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Persistence;

/// <summary>
/// Migration 0021 adds two nullable columns to resources and touches no existing row.
/// Seeded at version 20 with raw SQL so the assertions describe the schema.
/// </summary>
public sealed class Migration0021Tests : IDisposable
{
    private const string ProjectIdText = "b1111111-2222-3333-4444-555555555555";
    private const string FileIdText = "b2222222-3333-4444-5555-666666666666";
    private const string DocIdText = "b3333333-4444-5555-6666-777777777777";
    private const string LinkIdText = "b4444444-5555-6666-7777-888888888888";
    private const string Stamp = "2026-11-12T09:00:00.0000000-08:00";

    private readonly TempDatabase _database = new();
    private readonly MigrationRunner _runner;

    public Migration0021Tests()
        => _runner = new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance);

    [Fact]
    public void Migration21_KeepsEveryResourceRowAndAddsTwoNullColumns()
    {
        _runner.Apply(EmbeddedMigrations.Load().Where(migration => migration.Version <= 20).ToList());
        Execute(
            $"""
            INSERT INTO projects (id, name, accent_color, folder_segment, created_at, modified_at)
            VALUES ('{ProjectIdText}', 'Bridge', '#5A6B7F', 'Bridge', '{Stamp}', '{Stamp}');
            INSERT INTO project_files (id, project_id, title, description, folder_segment, created_at, modified_at)
            VALUES ('{FileIdText}', '{ProjectIdText}', 'Reference', NULL, 'Reference', '{Stamp}', '{Stamp}');
            INSERT INTO resources (id, file_id, kind, title, url, content, original_file_name,
                                   stored_path, added_at, index_state, index_text, modified_at)
            VALUES ('{DocIdText}', '{FileIdText}', 0, 'Spec', NULL, NULL, 'Spec.pdf',
                    'Bridge\Reference\Spec.pdf', '{Stamp}', 1, 'text', '{Stamp}'),
                   ('{LinkIdText}', '{FileIdText}', 1, 'Site', 'https://example.com', NULL, NULL,
                    NULL, '{Stamp}', 1, NULL, '{Stamp}');
            """);
        var before = Rows();
        var columnsBefore = Columns();

        _runner.Apply(EmbeddedMigrations.Load());

        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM schema_migrations WHERE version = 21;"));
        Assert.Equal(columnsBefore.Concat(["pinned_at", "custom_title"]).ToList(), Columns());
        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM resources;"));
        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM resources WHERE pinned_at IS NULL AND custom_title IS NULL;"));
        Assert.Equal(before, Rows().Select(row => row.Take(columnsBefore.Count).ToArray()).ToList());
    }

    private List<object?[]> Rows()
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM resources ORDER BY id;";
        using var reader = command.ExecuteReader();
        var rows = new List<object?[]>();
        while (reader.Read())
        {
            var values = new object?[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
            {
                values[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            }

            rows.Add(values);
        }

        return rows;
    }

    private List<string> Columns()
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info('resources') ORDER BY cid;";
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

    private long Scalar(string sql)
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void Dispose() => _database.Dispose();
}
