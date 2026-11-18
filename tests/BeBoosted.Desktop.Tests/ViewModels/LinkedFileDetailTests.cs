using System.Collections.Concurrent;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Projects;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// A File linked to a Google Drive folder: a read-only mirror that syncs when it opens and
/// on Sync now, and says how its last sync went on a status line of its own.
///
/// In <see cref="GlobalLoggerCollection"/> because one test here swaps the process-wide
/// Serilog logger to see what was logged; nothing else may run while it does.
/// </summary>
[Collection(GlobalLoggerCollection.Name)]
public sealed class LinkedFileDetailTests
{
    private const string FolderId = "folder123";
    private const string FolderUrl = "https://drive.google.com/drive/folders/folder123";

    /// <summary>Every await on a gated sync is bounded, so a regression fails instead of hanging.</summary>
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    private sealed record Fixture(ShellViewModel Shell, TestDriveHost Drive, ProjectDetailViewModel Project)
    {
        public ProjectsViewModel Projects => Shell.Projects;
    }

    /// <summary>A connected Drive whose folder "Essays" can be linked, inside a fresh project.</summary>
    private static Fixture Connected(BeBoosted.Application.Projects.IProjectMutations? mutations = null)
    {
        var drive = new TestDriveHost();
        drive.Connection.ProtectedRefreshToken = "x";
        drive.Client.SetItem(FakeDriveClient.Folder(FolderId, "Essays"));
        var shell = TestShell.Create(drive: drive, projectMutations: mutations);
        shell.Projects.NewProjectName = "College Admissions";
        Assert.True(shell.Projects.TryCreateProject());
        return new Fixture(shell, drive, shell.Projects.Detail!);
    }

    /// <summary>
    /// Links the folder through the New File flyout's path, which opens the File. The fake
    /// Drive answers synchronously, so the link and the open have finished by the time this
    /// returns — and so has the sync on open, unless the test is holding the list gate.
    /// </summary>
    private static FileDetailViewModel Link(Fixture fixture)
    {
        fixture.Project.NewDriveFolderLink = FolderUrl;
        var linking = fixture.Project.TryLinkDriveFolderAsync();
        Assert.True(linking.IsCompletedSuccessfully, "linking should finish synchronously over the fake Drive");
        var file = fixture.Projects.FileDetail;
        Assert.NotNull(file);
        Assert.True(file.IsLinked);
        return file;
    }

    /// <summary>"Draft" loose in the folder, "Outline" in its subfolder Research, "Notes" one level deeper.</summary>
    private static void SeedFolder(FakeDriveClient client)
    {
        client.SetChildren(FolderId, FakeDriveClient.Doc("d1", "Draft"), FakeDriveClient.Folder("research", "Research"));
        client.SetChildren("research", FakeDriveClient.Doc("d2", "Outline"), FakeDriveClient.Folder("notes", "Notes"));
        client.SetChildren("notes", FakeDriveClient.Doc("d3", "Interview notes"));
    }

