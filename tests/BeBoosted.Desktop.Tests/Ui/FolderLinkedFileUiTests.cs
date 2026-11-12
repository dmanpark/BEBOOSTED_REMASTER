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

    [AvaloniaFact]
    public void NewFileFlyout_ShowsTheFolderError()
    {
        var fixture = OpenProject();
        Assert.False(fixture.Shell.Projects.Detail!.TryLinkLocalFolder(Path.Combine(_folder.Root, "gone")));

        var content = OpenNewFileFlyout(fixture.Window);

        Assert.Contains(VisibleText(content), t => t.Text == "That folder can't be read.");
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
