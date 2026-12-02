namespace BeBoosted.Domain.Projects;

public enum ResourceKind
{
    Document = 0,
    Link = 1,
    Note = 2,
    Image = 3,
}

public enum ResourceIndexState
{
    Pending = 0,
    Indexed = 1,
    Failed = 2,
}

/// <summary>
/// One item inside a File: an uploaded document, a web link, a short note, or an image.
/// Documents/images keep their bytes in app-controlled storage under a stable id-based
/// path so citations survive reopening the application.
/// </summary>
public sealed class Resource
{
    private Resource(
        ResourceId id,
        ProjectFileId fileId,
        ResourceKind kind,
        string title,
        string? url,
        string? content,
        string? originalFileName,
        string? storedPath,
        DateTimeOffset addedAt,
        ResourceIndexState indexState,
        DateTimeOffset modifiedAt,
        ResourceGroupId? groupId,
        DriveItem? drive,
        FolderItem? folder,
        DateTimeOffset? pinnedAt,
        string? customTitle)
    {
        if (drive is not null && folder is not null)
        {
            throw new DomainException("A resource mirrors one source, not two.");
        }

        Id = id;
        FileId = fileId;
        Kind = kind;
        Title = title;
        Url = url;
        Content = content;
        OriginalFileName = originalFileName;
        StoredPath = storedPath;
        AddedAt = addedAt;
        IndexState = indexState;
        ModifiedAt = modifiedAt;
        GroupId = groupId;
        Drive = drive;
        Folder = folder;
        PinnedAt = pinnedAt;
        CustomTitle = customTitle;
    }

    public ResourceId Id { get; }

    public ProjectFileId FileId { get; private set; }

    public ResourceKind Kind { get; }

    public string Title { get; private set; }

    /// <summary>Links only.</summary>
    public string? Url { get; private set; }

    /// <summary>Notes only.</summary>
    public string? Content { get; private set; }

    /// <summary>Documents/images: the user's original file name.</summary>
    public string? OriginalFileName { get; }

    /// <summary>Documents/images: path relative to the resources directory.</summary>
    public string? StoredPath { get; private set; }

    public DateTimeOffset AddedAt { get; }

    public ResourceIndexState IndexState { get; private set; }

    public DateTimeOffset ModifiedAt { get; private set; }

    /// <summary>The group this resource belongs to, or null when it is loose.</summary>
    public ResourceGroupId? GroupId { get; private set; }

    /// <summary>Set when this resource mirrors a Google Drive file.</summary>
    public DriveItem? Drive { get; private set; }

    /// <summary>
    /// Set when this resource mirrors an item in a linked File's local folder; its
    /// <see cref="Url"/> is then the item's absolute local path. Never set together with Drive.
    /// </summary>
    public FolderItem? Folder { get; private set; }

    /// <summary>When the card was pinned to the top of its Board, or null when it is not pinned.</summary>
    public DateTimeOffset? PinnedAt { get; private set; }

    /// <summary>
    /// The user's own name for the card. Sync and refresh never touch it, so a linked card
    /// keeps its name when the source file is renamed. Null when there is none.
    /// </summary>
    public string? CustomTitle { get; private set; }

    /// <summary>What the card shows: the custom title when set, otherwise the source title.</summary>
    public string DisplayTitle => CustomTitle ?? Title;

    public static Resource CreateLink(ProjectFileId fileId, string title, string url, DateTimeOffset now)
        => new(
            ResourceId.New(), fileId, ResourceKind.Link, ValidateTitle(title),
            ValidateUrl(url), null, null, null, now, ResourceIndexState.Pending, now, null, null, null, null, null);

    public static Resource CreateFromDrive(
        ProjectFileId fileId,
        string title,
        string url,
        DriveItem drive,
        ResourceGroupId? groupId,
        DateTimeOffset now)
        => new(
            ResourceId.New(), fileId, ResourceKind.Link, ValidateTitle(title),
            ValidateUrl(url), null, null, null, now, ResourceIndexState.Pending, now, groupId, drive, null, null, null);

