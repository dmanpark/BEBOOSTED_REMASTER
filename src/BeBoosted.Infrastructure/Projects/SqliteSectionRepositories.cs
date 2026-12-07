using System.Globalization;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Infrastructure.Projects;

public sealed class SqliteProjectSectionRepository : IProjectSectionRepository
{
    private const string Columns =
        "id, project_id, kind, title, number_label, sort_order, note_resource_id, result_unit, higher_is_better, created_at, modified_at";

    private readonly SqliteConnectionFactory? _connectionFactory;
    private readonly SqliteConnection? _sharedConnection;
    private readonly SqliteTransaction? _transaction;

    public SqliteProjectSectionRepository(SqliteConnectionFactory connectionFactory)
        => _connectionFactory = connectionFactory;

    /// <summary>Binds every operation to one shared connection and transaction (a project mutation's unit).</summary>
    internal SqliteProjectSectionRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _sharedConnection = connection;
        _transaction = transaction;
    }

    private SqliteSession OpenSession() => _sharedConnection is not null
        ? new SqliteSession(_sharedConnection, _transaction, ownsConnection: false)
        : new SqliteSession(
            (_connectionFactory ?? throw new InvalidOperationException("The section repository has no connection source.")).Open(),
            null,
            ownsConnection: true);

    public void Add(ProjectSection section)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            $"""
            INSERT INTO project_sections ({Columns})
            VALUES ($id, $projectId, $kind, $title, $numberLabel, $sortOrder, $noteResourceId, $resultUnit, $higherIsBetter, $createdAt, $modifiedAt);
            """;
        Bind(command, section);
        command.ExecuteNonQuery();
    }

    public void Update(ProjectSection section)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            """
            UPDATE project_sections SET title = $title, number_label = $numberLabel,
                sort_order = $sortOrder, note_resource_id = $noteResourceId, result_unit = $resultUnit,
                higher_is_better = $higherIsBetter, modified_at = $modifiedAt
            WHERE id = $id;
            """;
        Bind(command, section);
        if (command.ExecuteNonQuery() == 0)
        {
            throw new DomainException("That section no longer exists.");
        }
    }

    public void SaveOrder(IReadOnlyList<ProjectSection> sections)
        // A reorder is its own transaction (SectionOrder's); no project unit reorders sections.
        => SectionOrder.Write(
            _connectionFactory
                ?? throw new InvalidOperationException("Sections are not reordered inside a project mutation."),
            "project_sections", "That section no longer exists.",
            sections.Select(s => (s.Id.ToString(), s.SortOrder, s.ModifiedAt)));

    public void Delete(ProjectSectionId id)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = "DELETE FROM project_sections WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        command.ExecuteNonQuery();
    }

    public ProjectSection? GetById(ProjectSectionId id)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM project_sections WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public IReadOnlyList<ProjectSection> GetForProject(ProjectId projectId)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            $"SELECT {Columns} FROM project_sections WHERE project_id = $projectId ORDER BY sort_order, created_at;";
        command.Parameters.AddWithValue("$projectId", projectId.ToString());
        using var reader = command.ExecuteReader();
        var sections = new List<ProjectSection>();
        while (reader.Read())
        {
            sections.Add(Map(reader));
        }

        return sections;
    }

    public int DetachCards(ProjectId projectId, IReadOnlyCollection<ResourceId> resourceIds)
    {
        if (resourceIds.Count == 0)
        {
            return 0;
        }

        using var session = OpenSession();
        var names = resourceIds.Select((_, index) => $"$r{index}").ToList();
        var inProject =
            """
            item_id IN (SELECT i.id FROM section_items i
                JOIN project_sections s ON s.id = i.section_id WHERE s.project_id = $projectId)
            """;
        void BindAll(SqliteCommand command)
        {
            command.Parameters.AddWithValue("$projectId", projectId.ToString());
            foreach (var (name, id) in names.Zip(resourceIds))
            {
                command.Parameters.AddWithValue(name, id.ToString());
            }
        }

        int detached;
        using (var count = session.CreateCommand())
        {
            count.CommandText =
                $"SELECT COUNT(DISTINCT resource_id) FROM item_attachments WHERE resource_id IN ({string.Join(", ", names)}) AND {inProject};";
            BindAll(count);
            detached = Convert.ToInt32(count.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        using var delete = session.CreateCommand();
        delete.CommandText =
            $"DELETE FROM item_attachments WHERE resource_id IN ({string.Join(", ", names)}) AND {inProject};";
        BindAll(delete);
        delete.ExecuteNonQuery();
        return detached;
    }

    private static void Bind(SqliteCommand command, ProjectSection section)
    {
        command.Parameters.AddWithValue("$id", section.Id.ToString());
        command.Parameters.AddWithValue("$projectId", section.ProjectId.ToString());
        command.Parameters.AddWithValue("$kind", (int)section.Kind);
        command.Parameters.AddWithValue("$title", section.Title);
        command.Parameters.AddWithValue("$numberLabel", (object?)section.NumberLabel ?? DBNull.Value);
        command.Parameters.AddWithValue("$sortOrder", section.SortOrder);
        command.Parameters.AddWithValue(
            "$noteResourceId", section.NoteResourceId is { } note ? note.ToString() : DBNull.Value);
        command.Parameters.AddWithValue("$resultUnit", (object?)section.ResultUnit ?? DBNull.Value);
        command.Parameters.AddWithValue("$higherIsBetter", section.HigherIsBetter ? 1 : 0);
        command.Parameters.AddWithValue("$createdAt", section.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$modifiedAt", section.ModifiedAt.ToString("O", CultureInfo.InvariantCulture));
    }

    private static ProjectSection Map(SqliteDataReader reader)
        => ProjectSection.Rehydrate(
            ProjectSectionId.Parse(reader.GetString(0)),
            ProjectId.Parse(reader.GetString(1)),
            (SectionKind)reader.GetInt32(2),
            reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.GetInt32(5),
            reader.IsDBNull(6) ? null : ResourceId.Parse(reader.GetString(6)),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.GetInt32(8) != 0,
            DateTimeOffset.Parse(reader.GetString(9), CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(reader.GetString(10), CultureInfo.InvariantCulture));
}

public sealed class SqliteSectionItemRepository : ISectionItemRepository
{
    private const string Columns =
        "id, section_id, title, status, number, spec, sort_order, done_at, created_at, modified_at";

    private readonly SqliteConnectionFactory _connectionFactory;

    public SqliteSectionItemRepository(SqliteConnectionFactory connectionFactory)
        => _connectionFactory = connectionFactory;

    public void Add(SectionItem item)
    {
        using var session = new SqliteSession(_connectionFactory.Open(), null, ownsConnection: true);
        using var command = session.CreateCommand();
        command.CommandText =
            $"""
            INSERT INTO section_items ({Columns})
            VALUES ($id, $sectionId, $title, $status, $number, $spec, $sortOrder, $doneAt, $createdAt, $modifiedAt);
            """;
        Bind(command, item);
        command.ExecuteNonQuery();
    }

    public void Update(SectionItem item)
    {
        using var session = new SqliteSession(_connectionFactory.Open(), null, ownsConnection: true);
        using var command = session.CreateCommand();
        command.CommandText =
            """
            UPDATE section_items SET title = $title, status = $status, number = $number, spec = $spec,
                sort_order = $sortOrder, done_at = $doneAt, modified_at = $modifiedAt
            WHERE id = $id;
            """;
        Bind(command, item);
        if (command.ExecuteNonQuery() == 0)
        {
            throw new DomainException("That item no longer exists.");
        }
    }

    public void SaveOrder(IReadOnlyList<SectionItem> items)
        => SectionOrder.Write(
            _connectionFactory, "section_items", "That item no longer exists.",
            items.Select(i => (i.Id.ToString(), i.SortOrder, i.ModifiedAt)));

    public void Delete(SectionItemId id)
    {
        using var session = new SqliteSession(_connectionFactory.Open(), null, ownsConnection: true);
        using var command = session.CreateCommand();
        command.CommandText = "DELETE FROM section_items WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        command.ExecuteNonQuery();
    }

    public SectionItem? GetById(SectionItemId id)
    {
        using var session = new SqliteSession(_connectionFactory.Open(), null, ownsConnection: true);
        using var command = session.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM section_items WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public IReadOnlyList<SectionItem> GetForSection(ProjectSectionId sectionId)
    {
        using var session = new SqliteSession(_connectionFactory.Open(), null, ownsConnection: true);
        using var command = session.CreateCommand();
        command.CommandText =
            $"SELECT {Columns} FROM section_items WHERE section_id = $sectionId ORDER BY sort_order, created_at;";
        command.Parameters.AddWithValue("$sectionId", sectionId.ToString());
        using var reader = command.ExecuteReader();
        var items = new List<SectionItem>();
        while (reader.Read())
        {
            items.Add(Map(reader));
        }

        return items;
    }

    private static void Bind(SqliteCommand command, SectionItem item)
    {
        command.Parameters.AddWithValue("$id", item.Id.ToString());
        command.Parameters.AddWithValue("$sectionId", item.SectionId.ToString());
        command.Parameters.AddWithValue("$title", item.Title);
        command.Parameters.AddWithValue("$status", (int)item.Status);
        command.Parameters.AddWithValue("$number", item.Number is { } number ? (object)number : DBNull.Value);
        command.Parameters.AddWithValue("$spec", (object?)item.Spec ?? DBNull.Value);
        command.Parameters.AddWithValue("$sortOrder", item.SortOrder);
        command.Parameters.AddWithValue(
            "$doneAt",
            item.DoneAt is { } doneAt ? doneAt.ToString("O", CultureInfo.InvariantCulture) : DBNull.Value);
        command.Parameters.AddWithValue("$createdAt", item.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$modifiedAt", item.ModifiedAt.ToString("O", CultureInfo.InvariantCulture));
    }

    private static SectionItem Map(SqliteDataReader reader)
        => SectionItem.Rehydrate(
            SectionItemId.Parse(reader.GetString(0)),
            ProjectSectionId.Parse(reader.GetString(1)),
            reader.GetString(2),
            (ItemStatus)reader.GetInt32(3),
            reader.IsDBNull(4) ? null : reader.GetDouble(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.GetInt32(6),
            reader.IsDBNull(7) ? null : DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(reader.GetString(8), CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(reader.GetString(9), CultureInfo.InvariantCulture));
}

/// <summary>
/// Writes rows' sort order and modified time in one transaction: every row, or, when one no
/// longer exists, none.
/// </summary>
internal static class SectionOrder
{
    public static void Write(
        SqliteConnectionFactory connectionFactory,
        string table,
        string missing,
        IEnumerable<(string Id, int SortOrder, DateTimeOffset ModifiedAt)> rows)
    {
        using var connection = connectionFactory.Open();
        using var transaction = connection.BeginTransaction();
        foreach (var (id, sortOrder, modifiedAt) in rows)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                $"UPDATE {table} SET sort_order = $sortOrder, modified_at = $modifiedAt WHERE id = $id;";
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$sortOrder", sortOrder);
            command.Parameters.AddWithValue("$modifiedAt", modifiedAt.ToString("O", CultureInfo.InvariantCulture));
            if (command.ExecuteNonQuery() == 0)
            {
                throw new DomainException(missing);
            }
        }

        transaction.Commit();
    }
}
