using BeBoosted.Application.Linked;
using BeBoosted.Desktop.Platform;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// A File that mirrors a folder on this computer: linked by path from the New File flyout,
/// synced when it opens and on Sync now, read-only like a Drive-linked File, and worded for a
/// folder wherever a Drive File names Drive.
/// </summary>
public sealed class FolderLinkedFileTests : IDisposable
{
    private const string Unreadable = "That folder can't be read.";
    private const string FolderRefusal =
        "This File mirrors a folder on this computer, so its contents can only change there.";

    /// <summary>The design date at 2:10 PM local, the time the shell's own clock reads.</summary>
    private static readonly DateTimeOffset Start = new(TestShell.DesignDate.ToDateTime(new TimeOnly(14, 10)));

    private readonly TempFolderTree _folder = new();

    public void Dispose() => _folder.Dispose();

    private sealed record Rig(ShellViewModel Shell, FakeFileReveal Reveal, ImmediateFolderSource Source, SettableClock Clock)
    {
        public ProjectsViewModel Projects => Shell.Projects;

        public ProjectDetailViewModel Project => Shell.Projects.Detail!;
    }

    /// <summary>A fresh project, over a folder source that finishes before it returns.</summary>
    private static Rig Create(IFolderSource? source = null)
    {
        var immediate = new ImmediateFolderSource();
        var reveal = new FakeFileReveal();
        var clock = new SettableClock(Start);
        var shell = TestShell.Create(reveal: reveal, clock: clock, folderSource: source ?? immediate);
        shell.Projects.NewProjectName = "Biology";
        Assert.True(shell.Projects.TryCreateProject());
        return new Rig(shell, reveal, immediate, clock);
    }

    /// <summary>"Syllabus.md" and "setup.exe" loose, "Reading.txt" in Week 1, "Microscope.md" a level deeper.</summary>
    private void SeedFolder()
    {
        _folder.Write("Syllabus.md", "Cells, membranes and the microscope.");
        _folder.Write("setup.exe", "MZ");
        _folder.Write(Path.Combine("Week 1", "Reading.txt"), "Chapter one.");
        _folder.Write(Path.Combine("Week 1", "Labs", "Microscope.md"), "Focus slowly.");
    }

    private FileDetailViewModel Link(Rig rig)
    {
        Assert.True(rig.Project.TryLinkLocalFolder(_folder.Root));
        var file = rig.Projects.FileDetail;
        Assert.NotNull(file);
        Assert.True(file.IsLinked);
        return file;
    }

    private static ResourceRowViewModel Row(FileDetailViewModel file, string title)
        => file.Resources.Single(row => row.Title == title);

    // ---- linking ----

    [Fact]
    public async Task LinkingAFolderByPath_CreatesTheFile_OpensIt_AndMirrorsTheRows()
    {
        SeedFolder();
        var rig = Create(new LocalFolderSourceForTests());

        Assert.True(rig.Project.TryLinkLocalFolder(_folder.Root));
        var file = rig.Projects.FileDetail;
        Assert.NotNull(file);
        await file.SyncOnOpenAsync().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal("Biology 101", file.Title);
        Assert.Equal(LinkedSourceKind.Folder, file.File.LinkKind);
        Assert.Equal(_folder.Root, file.File.Folder?.Root);
        Assert.False(file.IsEditable);
        Assert.Equal(["Microscope.md", "Reading.txt", "Syllabus.md", "setup.exe"],
            file.Resources.Select(r => r.Title).Order(StringComparer.Ordinal));
        Assert.Equal(["Syllabus.md", "setup.exe"], file.LooseResources.Select(r => r.Title).Order(StringComparer.Ordinal));
        var week = Assert.Single(file.Groups);
        Assert.Equal("Week 1", week.Title);
        Assert.False(week.IsEditable);
        Assert.Equal("Synced just now", file.DriveStatus);
        Assert.Null(rig.Shell.Failures.Message);
    }

