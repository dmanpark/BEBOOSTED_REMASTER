namespace BeBoosted.Domain.Projects;

/// <summary>
/// A "File": a curated reference collection inside one Project. Flat — Files never nest.
/// </summary>
public sealed class ProjectFile
{
    private ProjectFile(
        ProjectFileId id,
        ProjectId projectId,
        string title,
        string? description,
        string folderSegment,
        DateTimeOffset createdAt,
        DateTimeOffset modifiedAt,
        DriveLink? drive,
        FolderLink? folder)
    {
        if (drive is not null && folder is not null)
        {
            throw new DomainException("A File mirrors one source, not two.");
        }

        Id = id;
        ProjectId = projectId;
        Title = title;
        Description = description;
        FolderSegment = folderSegment;
        CreatedAt = createdAt;
        ModifiedAt = modifiedAt;
        Drive = drive;
        Folder = folder;
    }

    public ProjectFileId Id { get; }

    public ProjectId ProjectId { get; private set; }

    public string Title { get; private set; }

    public string? Description { get; private set; }

    /// <summary>
    /// The claimed, disambiguated directory name under which this File's resources are
    /// stored. The empty string means "not yet claimed" — the state a freshly created
    /// File holds in memory until a segment is reserved and <see cref="RelocateTo"/>
    /// records it, and the state Task 7's backfill looks for on rows persisted before
    /// this column existed.
    /// </summary>
    public string FolderSegment { get; private set; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset ModifiedAt { get; private set; }

    /// <summary>The Google Drive folder this File mirrors, or null for an ordinary File.</summary>
    public DriveLink? Drive { get; private set; }

    /// <summary>The local folder this File mirrors, or null. A File never has both a Drive and a folder link.</summary>
    public FolderLink? Folder { get; private set; }

    public bool IsLinked => Drive is not null || Folder is not null;

    /// <summary>What this File mirrors, or null for an ordinary File.</summary>
    public LinkedSourceKind? LinkKind
        => Drive is not null ? LinkedSourceKind.Drive
            : Folder is not null ? LinkedSourceKind.Folder
            : null;

    /// <summary>The source-neutral view of this File's link, or null for an ordinary File.</summary>
    public LinkedSource? Link
        => Drive is { } drive
            ? new LinkedSource(LinkedSourceKind.Drive, drive.FolderId, drive.LastSyncedAt, drive.Problem, drive.ProblemAt)
            : Folder is { } folder
                ? new LinkedSource(LinkedSourceKind.Folder, folder.Root, folder.LastSyncedAt, folder.Problem, folder.ProblemAt)
                : null;

    public static ProjectFile Create(ProjectId projectId, string title, string? description, DateTimeOffset now)
        => new(ProjectFileId.New(), projectId, ValidateTitle(title), Normalize(description), string.Empty, now, now, null, null);

    public static ProjectFile CreateLinked(ProjectId projectId, string title, string driveFolderId, DateTimeOffset now)
    {
        var folderId = driveFolderId?.Trim() ?? string.Empty;
        if (folderId.Length == 0)
        {
            throw new DomainException("A linked File needs a Drive folder.");
        }

        return new ProjectFile(
            ProjectFileId.New(), projectId, ValidateTitle(title), null, string.Empty, now, now,
            new DriveLink(folderId, null, DriveSyncProblem.None, null), null);
    }

    /// <summary>A File that mirrors a folder on this computer. The root must be a full local path.</summary>
    public static ProjectFile CreateFolderLinked(ProjectId projectId, string title, string root, DateTimeOffset now)
    {
        var path = root?.Trim() ?? string.Empty;
        if (!Path.IsPathFullyQualified(path))
        {
            throw new DomainException("That folder can't be read.");
        }

        return new ProjectFile(
            ProjectFileId.New(), projectId, ValidateTitle(title), null, string.Empty, now, now, null,
            new FolderLink(path, null, DriveSyncProblem.None, null));
    }

    public static ProjectFile Rehydrate(
        ProjectFileId id,
        ProjectId projectId,
        string title,
        string? description,
        DateTimeOffset createdAt,
        DateTimeOffset modifiedAt,
        string folderSegment,
        DriveLink? drive)
        => Rehydrate(id, projectId, title, description, createdAt, modifiedAt, folderSegment, drive, folder: null);

    public static ProjectFile Rehydrate(
        ProjectFileId id,
        ProjectId projectId,
        string title,
        string? description,
        DateTimeOffset createdAt,
        DateTimeOffset modifiedAt,
        string folderSegment,
        // Neither link is defaulted: a mapper that forgot one would compile and silently
        // turn a linked File into an ordinary one.
        DriveLink? drive,
        FolderLink? folder)
        => new(id, projectId, title, description, folderSegment, createdAt, modifiedAt, drive, folder);

    public void Rename(string title, DateTimeOffset now)
    {
        Title = ValidateTitle(title);
        ModifiedAt = now;
    }

    public void SetDescription(string? description, DateTimeOffset now)
    {
        Description = Normalize(description);
        ModifiedAt = now;
    }

    /// <summary>
    /// Records a claimed folder segment. Called only after a reservation for it has
    /// succeeded, so the row never names a directory that was never claimed.
    /// </summary>
    public void RelocateTo(string folderSegment, DateTimeOffset now)
    {
        var trimmed = folderSegment?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new DomainException("A File needs a claimed folder segment.");
        }

        FolderSegment = trimmed;
        ModifiedAt = now;
    }

    /// <summary>
    /// Moves this File into another Project, recording the folder segment already reserved
    /// for it there. The Project and the segment change together, because together they name
    /// where the File's documents belong: a row holding one without the other would point the
    /// reconciler at a folder no reservation claimed. Called only after the reservation under
    /// <paramref name="target"/> has succeeded.
    /// </summary>
    public void MoveTo(Project target, string reservedSegment, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Id == ProjectId)
        {
            throw new DomainException("That File is already in this project.");
        }

        var trimmed = reservedSegment?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new DomainException("A File needs a claimed folder segment.");
        }

        ProjectId = target.Id;
        FolderSegment = trimmed;
        ModifiedAt = now;
    }

    /// <summary>Records a completed sync. Sync bookkeeping is not a user edit, so ModifiedAt is untouched.</summary>
    public void RecordSyncSucceeded(DateTimeOffset now)
    {
        RequireLinked();
        Drive = Drive is { } drive ? drive with { LastSyncedAt = now, Problem = DriveSyncProblem.None, ProblemAt = null } : null;
        Folder = Folder is { } folder ? folder with { LastSyncedAt = now, Problem = DriveSyncProblem.None, ProblemAt = null } : null;
    }

    /// <summary>Records a failed sync, keeping the last success time. ModifiedAt is untouched.</summary>
    public void RecordSyncFailed(DriveSyncProblem problem, DateTimeOffset now)
    {
        if (problem == DriveSyncProblem.None)
        {
            throw new DomainException("A failed sync needs a problem.");
        }

        RequireLinked();
        Drive = Drive is { } drive ? drive with { Problem = problem, ProblemAt = now } : null;
        Folder = Folder is { } folder ? folder with { Problem = problem, ProblemAt = now } : null;
    }

    private void RequireLinked()
    {
        if (!IsLinked)
        {
            throw new DomainException("Only a linked File has a sync state.");
        }
    }

    private static string ValidateTitle(string title)
    {
        var trimmed = title?.Trim() ?? string.Empty;
        return trimmed.Length == 0 ? throw new DomainException("A File needs a title.") : trimmed;
    }

    private static string? Normalize(string? description)
        => string.IsNullOrWhiteSpace(description) ? null : description.Trim();
}