    private static TaskCompletionSource HoldTheList(FakeDriveClient client)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.ListGate = gate;
        return gate;
    }

    private static Task Bounded(Task task) => task.WaitAsync(Bound, TestContext.Current.CancellationToken);

    [Fact]
    public void LinkedFile_HidesEveryEditingAffordance()
    {
        var fixture = Connected();
        SeedFolder(fixture.Drive.Client);

        var file = Link(fixture);

        Assert.False(file.IsEditable);
        var group = Assert.Single(file.Groups);
        Assert.Equal("Research", group.Title);
        Assert.All(file.Groups, g => Assert.False(g.IsEditable));
        Assert.Equal(3, file.Resources.Count);
        Assert.All(file.Resources, row => Assert.False(row.IsEditable));
    }

    [Fact]
    public async Task OpeningALinkedFile_SyncsAndShowsItsItems()
    {
        var fixture = Connected();
        SeedFolder(fixture.Drive.Client);
        var gate = HoldTheList(fixture.Drive.Client);

        var file = Link(fixture);

        // The sync on open is under way: nothing listed yet, and the status line says so.
        Assert.True(file.IsSyncing);
        Assert.Equal("Syncing…", file.DriveStatus);
        Assert.Empty(file.Resources);

        gate.SetResult();
        await Bounded(file.SyncOnOpenAsync()); // joins the sync already running

        Assert.False(file.IsSyncing);
        Assert.Equal("Synced just now", file.DriveStatus);
        Assert.Equal(["Draft", "Interview notes", "Outline"], file.Resources.Select(r => r.Title).Order());
        Assert.Equal(["Draft"], file.LooseResources.Select(r => r.Title));
        var research = Assert.Single(file.Groups);
        Assert.Equal(["Interview notes", "Outline"], research.Resources.Select(r => r.Title).Order());
        Assert.Equal(["folder123", "research", "notes"], fixture.Drive.Client.ListCalls);
    }

    [Fact]
    public async Task SyncNow_IsDisabledWhileSyncing()
    {
        var fixture = Connected();
        SeedFolder(fixture.Drive.Client);
        var gate = HoldTheList(fixture.Drive.Client);
        var file = Link(fixture);
        var changes = 0;
        file.SyncNowCommand.CanExecuteChanged += (_, _) => Interlocked.Increment(ref changes);

        // Disabled by the sync on open, which the command itself did not start.
        Assert.True(file.IsSyncing);
        Assert.False(file.SyncNowCommand.CanExecute(null));

        gate.SetResult();
        await Bounded(file.SyncOnOpenAsync());

        Assert.True(file.SyncNowCommand.CanExecute(null));
        Assert.True(Volatile.Read(ref changes) >= 1, "the button must hear that it can be pressed again");

        // Sync now ignores the open throttle, and is disabled again while its own sync runs.
        var second = HoldTheList(fixture.Drive.Client);
        var listsBefore = fixture.Drive.Client.ListCalls.Count;
        var running = file.SyncNowCommand.ExecuteAsync(null);

        Assert.True(file.IsSyncing);
        Assert.Equal("Syncing…", file.DriveStatus);
        Assert.False(file.SyncNowCommand.CanExecute(null));
        Assert.Equal(listsBefore + 1, fixture.Drive.Client.ListCalls.Count);

        second.SetResult();
        await Bounded(running);

        Assert.False(file.IsSyncing);
        Assert.True(file.SyncNowCommand.CanExecute(null));
        Assert.Equal("Synced just now", file.DriveStatus);
    }

    [Fact]
    public async Task FailedSync_KeepsTheListAndShowsTheSentence()
    {
        var fixture = Connected();
        fixture.Drive.Client.SetChildren(FolderId, FakeDriveClient.Doc("d1", "Draft"));
        var file = Link(fixture);
        Assert.Equal(["Draft"], file.Resources.Select(r => r.Title));

        fixture.Drive.Client.ListFailure = DriveSyncProblem.Unreachable;
        await Bounded(file.SyncNowCommand.ExecuteAsync(null));

        Assert.Equal(["Draft"], file.Resources.Select(r => r.Title));
        Assert.Equal(DriveSyncProblem.Unreachable, file.File.Drive!.Problem);
        // TestShell's clock reads 2:10 PM, and the last good list is from that sync.
        Assert.Equal("Couldn't reach Google Drive — showing the list from 2:10 PM.", file.DriveStatus);
        Assert.False(file.IsSyncing);
    }

    /// <summary>
    /// Review Focus 1. A sync started by opening File A finishes after the user has moved on
    /// to File B. Its result lands in the library, but the screen it rebuilds is A's own and
    /// only while A is the File on screen — B is never touched, and nothing is thrown.
    /// </summary>
    [Fact]
    public async Task SyncFinishingAfterNavigatingAway_DoesNotTouchTheNewFile()
    {
        var fixture = Connected();
        fixture.Project.NewFileTitle = "Plain";
        Assert.True(fixture.Project.TryCreateFile());
        var plain = fixture.Projects.FileDetail!;
        plain.NewNoteTitle = "Reading list";
        plain.NewNoteContent = "Three books.";
        Assert.True(plain.TryAddNote());
        fixture.Projects.CloseFile();

        fixture.Drive.Client.SetChildren(FolderId, FakeDriveClient.Doc("d1", "Draft"));
        var gate = HoldTheList(fixture.Drive.Client);
        var linked = Link(fixture);
        Assert.True(linked.IsSyncing);
        var linkedSync = linked.SyncOnOpenAsync();

        fixture.Projects.CloseFile();
        fixture.Project.Files.Single(card => card.Title == "Plain").OpenCommand.Execute(null);
        var other = fixture.Projects.FileDetail!;
        Assert.NotSame(linked, other);
        var rowsBefore = other.Resources.ToList();
        var selectedBefore = other.Selected;

        fixture.Drive.Client.ListGate = null; // the held call already has the gate; later ones pass
        gate.SetResult();
        await Bounded(linkedSync);

        Assert.Same(other, fixture.Projects.FileDetail);
        Assert.Equal(rowsBefore, other.Resources);
        Assert.Same(selectedBefore, other.Selected);
        Assert.Equal(["Reading list"], other.Resources.Select(r => r.Title));
        Assert.Equal(string.Empty, other.DriveStatus);
        Assert.False(linked.IsSyncing);
        Assert.Empty(linked.Resources); // A, off screen, did not rebuild itself

        // The sync itself was not discarded: reopening A shows what it brought in.
        fixture.Projects.CloseFile();
        fixture.Project.Files.Single(card => card.Title == "Essays").OpenCommand.Execute(null);
        var reopened = fixture.Projects.FileDetail!;
        Assert.Equal(["Draft"], reopened.Resources.Select(r => r.Title));
        Assert.Equal("Synced just now", reopened.DriveStatus);
    }

    /// <summary>
    /// Ruling 15. Leaving a linked File and coming back while its sync still runs opens a
    /// new screen on the same File. That screen says the sync is running and holds Sync now
    /// back, and when the earlier sync lands it is the screen that catches up.
    /// </summary>
    [Fact]
    public async Task ReopeningDuringItsOwnSync_ShowsSyncingThenCatchesUp()
    {
        var fixture = Connected();
        fixture.Project.NewFileTitle = "Plain";
        Assert.True(fixture.Project.TryCreateFile());
        fixture.Projects.CloseFile();

        fixture.Drive.Client.SetChildren(FolderId, FakeDriveClient.Doc("d1", "Draft"));
        var gate = HoldTheList(fixture.Drive.Client);
        var first = Link(fixture);
        var firstSync = first.SyncOnOpenAsync();

        fixture.Projects.CloseFile();
        fixture.Project.Files.Single(card => card.Title == "Plain").OpenCommand.Execute(null);
        fixture.Projects.CloseFile();
        fixture.Project.Files.Single(card => card.Title == "Essays").OpenCommand.Execute(null);
        var reopened = fixture.Projects.FileDetail!;
        Assert.NotSame(first, reopened);
        var changes = 0;
        reopened.SyncNowCommand.CanExecuteChanged += (_, _) => Interlocked.Increment(ref changes);

        Assert.Equal("Syncing…", reopened.DriveStatus);
        Assert.False(reopened.SyncNowCommand.CanExecute(null));
        Assert.Empty(reopened.Resources);
        Assert.Equal([FolderId], fixture.Drive.Client.ListCalls); // the reopen did not start a second sync

        fixture.Drive.Client.ListGate = null;
        gate.SetResult();
        await Bounded(firstSync);

        Assert.Same(reopened, fixture.Projects.FileDetail);
        Assert.Equal(["Draft"], reopened.Resources.Select(r => r.Title));
        Assert.Equal("Synced just now", reopened.DriveStatus);
        Assert.True(reopened.SyncNowCommand.CanExecute(null));
        Assert.True(Volatile.Read(ref changes) >= 1, "Sync now must hear that it can be pressed again");
        Assert.Empty(first.Resources); // the screen the user left is still not rebuilt
    }

    /// <summary>
    /// Ruling 18. The shell keeps the open File across sections, so disconnecting in Settings
    /// and coming back must re-ask the sync — which says so at once, throttle or not — rather
    /// than leave the old "Synced" line standing.
    /// </summary>
    [Fact]
    public void ReturningToProjects_ResyncsTheOpenLinkedFile()
    {
        var fixture = Connected();
        fixture.Drive.Client.SetChildren(FolderId, FakeDriveClient.Doc("d1", "Draft"));
        fixture.Shell.NavigateCommand.Execute(AppSection.Projects);
        var file = Link(fixture);
        Assert.Equal("Synced just now", file.DriveStatus);

        fixture.Shell.NavigateCommand.Execute(AppSection.Settings);
        fixture.Drive.Connection.Clear(signInExpired: false); // Disconnect, as Settings does
        fixture.Shell.NavigateCommand.Execute(AppSection.Projects);

        // The fake Drive answers synchronously, so the resync has already landed.
        Assert.Same(file, fixture.Projects.FileDetail);
        Assert.Equal("Not connected to Google Drive — connect in Settings.", file.DriveStatus);
        Assert.Equal(["Draft"], file.Resources.Select(r => r.Title)); // the last good list stays
    }

    /// <summary>Ruling 18: reconnecting is the remedy the line asked for, so coming back syncs at once.</summary>
    [Fact]
    public async Task ReturningToProjects_AfterReconnecting_SyncsAtOnce()
    {
        var fixture = Connected();
        fixture.Drive.Client.SetChildren(FolderId, FakeDriveClient.Doc("d1", "Draft"));
        fixture.Shell.NavigateCommand.Execute(AppSection.Projects);
        var file = Link(fixture);

        fixture.Drive.Client.ListFailure = DriveSyncProblem.SignInExpired;
        await Bounded(file.SyncNowCommand.ExecuteAsync(null));
        Assert.Equal("Drive sign-in expired — reconnect in Settings.", file.DriveStatus);

        fixture.Shell.NavigateCommand.Execute(AppSection.Settings);
        fixture.Drive.Connection.ProtectedRefreshToken = "reconnected";
        fixture.Drive.Client.ListFailure = null;
        fixture.Drive.Client.SetChildren(FolderId, FakeDriveClient.Doc("d1", "Draft"), FakeDriveClient.Doc("d2", "Outline"));
        fixture.Shell.NavigateCommand.Execute(AppSection.Projects);

        // TestShell's clock stands still, so only skipping the throttle can have synced this.
        Assert.Equal("Synced just now", file.DriveStatus);
        Assert.Equal(["Draft", "Outline"], file.Resources.Select(r => r.Title).Order());
    }

    /// <summary>Ruling 19: deleting a linked File removes BeBoosted's copy of the list, and says Drive is untouched.</summary>
    [Fact]
    public void DeletingALinkedFile_SaysNothingInDriveChanges()
    {
        var fixture = Connected();
        SeedFolder(fixture.Drive.Client);
        var file = Link(fixture);

        file.RequestDeleteCommand.Execute(null);

        Assert.Equal(
            "Delete 'Essays'? Its 3 items are removed from BeBoosted. Nothing in Google Drive is changed.",
            file.Confirmation!.Message);
        Assert.Equal("Delete File", file.Confirmation.ConfirmLabel);
    }

    [Fact]
    public async Task DeletingALinkedFile_CountsOneItemOrNone()
    {
        var fixture = Connected();
        fixture.Drive.Client.SetChildren(FolderId, FakeDriveClient.Doc("d1", "Draft"));
        var file = Link(fixture);

        file.RequestDeleteCommand.Execute(null);
        Assert.Equal(
            "Delete 'Essays'? Its 1 item is removed from BeBoosted. Nothing in Google Drive is changed.",
            file.Confirmation!.Message);
        file.KeepPromptCommand.Execute(null);

        fixture.Drive.Client.SetChildren(FolderId);
        await Bounded(file.SyncNowCommand.ExecuteAsync(null));
        Assert.Empty(file.Resources);
        file.RequestDeleteCommand.Execute(null);
        Assert.Equal(
            "Delete 'Essays'? It's empty, so nothing else goes with it. Nothing in Google Drive is changed.",
            file.Confirmation!.Message);
    }

    [Fact]
    public async Task LinkedFileEmptyState_SaysWhetherItHasSyncedYet()
    {
        var fixture = Connected();
        var gate = HoldTheList(fixture.Drive.Client); // the folder itself is empty
        var file = Link(fixture);

        Assert.True(file.ShowEmptyState);
        Assert.Equal("What's in the Drive folder appears here after a sync.", file.EmptyStateHint);

        gate.SetResult();
        await Bounded(file.SyncOnOpenAsync());

        Assert.True(file.ShowEmptyState);
        Assert.Equal("This Drive folder is empty.", file.EmptyStateHint);
    }

    [Fact]
    public async Task UnexpectedSyncException_IsLoggedAndShown_NotThrown()
    {
        // Not a DriveClientException: the sync's own transaction is refused, as a storage
        // failure or a domain guard would refuse it. A unique message tells this test's log
        // event apart from any other test logging at the same time.
        var marker = $"The database is busy ({Guid.NewGuid():N}).";
        var fixture = Connected(new FailingProjectMutations(marker));
        fixture.Drive.Client.SetChildren(FolderId, FakeDriveClient.Doc("d1", "Draft"));
        var sink = new CapturingSink();
        var previous = Log.Logger;
        var capturing = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        Log.Logger = capturing;
        try
        {
            // The sync on open fails inside OpenFile's fire-and-forget — and must not throw.
            var file = Link(fixture);

            Assert.Equal("Sync failed unexpectedly — details are in the log.", file.DriveStatus);
            Assert.False(file.IsSyncing);
            Assert.True(file.SyncNowCommand.CanExecute(null));

            // Sync now meets the same failure through the command, which completes cleanly.
            await Bounded(file.SyncNowCommand.ExecuteAsync(null));

            Assert.Equal("Sync failed unexpectedly — details are in the log.", file.DriveStatus);
            Assert.DoesNotContain(marker, file.DriveStatus, StringComparison.Ordinal);
            Assert.Empty(file.Resources);
            Assert.Equal(
                2,
                sink.Events.Count(e => e.Level == LogEventLevel.Error && e.Exception?.Message == marker));
        }
        finally
        {
            Log.Logger = previous;
            capturing.Dispose();
        }
    }

    [Fact]
    public void DriveRow_ShowsTypeAndDeepPath()
    {
        var fixture = Connected();
        fixture.Drive.Client.SetChildren(
            FolderId, FakeDriveClient.Pdf("p1", "Transcript"), FakeDriveClient.Folder("research", "Research"));
        fixture.Drive.Client.SetChildren(
            "research", FakeDriveClient.Doc("d2", "Outline"), FakeDriveClient.Folder("notes", "Notes"));
        fixture.Drive.Client.SetChildren("notes", FakeDriveClient.Doc("d3", "Interview notes"));

        var file = Link(fixture);

        var loose = file.Resources.Single(r => r.Title == "Transcript");
        Assert.Equal("PDF", loose.TypeLabel);
        Assert.Equal(string.Empty, loose.PathLabel);
        Assert.Equal("PDF", loose.MetaText);

        // Directly in a top-level folder: its group header already names the path.
        var shallow = file.Resources.Single(r => r.Title == "Outline");
        Assert.Equal("Google Doc", shallow.TypeLabel);
        Assert.Equal(string.Empty, shallow.PathLabel);
        Assert.Equal("Google Doc", shallow.MetaText);

        var deep = file.Resources.Single(r => r.Title == "Interview notes");
        Assert.Equal("Google Doc", deep.TypeLabel);
        Assert.Equal("Research / Notes", deep.PathLabel);
        Assert.Equal("Google Doc · Research / Notes", deep.MetaText);
    }

    [Fact]
    public void OrdinaryFile_IsUnchanged()
    {
        var fixture = Connected();
        fixture.Project.NewFileTitle = "Plain";
        Assert.True(fixture.Project.TryCreateFile());
        var file = fixture.Projects.FileDetail!;
        Assert.Equal("Add documents, links, notes, or images with the actions above.", file.EmptyStateHint);
        file.NewLinkUrl = "https://example.com/brief";
        Assert.True(file.TryAddLink());
        file.NewGroupTitle = "Sources";
        Assert.True(file.TryCreateGroup());

        Assert.False(file.IsLinked);
        Assert.True(file.IsEditable);
        Assert.Equal(string.Empty, file.DriveStatus);
        Assert.False(file.IsSyncing);
        Assert.False(file.SyncNowCommand.CanExecute(null));
        Assert.All(file.Groups, g => Assert.True(g.IsEditable));
        var row = Assert.Single(file.Resources);
        Assert.True(row.IsEditable);
        Assert.Equal(string.Empty, row.TypeLabel);
        Assert.Equal(string.Empty, row.PathLabel);
        Assert.StartsWith("example.com · ", row.MetaText, StringComparison.Ordinal);
        Assert.Empty(fixture.Drive.Client.ListCalls);
    }

    private sealed class CapturingSink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
    }
}

/// <summary>
/// Tests that replace the process-wide <see cref="Log.Logger"/>. Parallelization is off, so
/// no other test logs into the replacement or runs while the default is gone.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GlobalLoggerCollection
{
    public const string Name = "Global Serilog logger";
}
