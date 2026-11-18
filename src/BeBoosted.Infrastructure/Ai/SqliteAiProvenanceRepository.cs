using System.Globalization;
using BeBoosted.Application.Ai;
using BeBoosted.Domain;
using BeBoosted.Domain.Ai;
using BeBoosted.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Infrastructure.Ai;

public sealed class SqliteAiProvenanceRepository(SqliteConnectionFactory connectionFactory)
    : IAiProvenanceRepository
{
    private const string AnswerColumns =
        "a.id, a.provenance_id, a.project_id, a.question, a.answer, a.created_at, "
        + "a.anchor_resource_id, a.anchor_text, a.anchor_offset";

    private const int AnswerColumnCount = 9;

    public void Add(AiProvenance provenance)
    {
        using var connection = connectionFactory.Open();
        using var transaction = connection.BeginTransaction();
        InsertProvenance(connection, transaction, provenance);
        transaction.Commit();
    }

    public void Update(AiProvenance provenance)
    {
        using var connection = connectionFactory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE ai_provenance SET needs_review = $needsReview WHERE id = $id;";
        command.Parameters.AddWithValue("$id", provenance.Id.ToString());
        command.Parameters.AddWithValue("$needsReview", provenance.NeedsReview ? 1L : 0L);
        command.ExecuteNonQuery();
    }

    public AiProvenance? GetById(AiProvenanceId id)
    {
        using var connection = connectionFactory.Open();
        return Load(connection, "WHERE p.id = $key", id.ToString()).FirstOrDefault();
    }

    public IReadOnlyList<AiProvenance> GetBySourceResource(ResourceId resourceId)
    {
        using var connection = connectionFactory.Open();
        return Load(
            connection,
            "WHERE p.id IN (SELECT provenance_id FROM ai_provenance_sources WHERE resource_id = $key)",
            resourceId.ToString());
    }

    public void AddAnswer(AiAnswer answer)
    {
        using var connection = connectionFactory.Open();
        InsertAnswer(connection, transaction: null, answer);
    }

    public void AddWithAnswer(AiProvenance provenance, AiAnswer answer)
    {
        using var connection = connectionFactory.Open();
        using var transaction = connection.BeginTransaction();
        InsertProvenance(connection, transaction, provenance);
        InsertAnswer(connection, transaction, answer);
        transaction.Commit();
    }

    public IReadOnlyList<AiAnswer> GetAnswersForProject(ProjectId projectId)
        => LoadAnswers("WHERE project_id = $key", projectId.ToString());

    public AiAnswer? GetAnswerByProvenance(AiProvenanceId provenanceId)
        => LoadAnswers("WHERE provenance_id = $key", provenanceId.ToString()).FirstOrDefault();

    public IReadOnlyList<Annotation> GetAnnotations(ResourceId resourceId)
    {
        using var connection = connectionFactory.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT {AnswerColumns}, p.needs_review
            FROM ai_answers a
            JOIN ai_provenance p ON p.id = a.provenance_id
            WHERE a.anchor_resource_id = $key
            ORDER BY a.anchor_offset, a.created_at, a.id;
            """;
        command.Parameters.AddWithValue("$key", resourceId.ToString());
        var rows = new List<(AiAnswer Answer, bool NeedsReview)>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                rows.Add((ReadAnswer(reader), reader.GetInt64(AnswerColumnCount) == 1));
            }
        }

        var annotations = new List<Annotation>(rows.Count);
        foreach (var (answer, needsReview) in rows)
        {
            var citations = ReadSources(connection, answer.ProvenanceId)
                .Where(source => source != resourceId)
                .ToList();
            annotations.Add(new Annotation(answer, needsReview, citations));
        }

        return annotations;
    }

    public void Delete(AiProvenanceId id)
    {
        using var connection = connectionFactory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM ai_provenance WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        command.ExecuteNonQuery();
    }

    private static void InsertProvenance(
        SqliteConnection connection, SqliteTransaction transaction, AiProvenance provenance)
    {
        using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText =
                """
                INSERT INTO ai_provenance (id, operation, needs_review, created_at)
                VALUES ($id, $operation, $needsReview, $createdAt);
                """;
            insert.Parameters.AddWithValue("$id", provenance.Id.ToString());
            insert.Parameters.AddWithValue("$operation", (long)provenance.Operation);
            insert.Parameters.AddWithValue("$needsReview", provenance.NeedsReview ? 1L : 0L);
            insert.Parameters.AddWithValue(
                "$createdAt", provenance.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
            insert.ExecuteNonQuery();
        }

        foreach (var resourceId in provenance.SourceResourceIds)
        {
            using var link = connection.CreateCommand();
            link.Transaction = transaction;
            link.CommandText =
                "INSERT INTO ai_provenance_sources (provenance_id, resource_id) VALUES ($provenanceId, $resourceId);";
            link.Parameters.AddWithValue("$provenanceId", provenance.Id.ToString());
            link.Parameters.AddWithValue("$resourceId", resourceId.ToString());
            link.ExecuteNonQuery();
        }
    }

    private static void InsertAnswer(
        SqliteConnection connection, SqliteTransaction? transaction, AiAnswer answer)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO ai_answers (id, provenance_id, project_id, question, answer, created_at,
                                    anchor_resource_id, anchor_text, anchor_offset)
            VALUES ($id, $provenanceId, $projectId, $question, $answer, $createdAt,
                    $anchorResourceId, $anchorText, $anchorOffset);
            """;
        command.Parameters.AddWithValue("$id", answer.Id.ToString());
        command.Parameters.AddWithValue("$provenanceId", answer.ProvenanceId.ToString());
        command.Parameters.AddWithValue("$projectId", answer.ProjectId.ToString());
        command.Parameters.AddWithValue("$question", answer.Question);
        command.Parameters.AddWithValue("$answer", answer.AnswerText);
        command.Parameters.AddWithValue("$createdAt", answer.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        var anchor = answer.Anchor;
        command.Parameters.AddWithValue(
            "$anchorResourceId", anchor is null ? DBNull.Value : anchor.ResourceId.ToString());
        command.Parameters.AddWithValue("$anchorText", anchor is null ? DBNull.Value : anchor.Text);
        command.Parameters.AddWithValue("$anchorOffset", anchor is null ? DBNull.Value : (long)anchor.Offset);
        command.ExecuteNonQuery();
    }

    private List<AiProvenance> Load(SqliteConnection connection, string whereClause, string key)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT p.id, p.operation, p.needs_review, p.created_at FROM ai_provenance p {whereClause};";
        command.Parameters.AddWithValue("$key", key);
        var records = new List<(AiProvenanceId Id, AiOperationKind Op, bool NeedsReview, DateTimeOffset Created)>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                records.Add((
                    AiProvenanceId.Parse(reader.GetString(0)),
                    (AiOperationKind)reader.GetInt64(1),
                    reader.GetInt64(2) == 1,
                    DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture)));
            }
        }

        var results = new List<AiProvenance>(records.Count);
        foreach (var record in records)
        {
            results.Add(AiProvenance.Rehydrate(
                record.Id, record.Op, ReadSources(connection, record.Id), record.NeedsReview, record.Created));
        }

        return results;
    }

    private static List<ResourceId> ReadSources(SqliteConnection connection, AiProvenanceId provenanceId)
    {
        using var sources = connection.CreateCommand();
        sources.CommandText =
            "SELECT resource_id FROM ai_provenance_sources WHERE provenance_id = $provenanceId;";
        sources.Parameters.AddWithValue("$provenanceId", provenanceId.ToString());
        var resourceIds = new List<ResourceId>();
        using var reader = sources.ExecuteReader();
        while (reader.Read())
        {
            resourceIds.Add(ResourceId.Parse(reader.GetString(0)));
        }

        return resourceIds;
    }

    private List<AiAnswer> LoadAnswers(string whereClause, string key)
    {
        using var connection = connectionFactory.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT {AnswerColumns} FROM ai_answers a {whereClause} ORDER BY created_at;";
        command.Parameters.AddWithValue("$key", key);
        using var reader = command.ExecuteReader();
        var answers = new List<AiAnswer>();
        while (reader.Read())
        {
            answers.Add(ReadAnswer(reader));
        }

        return answers;
    }

    /// <summary>Reads the <see cref="AnswerColumns"/> at the start of the current row.</summary>
    private static AiAnswer ReadAnswer(SqliteDataReader reader)
    {
        var anchor = reader.IsDBNull(6)
            ? null
            : new PassageAnchor(ResourceId.Parse(reader.GetString(6)), reader.GetString(7), reader.GetInt32(8));
        return new AiAnswer(
            Guid.Parse(reader.GetString(0)),
            AiProvenanceId.Parse(reader.GetString(1)),
            ProjectId.Parse(reader.GetString(2)),
            reader.GetString(3),
            reader.GetString(4),
            DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture),
            anchor);
    }
}