    /// <summary>
    /// The picker is modal and closes the New File flyout on its way up, so a refusal is
    /// reported where it is seen: the notice bar, in the service's own sentence.
    /// </summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("relative")]
    [InlineData("none")]
    public void LinkingAFolderThatCannotBeRead_ReportsTheSentence_AndCreatesNothing(string which)
    {
        var rig = Create();
        var path = which switch
        {
            "missing" => Path.Combine(_folder.Root, "gone"),
            "relative" => "Biology 101",
            _ => null,
        };

        Assert.False(rig.Project.TryLinkLocalFolder(path));

        Assert.Equal(Unreadable, rig.Shell.Failures.Message);
        Assert.Null(rig.Projects.FileDetail);
        Assert.Empty(rig.Project.Files);
    }

    // ---- status ----

    [Fact]
    public void Status_SyncedJustNow_ThenMinutesLater()
    {
        SeedFolder();
        var rig = Create();
        var file = Link(rig);
        Assert.Equal("Synced just now", file.DriveStatus);

        // Within the open throttle, so reopening reads the status without syncing again.
        rig.Clock.Now = Start.AddSeconds(100);
        rig.Projects.OpenFile(file.File.Id);

        Assert.Equal("Synced 1 min ago", rig.Projects.FileDetail?.DriveStatus);
    }

    [Fact]
    public async Task Status_AMovedFolder_IsNotFound_AndTheListStays()
    {
        SeedFolder();
        var rig = Create();
        var file = Link(rig);
        Assert.Equal(4, file.Resources.Count);

        _folder.MoveRootAway();
        await file.SyncNowCommand.ExecuteAsync(null);

        Assert.Equal("Folder not found — it was moved or deleted.", file.DriveStatus);
        Assert.Equal(4, file.Resources.Count);
    }

    [Fact]
    public async Task Status_AnUnreadableFolder_ShowsTheListFromTheLastSync()
    {
        SeedFolder();
        var rig = Create();
        var file = Link(rig);

        rig.Clock.Now = Start.AddMinutes(5);
        rig.Source.Failure = new FolderSourceException(BeBoosted.Domain.Projects.DriveSyncProblem.NoAccess, "denied");
        await file.SyncNowCommand.ExecuteAsync(null);

        Assert.Equal("That folder can't be read — showing the list from 2:10 PM.", file.DriveStatus);
        Assert.Equal(4, file.Resources.Count);
    }

    [Fact]
    public void Status_AFolderUnreadableBeforeItEverSynced_SaysItCannotBeRead()
    {
        var rig = Create();
        rig.Source.Failure = new FolderSourceException(BeBoosted.Domain.Projects.DriveSyncProblem.NoAccess, "denied");

        var file = Link(rig);

        Assert.Equal(Unreadable, file.DriveStatus);
    }

    [Fact]
    public void EmptyState_BeforeTheFirstSync_SaysTheListAppearsAfterASync()
    {
        var rig = Create(new PendingFolderSource());

        var file = Link(rig);

        Assert.True(file.ShowEmptyState);
        Assert.Equal("What's in the folder appears here after a sync.", file.EmptyStateHint);
    }

    [Fact]
    public void EmptyFolder_SaysSoOnceSynced()
    {
        var rig = Create();
        var file = Link(rig);

        Assert.True(file.ShowEmptyState);
        Assert.Equal("This folder is empty.", file.EmptyStateHint);
    }

    // ---- read-only ----

    [Fact]
    public void AddingToAFolderFile_ReportsTheFolderSentence()
    {
        var rig = Create();
        var file = Link(rig);
        file.NewLinkUrl = "https://example.org/guide";

        Assert.False(file.TryAddLink());

        Assert.Equal(FolderRefusal, file.GroupNotice);
        Assert.Empty(file.Resources);
    }

