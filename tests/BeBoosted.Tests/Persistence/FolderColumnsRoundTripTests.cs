using System.Globalization;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Persistence;

/// <summary>
/// The link kind and the folder columns survive a write and a read through the real
/// repositories, and a Drive File still round-trips exactly as before.
/// </summary>
public sealed class FolderColumnsRoundTripTests : IDisposable
{
    private readonly ResourceGroupFixture _f = new();

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "Courses", "Biology");

    private ProjectFile AddFolderFile()
    {
        var file = ProjectFile.CreateFolderLinked(_f.Project.Id, "Biology", Root, _f.Now);
        file.RelocateTo("Biology", _f.Now);
        _f.Files.Add(file);
        return file;
    }

    [Fact]
    public void FolderFile_RoundTripsItsRootAndKind()
    {
        var file = AddFolderFile();

        var read = _f.Files.GetById(file.Id)!;

        Assert.Equal(new FolderLink(Root, null, DriveSyncProblem.None, null), read.Folder);
        Assert.Null(read.Drive);
        Assert.Equal(LinkedSourceKind.Folder, read.LinkKind);
        Assert.Equal(["folder", Root, null], FileColumns(file.Id, "link_kind", "folder_root", "drive_folder_id"));
    }

    [Fact]
    public void FolderFile_RoundTripsASyncProblem()
    {
        var file = AddFolderFile();
        file.RecordSyncSucceeded(_f.Now);
        file.RecordSyncFailed(DriveSyncProblem.SourceMissing, _f.Now.AddMinutes(5));
        _f.Files.Update(file);

        var read = _f.Files.GetById(file.Id)!;

        Assert.Equal(new FolderLink(Root, _f.Now, DriveSyncProblem.SourceMissing, _f.Now.AddMinutes(5)), read.Folder);
        Assert.Null(read.Drive);
        Assert.Equal(file.Link, read.Link);
        Assert.Equal(6L, FileColumns(file.Id, "drive_sync_problem")[0]);

        read.RecordSyncSucceeded(_f.Now.AddMinutes(9));
        _f.Files.Update(read);
        Assert.Equal(
            new FolderLink(Root, _f.Now.AddMinutes(9), DriveSyncProblem.None, null), _f.Files.GetById(file.Id)!.Folder);
    }

    [Fact]
    public void FolderFile_IsListedForItsProjectAsAFolderFile()
    {
        var file = AddFolderFile();

        var listed = Assert.Single(_f.Files.GetForProject(_f.Project.Id), candidate => candidate.Id == file.Id);

        Assert.Equal(LinkedSourceKind.Folder, listed.LinkKind);
    }

    [Fact]
    public void DriveFile_StillRoundTripsIdentically()
    {
        var file = ProjectFile.CreateLinked(_f.Project.Id, "Drive", "folder-1", _f.Now);
        file.RelocateTo("Drive", _f.Now);
        _f.Files.Add(file);
        file.RecordSyncSucceeded(_f.Now);
        file.RecordSyncFailed(DriveSyncProblem.NoAccess, _f.Now.AddMinutes(5));
        _f.Files.Update(file);

        var read = _f.Files.GetById(file.Id)!;

        Assert.Equal(new DriveLink("folder-1", _f.Now, DriveSyncProblem.NoAccess, _f.Now.AddMinutes(5)), read.Drive);
        Assert.Null(read.Folder);
        Assert.Equal(LinkedSourceKind.Drive, read.LinkKind);
        Assert.Equal(["drive", null, "folder-1"], FileColumns(file.Id, "link_kind", "folder_root", "drive_folder_id"));
    }

    /// <summary>
    /// A build older than migration 0019 can still write to this database, and its Drive rows
    /// carry a folder id but no kind. Such a row reads as Drive, the migration's own rule, and the
    /// next write names its kind instead of erasing the link.
    /// </summary>
    [Fact]
    public void DriveRowWithoutAKind_ReadsAsDrive_AndARenameNamesTheKind()
    {
        var id = ProjectFileId.New();
        var stamp = _f.Now.ToString("O", CultureInfo.InvariantCulture);
        using (var connection = _f.Database.Factory.Open())
        using (var command = connection.CreateCommand())
        {
            command.CommandText =
                """
                INSERT INTO project_files (id, project_id, title, folder_segment, created_at, modified_at,
                                           drive_folder_id)
                VALUES ($id, $projectId, 'Legacy', 'Legacy', $stamp, $stamp, 'legacy-folder');
                """;
            command.Parameters.AddWithValue("$id", id.ToString());
            command.Parameters.AddWithValue("$projectId", _f.Project.Id.ToString());
            command.Parameters.AddWithValue("$stamp", stamp);
            command.ExecuteNonQuery();
        }

        var read = _f.Files.GetById(id)!;

        Assert.True(read.IsLinked);
        Assert.Equal(LinkedSourceKind.Drive, read.LinkKind);
        Assert.Equal("legacy-folder", read.Drive?.FolderId);
        Assert.Null(read.Folder);

        read.Rename("Legacy renamed", _f.Now.AddMinutes(1));
        _f.Files.Update(read);

        Assert.Equal(
            ["Legacy renamed", "drive", "legacy-folder"], FileColumns(id, "title", "link_kind", "drive_folder_id"));
    }

    [Fact]
    public void OrdinaryFile_WritesNoLinkKind()
    {
        var read = _f.Files.GetById(_f.File.Id)!;

        Assert.Null(read.LinkKind);
        Assert.Null(read.Folder);
        Assert.Equal([null, null], FileColumns(_f.File.Id, "link_kind", "folder_root"));
    }

    /// <summary>
    /// A kind this build does not know is refused rather than read as an ordinary File, which
    /// would silently lift the linked-File guard and let its mirrored contents be edited.
    /// </summary>
    [Fact]
    public void UnknownLinkKind_IsRefusedOnRead()
    {
        using (var connection = _f.Database.Factory.Open())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE project_files SET link_kind = 'dropbox' WHERE id = $id;";
            command.Parameters.AddWithValue("$id", _f.File.Id.ToString());
            command.ExecuteNonQuery();
        }

        Assert.Throws<InvalidOperationException>(() => _f.Files.GetById(_f.File.Id));
    }

    [Fact]
    public void FolderGroup_RoundTripsItsPath()
    {
        var group = ResourceGroup.CreateForFolder(_f.File.Id, "Week 1", 0, "Week 1", _f.Now);
        group.RelocateTo("Week 1", _f.Now);
        _f.Groups.Add(group);

        var read = _f.Groups.GetById(group.Id)!;

        Assert.Equal("Week 1", read.FolderItemPath);
        Assert.Null(read.DriveFolderId);
        Assert.Equal("Week 1", Assert.Single(_f.Groups.GetForFile(_f.File.Id)).FolderItemPath);
        Assert.Null(_f.Group("Plain").FolderItemPath);
    }

    [Fact]
    public void FolderResourceInAGroup_RoundTripsThroughAddAndUpdate()
    {
        var group = ResourceGroup.CreateForFolder(_f.File.Id, "Week 1", 0, "Week 1", _f.Now);
        group.RelocateTo("Week 1", _f.Now);
        _f.Groups.Add(group);
        var path = Path.Combine(Root, "Week 1", "notes.md");
        var item = new FolderItem(Path.Combine("Week 1", "notes.md"), _f.Now.AddDays(-1));
        var resource = Resource.CreateFromFolder(_f.File.Id, "notes", path, item, group.Id, _f.Now);
        _f.Resources.Add(resource);

        var read = _f.Resources.GetById(resource.Id)!;
        Assert.Equal(item, read.Folder);
        Assert.Null(read.Drive);
        Assert.Equal(path, read.Url);
        Assert.Equal(group.Id, read.GroupId);
        Assert.Equal(ResourceKind.Link, read.Kind);

        var movedPath = Path.Combine(Root, "moved.md");
        var moved = new FolderItem("moved.md", _f.Now);
        read.UpdateFromFolder("moved", movedPath, moved, null, _f.Now.AddMinutes(1));
        _f.Resources.Update(read);

        var updated = Assert.Single(_f.Resources.GetForFile(_f.File.Id));
        Assert.Equal(moved, updated.Folder);
        Assert.Equal(movedPath, updated.Url);
        Assert.Null(updated.GroupId);
        Assert.Equal("moved", updated.Title);
    }

    [Fact]
    public void FolderPathsWithALeadingSpace_RoundTripUnchanged()
    {
        var group = ResourceGroup.CreateForFolder(_f.File.Id, "Week 1", 0, " Week 1", _f.Now);
        group.RelocateTo("Week 1", _f.Now);
        _f.Groups.Add(group);
        var item = new FolderItem(Path.Combine(" Week 1", " notes.md"), _f.Now);
        var resource = Resource.CreateFromFolder(
            _f.File.Id, "notes", Path.Combine(Root, " Week 1", " notes.md"), item, group.Id, _f.Now);
        _f.Resources.Add(resource);

        Assert.Equal(" Week 1", _f.Groups.GetById(group.Id)?.FolderItemPath);
        Assert.Equal(item, _f.Resources.GetById(resource.Id)?.Folder);
    }

    [Fact]
    public void SearchInProject_ReadsTheFolderColumns()
    {
        var item = new FolderItem("notes.md", _f.Now);
        var resource = Resource.CreateFromFolder(
            _f.File.Id, "notes", Path.Combine(Root, "notes.md"), item, null, _f.Now);
        _f.Resources.Add(resource);
        _f.Resources.SetIndexText(resource.Id, "mitochondria");

        var hit = Assert.Single(_f.Resources.SearchInProject(_f.Project.Id, "mitochondria"));

        Assert.Equal(item, hit.Folder);
    }

    [Fact]
    public void DriveResource_WritesNoFolderColumns()
    {
        var resource = Resource.CreateFromDrive(_f.File.Id, "Doc", "https://drive.google.com/d",
            new DriveItem("fid", "application/pdf", _f.Now, "A"), null, _f.Now);
        _f.Resources.Add(resource);

        var read = _f.Resources.GetById(resource.Id)!;

        Assert.Equal(resource.Drive, read.Drive);
        Assert.Null(read.Folder);
    }

    private object?[] FileColumns(ProjectFileId id, params string[] columns)
    {
        using var connection = _f.Database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {string.Join(", ", columns)} FROM project_files WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        var values = new object?[reader.FieldCount];
        for (var i = 0; i < reader.FieldCount; i++)
        {
            values[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
        }

        return values;
    }

    public void Dispose() => _f.Dispose();
}
