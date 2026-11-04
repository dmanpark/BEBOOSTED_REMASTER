using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// A linked File as the window renders it: a Drive badge, a status line and Sync now in
/// place of every editing affordance. Setup goes through view-model entry points; every
/// assertion reads the rendered controls, found by accessible name.
/// </summary>
public sealed class LinkedFileUiTests
{
    private const string FolderId = "folder123";

    private sealed record Fixture(MainWindow Window, FileDetailViewModel File, TestDriveHost Drive, FakeFileReveal Reveal);

    /// <summary>
    /// College Admissions → Essays, linked to a Drive folder holding "Draft" loose and
    /// "Outline" in its subfolder Research. The fake Drive answers synchronously, so the
    /// sync on open has finished before the first frame.
    /// </summary>
    private static Fixture OpenLinkedFile()
    {
        var drive = new TestDriveHost();
        drive.Connection.ProtectedRefreshToken = "x";
        drive.Client.SetItem(FakeDriveClient.Folder(FolderId, "Essays"));
        drive.Client.SetChildren(FolderId, FakeDriveClient.Doc("d1", "Draft"), FakeDriveClient.Folder("research", "Research"));
        drive.Client.SetChildren("research", FakeDriveClient.Doc("d2", "Outline"));
        var reveal = new FakeFileReveal();
        var shell = TestShell.Create(drive: drive, reveal: reveal);
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        var projects = shell.Projects;
        projects.NewProjectName = "College Admissions";
        Assert.True(projects.TryCreateProject());
        projects.Detail!.NewDriveFolderLink = "https://drive.google.com/drive/folders/folder123";
        var linking = projects.Detail.TryLinkDriveFolderAsync();
        Assert.True(linking.IsCompletedSuccessfully, "linking should finish synchronously over the fake Drive");
        var file = projects.FileDetail!;
        Assert.True(file.IsLinked);
        window.CaptureRenderedFrame();
        window.CaptureRenderedFrame();
        return new Fixture(window, file, drive, reveal);
    }

    private static void Select(Fixture fixture, string title)
    {
        fixture.File.SelectResource(fixture.File.Resources.Single(r => r.Title == title).Resource.Id);
        fixture.Window.CaptureRenderedFrame();
    }

    private static IEnumerable<Button> VisibleButtons(Visual root)
        => root.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible);

    private static Button ButtonNamed(Visual root, string automationName)
        => VisibleButtons(root).Single(b => AutomationProperties.GetName(b) == automationName);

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

    [AvaloniaFact]
    public void LinkedFileHeader_ShowsBadgeStatusAndSyncNow_AndNoAddButtons()
    {
        var fixture = OpenLinkedFile();
        var window = fixture.Window;

        var badge = Assert.Single(
            VisibleText(window), t => AutomationProperties.GetName(t) == "Linked to Google Drive");
        Assert.Equal("DRIVE", badge.Text);

        var status = Assert.Single(VisibleText(window), t => t.Name == "DriveStatusLine");
        Assert.Equal("Synced just now", status.Text);

        var syncNow = ButtonNamed(window, "Sync this File with Google Drive now");
        Assert.Equal("Sync now", syncNow.Content);
        Assert.True(syncNow.IsEffectivelyEnabled);

        foreach (var name in new[] { "Add a document", "Add a link", "Add a note", "Add an image", "New resource group" })
        {
            Assert.True(MaybeButtonNamed(window, name) is null, $"'{name}' renders on a linked File");
        }

        // The File itself is still BeBoosted's to rename and delete.
        Assert.NotNull(MaybeButtonNamed(window, "Rename this File"));
        Assert.NotNull(MaybeButtonNamed(window, "Delete File Essays"));

        // The rendered button is bound: pressing it runs a forced sync past the open throttle.
        var listsBefore = fixture.Drive.Client.ListCalls.Count;
        Click(window, syncNow);
        Assert.True(fixture.Drive.Client.ListCalls.Count > listsBefore, "Sync now did not reach Drive");
        Assert.Equal("Synced just now", status.Text);
    }

    [AvaloniaFact]
    public void LinkedFile_HidesGroupRowAndReadingPaneEditing()
    {
        var fixture = OpenLinkedFile();
        var window = fixture.Window;
        Select(fixture, "Draft");

        Assert.Contains(VisibleText(window), t => t.Text == "Research");
        foreach (var name in new[]
                 {
                     "Rename group Research", "Ungroup Research", "Delete group Research",
                     "Move Draft", "Move Outline", "Rename Draft", "Remove Draft",
                 })
        {
            Assert.True(MaybeButtonNamed(window, name) is null, $"'{name}' renders on a linked File");
        }

        // The rows' meta line names the Drive type.
        Assert.Contains(VisibleText(window), t => t.Text == "Google Doc");
    }

    [AvaloniaFact]
    public void LinkedRow_OpenInBrowser_OpensTheDriveUrl()
    {
        var fixture = OpenLinkedFile();
        Select(fixture, "Draft");

        var open = Assert.Single(VisibleButtons(fixture.Window), b => b.Content is "Open in browser");
        Click(fixture.Window, open);

        Assert.Equal(["https://drive.google.com/open?id=d1"], fixture.Reveal.Opened);
    }
}
