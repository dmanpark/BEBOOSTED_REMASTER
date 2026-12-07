using System.Globalization;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Infrastructure.Projects;

/// <summary>project_files.link_kind: 'drive' or 'folder' for a linked File, null for an ordinary one.</summary>
internal static class LinkKindColumn
{
    internal static string? Write(LinkedSourceKind? kind) => kind switch
    {
        LinkedSourceKind.Drive => "drive",
        LinkedSourceKind.Folder => "folder",
        _ => null,
    };

    internal static LinkedSourceKind? Read(SqliteDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal)
            ? null
            : reader.GetString(ordinal) switch
            {
                "drive" => LinkedSourceKind.Drive,
                "folder" => LinkedSourceKind.Folder,
                var unknown => throw new InvalidOperationException($"Unknown link kind '{unknown}'."),
            };
}

internal static class DriveColumns
{
    internal static string? Iso(DateTimeOffset? value)
        => value?.ToString("O", CultureInfo.InvariantCulture);

    internal static DateTimeOffset? ReadTime(SqliteDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal)
            ? null
            : DateTimeOffset.Parse(reader.GetString(ordinal), CultureInfo.InvariantCulture);
}

public sealed class SqliteProjectRepository : IProjectRepository
{
    private readonly SqliteConnectionFactory? _connectionFactory;
    private readonly SqliteConnection? _sharedConnection;
    private readonly SqliteTransaction? _transaction;

    private const string Columns =
        "id, name, accent_color, folder_segment, created_at, modified_at, area_id, status, target_date";

    public SqliteProjectRepository(SqliteConnectionFactory connectionFactory)
        => _connectionFactory = connectionFactory;

    /// <summary>Binds every operation to one shared connection and transaction.</summary>
    internal SqliteProjectRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _sharedConnection = connection;
        _transaction = transaction;
    }

    private SqliteSession OpenSession() => _sharedConnection is not null
        ? new SqliteSession(_sharedConnection, _transaction, ownsConnection: false)
        : new SqliteSession(_connectionFactory!.Open(), null, ownsConnection: true);

    public void Add(Project project)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            $"""
            INSERT INTO projects ({Columns})
            VALUES ($id, $name, $accent, $folderSegment, $createdAt, $modifiedAt, $areaId, $status, $targetDate);
            """;
        Bind(command, project);
        command.ExecuteNonQuery();
    }

    public void Update(Project project)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            """
            UPDATE projects SET name = $name, accent_color = $accent, folder_segment = $folderSegment,
                modified_at = $modifiedAt, area_id = $areaId, status = $status, target_date = $targetDate
            WHERE id = $id;
            """;
        Bind(command, project);
        if (command.ExecuteNonQuery() == 0)
        {
            throw new DomainException("That project no longer exists.");
        }
    }

    public void Delete(ProjectId id)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = "DELETE FROM projects WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        command.ExecuteNonQuery();
    }

    public Project? GetById(ProjectId id)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            $"SELECT {Columns} FROM projects WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public IReadOnlyList<Project> GetAll()
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            $"SELECT {Columns} FROM projects ORDER BY created_at;";
        using var reader = command.ExecuteReader();
        var projects = new List<Project>();
        while (reader.Read())
        {
            projects.Add(Map(reader));
        }

        return projects;
    }

    private static void Bind(SqliteCommand command, Project project)
    {
        command.Parameters.AddWithValue("$id", project.Id.ToString());
        command.Parameters.AddWithValue("$name", project.Name);
        command.Parameters.AddWithValue("$accent", project.AccentColor);
        command.Parameters.AddWithValue("$folderSegment", project.FolderSegment);
        command.Parameters.AddWithValue("$createdAt", project.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$modifiedAt", project.ModifiedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$areaId", (object?)project.AreaId?.ToString() ?? DBNull.Value);
        command.Parameters.AddWithValue("$status", (int)project.Status);
        command.Parameters.AddWithValue(
            "$targetDate", (object?)project.TargetDate?.ToString("O", CultureInfo.InvariantCulture) ?? DBNull.Value);
    }

    private static Project Map(SqliteDataReader reader)
        => Project.Rehydrate(
            ProjectId.Parse(reader.GetString(0)),
            reader.GetString(1),
            reader.GetString(2),
            DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture),
            reader.GetString(3),
            reader.IsDBNull(6) ? null : AreaId.Parse(reader.GetString(6)),
            (ProjectStatus)reader.GetInt32(7),
            reader.IsDBNull(8) ? null : DateOnly.Parse(reader.GetString(8), CultureInfo.InvariantCulture));
}

