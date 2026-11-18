using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Persistence;

/// <summary>
/// Upgrade coverage for 0014_drive_linked_files: rows written before the migration read
/// back as ordinary (non-Drive) rows, and the partial unique index on resources behaves.
/// Seeded with raw SQL so the assertions describe the on-disk schema.
/// </summary>
public sealed class DriveLinkedFilesMigrationTests : IDisposable
{
    private const string ProjectIdText = "41111111-2222-3333-4444-555555555555";
    private const string FileIdText = "4aaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
    private const string File2IdText = "4aaaaaaa-bbbb-cccc-dddd-ffffffffffff";
    private const string GroupIdText = "47777777-8888-7777-6666-555555555555";
    private const string DocIdText = "49999999-8888-7777-6666-555555555555";
    private const string LinkIdText = "48888888-8888-7777-6666-555555555555";
    private const string Stamp = "2026-08-01T09:00:00.0000000-07:00";

    private readonly TempDatabase _database = new();
    private readonly MigrationRunner _runner;

    public DriveLinkedFilesMigrationTests()
        => _runner = new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance);

    private void Exec(string sql)
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private void BuildPre0014Database()
    {
        _runner.Apply(EmbeddedMigrations.Load().Where(m => m.Version <= 13).ToList());
        Exec(
            $"""
            INSERT INTO projects (id, name, accent_color, folder_segment, created_at, modified_at)
            VALUES ('{ProjectIdText}', 'CAPPs', '#5A6B7F', 'CAPPs', '{Stamp}', '{Stamp}');
            INSERT INTO project_files (id, project_id, title, description, folder_segment, created_at, modified_at)
            VALUES ('{FileIdText}', '{ProjectIdText}', 'Transcripts', NULL, 'Transcripts', '{Stamp}', '{Stamp}'),
                   ('{File2IdText}', '{ProjectIdText}', 'Other', NULL, 'Other', '{Stamp}', '{Stamp}');
            INSERT INTO resource_groups (id, file_id, title, folder_segment, sort_order, created_at, modified_at)
            VALUES ('{GroupIdText}', '{FileIdText}', 'Notes', 'Notes', 0, '{Stamp}', '{Stamp}');
            INSERT INTO resources (id, file_id, kind, title, url, content, original_file_name,
                                   stored_path, added_at, index_state, index_text, modified_at)
            VALUES ('{DocIdText}', '{FileIdText}', 0, 'Transcript', NULL, NULL, 'Transcript.pdf',
                    'CAPPs\Transcripts\Transcript.pdf', '{Stamp}', 1, 'text', '{Stamp}'),
                   ('{LinkIdText}', '{FileIdText}', 1, 'Site', 'https://example.com', NULL, NULL,
                    NULL, '{Stamp}', 1, NULL, '{Stamp}');
            """);
    }

    private void ApplyAll() => _runner.Apply(EmbeddedMigrations.Load());

    private void InsertDriveResource(string id, string fileId, string driveFileId)
        => Exec(
            $"""
            INSERT INTO resources (id, file_id, kind, title, url, added_at, index_state, modified_at,
                                   drive_file_id, drive_mime_type)
            VALUES ('{id}', '{fileId}', 1, 'D', 'https://drive.google.com/x', '{Stamp}', 0, '{Stamp}',
                    '{driveFileId}', 'text/plain');
            """);

    [Fact]
    public void Migration14_ExistingRowsReadBackUnchanged()
    {
        BuildPre0014Database();

        ApplyAll();

        var files = new SqliteProjectFileRepository(_database.Factory).GetForProject(ProjectId.Parse(ProjectIdText));
        Assert.Equal(2, files.Count);
        Assert.All(files, f => Assert.Null(f.Drive));
        var group = Assert.Single(new SqliteResourceGroupRepository(_database.Factory)
            .GetForFile(ProjectFileId.Parse(FileIdText)));
        Assert.Null(group.DriveFolderId);
        var resources = new SqliteResourceRepository(_database.Factory).GetForFile(ProjectFileId.Parse(FileIdText));
        Assert.Equal(2, resources.Count);
        Assert.All(resources, r => Assert.Null(r.Drive));
    }

    [Fact]
    public void Migration14_DuplicateDriveItemInOneFile_IsRejected()
    {
        BuildPre0014Database();
        ApplyAll();
        InsertDriveResource("49999999-0000-0000-0000-000000000001", FileIdText, "drive-1");

        Assert.Throws<SqliteException>(
            () => InsertDriveResource("49999999-0000-0000-0000-000000000002", FileIdText, "drive-1"));
    }

    [Fact]
    public void Migration14_SameDriveItemInTwoFiles_IsAllowed()
    {
        BuildPre0014Database();
        ApplyAll();

        InsertDriveResource("49999999-0000-0000-0000-000000000001", FileIdText, "drive-1");
        InsertDriveResource("49999999-0000-0000-0000-000000000002", File2IdText, "drive-1");
    }

    public void Dispose() => _database.Dispose();
}
