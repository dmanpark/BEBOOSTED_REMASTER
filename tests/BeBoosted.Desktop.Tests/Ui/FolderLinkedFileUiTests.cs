using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// A folder-linked File as the window renders it: the New File flyout's folder option, a
/// FOLDER badge and status line, and a reading pane that opens a folder item locally or shows
/// it in its folder, never in a browser. Setup goes through view-model entry points; every
/// assertion reads the rendered controls.
/// </summary>
public sealed class FolderLinkedFileUiTests : IDisposable
{
    private readonly TempFolderTree _folder = new();

    public void Dispose() => _folder.Dispose();

    private sealed record Fixture(MainWindow Window, ShellViewModel Shell, FakeFileReveal Reveal)
    {
        public FileDetailViewModel File => Shell.Projects.FileDetail!;
    }

    /// <summary>"Syllabus.md", "Lab safety.txt" and "setup.exe" loose; "Reading.txt" in Week 1, and one deeper.</summary>
    private void SeedFolder()
    {
        _folder.Write("Syllabus.md", "Cells, membranes and the microscope.");
        _folder.Write("Lab safety.txt", "Goggles on.");
        _folder.Write("setup.exe", "MZ");
        _folder.Write(Path.Combine("Week 1", "Reading.txt"), "Chapter one.");
        _folder.Write(Path.Combine("Week 1", "Labs", "Microscope.md"), "Focus slowly.");
    }

    private static Fixture OpenProject(int width = 1440, int height = 960)
    {
        var reveal = new FakeFileReveal();
        var shell = TestShell.Create(reveal: reveal, folderSource: new ImmediateFolderSource());
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.NewProjectName = "Biology";
        Assert.True(shell.Projects.TryCreateProject());
        window.CaptureRenderedFrame();
        return new Fixture(window, shell, reveal);
    }

    /// <summary>Links the seeded folder; the immediate source has synced it before the first frame.</summary>
    private Fixture OpenFolderFile(int width = 1440, int height = 960)
    {
        var fixture = OpenProject(width, height);
        Assert.True(fixture.Shell.Projects.Detail!.TryLinkLocalFolder(_folder.Root));
        Assert.True(fixture.File.IsLinked);
        fixture.Window.CaptureRenderedFrame();
        fixture.Window.CaptureRenderedFrame();
        return fixture;
    }

    private static void Select(Fixture fixture, string title)
    {
        fixture.File.SelectResource(fixture.File.Resources.Single(r => r.Title == title).Resource.Id);
        fixture.Window.CaptureRenderedFrame();
    }