public sealed class SqliteAreaRepository : IAreaRepository
{
    private const string Columns = "id, name, sort_order, created_at, modified_at";

    private readonly SqliteConnectionFactory? _connectionFactory;
    private readonly SqliteConnection? _sharedConnection;
    private readonly SqliteTransaction? _transaction;

    public SqliteAreaRepository(SqliteConnectionFactory connectionFactory)
        => _connectionFactory = connectionFactory;

    /// <summary>Binds every operation to one shared connection and transaction.</summary>
    internal SqliteAreaRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _sharedConnection = connection;
        _transaction = transaction;
    }

    private SqliteSession OpenSession() => _sharedConnection is not null
        ? new SqliteSession(_sharedConnection, _transaction, ownsConnection: false)
        : new SqliteSession(ConnectionFactory().Open(), null, ownsConnection: true);

    private SqliteConnectionFactory ConnectionFactory()
        => _connectionFactory ?? throw new InvalidOperationException("The area repository has no connection source.");

    public void Add(Area area)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            $"""
            INSERT INTO areas ({Columns})
            VALUES ($id, $name, $sortOrder, $createdAt, $modifiedAt);
            """;
        Bind(command, area);
        command.ExecuteNonQuery();
    }

    public void Update(Area area)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            """
            UPDATE areas SET name = $name, sort_order = $sortOrder, modified_at = $modifiedAt
            WHERE id = $id;
            """;
        Bind(command, area);
        if (command.ExecuteNonQuery() == 0)
        {
            throw new DomainException("That area no longer exists.");
        }
    }

    public void SaveOrder(IReadOnlyList<Area> areas)
    {
        // Inside a unit of work, the unit's transaction already holds these writes together.
        if (_sharedConnection is not null)
        {
            using var session = OpenSession();
            WriteOrder(areas, session.CreateCommand);
            return;
        }

        using var connection = ConnectionFactory().Open();
        using var transaction = connection.BeginTransaction();
        WriteOrder(areas, () =>
        {
            var command = connection.CreateCommand();
            command.Transaction = transaction;
            return command;
        });
        transaction.Commit();
    }

    private static void WriteOrder(IReadOnlyList<Area> areas, Func<SqliteCommand> createCommand)
    {
        foreach (var area in areas)
        {
            using var command = createCommand();
            command.CommandText =
                "UPDATE areas SET sort_order = $sortOrder, modified_at = $modifiedAt WHERE id = $id;";
            command.Parameters.AddWithValue("$id", area.Id.ToString());
            command.Parameters.AddWithValue("$sortOrder", area.SortOrder);
            command.Parameters.AddWithValue(
                "$modifiedAt", area.ModifiedAt.ToString("O", CultureInfo.InvariantCulture));
            if (command.ExecuteNonQuery() == 0)
            {
                throw new DomainException("That area no longer exists.");
            }
        }
    }

    public void Delete(AreaId id)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = "DELETE FROM areas WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        command.ExecuteNonQuery();
    }

    public Area? GetById(AreaId id)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM areas WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public IReadOnlyList<Area> GetAll()
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM areas ORDER BY sort_order, created_at;";
        using var reader = command.ExecuteReader();
        var areas = new List<Area>();
        while (reader.Read())
        {
            areas.Add(Map(reader));
        }

        return areas;
    }

    private static void Bind(SqliteCommand command, Area area)
    {
        command.Parameters.AddWithValue("$id", area.Id.ToString());
        command.Parameters.AddWithValue("$name", area.Name);
        command.Parameters.AddWithValue("$sortOrder", area.SortOrder);
        command.Parameters.AddWithValue("$createdAt", area.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$modifiedAt", area.ModifiedAt.ToString("O", CultureInfo.InvariantCulture));
    }

    private static Area Map(SqliteDataReader reader)
        => Area.Rehydrate(
            AreaId.Parse(reader.GetString(0)),
            reader.GetString(1),
            reader.GetInt32(2),
            DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture));
}