    [Fact]
    public void DeletePrompt_SaysTheFolderIsUntouched()
    {
        SeedFolder();
        var rig = Create();
        var file = Link(rig);

        file.RequestDeleteCommand.Execute(null);

        Assert.Equal(
            "Delete 'Biology 101'? Its 4 items are removed from BeBoosted. Nothing in the folder is changed.",
            file.Confirmation?.Message);
    }

    [Fact]
    public void DeletePrompt_ForAnEmptyFolderFile_SaysTheFolderIsUntouched()
    {
        var rig = Create();
        var file = Link(rig);

        file.RequestDeleteCommand.Execute(null);

        Assert.Equal(
            "Delete 'Biology 101'? It's empty, so nothing else goes with it. Nothing in the folder is changed.",
            file.Confirmation?.Message);
    }

    // ---- badge ----

    [Fact]
    public void Badge_ReadsFolder_OnTheFileAndItsCard()
    {
        var rig = Create();
        var file = Link(rig);

        Assert.Equal("FOLDER", file.LinkBadge);
        Assert.Equal("Linked to a folder on this computer", file.LinkBadgeName);
        Assert.Equal("Sync this File with its folder now", file.SyncNowName);
        rig.Projects.CloseFile();
        var card = Assert.Single(rig.Project.Files);
        Assert.True(card.IsLinked);
        Assert.Equal("FOLDER", card.LinkBadge);
        Assert.Equal("Linked to a folder on this computer", card.LinkBadgeName);
    }

    [Fact]
    public void Badge_ReadsDrive_OnADriveFileAndItsCard()
    {
        var drive = new TestDriveHost();
        drive.Connection.ProtectedRefreshToken = "x";
        drive.Client.SetItem(FakeDriveClient.Folder("folder123", "Essays"));
        var shell = TestShell.Create(drive: drive);
        shell.Projects.NewProjectName = "College Admissions";
        Assert.True(shell.Projects.TryCreateProject());
        shell.Projects.Detail!.NewDriveFolderLink = "https://drive.google.com/drive/folders/folder123";
        Assert.True(shell.Projects.Detail.TryLinkDriveFolderAsync().IsCompletedSuccessfully);
        var file = shell.Projects.FileDetail!;

        Assert.Equal("DRIVE", file.LinkBadge);
        Assert.Equal("Linked to Google Drive", file.LinkBadgeName);
        Assert.Equal("Sync this File with Google Drive now", file.SyncNowName);
        shell.Projects.CloseFile();
        var card = Assert.Single(shell.Projects.Detail.Files);
        Assert.Equal("DRIVE", card.LinkBadge);
        Assert.Equal("Linked to Google Drive", card.LinkBadgeName);
    }

    // ---- rows ----

    [Fact]
    public void FolderRows_OpenThroughOpenFile_AndShowInTheirFolder()
    {
        SeedFolder();
        var rig = Create();
        var file = Link(rig);
        var syllabus = Row(file, "Syllabus.md");

        Assert.True(syllabus.IsFolderItem);
        Assert.False(syllabus.IsLink);
        Assert.True(syllabus.CanOpenExternally);
        Assert.True(syllabus.CanRevealInFolder);
        syllabus.OpenExternallyCommand.Execute(null);
        syllabus.RevealInFolderCommand.Execute(null);

        Assert.Equal([_folder.PathOf("Syllabus.md")], rig.Reveal.OpenedFiles);
        Assert.Equal([_folder.PathOf("Syllabus.md")], rig.Reveal.Revealed);
        Assert.Empty(rig.Reveal.OpenedUrls);
    }

    [Fact]
    public void ExecutableRows_OfferNoOpen()
    {
        SeedFolder();
        var rig = Create();
        var file = Link(rig);
        var setup = Row(file, "setup.exe");

        Assert.False(setup.CanOpenExternally);
        Assert.True(setup.CanRevealInFolder);
        setup.OpenExternallyCommand.Execute(null);

        Assert.Empty(rig.Reveal.Opened);
    }

