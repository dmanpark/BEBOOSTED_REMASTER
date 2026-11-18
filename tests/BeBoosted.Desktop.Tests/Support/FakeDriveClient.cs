using BeBoosted.Application.Drive;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Tests.Support;

/// <summary>
/// In-memory Drive: children per folder, items by id, export text or failure per id, call
/// recording, and an optional gate. Like Drive, an item is only gettable once registered —
/// <see cref="SetChildren"/> registers the children, never the folder itself, so a linked
/// root must be registered with <see cref="SetItem"/> — and a trashed item reads as no
/// access, while a trashed folder lists nothing.
/// </summary>
public sealed class FakeDriveClient : IDriveClient
{
    private readonly Dictionary<string, IReadOnlyList<DriveEntry>> _children = [];
    private readonly Dictionary<string, DriveEntry> _items = [];
    private readonly Dictionary<string, string> _exports = [];
    private readonly Dictionary<string, DriveSyncProblem> _exportFailures = [];
    private readonly HashSet<string> _trashed = [];

    public DriveSyncProblem? ListFailure { get; set; }
    public TaskCompletionSource? ListGate { get; set; }
    public List<string> ListCalls { get; } = [];
    public List<string> ExportCalls { get; } = [];
    public DriveSyncProblem? GetItemFailure { get; set; }

    /// <summary>When set, every get waits on it — a cancelled test cannot hang on a held gate.</summary>
    public TaskCompletionSource? GetItemGate { get; set; }
    public string AccountEmail { get; set; } = "me@example.com";

    public void SetChildren(string folderId, params DriveEntry[] children)
    {
        _children[folderId] = children;
        foreach (var child in children) _items[child.Id] = child;
    }

    public void SetItem(DriveEntry entry) => _items[entry.Id] = entry;
    public void SetExport(string fileId, string text) => _exports[fileId] = text;
    public void FailExport(string fileId, DriveSyncProblem problem) => _exportFailures[fileId] = problem;

    /// <summary>Moves an item to the trash, as the real client sees it: get is NoAccess, and it lists and is listed as nothing.</summary>
    public void Trash(string id) => _trashed.Add(id);

    public async Task<DriveEntry> GetItemAsync(string id, CancellationToken ct)
    {
        if (GetItemGate is { } gate) await gate.Task.WaitAsync(ct);
        if (GetItemFailure is { } failure) throw new DriveClientException(failure, "Get failed.");
        return !_trashed.Contains(id) && _items.TryGetValue(id, out var e)
            ? e
            : throw new DriveClientException(DriveSyncProblem.NoAccess, $"No item {id}.");
    }

    public async Task<IReadOnlyList<DriveEntry>> ListChildrenAsync(string folderId, CancellationToken ct)
    {
        ListCalls.Add(folderId);
        if (ListGate is { } gate) await gate.Task.WaitAsync(ct); // a cancelled test cannot hang on a held gate
        if (ListFailure is { } problem) throw new DriveClientException(problem, "List failed.");
        if (_trashed.Contains(folderId)) return [];
        return (_children.GetValueOrDefault(folderId) ?? []).Where(child => !_trashed.Contains(child.Id)).ToList();
    }

    public Task<string> ExportTextAsync(string fileId, string exportMimeType, CancellationToken ct)
    {
        ExportCalls.Add(fileId);
        if (_exportFailures.TryGetValue(fileId, out var problem))
            throw new DriveClientException(problem, "Export failed.");
        return Task.FromResult(_exports.GetValueOrDefault(fileId) ?? "");
    }

    public Task<string> GetAccountEmailAsync(CancellationToken ct) => Task.FromResult(AccountEmail);

    private static string Link(string id) => $"https://drive.google.com/open?id={id}";

    public static DriveEntry Doc(string id, string name, DateTimeOffset? modified = null) =>
        new(id, name, DriveTypes.Doc, modified, Link(id), null, null);

    public static DriveEntry Folder(string id, string name) =>
        new(id, name, DriveTypes.Folder, null, Link(id), null, null);

    public static DriveEntry Pdf(string id, string name) =>
        new(id, name, "application/pdf", null, Link(id), null, null);

    public static DriveEntry FolderShortcut(string id, string name, string targetId) =>
        new(id, name, DriveTypes.Shortcut, null, Link(id), targetId, DriveTypes.Folder);

    public static DriveEntry FileShortcut(string id, string name, string targetId, string targetMime) =>
        new(id, name, DriveTypes.Shortcut, null, Link(id), targetId, targetMime);
}