public sealed class SqliteProjectFileRepository : IProjectFileRepository
{
    private readonly SqliteConnectionFactory? _connectionFactory;
    private readonly SqliteConnection? _sharedConnection;
    private readonly SqliteTransaction? _transaction;

    private const string Columns = "id, project_id, title, description, folder_segment, created_at, modified_at, " +
        "drive_folder_id, drive_last_synced_at, drive_sync_problem, drive_problem_at, link_kind, folder_root";

    public SqliteProjectFileRepository(SqliteConnectionFactory connectionFactory)
        => _connectionFactory = connectionFactory;

    /// <summary>Binds every operation to one shared connection and transaction.</summary>
    internal SqliteProjectFileRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _sharedConnection = connection;
        _transaction = transaction;
    }

    private SqliteSession OpenSession() => _sharedConnection is not null
        ? new SqliteSession(_sharedConnection, _transaction, ownsConnection: false)
        : new SqliteSession(_connectionFactory!.Open(), null, ownsConnection: true);

    public void Add(ProjectFile file)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            $"""
            INSERT INTO project_files ({Columns})
            VALUES ($id, $projectId, $title, $description, $folderSegment, $createdAt, $modifiedAt,
                    $driveFolderId, $driveLastSyncedAt, $driveSyncProblem, $driveProblemAt, $linkKind, $folderRoot);
            """;
        Bind(command, file);
        command.ExecuteNonQuery();
    }

    public void Update(ProjectFile file)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            """
            UPDATE project_files SET project_id = $projectId, title = $title, description = $description,
                folder_segment = $folderSegment, modified_at = $modifiedAt,
                drive_folder_id = $driveFolderId, drive_last_synced_at = $driveLastSyncedAt,
                drive_sync_problem = $driveSyncProblem, drive_problem_at = $driveProblemAt,
                link_kind = $linkKind, folder_root = $folderRoot
            WHERE id = $id;
            """;
        Bind(command, file);
        if (command.ExecuteNonQuery() == 0)
        {
            throw new DomainException("That File no longer exists.");
        }
    }

    public void Delete(ProjectFileId id)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = "DELETE FROM project_files WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        command.ExecuteNonQuery();
    }

    public ProjectFile? GetById(ProjectFileId id)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM project_files WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public IReadOnlyList<ProjectFile> GetForProject(ProjectId projectId)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM project_files WHERE project_id = $projectId ORDER BY created_at;";
        command.Parameters.AddWithValue("$projectId", projectId.ToString());
        using var reader = command.ExecuteReader();
        var files = new List<ProjectFile>();
        while (reader.Read())
        {
            files.Add(Map(reader));
        }

        return files;
    }

    private static void Bind(SqliteCommand command, ProjectFile file)
    {
        command.Parameters.AddWithValue("$id", file.Id.ToString());
        command.Parameters.AddWithValue("$projectId", file.ProjectId.ToString());
        command.Parameters.AddWithValue("$title", file.Title);
        command.Parameters.AddWithValue("$description", (object?)file.Description ?? DBNull.Value);
        command.Parameters.AddWithValue("$folderSegment", file.FolderSegment);
        command.Parameters.AddWithValue("$createdAt", file.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$modifiedAt", file.ModifiedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$driveFolderId", (object?)file.Drive?.FolderId ?? DBNull.Value);
        // The status columns are named for Drive but describe the link, whichever kind it is.
        command.Parameters.AddWithValue("$driveLastSyncedAt", (object?)DriveColumns.Iso(file.Link?.LastSyncedAt) ?? DBNull.Value);
        command.Parameters.AddWithValue("$driveSyncProblem", (long)(file.Link?.Problem ?? DriveSyncProblem.None));
        command.Parameters.AddWithValue("$driveProblemAt", (object?)DriveColumns.Iso(file.Link?.ProblemAt) ?? DBNull.Value);
        command.Parameters.AddWithValue("$linkKind", (object?)LinkKindColumn.Write(file.LinkKind) ?? DBNull.Value);
        command.Parameters.AddWithValue("$folderRoot", (object?)file.Folder?.Root ?? DBNull.Value);
    }

    private static ProjectFile Map(SqliteDataReader reader)
    {
        // A build older than migration 0019 can still write here, leaving link_kind NULL on a
        // Drive row. Read it as Drive, as the migration did, or the next Update erases the link.
        var kind = LinkKindColumn.Read(reader, 11) ?? (reader.IsDBNull(7) ? null : LinkedSourceKind.Drive);
        return ProjectFile.Rehydrate(
            ProjectFileId.Parse(reader.GetString(0)),
            ProjectId.Parse(reader.GetString(1)),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture),
            reader.GetString(4),
            kind == LinkedSourceKind.Drive
                ? new DriveLink(
                    reader.GetString(7),
                    DriveColumns.ReadTime(reader, 8),
                    (DriveSyncProblem)reader.GetInt64(9),
                    DriveColumns.ReadTime(reader, 10))
                : null,
            kind == LinkedSourceKind.Folder
                ? new FolderLink(
                    reader.GetString(12),
                    DriveColumns.ReadTime(reader, 8),
                    (DriveSyncProblem)reader.GetInt64(9),
                    DriveColumns.ReadTime(reader, 10))
                : null);
    }
}

