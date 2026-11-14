using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using BeBoosted.Desktop.Platform;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// What the user reads when Open or Show in folder does not happen, on the File view and on the
/// Desk. A notice never carries the platform's words or a developer's: a launch that failed, and
/// one the reveal service refused, each read as one plain sentence, and the detail goes to the
/// log. The log, in turn, never holds a file's path or a web address past its host: a log is what
/// people attach to a bug report. These tests replace the process-wide logger to read what was
/// logged.
/// </summary>
[Collection(GlobalLoggerCollection.Name)]
public sealed class LaunchNoticeTests
{
    /// <summary>The kind of text Windows gives for a launch it could not make.</summary>
    private const string SystemText =
        "An error occurred trying to start process 'C:\\windows\\explorer.exe' with working directory 'C:\\app'. Access is denied.";

    private static readonly DateTimeOffset Now = new(2026, 8, 11, 14, 10, 0, TimeSpan.Zero);

    private sealed class CapturingSink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
    }

    /// <summary>Every launch fails the way the platform fails one: with its own exception and its own words.</summary>
    private sealed class FailingReveal : IFileRevealService
    {
        public void OpenFile(string path) => throw new Win32Exception(5, SystemText);

        public void RevealInFolder(string path) => throw new Win32Exception(5, SystemText);

        public void OpenUrl(string url) => throw new Win32Exception(5, SystemText);
    }

    /// <summary>Every launch is refused, as the reveal service refuses a program without its full path.</summary>
    private sealed class RefusingReveal : IFileRevealService
    {
        public void OpenFile(string path)
            => throw new LaunchRefusedException("open", "No folder lookup was involved.");

        public void RevealInFolder(string path)
            => throw new LaunchRefusedException("explorer.exe", "The Windows folder lookup returned ''.");

        public void OpenUrl(string url)
            => throw new LaunchRefusedException("open", "No folder lookup was involved.");
    }

    /// <summary>Runs the action with a capturing logger in place and returns what it logged.</summary>
    private static List<LogEvent> Logged(Action action)
    {
        var sink = new CapturingSink();
        var previous = Log.Logger;
        var capturing = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        Log.Logger = capturing;
        try
        {
            action();
        }
        finally
        {
            Log.Logger = previous;
            capturing.Dispose();
        }

        return [.. sink.Events];
    }

    /// <summary>The real reveal service on Windows, with the Windows folder lookup returning nothing.</summary>
    private static (DefaultFileRevealService Service, List<ProcessStartInfo> Started) WithNoWindowsFolder()
    {
        var started = new List<ProcessStartInfo>();
        var service = new DefaultFileRevealService(
            isMacOS: false,
            command =>
            {
                started.Add(command);
                return null;
            },
            windowsFolder: () => string.Empty);
        return (service, started);
    }

    /// <summary>A mirrored folder item's row on the File view, over the given reveal service.</summary>
    private static ResourceRowViewModel FileRow(IFileRevealService reveal, string title, string path)
    {
        var resources = new InMemoryResourceRepository();
        var shell = TestShell.Create(reveal: reveal, resources: resources);
        shell.Projects.NewProjectName = "English Literature";
        shell.Projects.TryCreateProject();
        shell.Projects.Detail!.NewFileTitle = "Jane Eyre";
        shell.Projects.Detail.TryCreateFile();
        var file = shell.Projects.FileDetail!;
        var item = ResourceOpenPathTests.FolderItem(file.File.Id, title, path);
        resources.Add(item);
        file.Refresh();
        return file.Resources.Single(row => row.Resource.Id == item.Id);
    }

    /// <summary>The same item's row on the Desk, over the given reveal service.</summary>
    private static DeskResourceViewModel DeskRow(IFileRevealService reveal, string title, string path)
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var projects = new InMemoryProjectRepository();
        var files = new InMemoryProjectFileRepository();
        var resources = new InMemoryResourceRepository();
        var shell = TestShell.Create(
            tasks: tasks, blocks: blocks, projects: projects, files: files, resources: resources, reveal: reveal);
        var project = Project.Create("Schoolwork", "#7B8FA6", Now);
        projects.Add(project);
        var file = ProjectFile.Create(project.Id, "Reading notes", null, Now);
        files.Add(file);
        resources.Add(ResourceOpenPathTests.FolderItem(file.Id, title, path));
        var task = TaskItem.Create("Read", Now, estimatedDuration: TimeSpan.FromMinutes(90), projectId: project.Id);
        tasks.Add(task);
        var session = CalendarBlock.CreateTaskSession(
            task.Id, TestShell.DesignDate, new TimeOnly(9, 0), new TimeOnly(10, 30), Now);
        blocks.Add(session);
        shell.OpenDesk(session.Id, TestShell.DesignDate);
        var desk = Assert.IsType<DeskViewModel>(shell.ActiveDesk);
        desk.OpenMaterialCommand.Execute(desk.Materials.Single());
        return Assert.Single(desk.OpenFile!.Resources);
    }

    /// <summary>One error, with the refused name and what the lookup returned, and nothing logged twice.</summary>
    private static void AssertTheRefusalIsLogged(List<LogEvent> logged)
    {
        var refusal = Assert.Single(
            logged,
            e => e.Level == LogEventLevel.Error
                && e.MessageTemplate.Text.StartsWith("Refused to start", StringComparison.Ordinal));
        var text = refusal.RenderMessage();
        Assert.Contains("explorer.exe", text, StringComparison.Ordinal);
        Assert.Contains("Windows folder lookup", text, StringComparison.Ordinal);
        Assert.DoesNotContain(
            logged, e => e.MessageTemplate.Text.StartsWith("A launch failed", StringComparison.Ordinal));
    }

    /// <summary>
    /// One error for the failed launch: which resource, its kind, the exception's type and the
    /// system's error code. No exception is attached, and neither the platform's text nor any of
    /// the given strings appears anywhere in the event: the platform writes the launch target into
    /// its message, so the file's path or the web address would ride along with it.
    /// </summary>
    private static LogEvent AssertTheFailureIsLogged(
        List<LogEvent> logged, Resource resource, params string[] mustNotAppear)
    {
        var failure = Assert.Single(
            logged,
            e => e.Level == LogEventLevel.Error
                && e.MessageTemplate.Text.StartsWith("A launch failed", StringComparison.Ordinal));
        Assert.Null(failure.Exception);
        var text = failure.RenderMessage();
        Assert.Contains(resource.Id.Value.ToString(), text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(resource.Kind.ToString(), text, StringComparison.Ordinal);
        Assert.Contains(nameof(Win32Exception), text, StringComparison.Ordinal);
        Assert.Contains("system error 5", text, StringComparison.Ordinal);
        var everything = text + " " + string.Join(" ", failure.Properties.Values.Select(value => value.ToString()));
        Assert.DoesNotContain(SystemText, everything, StringComparison.Ordinal);
        foreach (var hidden in mustNotAppear)
        {
            Assert.DoesNotContain(hidden, everything, StringComparison.OrdinalIgnoreCase);
        }

        return failure;
    }

    // ---- Show in folder refused: Explorer has no full path to start from ----

    [Fact]
    public void OnTheFileView_ARevealWithNoWindowsFolder_ShowsItsSentence_AndTheLogHasTheDetail()
    {
        using var disk = new ResourceOpenPathTests.TempFile("setup.exe");
        var (reveal, started) = WithNoWindowsFolder();
        var row = FileRow(reveal, "setup.exe", disk.Path);

        var logged = Logged(() => row.RevealInFolderCommand.Execute(null));

        Assert.Equal("Couldn't show 'setup.exe' in its folder.", row.OpenNotice);
        Assert.Empty(started);
        AssertTheRefusalIsLogged(logged);
    }

    [Fact]
    public void OnTheDesk_ARevealWithNoWindowsFolder_ShowsTheSameSentence_AndTheLogHasTheDetail()
    {
        using var disk = new ResourceOpenPathTests.TempFile("setup.exe");
        var (reveal, started) = WithNoWindowsFolder();
        var row = DeskRow(reveal, "setup.exe", disk.Path);
        Assert.True(row.CanRevealInFolder);

        var logged = Logged(() => row.RevealInFolderCommand.Execute(null));

        Assert.Equal("Couldn't show 'setup.exe' in its folder.", row.OpenNotice);
        Assert.Empty(started);
        AssertTheRefusalIsLogged(logged);
    }

    // ---- Show in folder failed: the platform threw ----

    [Fact]
    public void OnTheFileView_AFailedReveal_ShowsItsSentence_WithoutThePlatformsWords()
    {
        using var disk = new ResourceOpenPathTests.TempFile("setup.exe");
        var row = FileRow(new FailingReveal(), "setup.exe", disk.Path);

        var logged = Logged(() => row.RevealInFolderCommand.Execute(null));

        Assert.Equal("Couldn't show 'setup.exe' in its folder.", row.OpenNotice);
        AssertTheFailureIsLogged(logged, row.Resource, disk.Path, System.IO.Path.GetFileName(disk.Path));
    }

    [Fact]
    public void OnTheDesk_AFailedReveal_ShowsTheSameSentence_WithoutThePlatformsWords()
    {
        using var disk = new ResourceOpenPathTests.TempFile("setup.exe");
        var row = DeskRow(new FailingReveal(), "setup.exe", disk.Path);

        var logged = Logged(() => row.RevealInFolderCommand.Execute(null));

        Assert.Equal("Couldn't show 'setup.exe' in its folder.", row.OpenNotice);
        AssertTheFailureIsLogged(logged, row.Resource, disk.Path, System.IO.Path.GetFileName(disk.Path));
    }

    // ---- Open failed: the platform threw ----

    [Fact]
    public void OnTheFileView_AFailedOpen_ShowsItsSentence_WithoutThePlatformsWords()
    {
        using var disk = new ResourceOpenPathTests.TempFile("Week 3 reading.md");
        var row = FileRow(new FailingReveal(), "Week 3 reading", disk.Path);

        var logged = Logged(() => row.OpenExternallyCommand.Execute(null));

        Assert.Equal("Couldn't open 'Week 3 reading'.", row.OpenNotice);
        AssertTheFailureIsLogged(logged, row.Resource, disk.Path, System.IO.Path.GetFileName(disk.Path));
    }

    [Fact]
    public void OnTheDesk_AFailedOpen_ShowsTheSameSentence_WithoutThePlatformsWords()
    {
        using var disk = new ResourceOpenPathTests.TempFile("Week 3 reading.md");
        var row = DeskRow(new FailingReveal(), "Week 3 reading", disk.Path);
        Assert.True(row.CanOpen);

        var logged = Logged(() => row.OpenCommand.Execute(null));

        Assert.Equal("Couldn't open 'Week 3 reading'.", row.OpenNotice);
        AssertTheFailureIsLogged(logged, row.Resource, disk.Path, System.IO.Path.GetFileName(disk.Path));
    }

    // ---- What the log keeps of a web address ----

    [Fact]
    public void AFailedLinkOpen_LogsTheSchemeAndHost_AndNothingElseOfTheAddress()
    {
        var link = Resource.CreateLink(
            ProjectFileId.New(),
            "Group notes",
            "https://sam:hunter2@docs.example.com:8443/document/d/1AbC-shared-TOKEN/edit?usp=sharing&key=SECRET#heading",
            Now);
        var opener = new ResourceOpener(new FailingReveal());

        var logged = Logged(
            () => Assert.Equal(OpenOutcome.CouldNotOpen, opener.Open(link, storedAbsolutePath: null).Outcome));

        var failure = AssertTheFailureIsLogged(
            logged, link, "1AbC-shared-TOKEN", "SECRET", "usp=", "document/d", "heading", "Group notes",
            "sam", "hunter2", ":8443");
        Assert.Contains("https://docs.example.com", failure.RenderMessage(), StringComparison.Ordinal);
    }

    // ---- Open refused: cannot happen today, and has its sentence all the same ----

    [Fact]
    public void OnTheFileView_ARefusedOpen_ShowsTheOpenSentence_AndNothingEscapes()
    {
        using var disk = new ResourceOpenPathTests.TempFile("Week 3 reading.md");
        var row = FileRow(new RefusingReveal(), "Week 3 reading", disk.Path);

        row.OpenExternallyCommand.Execute(null);

        Assert.Equal("Couldn't open 'Week 3 reading'.", row.OpenNotice);
    }

    [Fact]
    public void OnTheDesk_ARefusedOpen_ShowsTheOpenSentence_AndNothingEscapes()
    {
        using var disk = new ResourceOpenPathTests.TempFile("Week 3 reading.md");
        var row = DeskRow(new RefusingReveal(), "Week 3 reading", disk.Path);

        row.OpenCommand.Execute(null);

        Assert.Equal("Couldn't open 'Week 3 reading'.", row.OpenNotice);
    }
}
