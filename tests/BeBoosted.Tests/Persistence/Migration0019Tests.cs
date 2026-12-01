using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Persistence;

/// <summary>
/// Migration 0019 names the kind of a linked File and gives folder identity its own columns.
/// It is additive: the only existing value it writes is the new <c>link_kind</c> on Files that
/// already mirror a Drive folder. Seeded with raw SQL so the assertions describe the schema.
/// </summary>
public sealed class Migration0019Tests : IDisposable
{
    private const string ProjectId = "b1111111-2222-3333-4444-555555555555";
    private const string DriveFileId = "b2222222-3333-4444-5555-666666666666";
    private const string PlainFileId = "b3333333-4444-5555-6666-777777777777";
    private const string DriveGroupId = "b4444444-5555-6666-7777-888888888888";
    private const string DriveResourceId = "b5555555-6666-7777-8888-999999999999";
    private const string PlainResourceId = "b6666666-7777-8888-9999-aaaaaaaaaaaa";
    private const string Stamp = "2026-11-12T09:00:00.0000000-08:00";
    private const string Synced = "2026-11-12T08:00:00.0000000-08:00";

    private readonly TempDatabase _database = new();
    private readonly MigrationRunner _runner;

    public Migration0019Tests()
        => _runner = new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance);

    [Fact]
    public void Migration19_MarksDriveFilesAndAddsEmptyFolderColumns_AndChangesNothingElse()
    {
        _runner.Apply(EmbeddedMigrations.Load().Where(migration => migration.Version <= 18).ToList());
        Execute(SeedWorld());
        var driveFileBefore = Row("project_files", DriveFileId);
        var plainFileBefore = Row("project_files", PlainFileId);
        var groupBefore = Row("resource_groups", DriveGroupId);
        var driveResourceBefore = Row("resources", DriveResourceId);
        var plainResourceBefore = Row("resources", PlainResourceId);

        _runner.Apply(EmbeddedMigrations.Load().Where(migration => migration.Version <= 19).ToList());

        Assert.Equal(1L, Scalar<long>("SELECT COUNT(*) FROM schema_migrations WHERE version = 19;"));
        Assert.Equal(["link_kind", "folder_root"], Columns("project_files")[^2..]);
        Assert.Equal(["folder_item_path", "folder_modified_time"], Columns("resources")[^2..]);
        Assert.Equal(["folder_item_path"], Columns("resource_groups")[^1..]);
        Assert.Equal(driveFileBefore.Length + 2, Columns("project_files").Count);
        Assert.Equal(driveResourceBefore.Length + 2, Columns("resources").Count);
        Assert.Equal(groupBefore.Length + 1, Columns("resource_groups").Count);

        var driveFile = Row("project_files", DriveFileId);
        Assert.Equal(driveFileBefore, driveFile[..driveFileBefore.Length]);
        Assert.Equal(["drive", null], driveFile[driveFileBefore.Length..]);
        var plainFile = Row("project_files", PlainFileId);
        Assert.Equal(plainFileBefore, plainFile[..plainFileBefore.Length]);
        Assert.Equal([null, null], plainFile[plainFileBefore.Length..]);

        var driveResource = Row("resources", DriveResourceId);
        Assert.Equal(driveResourceBefore, driveResource[..driveResourceBefore.Length]);
        Assert.Equal([null, null], driveResource[driveResourceBefore.Length..]);
        var plainResource = Row("resources", PlainResourceId);
        Assert.Equal(plainResourceBefore, plainResource[..plainResourceBefore.Length]);
        Assert.Equal([null, null], plainResource[plainResourceBefore.Length..]);
        var group = Row("resource_groups", DriveGroupId);
        Assert.Equal(groupBefore, group[..groupBefore.Length]);
        Assert.Equal([null], group[groupBefore.Length..]);

        Assert.Equal(1L, Index("ix_resources_folder_item", "resources"));
        Assert.Equal(1L, Index("ix_groups_folder_item", "resource_groups"));
    }

    [Fact]
    public void Migration19_DriveRowsStillReadBackAsDrive()
    {
        _runner.Apply(EmbeddedMigrations.Load().Where(migration => migration.Version <= 18).ToList());
        Execute(SeedWorld());

        _runner.Apply(EmbeddedMigrations.Load());

        var files = new SqliteProjectFileRepository(_database.Factory);
        var driveFile = files.GetById(ProjectFileId.Parse(DriveFileId))!;
        Assert.Equal(LinkedSourceKind.Drive, driveFile.LinkKind);
        Assert.Equal("folder-1", driveFile.Drive!.FolderId);
        Assert.Equal(DriveSyncProblem.NoAccess, driveFile.Drive.Problem);
        Assert.Null(driveFile.Folder);
        Assert.Null(files.GetById(ProjectFileId.Parse(PlainFileId))!.LinkKind);
        var driveResource = new SqliteResourceRepository(_database.Factory).GetById(ResourceId.Parse(DriveResourceId))!;
        Assert.Equal("drive-1", driveResource.Drive!.FileId);
        Assert.Null(driveResource.Folder);
        var group = new SqliteResourceGroupRepository(_database.Factory).GetById(ResourceGroupId.Parse(DriveGroupId))!;
        Assert.Equal("sub-1", group.DriveFolderId);
        Assert.Null(group.FolderItemPath);
    }

    [Fact]
    public void TwoResourcesInOneFile_WithTheSameFolderPath_AreRejected()
    {
        MigratedWorld();
        InsertFolderResource("b7000000-0000-0000-0000-000000000001", PlainFileId, "Week 1/notes.md");

        var rejected = Assert.Throws<SqliteException>(
            () => InsertFolderResource("b7000000-0000-0000-0000-000000000002", PlainFileId, "Week 1/notes.md"));

        AssertFolderPathConflict(rejected);
    }

    [Fact]
    public void TheSameFolderPathInTwoFiles_IsAllowedForResources()
    {
        MigratedWorld();

        InsertFolderResource("b7000000-0000-0000-0000-000000000001", PlainFileId, "Week 1/notes.md");
        InsertFolderResource("b7000000-0000-0000-0000-000000000002", DriveFileId, "Week 1/notes.md");

        Assert.Equal(2L, Scalar<long>("SELECT COUNT(*) FROM resources WHERE folder_item_path = 'Week 1/notes.md';"));
    }

    [Fact]
    public void TwoGroupsInOneFile_WithTheSameFolderPath_AreRejected()
    {
        MigratedWorld();
        InsertFolderGroup("b8000000-0000-0000-0000-000000000001", PlainFileId, "Week 1", "Week 1");

        var rejected = Assert.Throws<SqliteException>(
            () => InsertFolderGroup("b8000000-0000-0000-0000-000000000002", PlainFileId, "Week 1", "Week 1 (2)"));

        AssertFolderPathConflict(rejected);
    }

    [Fact]
    public void TheSameFolderPathInTwoFiles_IsAllowedForGroups()
    {
        MigratedWorld();

        InsertFolderGroup("b8000000-0000-0000-0000-000000000001", PlainFileId, "Week 1", "Week 1");
        InsertFolderGroup("b8000000-0000-0000-0000-000000000002", DriveFileId, "Week 1", "Week 1");

        Assert.Equal(2L, Scalar<long>("SELECT COUNT(*) FROM resource_groups WHERE folder_item_path = 'Week 1';"));
    }

    private void MigratedWorld()
    {
        _runner.Apply(EmbeddedMigrations.Load());
        Execute(SeedWorld());
    }

    private static string SeedWorld()
        => $"""
            INSERT INTO projects (id, name, accent_color, folder_segment, created_at, modified_at)
            VALUES ('{ProjectId}', 'Biology', '#3366FF', 'Biology', '{Stamp}', '{Stamp}');
            INSERT INTO project_files (id, project_id, title, folder_segment, created_at, modified_at,
                                       drive_folder_id, drive_last_synced_at, drive_sync_problem, drive_problem_at)
            VALUES ('{DriveFileId}', '{ProjectId}', 'Drive', 'Drive', '{Stamp}', '{Stamp}',
                    'folder-1', '{Synced}', 4, '{Stamp}');
            INSERT INTO project_files (id, project_id, title, description, folder_segment, created_at, modified_at)
            VALUES ('{PlainFileId}', '{ProjectId}', 'Plain', 'Ordinary', 'Plain', '{Stamp}', '{Stamp}');
            INSERT INTO resource_groups (id, file_id, title, folder_segment, sort_order, created_at, modified_at,
                                         drive_folder_id)
            VALUES ('{DriveGroupId}', '{DriveFileId}', 'Sub', 'Sub', 0, '{Stamp}', '{Stamp}', 'sub-1');
            INSERT INTO resources (id, file_id, kind, title, url, added_at, index_state, modified_at, group_id,
                                   drive_file_id, drive_mime_type, drive_modified_time, drive_path)
            VALUES ('{DriveResourceId}', '{DriveFileId}', 1, 'Doc', 'https://drive.google.com/d', '{Stamp}', 1,
                    '{Stamp}', '{DriveGroupId}', 'drive-1', 'application/pdf', '{Synced}', 'Sub');
            INSERT INTO resources (id, file_id, kind, title, content, added_at, index_state, modified_at)
            VALUES ('{PlainResourceId}', '{PlainFileId}', 2, 'Note', 'Cells.', '{Stamp}', 0, '{Stamp}');
            """;

    private void InsertFolderResource(string id, string fileId, string path)
        => Execute(
            $"""
            INSERT INTO resources (id, file_id, kind, title, url, added_at, index_state, modified_at,
                                   folder_item_path, folder_modified_time)
            VALUES ('{id}', '{fileId}', 1, 'notes', 'C:\Courses\notes.md', '{Stamp}', 0, '{Stamp}',
                    '{path}', '{Stamp}');
            """);

    private void InsertFolderGroup(string id, string fileId, string path, string segment)
        => Execute(
            $"""
            INSERT INTO resource_groups (id, file_id, title, folder_segment, sort_order, created_at, modified_at,
                                         folder_item_path)
            VALUES ('{id}', '{fileId}', 'Week 1', '{segment}', 0, '{Stamp}', '{Stamp}', '{path}');
            """);

    /// <summary>A constraint failure (SQLite code 19) on the folder-path index, not on anything else.</summary>
    private static void AssertFolderPathConflict(SqliteException rejected)
    {
        Assert.Equal(19, rejected.SqliteErrorCode);
        Assert.Contains("folder_item_path", rejected.Message, StringComparison.Ordinal);
    }

    private long Index(string name, string table)
        => Scalar<long>(
            $"SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = '{name}' AND tbl_name = '{table}';");

    private object?[] Row(string table, string id)
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT * FROM {table} WHERE id = '{id}';";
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