public sealed class SqliteResourceRepository : IResourceRepository
{
    private readonly SqliteConnectionFactory? _connectionFactory;
    private readonly SqliteConnection? _sharedConnection;
    private readonly SqliteTransaction? _transaction;

    // Written out again, by hand, in Update's parameter block and in SearchInProject's
    // explicit SELECT list. All three have to agree: a column added to one and missed in
    // another is a silent read/write mismatch, not a compile error.
    private const string Columns =
        "id, file_id, kind, title, url, content, original_file_name, stored_path, added_at, index_state, " +
        "modified_at, group_id, drive_file_id, drive_mime_type, drive_modified_time, drive_path, " +
        "folder_item_path, folder_modified_time, pinned_at, custom_title";

    public SqliteResourceRepository(SqliteConnectionFactory connectionFactory)
        => _connectionFactory = connectionFactory;

    /// <summary>Binds every operation to one shared connection and transaction.</summary>
    internal SqliteResourceRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _sharedConnection = connection;
        _transaction = transaction;
    }

    private SqliteSession OpenSession() => _sharedConnection is not null
        ? new SqliteSession(_sharedConnection, _transaction, ownsConnection: false)
        : new SqliteSession(_connectionFactory!.Open(), null, ownsConnection: true);

    public void Add(Resource resource)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            $"""
            INSERT INTO resources ({Columns})
            VALUES ($id, $fileId, $kind, $title, $url, $content, $originalFileName, $storedPath,
                    $addedAt, $indexState, $modifiedAt, $groupId,
                    $driveFileId, $driveMimeType, $driveModifiedTime, $drivePath,
                    $folderItemPath, $folderModifiedTime, $pinnedAt, $customTitle);
            """;
        Bind(command, resource);
        command.ExecuteNonQuery();
    }

    public void Update(Resource resource)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            """
            UPDATE resources SET
                file_id = $fileId, title = $title, url = $url, content = $content, stored_path = $storedPath,
                index_state = $indexState, modified_at = $modifiedAt, group_id = $groupId,
                drive_file_id = $driveFileId, drive_mime_type = $driveMimeType,
                drive_modified_time = $driveModifiedTime, drive_path = $drivePath,
                folder_item_path = $folderItemPath, folder_modified_time = $folderModifiedTime,
                pinned_at = $pinnedAt, custom_title = $customTitle
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", resource.Id.ToString());
        // A card moved between Files (ProjectService.MoveResources) changes its File here.
        command.Parameters.AddWithValue("$fileId", resource.FileId.ToString());
        command.Parameters.AddWithValue("$title", resource.Title);
        command.Parameters.AddWithValue("$url", (object?)resource.Url ?? DBNull.Value);
        command.Parameters.AddWithValue("$content", (object?)resource.Content ?? DBNull.Value);
        // The layout reconciler relocates stored bytes, so the path is no longer fixed.
        command.Parameters.AddWithValue("$storedPath", (object?)resource.StoredPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$indexState", (long)resource.IndexState);
        command.Parameters.AddWithValue("$modifiedAt", resource.ModifiedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$groupId", (object?)resource.GroupId?.ToString() ?? DBNull.Value);
        BindDrive(command, resource);
        BindCard(command, resource);
        // index_text stays out of this statement on purpose. Moving a resource between
        // groups is not a content change, so the text the indexer already extracted has
        // to survive the write — only SetIndexText may touch it.
        if (command.ExecuteNonQuery() == 0)
        {
            throw new DomainException("That resource no longer exists.");
        }
    }

    public void Delete(ResourceId id)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = "DELETE FROM resources WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        command.ExecuteNonQuery();
    }

    public Resource? GetById(ResourceId id)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM resources WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public IReadOnlyList<Resource> GetForFile(ProjectFileId fileId)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM resources WHERE file_id = $fileId ORDER BY added_at;";
        command.Parameters.AddWithValue("$fileId", fileId.ToString());
        using var reader = command.ExecuteReader();
        var resources = new List<Resource>();
        while (reader.Read())
        {
            resources.Add(Map(reader));
        }

        return resources;
    }

    public int CountForFile(ProjectFileId fileId)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM resources WHERE file_id = $fileId;";
        command.Parameters.AddWithValue("$fileId", fileId.ToString());
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void SetIndexText(ResourceId id, string text)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = "UPDATE resources SET index_text = $text WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        command.Parameters.AddWithValue("$text", text);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<Resource> SearchInProject(ProjectId projectId, string query)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            """
            SELECT r.id, r.file_id, r.kind, r.title, r.url, r.content, r.original_file_name,
                   r.stored_path, r.added_at, r.index_state, r.modified_at, r.group_id,
                   r.drive_file_id, r.drive_mime_type, r.drive_modified_time, r.drive_path,
                   r.folder_item_path, r.folder_modified_time, r.pinned_at, r.custom_title
            FROM resources r
            JOIN project_files f ON f.id = r.file_id
            WHERE f.project_id = $projectId
              AND (r.index_text LIKE $query COLLATE NOCASE OR r.title LIKE $query COLLATE NOCASE
                   OR r.custom_title LIKE $query COLLATE NOCASE)
            ORDER BY r.added_at;
            """;
        command.Parameters.AddWithValue("$projectId", projectId.ToString());
        command.Parameters.AddWithValue("$query", $"%{query}%");
        using var reader = command.ExecuteReader();
        var resources = new List<Resource>();
        while (reader.Read())
        {
            resources.Add(Map(reader));
        }

        return resources;
    }

    private static void Bind(SqliteCommand command, Resource resource)
    {
        command.Parameters.AddWithValue("$id", resource.Id.ToString());
        command.Parameters.AddWithValue("$fileId", resource.FileId.ToString());
        command.Parameters.AddWithValue("$kind", (long)resource.Kind);
        command.Parameters.AddWithValue("$title", resource.Title);
        command.Parameters.AddWithValue("$url", (object?)resource.Url ?? DBNull.Value);
        command.Parameters.AddWithValue("$content", (object?)resource.Content ?? DBNull.Value);
        command.Parameters.AddWithValue("$originalFileName", (object?)resource.OriginalFileName ?? DBNull.Value);
        command.Parameters.AddWithValue("$storedPath", (object?)resource.StoredPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$addedAt", resource.AddedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$indexState", (long)resource.IndexState);
        command.Parameters.AddWithValue("$modifiedAt", resource.ModifiedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$groupId", (object?)resource.GroupId?.ToString() ?? DBNull.Value);
        BindDrive(command, resource);
        BindCard(command, resource);
    }

    private static void BindCard(SqliteCommand command, Resource resource)
    {
        command.Parameters.AddWithValue(
            "$pinnedAt", (object?)resource.PinnedAt?.ToString("O", CultureInfo.InvariantCulture) ?? DBNull.Value);
        command.Parameters.AddWithValue("$customTitle", (object?)resource.CustomTitle ?? DBNull.Value);
    }

    private static void BindDrive(SqliteCommand command, Resource resource)
    {
        command.Parameters.AddWithValue("$driveFileId", (object?)resource.Drive?.FileId ?? DBNull.Value);
        command.Parameters.AddWithValue("$driveMimeType", (object?)resource.Drive?.MimeType ?? DBNull.Value);
        command.Parameters.AddWithValue("$driveModifiedTime", (object?)DriveColumns.Iso(resource.Drive?.ModifiedTime) ?? DBNull.Value);
        command.Parameters.AddWithValue("$drivePath", (object?)resource.Drive?.Path ?? DBNull.Value);
        command.Parameters.AddWithValue("$folderItemPath", (object?)resource.Folder?.RelativePath ?? DBNull.Value);
        command.Parameters.AddWithValue(
            "$folderModifiedTime", (object?)DriveColumns.Iso(resource.Folder?.ModifiedTime) ?? DBNull.Value);
    }

    private static Resource Map(SqliteDataReader reader)
        => Resource.Rehydrate(
            ResourceId.Parse(reader.GetString(0)),
            ProjectFileId.Parse(reader.GetString(1)),
            (ResourceKind)reader.GetInt64(2),
            reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            DateTimeOffset.Parse(reader.GetString(8), CultureInfo.InvariantCulture),
            (ResourceIndexState)reader.GetInt64(9),
            DateTimeOffset.Parse(reader.GetString(10), CultureInfo.InvariantCulture),
            reader.IsDBNull(11) ? null : ResourceGroupId.Parse(reader.GetString(11)),
            reader.IsDBNull(12)
                ? null
                : new DriveItem(
                    reader.GetString(12),
                    reader.GetString(13),
                    DriveColumns.ReadTime(reader, 14),
                    reader.IsDBNull(15) ? null : reader.GetString(15)),
            reader.IsDBNull(16)
                ? null
                : new FolderItem(
                    reader.GetString(16),
                    DateTimeOffset.Parse(reader.GetString(17), CultureInfo.InvariantCulture)),
            reader.IsDBNull(18) ? null : DateTimeOffset.Parse(reader.GetString(18), CultureInfo.InvariantCulture),
            reader.IsDBNull(19) ? null : reader.GetString(19));
}

/// <summary>
/// The one level of containers inside a File. Same factory/shared-connection shape as
/// every other project repository here, so a group write can join a project mutation's
/// transaction and roll back with it.
/// </summary>
public sealed class SqliteResourceGroupRepository : IResourceGroupRepository
{
    private readonly SqliteConnectionFactory? _connectionFactory;
    private readonly SqliteConnection? _sharedConnection;
    private readonly SqliteTransaction? _transaction;

    private const string Columns =
        "id, file_id, title, folder_segment, sort_order, created_at, modified_at, drive_folder_id, folder_item_path";

    public SqliteResourceGroupRepository(SqliteConnectionFactory connectionFactory)
        => _connectionFactory = connectionFactory;

    /// <summary>Binds every operation to one shared connection and transaction.</summary>
    internal SqliteResourceGroupRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _sharedConnection = connection;
        _transaction = transaction;
    }

    private SqliteSession OpenSession() => _sharedConnection is not null
        ? new SqliteSession(_sharedConnection, _transaction, ownsConnection: false)
        : new SqliteSession(_connectionFactory!.Open(), null, ownsConnection: true);

    public void Add(ResourceGroup group)
    {
        RequireReservedSegment(group);
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            $"""
            INSERT INTO resource_groups ({Columns})
            VALUES ($id, $fileId, $title, $folderSegment, $sortOrder, $createdAt, $modifiedAt, $driveFolderId,
                    $folderItemPath);
            """;
        Bind(command, group);
        command.ExecuteNonQuery();
    }

    public void Update(ResourceGroup group)
    {
        RequireReservedSegment(group);
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            """
            UPDATE resource_groups SET title = $title, folder_segment = $folderSegment,
                sort_order = $sortOrder, modified_at = $modifiedAt, drive_folder_id = $driveFolderId,
                folder_item_path = $folderItemPath
            WHERE id = $id;
            """;
        Bind(command, group);
        if (command.ExecuteNonQuery() == 0)
        {
            throw new DomainException("That group no longer exists.");
        }
    }

    /// <summary>
    /// Removes the group row only. resources.group_id is ON DELETE SET NULL, so the
    /// members survive and become loose in the File — deliberately not CASCADE, because
    /// that is what makes Ungroup a non-destructive action.
    /// </summary>
    public void Delete(ResourceGroupId id)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = "DELETE FROM resource_groups WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        command.ExecuteNonQuery();
    }

    public ResourceGroup? GetById(ResourceGroupId id)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM resource_groups WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    /// <summary>
    /// Ordered by sort_order, then creation, then id. The id tiebreak is what keeps the
    /// sequence stable when several groups are created inside the same clock tick.
    /// </summary>
    public IReadOnlyList<ResourceGroup> GetForFile(ProjectFileId fileId)
    {
        using var session = OpenSession();
        using var command = session.CreateCommand();
        command.CommandText =
            $"SELECT {Columns} FROM resource_groups WHERE file_id = $fileId ORDER BY sort_order, created_at, id;";
        command.Parameters.AddWithValue("$fileId", fileId.ToString());
        using var reader = command.ExecuteReader();
        var groups = new List<ResourceGroup>();
        while (reader.Read())
        {
            groups.Add(Map(reader));
        }

        return groups;
    }

    /// <summary>
    /// The empty segment is the in-memory "not yet reserved" state a freshly created
    /// group holds. Persisting it would leave a row naming a directory nothing ever
    /// claimed, which every later reconcile would then fight over.
    /// </summary>
    private static void RequireReservedSegment(ResourceGroup group)
    {
        if (string.IsNullOrWhiteSpace(group.FolderSegment))
        {
            throw new DomainException("A group needs a claimed folder segment.");
        }
    }

    private static void Bind(SqliteCommand command, ResourceGroup group)
    {
        command.Parameters.AddWithValue("$id", group.Id.ToString());
        command.Parameters.AddWithValue("$fileId", group.FileId.ToString());
        command.Parameters.AddWithValue("$title", group.Title);
        command.Parameters.AddWithValue("$folderSegment", group.FolderSegment);
        command.Parameters.AddWithValue("$sortOrder", (long)group.SortOrder);
        command.Parameters.AddWithValue("$createdAt", group.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$modifiedAt", group.ModifiedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$driveFolderId", (object?)group.DriveFolderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$folderItemPath", (object?)group.FolderItemPath ?? DBNull.Value);
    }

    private static ResourceGroup Map(SqliteDataReader reader)
        => ResourceGroup.Rehydrate(
            ResourceGroupId.Parse(reader.GetString(0)),
            ProjectFileId.Parse(reader.GetString(1)),
            reader.GetString(2),
            (int)reader.GetInt64(4),
            DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture),
            reader.GetString(3),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.IsDBNull(8) ? null : reader.GetString(8));
}
