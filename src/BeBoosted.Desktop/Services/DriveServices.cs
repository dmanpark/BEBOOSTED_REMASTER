using BeBoosted.Application.Drive;
using BeBoosted.Application.Linked;

namespace BeBoosted.Desktop.Services;

/// <summary>
/// The linked-File pieces the Projects screens use, bundled so one constructor parameter carries
/// them: Drive's connection, client and sync, and the sync of a folder on this computer.
/// </summary>
public sealed record DriveServices(
    DriveConnection Connection, IDriveClient Client, DriveSyncService Sync, FolderSyncService FolderSync);