    /// <summary>A Link resource mirroring an item in a linked File's local folder; its Url is the absolute path.</summary>
    public static Resource CreateFromFolder(
        ProjectFileId fileId,
        string title,
        string absolutePath,
        FolderItem folder,
        ResourceGroupId? groupId,
        DateTimeOffset now)
        => new(
            ResourceId.New(), fileId, ResourceKind.Link, ValidateTitle(title),
            ValidateLocalPath(absolutePath), null, null, null, now, ResourceIndexState.Pending, now, groupId, null,
            ValidateFolderItem(folder), null, null);

    public static Resource CreateNote(ProjectFileId fileId, string title, string content, DateTimeOffset now)
        => new(
            ResourceId.New(), fileId, ResourceKind.Note, ValidateTitle(title),
            null, content ?? string.Empty, null, null, now, ResourceIndexState.Pending, now, null, null, null, null, null);

    public static Resource CreateStored(
        ProjectFileId fileId,
        ResourceKind kind,
        string title,
        string originalFileName,
        string storedPath,
        DateTimeOffset now)
    {
        if (kind is not (ResourceKind.Document or ResourceKind.Image))
        {
            throw new DomainException("Only documents and images use local storage.");
        }

        return new Resource(
            ResourceId.New(), fileId, kind, ValidateTitle(title),
            null, null, originalFileName, storedPath, now, ResourceIndexState.Pending, now, null, null, null, null, null);
    }

    public static Resource Rehydrate(
        ResourceId id,
        ProjectFileId fileId,
        ResourceKind kind,
        string title,
        string? url,
        string? content,
        string? originalFileName,
        string? storedPath,
        DateTimeOffset addedAt,
        ResourceIndexState indexState,
        DateTimeOffset modifiedAt,
        // Deliberately not defaulted. A mapper that forgets this argument would compile
        // and silently unfile the resource — the read/write mismatch this feature is
        // most exposed to, and one no test near the mapper would catch.
        ResourceGroupId? groupId,
        // Not defaulted either, for the same reason as groupId.
        DriveItem? drive,
        // Nor are the last two, for the same reason: a mapper that forgets them compiles and
        // silently unpins the card or drops the user's name for it.
        DateTimeOffset? pinnedAt,
        string? customTitle)
        => Rehydrate(
            id, fileId, kind, title, url, content, originalFileName, storedPath, addedAt, indexState, modifiedAt,
            groupId, drive, folder: null, pinnedAt, customTitle);

    public static Resource Rehydrate(
        ResourceId id,
        ProjectFileId fileId,
        ResourceKind kind,
        string title,
        string? url,
        string? content,
        string? originalFileName,
        string? storedPath,
        DateTimeOffset addedAt,
        ResourceIndexState indexState,
        DateTimeOffset modifiedAt,
        // None of the last five is defaulted, for the reason given on the overload above.
        ResourceGroupId? groupId,
        DriveItem? drive,
        FolderItem? folder,
        DateTimeOffset? pinnedAt,
        string? customTitle)
        => new(
            id, fileId, kind, title, url, content, originalFileName, storedPath, addedAt, indexState, modifiedAt,
            groupId, drive, folder, pinnedAt, customTitle);

    /// <summary>Refreshes a Drive-mirrored resource in place, keeping its id.</summary>
    public void UpdateFromDrive(string title, string url, DriveItem drive, ResourceGroupId? groupId, DateTimeOffset now)
    {
        if (Drive is null)
        {
            throw new DomainException("Only a resource mirrored from Drive can be updated from Drive.");
        }

        Title = ValidateTitle(title);
        Url = ValidateUrl(url);
        Drive = drive;
        GroupId = groupId;
        Touch(now);
    }

    /// <summary>Refreshes a folder-mirrored resource in place, keeping its id.</summary>
    public void UpdateFromFolder(string title, string absolutePath, FolderItem folder, ResourceGroupId? groupId, DateTimeOffset now)
    {
        if (Folder is null)
        {
            throw new DomainException("Only a resource mirrored from a folder can be updated from a folder.");
        }

        var validTitle = ValidateTitle(title);
        var path = ValidateLocalPath(absolutePath);
        var item = ValidateFolderItem(folder);
        Title = validTitle;
        Url = path;
        Folder = item;
        GroupId = groupId;
        Touch(now);
    }