    private static IEnumerable<Button> VisibleButtons(Visual root)
        => root.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible);

    private static Button? MaybeButtonNamed(Visual root, string automationName)
        => VisibleButtons(root).SingleOrDefault(b => AutomationProperties.GetName(b) == automationName);

    private static IEnumerable<TextBlock> VisibleText(Visual root)
        => root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible);

    private static void Click(TopLevel host, Control control)
    {
        var point = control.TranslatePoint(
            new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
        host.MouseDown(point, MouseButton.Left);
        host.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        host.CaptureRenderedFrame();
    }

    /// <summary>Opens the New File flyout by pointer and returns its realized content.</summary>
    private static Control OpenNewFileFlyout(MainWindow window)
    {
        var button = Assert.Single(VisibleButtons(window), b => AutomationProperties.GetName(b) == "Create a new File");
        Click(window, button);
        var flyout = Assert.IsType<Flyout>(button.Flyout);
        Assert.True(flyout.IsOpen, "New File did not open its flyout.");
        var content = Assert.IsAssignableFrom<Control>(flyout.Content);
        Dispatcher.UIThread.RunJobs();
        TopLevel.GetTopLevel(content)?.CaptureRenderedFrame();
        return content;
    }

    [AvaloniaFact]
    public void NewFileFlyout_OffersLinkingAFolderOnThisComputer()
    {
        var fixture = OpenProject();

        var content = OpenNewFileFlyout(fixture.Window);

        var option = MaybeButtonNamed(content, "Link a folder on this computer");
        Assert.NotNull(option);
        Assert.Equal("Link a folder on this computer", option.Content);
        Assert.DoesNotContain(VisibleText(content), t => t.Text == "That folder can't be read.");
    }

    /// <summary>
    /// The folder picker is modal: it deactivates the window, and the light-dismiss flyout
    /// closes under it. The picked path then reaches the view model the way the view hands it
    /// over, and a refusal must be seen with the flyout gone.
    /// </summary>
    [AvaloniaFact]
    public void ARefusedFolderPick_WithTheFlyoutClosed_ShowsTheSentenceInTheNoticeBar()
    {
        var fixture = OpenProject();
        var window = fixture.Window;
        OpenNewFileFlyout(window);
        var flyout = NewFileFlyout(window);
        flyout.Hide();
        Dispatcher.UIThread.RunJobs();
        Assert.False(flyout.IsOpen);

        Assert.False(fixture.Shell.Projects.Detail!.TryLinkLocalFolder(Path.Combine(_folder.Root, "gone")));
        window.CaptureRenderedFrame();

        var bar = window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "FailureBar");
        Assert.NotNull(bar);
        Assert.True(bar.IsEffectivelyVisible);
        Assert.Contains(VisibleText(bar), t => t.Text == "That folder can't be read.");
        Assert.Empty(fixture.Shell.Projects.Detail.Files);
    }

    [AvaloniaFact]
    public void ALinkError_FromOneOpening_IsGoneOnTheNext()
    {
        var drive = new TestDriveHost();
        drive.Connection.ProtectedRefreshToken = "x";
        var shell = TestShell.Create(drive: drive, folderSource: new ImmediateFolderSource());
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.NewProjectName = "Biology";
        Assert.True(shell.Projects.TryCreateProject());
        window.CaptureRenderedFrame();

        var content = OpenNewFileFlyout(window);
        shell.Projects.Detail!.NewDriveFolderLink = "not a folder link";
        var host = Assert.IsAssignableFrom<TopLevel>(TopLevel.GetTopLevel(content));
        Click(host, Assert.Single(VisibleButtons(content), b => AutomationProperties.GetName(b) == "Link the Google Drive folder"));
        Assert.Contains(VisibleText(content), t => t.Text == "That isn't a Google Drive folder link.");
        NewFileFlyout(window).Hide();
        Dispatcher.UIThread.RunJobs();

        content = OpenNewFileFlyout(window);

        Assert.DoesNotContain(VisibleText(content), t => t.Text == "That isn't a Google Drive folder link.");
        Assert.DoesNotContain(VisibleText(content), t => AutomationProperties.GetName(t) == "Google Drive link problem");
    }

    private static Flyout NewFileFlyout(MainWindow window)
        => Assert.IsType<Flyout>(
            Assert.Single(VisibleButtons(window), b => AutomationProperties.GetName(b) == "Create a new File").Flyout);

    [AvaloniaFact]
    public void TheDesk_BadgesEachLinkedFile_ByItsKind()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var drive = new TestDriveHost();
        drive.Connection.ProtectedRefreshToken = "x";
        drive.Client.SetItem(FakeDriveClient.Folder("folder123", "Essays"));
        var shell = TestShell.Create(
            tasks: tasks, blocks: blocks, drive: drive, folderSource: new ImmediateFolderSource());
        shell.Projects.NewProjectName = "Biology";
        Assert.True(shell.Projects.TryCreateProject());
        var project = shell.Projects.Detail!;
        Assert.True(project.TryLinkLocalFolder(_folder.Root));
        project.NewDriveFolderLink = "https://drive.google.com/drive/folders/folder123";
        Assert.True(project.TryLinkDriveFolderAsync().IsCompletedSuccessfully);
        var now = new DateTimeOffset(TestShell.DesignDate.ToDateTime(new TimeOnly(14, 10)));
        var task = BeBoosted.Domain.Tasks.TaskItem.Create(
            "Read the syllabus", now, estimatedDuration: TimeSpan.FromMinutes(60), projectId: project.Project.Id);
        tasks.Add(task);
        var session = BeBoosted.Domain.Calendar.CalendarBlock.CreateTaskSession(
            task.Id, TestShell.DesignDate, new TimeOnly(15, 0), new TimeOnly(16, 0), now);
        blocks.Add(session);
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.OpenDesk(session.Id, TestShell.DesignDate);
        var desk = Assert.IsType<DeskViewModel>(shell.ActiveDesk);
        window.CaptureRenderedFrame();
        var deskView = window.GetVisualDescendants().OfType<DeskView>().Single();

        IReadOnlyList<string?> Badges(string name)
            => [.. VisibleText(deskView).Where(t => AutomationProperties.GetName(t) == name).Select(t => t.Text)];

        // The shelf: one folio of each kind.
        Assert.Equal(["FOLDER"], Badges("Linked to a folder on this computer"));
        Assert.Equal(["DRIVE"], Badges("Linked to Google Drive"));

        // The File being read carries its own kind's badge beside the shelf's.
        desk.OpenMaterialCommand.Execute(desk.Materials.Single(m => m.File.LinkKind == LinkedSourceKind.Folder));
        window.CaptureRenderedFrame();
        Assert.Equal(["FOLDER", "FOLDER"], Badges("Linked to a folder on this computer"));
        Assert.Equal(["DRIVE"], Badges("Linked to Google Drive"));

        desk.OpenMaterialCommand.Execute(desk.Materials.Single(m => m.File.LinkKind == LinkedSourceKind.Drive));
        window.CaptureRenderedFrame();
        Assert.Equal(["FOLDER"], Badges("Linked to a folder on this computer"));
        Assert.Equal(["DRIVE", "DRIVE"], Badges("Linked to Google Drive"));
    }

    [AvaloniaFact]
    public void FolderFile_ShowsTheFolderBadge_TheStatus_AndSyncNow()
    {
        SeedFolder();
        var fixture = OpenFolderFile();
        var window = fixture.Window;

        var badge = Assert.Single(
            VisibleText(window), t => AutomationProperties.GetName(t) == "Linked to a folder on this computer");
        Assert.Equal("FOLDER", badge.Text);
        Assert.DoesNotContain(VisibleText(window), t => t.Text == "DRIVE");

        var status = Assert.Single(VisibleText(window), t => t.Name == "DriveStatusLine");
        Assert.Equal("Synced just now", status.Text);

        var syncNow = MaybeButtonNamed(window, "Sync this File with its folder now");
        Assert.NotNull(syncNow);
        Assert.Equal("Sync now", syncNow.Content);
        foreach (var name in new[] { "Add a document", "Add a link", "Add a note", "Add an image", "New resource group" })
        {
            Assert.True(MaybeButtonNamed(window, name) is null, $"'{name}' renders on a folder File");
        }

        // The rows name their deep path the way a Drive row does.
        Assert.Contains(VisibleText(window), t => t.Text?.EndsWith(" · Week 1 / Labs", StringComparison.Ordinal) == true);
    }

    [AvaloniaFact]
    public void FolderItemPanel_OffersOpenAndShowInFolder_AndNoBrowser()
    {
        SeedFolder();
        var fixture = OpenFolderFile();
        Select(fixture, "Syllabus.md");
        var window = fixture.Window;

        Assert.DoesNotContain(VisibleButtons(window), b => b.Content is "Open in browser");
        Assert.Contains(VisibleText(window), t => t.Text == "Syllabus.md" && t.Classes.Contains("mono"));
        var open = Assert.Single(VisibleButtons(window), b => b.Content is "Open");
        var show = Assert.Single(VisibleButtons(window), b => b.Content is "Show in folder");

        Click(window, open);
        Click(window, show);

        Assert.Equal([_folder.PathOf("Syllabus.md")], fixture.Reveal.OpenedFiles);
        Assert.Equal([_folder.PathOf("Syllabus.md")], fixture.Reveal.Revealed);
        Assert.Empty(fixture.Reveal.OpenedUrls);
    }

    [AvaloniaFact]
    public void AnExecutableFolderItem_OffersOnlyShowInFolder()
    {
        SeedFolder();
        var fixture = OpenFolderFile();
        Select(fixture, "setup.exe");
        var window = fixture.Window;

        Assert.DoesNotContain(VisibleButtons(window), b => b.Content is "Open" or "Open in browser");
        var show = Assert.Single(VisibleButtons(window), b => b.Content is "Show in folder");

        Click(window, show);

        Assert.Equal([_folder.PathOf("setup.exe")], fixture.Reveal.Revealed);
        Assert.Empty(fixture.Reveal.OpenedFiles);
        Assert.Empty(fixture.Reveal.OpenedUrls);
    }

    // ---- captures ----------------------------------------------------------------------

    [AvaloniaFact]
    public void CaptureFolderLinkedFile()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);
        SeedFolder();

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var fixture = OpenFolderFile(width, height);
            Select(fixture, "Syllabus.md");
            Capture(fixture.Window, directory!, $"folder-linked-file-{width}x{height}.png");
            fixture.Window.Close();
        }

        var missing = OpenFolderFile(1280, 800);
        _folder.MoveRootAway();
        Assert.True(missing.File.SyncNowCommand.ExecuteAsync(null).IsCompletedSuccessfully);
        Select(missing, "Syllabus.md");
        Assert.Equal("Folder not found — it was moved or deleted.", missing.File.DriveStatus);
        Capture(missing.Window, directory!, "folder-linked-file-missing-1280x800.png");
        missing.Window.Close();
    }

    private static void Capture(Window window, string directory, string fileName)
    {
        window.CaptureRenderedFrame();
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, fileName), new PngBitmapEncoderOptions());
    }
}
