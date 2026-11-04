using System.Globalization;
using BeBoosted.Domain.Projects;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Persistence;

/// <summary>The Drive columns survive a write and a read through the real repositories.</summary>
public sealed class DriveColumnsRoundTripTests : IDisposable
{
    private readonly ResourceGroupFixture _f = new();

    private static DateTimeOffset At(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);

    [Fact]
    public void LinkedFile_RoundTripsItsDriveLink()
    {
        var file = ProjectFile.CreateLinked(_f.Project.Id, "Drive", "folder-1", _f.Now);
        file.RelocateTo("Drive", _f.Now);
        _f.Files.Add(file);
        Assert.Equal(new DriveLink("folder-1", null, DriveSyncProblem.None, null), _f.Files.GetById(file.Id)!.Drive);

        file.RecordSyncSucceeded(_f.Now);
        file.RecordSyncFailed(DriveSyncProblem.NoAccess, _f.Now.AddMinutes(5));
        _f.Files.Update(file);

        var read = _f.Files.GetById(file.Id)!;
        Assert.Equal(new DriveLink("folder-1", _f.Now, DriveSyncProblem.NoAccess, _f.Now.AddMinutes(5)), read.Drive);
        Assert.Equal(file.Drive, read.Drive);
        Assert.Null(_f.Files.GetById(_f.File.Id)!.Drive);
    }

    [Fact]
    public void DriveItem_RoundTripsThroughAddAndUpdate()
    {
        var item = Resource.CreateFromDrive(_f.File.Id, "Doc", "https://drive.google.com/d",
            new DriveItem("fid", "application/pdf", At("2026-08-01T10:00:00Z"), "A/B"), null, _f.Now);
        _f.Resources.Add(item);
        Assert.Equal(item.Drive, _f.Resources.GetById(item.Id)!.Drive);

        item.UpdateFromDrive("Doc2", "https://drive.google.com/d2",
            new DriveItem("fid", "application/pdf", null, null), null, _f.Now);
        _f.Resources.Update(item);

        var read = _f.Resources.GetById(item.Id)!;
        Assert.Equal(new DriveItem("fid", "application/pdf", null, null), read.Drive);
        Assert.Equal("Doc2", read.Title);
    }

    [Fact]
    public void DriveGroup_RoundTripsItsFolderId()
    {
        var group = ResourceGroup.CreateForDrive(_f.File.Id, "Sub", 0, "folder-9", _f.Now);
        group.RelocateTo("Sub", _f.Now);
        _f.Groups.Add(group);

        Assert.Equal("folder-9", _f.Groups.GetById(group.Id)!.DriveFolderId);
        Assert.Null(_f.Group("Plain").DriveFolderId);
    }

    [Fact]
    public void SearchInProject_FindsDriveItemIndexTextAndReadsItsDriveColumns()
    {
        var item = Resource.CreateFromDrive(_f.File.Id, "Track Ideas", "https://drive.google.com/d",
            new DriveItem("fid", "text/plain", At("2026-08-01T10:00:00Z"), "A"), null, _f.Now);
        _f.Resources.Add(item);
        _f.Resources.SetIndexText(item.Id, "Track Ideas\nasteroid deflection");

        var hit = Assert.Single(_f.Resources.SearchInProject(_f.Project.Id, "deflection"));

        Assert.Equal(item.Drive, hit.Drive);
    }

    [Fact]
    public void Update_LeavesIndexTextAlone()
    {
        var item = Resource.CreateFromDrive(_f.File.Id, "Track Ideas", "https://drive.google.com/d",
            new DriveItem("fid", "text/plain", null, null), null, _f.Now);
        _f.Resources.Add(item);
        _f.Resources.SetIndexText(item.Id, "asteroid deflection");

        item.UpdateFromDrive("Renamed", "https://drive.google.com/d",
            new DriveItem("fid", "text/plain", At("2026-08-02T10:00:00Z"), "P"), null, _f.Now);
        _f.Resources.Update(item);

        Assert.Single(_f.Resources.SearchInProject(_f.Project.Id, "deflection"));
    }

    public void Dispose() => _f.Dispose();
}
