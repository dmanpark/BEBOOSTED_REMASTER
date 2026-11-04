using BeBoosted.Application.Drive;

namespace BeBoosted.Desktop.Services;

/// <summary>The Drive pieces the Projects screens use, bundled so one constructor parameter carries them.</summary>
public sealed record DriveServices(DriveConnection Connection, IDriveClient Client, DriveSyncService Sync);
