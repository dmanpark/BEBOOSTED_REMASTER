using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Tests.ViewModels;

public sealed class DriveLinkingViewModelTests
{
    private const string FolderUrl = "https://drive.google.com/drive/folders/folder123";

    private static (ShellViewModel Shell, TestDriveHost Drive, ProjectDetailViewModel Detail) Open(bool connected = true)
    {
        var drive = new TestDriveHost();
        if (connected) drive.Connection.ProtectedRefreshToken = "x";
        var shell = TestShell.Create(drive: drive);
        shell.Projects.NewProjectName = "College Admissions";
        shell.Projects.TryCreateProject();
        return (shell, drive, shell.Projects.Detail!);
    }

    [Fact]
    public async Task Link_NotConnected_SaysConnectFirst_AndCreatesNothing()
    {
        var (shell, _, detail) = Open(connected: false);
        detail.NewDriveFolderLink = FolderUrl;

        Assert.False(detail.IsDriveConnected);
        Assert.False(await detail.TryLinkDriveFolderAsync());

        Assert.Equal("Connect Google Drive in Settings first.", detail.DriveLinkError);
        Assert.Empty(detail.Files);
        Assert.False(shell.Projects.IsFileVisible);
    }

    [Fact]
    public async Task Link_BadText_SaysNotAFolderLink()
    {
        var (_, _, detail) = Open();
        detail.NewDriveFolderLink = "not a link";

        Assert.False(await detail.TryLinkDriveFolderAsync());

        Assert.Equal("That isn't a Google Drive folder link.", detail.DriveLinkError);
        Assert.Empty(detail.Files);
    }

    [Fact]
    public async Task Link_ADocNotAFolder_SaysNotAFolderLink()
    {
        var (_, drive, detail) = Open();
        drive.Client.SetItem(FakeDriveClient.Doc("folder123", "A doc"));
        detail.NewDriveFolderLink = FolderUrl;

        Assert.False(await detail.TryLinkDriveFolderAsync());

        Assert.Equal("That isn't a Google Drive folder link.", detail.DriveLinkError);
        Assert.Empty(detail.Files);
    }

    [Fact]
    public async Task Link_Unreachable_ShowsTheProblemWithoutTime()
    {
        var (_, drive, detail) = Open();

        drive.Client.GetItemFailure = DriveSyncProblem.Unreachable;
        detail.NewDriveFolderLink = FolderUrl;

        Assert.False(await detail.TryLinkDriveFolderAsync());

        Assert.Equal("Couldn't reach Google Drive.", detail.DriveLinkError);
        Assert.Empty(detail.Files);
    }

    /// <summary>
    /// Ruling 19: a link Google answers with no access — a folder in the trash reads the same
    /// way since Ruling 17 — is not a folder the user can link.
    /// </summary>
    [Fact]
    public async Task Link_NoAccessOrTrashed_SaysNotAFolderLink()
    {
        var (_, drive, detail) = Open();
        drive.Client.SetItem(FakeDriveClient.Folder("folder123", "Essays"));
        drive.Client.Trash("folder123");
        detail.NewDriveFolderLink = FolderUrl;

        Assert.False(await detail.TryLinkDriveFolderAsync());

        Assert.Equal("That isn't a Google Drive folder link.", detail.DriveLinkError);
        Assert.Empty(detail.Files);
    }

    /// <summary>
    /// Ruling 19: the user moved to another project while Google was being asked. The File
    /// still lands in the project it was linked from, but the screen stays where the user went.
    /// </summary>
    [Fact]
    public async Task Link_ProjectSwitchedDuringTheCheck_CreatesTheFileWithoutOpeningIt()
    {
        var (shell, drive, detail) = Open();
        drive.Client.SetItem(FakeDriveClient.Folder("folder123", "Essays"));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        drive.Client.GetItemGate = gate;
        detail.NewDriveFolderLink = FolderUrl;

        var linking = detail.TryLinkDriveFolderAsync();
        Assert.False(linking.IsCompleted);
        shell.Projects.NewProjectName = "Robotics";
        Assert.True(shell.Projects.TryCreateProject());
        var other = shell.Projects.Detail!;
        Assert.NotSame(detail, other);

        drive.Client.GetItemGate = null;
        gate.SetResult();
        Assert.True(await linking.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        Assert.Same(other, shell.Projects.Detail);
        Assert.Null(shell.Projects.FileDetail);
        Assert.Empty(other.Files);
        var card = Assert.Single(detail.Files);
        Assert.Equal("Essays", card.Title);
        Assert.True(card.File.IsLinked);
        Assert.Equal(detail.Project.Id, card.File.ProjectId);
    }

    [Fact]
    public async Task Link_Success_CreatesALinkedFileNamedAfterTheFolderAndOpensIt()
    {
        var (shell, drive, detail) = Open();
        drive.Client.SetItem(FakeDriveClient.Folder("folder123", "Essays"));
        detail.NewDriveFolderLink = FolderUrl;
        detail.DriveLinkError = "old";

        Assert.True(await detail.TryLinkDriveFolderAsync());

        Assert.Null(detail.DriveLinkError);
        Assert.Equal(string.Empty, detail.NewDriveFolderLink);
        Assert.False(detail.IsLinkingDrive);
        var card = Assert.Single(detail.Files);
        Assert.Equal("Essays", card.Title);
        Assert.True(card.File.IsLinked);
        Assert.Equal("folder123", card.File.Drive!.FolderId);
        Assert.True(shell.Projects.IsFileVisible);
        Assert.Equal("Essays", shell.Projects.FileDetail!.Title);
    }

    [Fact]
    public void OpenDriveSettings_NavigatesTheShellToSettings()
    {
        var (shell, _, detail) = Open();

        detail.OpenDriveSettingsCommand.Execute(null);

        Assert.True(shell.IsSettingsActive);
    }

    [Fact]
    public async Task FileCard_ShowsTheDriveBadgeOnlyForLinkedFiles()
    {
        var (_, drive, detail) = Open();
        detail.NewFileTitle = "Plain";
        Assert.True(detail.TryCreateFile());
        drive.Client.SetItem(FakeDriveClient.Folder("folder123", "Essays"));
        detail.NewDriveFolderLink = FolderUrl;
        Assert.True(await detail.TryLinkDriveFolderAsync());

        Assert.Equal(2, detail.Files.Count);
        Assert.False(detail.Files.Single(f => f.Title == "Plain").IsLinked);
        Assert.True(detail.Files.Single(f => f.Title == "Essays").IsLinked);
    }
}