    [Fact]
    public void FolderRows_ShowTheirPath_TypeAndDate()
    {
        SeedFolder();
        var rig = Create();
        var file = Link(rig);
        var deep = Row(file, "Microscope.md");
        var loose = Row(file, "Syllabus.md");

        Assert.Equal(Path.Combine("Week 1", "Labs", "Microscope.md"), deep.FolderPath);
        Assert.Equal("MD", deep.KindChip);
        Assert.EndsWith(" · Week 1 / Labs", deep.MetaText, StringComparison.Ordinal);
        Assert.Equal("Syllabus.md", loose.FolderPath);
        Assert.DoesNotContain("/", loose.MetaText, StringComparison.Ordinal);
        Assert.StartsWith("Syllabus.md · ", loose.PreviewMeta, StringComparison.Ordinal);
    }

    [Fact]
    public void Availability_ReadsTheResolvedPath()
    {
        var opener = new ResourceOpener(new FakeFileReveal());
        var stored = Resource.CreateStored(
            BeBoosted.Domain.ProjectFileId.New(), ResourceKind.Document, "Syllabus", "syllabus.pdf",
            "Schoolwork/Reading/syllabus.pdf", Start);

        Assert.False(opener.CanOpen(stored, storedAbsolutePath: null));
        Assert.False(opener.CanReveal(stored, storedAbsolutePath: null));
        Assert.True(opener.CanOpen(stored, @"C:\library\syllabus.pdf"));
        Assert.True(opener.CanReveal(stored, @"C:\library\syllabus.pdf"));
    }

    // ---- Desk ----

    [Fact]
    public void DeskChips_AFolderItem_ByItsExtension_AsTheFileRowDoes()
    {
        SeedFolder();
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var clock = new SettableClock(Start);
        var shell = TestShell.Create(
            tasks: tasks, blocks: blocks, clock: clock, folderSource: new ImmediateFolderSource());
        shell.Projects.NewProjectName = "Biology";
        Assert.True(shell.Projects.TryCreateProject());
        var project = shell.Projects.Detail!;
        Assert.True(project.TryLinkLocalFolder(_folder.Root));
        var task = TaskItem.Create(
            "Read the syllabus", clock.Now, estimatedDuration: TimeSpan.FromMinutes(60), projectId: project.Project.Id);
        tasks.Add(task);
        var session = CalendarBlock.CreateTaskSession(
            task.Id, TestShell.DesignDate, new TimeOnly(15, 0), new TimeOnly(16, 0), clock.Now);
        blocks.Add(session);

        shell.OpenDesk(session.Id, TestShell.DesignDate);
        var desk = Assert.IsType<DeskViewModel>(shell.ActiveDesk);
        desk.OpenMaterialCommand.Execute(Assert.Single(desk.Materials));

        var rows = Assert.IsType<DeskFileViewModel>(desk.OpenFile).Resources;
        Assert.Equal("MD", rows.Single(r => r.Title == "Syllabus.md").KindChip);
        Assert.Equal("TXT", rows.Single(r => r.Title == "Reading.txt").KindChip);
        Assert.Equal("EXE", rows.Single(r => r.Title == "setup.exe").KindChip);
    }

    /// <summary>A read that never finishes: the File stays as it is before its first sync.</summary>
    private sealed class PendingFolderSource : IFolderSource
    {
        public Task<FolderRead> ReadAsync(string root, CancellationToken ct)
            => new TaskCompletionSource<FolderRead>().Task;
    }

    /// <summary>The real reader, asynchronous as the app runs it.</summary>
    private sealed class LocalFolderSourceForTests : IFolderSource
    {
        private readonly BeBoosted.Infrastructure.Linked.LocalFolderSource _inner = new();

        public Task<FolderRead> ReadAsync(string root, CancellationToken ct) => _inner.ReadAsync(root, ct);
    }
}
