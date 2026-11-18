using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Persistence;

/// <summary>
/// Migration 0018 gives an answer an optional anchor on a note's passage. It is additive:
/// three nullable columns, an index, and a trigger that removes an anchored answer's
/// provenance when the answer goes. Unanchored (chat) answers are untouched by all of it.
/// </summary>
public sealed class Migration0018Tests : IDisposable
{
    private const string ProjectId = "a1111111-2222-3333-4444-555555555555";
    private const string FileId = "a2222222-3333-4444-5555-666666666666";
    private const string NoteId = "a3333333-4444-5555-6666-777777777777";
    private const string OtherNoteId = "a4444444-5555-6666-7777-888888888888";
    private const string ProvenanceId = "a5555555-6666-7777-8888-999999999999";
    private const string AnswerId = "a6666666-7777-8888-9999-aaaaaaaaaaaa";
    private const string AnchoredProvenanceId = "a7777777-8888-9999-aaaa-bbbbbbbbbbbb";
    private const string AnchoredAnswerId = "a8888888-9999-aaaa-bbbb-cccccccccccc";
    private const string Stamp = "2026-11-11T09:00:00.0000000-08:00";

    private readonly TempDatabase _database = new();
    private readonly MigrationRunner _runner;

    public Migration0018Tests()
        => _runner = new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance);

    [Fact]
    public void Migration18_AddsTheAnchorColumnsIndexAndTrigger_AndLeavesExistingAnswersUntouched()
    {
        _runner.Apply(EmbeddedMigrations.Load().Where(migration => migration.Version <= 17).ToList());
        Execute(SeedWorld());
        Execute(SeedUnanchoredAnswer(sourceId: NoteId));
        var before = AnswerRow(AnswerId);

        _runner.Apply(EmbeddedMigrations.Load());

        Assert.Equal(1L, Scalar<long>("SELECT COUNT(*) FROM schema_migrations WHERE version = 18;"));
        Assert.Equal(
            ["id", "provenance_id", "project_id", "question", "answer", "created_at",
             "anchor_resource_id", "anchor_text", "anchor_offset"],
            Columns("ai_answers"));
        Assert.Equal(
            1L,
            Scalar<long>(
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' "
                + "AND name = 'idx_ai_answers_anchor' AND tbl_name = 'ai_answers';"));
        Assert.Equal(
            1L,
            Scalar<long>(
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' "
                + "AND name = 'trg_ai_answers_drop_provenance' AND tbl_name = 'ai_answers';"));
        Assert.Equal(
            1L,
            Scalar<long>(
                "SELECT COUNT(*) FROM pragma_foreign_key_list('ai_answers') WHERE \"from\" = 'anchor_resource_id' "
                + "AND \"table\" = 'resources' AND \"to\" = 'id' AND on_delete = 'CASCADE';"));

        Assert.Equal(before, AnswerRow(AnswerId)[..6]);
        Assert.Equal([null, null, null], AnswerRow(AnswerId)[6..]);
        Assert.Equal(1L, Scalar<long>($"SELECT COUNT(*) FROM ai_provenance WHERE id = '{ProvenanceId}';"));
        Assert.Equal(
            1L, Scalar<long>($"SELECT COUNT(*) FROM ai_provenance_sources WHERE provenance_id = '{ProvenanceId}';"));
    }

    [Fact]
    public void DeletingAnUnanchoredAnswer_LeavesItsProvenanceAndSources()
    {
        _runner.Apply(EmbeddedMigrations.Load());
        Execute(SeedWorld());
        Execute(SeedUnanchoredAnswer(sourceId: NoteId));

        Execute($"DELETE FROM ai_answers WHERE id = '{AnswerId}';");

        Assert.Equal(1L, Scalar<long>($"SELECT COUNT(*) FROM ai_provenance WHERE id = '{ProvenanceId}';"));
        Assert.Equal(
            1L, Scalar<long>($"SELECT COUNT(*) FROM ai_provenance_sources WHERE provenance_id = '{ProvenanceId}';"));
    }

    [Fact]
    public void DeletingAnAnchoredAnswer_RemovesItsProvenanceAndSources()
    {
        _runner.Apply(EmbeddedMigrations.Load());
        Execute(SeedWorld());
        Execute(SeedAnchoredAnswer(anchorId: NoteId));

        Execute($"DELETE FROM ai_answers WHERE id = '{AnchoredAnswerId}';");

        Assert.Equal(0L, Scalar<long>($"SELECT COUNT(*) FROM ai_provenance WHERE id = '{AnchoredProvenanceId}';"));
        Assert.Equal(
            0L,
            Scalar<long>($"SELECT COUNT(*) FROM ai_provenance_sources WHERE provenance_id = '{AnchoredProvenanceId}';"));
    }

    /// <summary>
    /// Deleting a resource that anchors nothing leaves both an unanchored answer that cites it
    /// and an annotation anchored elsewhere — answers, provenance and sources alike.
    /// </summary>
    [Fact]
    public void DeletingAnUnrelatedResource_LeavesUnanchoredAnswersAndOtherAnnotationsIntact()
    {
        _runner.Apply(EmbeddedMigrations.Load());
        Execute(SeedWorld());
        Execute(SeedUnanchoredAnswer(sourceId: OtherNoteId));
        Execute(SeedAnchoredAnswer(anchorId: NoteId));

        Execute($"DELETE FROM resources WHERE id = '{OtherNoteId}';");

        Assert.Equal(2L, Scalar<long>("SELECT COUNT(*) FROM ai_answers;"));
        Assert.Equal(2L, Scalar<long>("SELECT COUNT(*) FROM ai_provenance;"));
        Assert.Equal(
            1L, Scalar<long>($"SELECT COUNT(*) FROM ai_provenance_sources WHERE provenance_id = '{ProvenanceId}';"));
        Assert.Equal(
            1L,
            Scalar<long>($"SELECT COUNT(*) FROM ai_provenance_sources WHERE provenance_id = '{AnchoredProvenanceId}';"));
    }

    private static string SeedWorld()
        => $"""
            INSERT INTO projects (id, name, accent_color, created_at, modified_at)
            VALUES ('{ProjectId}', 'DECA', '#3366FF', '{Stamp}', '{Stamp}');
            INSERT INTO project_files (id, project_id, title, created_at, modified_at)
            VALUES ('{FileId}', '{ProjectId}', 'Essays', '{Stamp}', '{Stamp}');
            INSERT INTO resources (id, file_id, kind, title, content, added_at, modified_at)
            VALUES ('{NoteId}', '{FileId}', 2, 'Leadership', 'Led three DECA teams.', '{Stamp}', '{Stamp}');
            INSERT INTO resources (id, file_id, kind, title, content, added_at, modified_at)
            VALUES ('{OtherNoteId}', '{FileId}', 2, 'Awards', 'State finalist.', '{Stamp}', '{Stamp}');
            """;

    private static string SeedUnanchoredAnswer(string sourceId)
        => $"""
            INSERT INTO ai_provenance (id, operation, needs_review, created_at)
            VALUES ('{ProvenanceId}', 3, 0, '{Stamp}');
            INSERT INTO ai_provenance_sources (provenance_id, resource_id)
            VALUES ('{ProvenanceId}', '{sourceId}');
            INSERT INTO ai_answers (id, provenance_id, project_id, question, answer, created_at)
            VALUES ('{AnswerId}', '{ProvenanceId}', '{ProjectId}', 'What did I lead?', 'Three DECA teams.', '{Stamp}');
            """;

    private static string SeedAnchoredAnswer(string anchorId)
        => $"""
            INSERT INTO ai_provenance (id, operation, needs_review, created_at)
            VALUES ('{AnchoredProvenanceId}', 3, 0, '{Stamp}');
            INSERT INTO ai_provenance_sources (provenance_id, resource_id)
            VALUES ('{AnchoredProvenanceId}', '{anchorId}');
            INSERT INTO ai_answers (id, provenance_id, project_id, question, answer, created_at,
                                    anchor_resource_id, anchor_text, anchor_offset)
            VALUES ('{AnchoredAnswerId}', '{AnchoredProvenanceId}', '{ProjectId}', 'How many?', 'Three.',
                    '{Stamp}', '{anchorId}', 'three DECA teams', 4);
            """;

    private object?[] AnswerRow(string id)
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT * FROM ai_answers WHERE id = '{id}';";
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