    public void Rename(string title, DateTimeOffset now)
    {
        Title = ValidateTitle(title);
        Touch(now);
    }

    /// <summary>
    /// Records a new location after the bytes were moved on disk. Called only once the
    /// move has succeeded, so the stored path never names a file that is not there.
    /// </summary>
    public void RelocateTo(string storedPath, DateTimeOffset now)
    {
        if (StoredPath is null)
        {
            throw new DomainException("Only a stored document or image has a location to change.");
        }

        var trimmed = storedPath?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new DomainException("A stored resource needs a path.");
        }

        StoredPath = trimmed;
        Touch(now);
    }

    public void UpdateNoteContent(string content, DateTimeOffset now)
    {
        if (Kind != ResourceKind.Note)
        {
            throw new DomainException("Only notes carry inline content.");
        }

        Content = content ?? string.Empty;
        IndexState = ResourceIndexState.Pending; // content changed → re-index
        Touch(now);
    }

    public void MarkIndexed(DateTimeOffset now)
    {
        IndexState = ResourceIndexState.Indexed;
        Touch(now);
    }

    public void MarkIndexFailed(DateTimeOffset now)
    {
        IndexState = ResourceIndexState.Failed;
        Touch(now);
    }

    /// <summary>Moves this resource into a group, or back to loose when null.</summary>
    public void MoveToGroup(ResourceGroupId? groupId, DateTimeOffset now)
    {
        GroupId = groupId;
        Touch(now);
    }

    /// <summary>
    /// Moves this card into another File, filed in <paramref name="groupId"/> there or loose when
    /// null. The File and the group change together, because a group belongs to one File: a row
    /// holding the new File with the old group would name a folder the layout can never resolve.
    /// Only the row moves; <see cref="StoredPath"/> still names where the bytes are until the
    /// reconciler moves them. The id, the pin and the custom title are the card's own and go with it.
    /// </summary>
    public void MoveToFile(ProjectFileId fileId, ResourceGroupId? groupId, DateTimeOffset now)
    {
        FileId = fileId;
        GroupId = groupId;
        Touch(now);
    }

    /// <summary>Pins the card to the top of its Board.</summary>
    public void Pin(DateTimeOffset now)
    {
        PinnedAt = now;
        Touch(now);
    }

    public void Unpin(DateTimeOffset now)
    {
        PinnedAt = null;
        Touch(now);
    }

    /// <summary>Names the card. Blank or null clears the name, so the source title shows again.</summary>
    public void SetCustomTitle(string? title, DateTimeOffset now)
    {
        var trimmed = title?.Trim();
        CustomTitle = string.IsNullOrEmpty(trimmed) ? null : trimmed;
        Touch(now);
    }

    private static string ValidateUrl(string url)
    {
        var trimmed = url?.Trim() ?? string.Empty;
        return trimmed.Length == 0 ? throw new DomainException("A link needs a URL.") : trimmed;
    }

    private static string ValidateTitle(string title)
    {
        var trimmed = title?.Trim() ?? string.Empty;
        return trimmed.Length == 0 ? throw new DomainException("A resource needs a title.") : trimmed;
    }

    /// <summary>A folder item's Url is the absolute local path it opens through.</summary>
    private static string ValidateLocalPath(string absolutePath)
    {
        var trimmed = absolutePath?.Trim() ?? string.Empty;
        return Path.IsPathFullyQualified(trimmed)
            ? trimmed
            : throw new DomainException("A folder item needs a full local path.");
    }

    private static FolderItem ValidateFolderItem(FolderItem folder)
        => folder with
        {
            RelativePath = FolderPaths.RequireRelative(
                folder.RelativePath, "A folder item needs a path inside its folder."),
        };

    private void Touch(DateTimeOffset now) => ModifiedAt = now;
}
