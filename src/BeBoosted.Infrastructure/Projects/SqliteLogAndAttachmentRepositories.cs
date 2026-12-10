using System.Globalization;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Infrastructure.Projects;

public sealed class SqliteLogEntryRepository : ILogEntryRepository
{
    private const string Columns = "id, section_id, logged_on, title, result, note, created_at, modified_at";

    private readonly SqliteConnectionFactory _connectionFactory;

    public SqliteLogEntryRepository(SqliteConnectionFactory connectionFactory)
        => _connectionFactory = connectionFactory;

    public void Add(LogEntry entry)
    {
        using var session = new SqliteSession(_connectionFactory.Open(), null, ownsConnection: true);
        using var command = session.CreateCommand();
        command.CommandText =
            $"""
            INSERT INTO log_entries ({Columns})
            VALUES ($id, $sectionId, $loggedOn, $title, $result, $note, $createdAt, $modifiedAt);
            """;
        Bind(command, entry);
        command.ExecuteNonQuery();
    }

    public void Update(LogEntry entry)
    {
        using var session = new SqliteSession(_connectionFactory.Open(), null, ownsConnection: true);
        using var command = session.CreateCommand();
        command.CommandText =
            """
            UPDATE log_entries SET logged_on = $loggedOn, title = $title, result = $result, note = $note,
                modified_at = $modifiedAt
            WHERE id = $id;
            """;
        Bind(command, entry);
        if (command.ExecuteNonQuery() == 0)
        {
            throw new DomainException("That entry no longer exists.");
        }
    }

    public void Delete(LogEntryId id)
    {
        using var session = new SqliteSession(_connectionFactory.Open(), null, ownsConnection: true);
        using var command = session.CreateCommand();
        command.CommandText = "DELETE FROM log_entries WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        command.ExecuteNonQuery();
    }

    public LogEntry? GetById(LogEntryId id)
    {
        using var session = new SqliteSession(_connectionFactory.Open(), null, ownsConnection: true);
        using var command = session.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM log_entries WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public IReadOnlyList<LogEntry> GetForSection(ProjectSectionId sectionId)
    {
        using var session = new SqliteSession(_connectionFactory.Open(), null, ownsConnection: true);
        using var command = session.CreateCommand();
        command.CommandText =
            $"SELECT {Columns} FROM log_entries WHERE section_id = $sectionId ORDER BY logged_on DESC, created_at DESC;";
        command.Parameters.AddWithValue("$sectionId", sectionId.ToString());
        using var reader = command.ExecuteReader();
        var entries = new List<LogEntry>();
        while (reader.Read())
        {
            entries.Add(Map(reader));
        }

        return entries;
    }

    private static void Bind(SqliteCommand command, LogEntry entry)
    {
        command.Parameters.AddWithValue("$id", entry.Id.ToString());
        command.Parameters.AddWithValue("$sectionId", entry.SectionId.ToString());
        command.Parameters.AddWithValue("$loggedOn", entry.LoggedOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$title", entry.Title);
        command.Parameters.AddWithValue("$result", entry.Result is { } result ? (object)result : DBNull.Value);
        command.Parameters.AddWithValue("$note", (object?)entry.Note ?? DBNull.Value);
        command.Parameters.AddWithValue("$createdAt", entry.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$modifiedAt", entry.ModifiedAt.ToString("O", CultureInfo.InvariantCulture));
    }

    private static LogEntry Map(SqliteDataReader reader)
        => LogEntry.Rehydrate(
            LogEntryId.Parse(reader.GetString(0)),
            ProjectSectionId.Parse(reader.GetString(1)),
            DateOnly.ParseExact(reader.GetString(2), "yyyy-MM-dd", CultureInfo.InvariantCulture),
            reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetDouble(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture));
}

public sealed class SqliteItemAttachmentRepository : IItemAttachmentRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public SqliteItemAttachmentRepository(SqliteConnectionFactory connectionFactory)
        => _connectionFactory = connectionFactory;

    public void Add(ItemAttachment attachment)
    {
        using var session = new SqliteSession(_connectionFactory.Open(), null, ownsConnection: true);
        using var command = session.CreateCommand();
        command.CommandText =
            """
            INSERT INTO item_attachments (item_id, resource_id, sort_order)
            VALUES ($itemId, $resourceId, $sortOrder);
            """;
        command.Parameters.AddWithValue("$itemId", attachment.ItemId.ToString());
        command.Parameters.AddWithValue("$resourceId", attachment.ResourceId.ToString());
        command.Parameters.AddWithValue("$sortOrder", attachment.SortOrder);
        command.ExecuteNonQuery();
    }

    public void Remove(SectionItemId itemId, ResourceId resourceId)
    {
        using var session = new SqliteSession(_connectionFactory.Open(), null, ownsConnection: true);
        using var command = session.CreateCommand();
        command.CommandText = "DELETE FROM item_attachments WHERE item_id = $itemId AND resource_id = $resourceId;";
        command.Parameters.AddWithValue("$itemId", itemId.ToString());
        command.Parameters.AddWithValue("$resourceId", resourceId.ToString());
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<ItemAttachment> GetForItem(SectionItemId itemId)
    {
        using var session = new SqliteSession(_connectionFactory.Open(), null, ownsConnection: true);
        using var command = session.CreateCommand();
        command.CommandText =
            """
            SELECT item_id, resource_id, sort_order FROM item_attachments
            WHERE item_id = $itemId ORDER BY sort_order, resource_id;
            """;
        command.Parameters.AddWithValue("$itemId", itemId.ToString());
        using var reader = command.ExecuteReader();
        var attachments = new List<ItemAttachment>();
        while (reader.Read())
        {
            attachments.Add(new ItemAttachment(
                SectionItemId.Parse(reader.GetString(0)),
                ResourceId.Parse(reader.GetString(1)),
                reader.GetInt32(2)));
        }

        return attachments;
    }
}
