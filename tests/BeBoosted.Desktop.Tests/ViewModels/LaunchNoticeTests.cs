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

    /// <summary>The value the failed launch logged under <paramref name="name"/>, or null when it logged none.</summary>
    private static object? PropertyOf(LogEvent failure, string name)
        => failure.Properties.TryGetValue(name, out var value) ? Assert.IsType<ScalarValue>(value).Value : null;

    /// <summary>
    /// Everything the event says, with the resource's id taken out: a fresh id is random hex,
    /// so it could hold a run of digits a test means to find nowhere else.
    /// </summary>
    private static string EverythingButTheId(LogEvent failure, Resource resource)
        => (failure.RenderMessage() + " " + string.Join(" ", failure.Properties.Values.Select(value => value.ToString())))
            .Replace(resource.Id.Value.ToString(), string.Empty, StringComparison.OrdinalIgnoreCase);

    /// <summary>Opens the resource over a platform that fails every launch, and returns what was logged.</summary>
    private static List<LogEvent> FailedOpen(Resource resource, string? storedAbsolutePath)
    {
        var opener = new ResourceOpener(new FailingReveal());
        return Logged(
            () => Assert.Equal(OpenOutcome.CouldNotOpen, opener.Open(resource, storedAbsolutePath).Outcome));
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

    // ---- Where the failed launch came from ----

    [Fact]
    public void AFailedFolderItemOpen_NamesItsSourceAsAMirroredFolder_AndItsExtension()
    {
        using var disk = new ResourceOpenPathTests.TempFile("Week 3 reading.md");
        var item = ResourceOpenPathTests.FolderItem(ProjectFileId.New(), "Week 3 reading", disk.Path);

        var failure = AssertTheFailureIsLogged(
            FailedOpen(item, storedAbsolutePath: null), item, disk.Path, "Week 3 reading");

        Assert.Equal("mirrored folder", PropertyOf(failure, "Source"));
        Assert.Equal("md", PropertyOf(failure, "Extension"));
    }

    [Theory]
    [InlineData(ResourceKind.Document, "syllabus.pdf", "pdf")]
    [InlineData(ResourceKind.Image, "diagram.png", "png")]
    public void AFailedStoredFileOpen_NamesItsSourceAsAStoredFile_AndItsExtension(
        ResourceKind kind, string name, string extension)
    {
        using var disk = new ResourceOpenPathTests.TempFile(name);
        var stored = Resource.CreateStored(
            ProjectFileId.New(), kind, "Course reading", name, "Schoolwork/Reading/" + name, Now);

        var failure = AssertTheFailureIsLogged(
            FailedOpen(stored, disk.Path), stored, disk.Path, name, "Course reading", "Schoolwork");

        Assert.Equal("stored file", PropertyOf(failure, "Source"));
        Assert.Equal(extension, PropertyOf(failure, "Extension"));
    }

    [Fact]
    public void AFailedDriveItemOpen_NamesItsSourceAsDrive_WithNoExtension()
    {
        var drive = Resource.CreateFromDrive(
            ProjectFileId.New(),
            "Syllabus",
            "https://drive.google.com/file/d/1AbC-drive-ID/view?usp=drivesdk",
            new DriveItem("1AbC-drive-ID", "application/pdf", Now, null),
            groupId: null,
            Now);

        var failure = AssertTheFailureIsLogged(
            FailedOpen(drive, storedAbsolutePath: null), drive, "1AbC-drive-ID", "drivesdk", "file/d", "Syllabus");

        Assert.Equal("Drive", PropertyOf(failure, "Source"));
        Assert.False(failure.Properties.ContainsKey("Extension"));
        Assert.Contains("https://drive.google.com", failure.RenderMessage(), StringComparison.Ordinal);
    }

    /// <summary>The owner's address: only its scheme and host may reach the log.</summary>
    [Fact]
    public void AFailedWebLinkOpen_NamesItsSourceAsAWebLink_AndKeepsOnlyTheSchemeAndHost()
    {
        var link = Resource.CreateLink(
            ProjectFileId.New(), "Shared reading", "https://user:pass@host:8443/path?token=x", Now);

        var failure = AssertTheFailureIsLogged(FailedOpen(link, storedAbsolutePath: null), link, "Shared reading");

        Assert.Equal("web link", PropertyOf(failure, "Source"));
        Assert.False(failure.Properties.ContainsKey("Extension"));
        var everything = EverythingButTheId(failure, link);
        Assert.Contains("https", everything, StringComparison.Ordinal);
        Assert.Contains("host", everything, StringComparison.Ordinal);
        foreach (var hidden in new[] { "user", "pass", "8443", "/path", "token" })
        {
            Assert.DoesNotContain(hidden, everything, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// An address that does not parse has no scheme and host to keep, so the log keeps nothing of
    /// it. The missing <c>Origin</c> shows that the entry for an unparsed address was the one written.
    /// </summary>
    [Fact]
    public void AFailedOpenOfAnAddressThatDoesNotParse_NamesItsSourceAsAWebLink_AndKeepsNothingOfTheAddress()
    {
        const string address = "my notes?token=x";
        Assert.False(Uri.TryCreate(address, UriKind.Absolute, out _));
        Assert.False(Uri.TryCreate("https://" + address, UriKind.Absolute, out _)); // as the opener reads it
        var link = Resource.CreateLink(ProjectFileId.New(), "Shared reading", address, Now);

        var failure = AssertTheFailureIsLogged(
            FailedOpen(link, storedAbsolutePath: null), link, "notes", "token", "Shared reading");

        Assert.Equal("web link", PropertyOf(failure, "Source"));
        Assert.False(failure.Properties.ContainsKey("Extension"));
        Assert.False(failure.Properties.ContainsKey("Origin"));
    }

    // ---- What the log keeps of a local file's name: its extension, and nothing else ----

    [Theory]
    [InlineData("Syllabus.PDF", "pdf")]
    [InlineData("analysis.ipynb", "ipynb")]
    [InlineData("backup.tar.gz", "gz")]
    [InlineData("notes.abcdefghij", "abcdefghij")] // ten: the longest kept
    [InlineData("notes.abcdefghijkl", "(other)")] // twelve
    [InlineData("notes.p_df", "(other)")]
    [InlineData("notes.pdé", "(other)")] // a letter, but not an ASCII one
    [InlineData("README", "(none)")]
    [InlineData("report.pdf.", "pdf")] // Windows ignores the trailing dot, and so does the opener
    [InlineData("notes.abcdefghijk", "(other)")] // eleven: one past the longest kept
    [InlineData("notes.ABCDEFGHIJ", "abcdefghij")] // ten, lower-cased
    [InlineData(".gitignore", "gitignore")] // a dot-only name: the owner's rule as written
    public void AFailedLaunch_LogsTheExtensionOfThePathItLaunched(string name, string extension)
    {
        using var disk = new ResourceOpenPathTests.TempFile(name);
        var stored = Resource.CreateStored(
            ProjectFileId.New(), ResourceKind.Document, "Course reading", name, "Schoolwork/" + name, Now);

        var failure = AssertTheFailureIsLogged(FailedOpen(stored, disk.Path), stored, disk.Path, name);

        Assert.Equal(extension, PropertyOf(failure, "Extension"));
    }

    /// <summary>
    /// A name holding <c>:</c> names a stream, and what follows its last dot is the stream's name,
    /// not the file's type: the opener reads no type from it, and neither does the log.
    /// </summary>
    [Fact]
    public void AFailedLaunchOfAStream_LogsNoExtensionFromTheStreamsName()
    {
        using var disk = new ResourceOpenPathTests.TempFile("setup.exe");
        var stream = disk.Path + ":notes.txt";
        System.IO.File.WriteAllText(stream, "bytes");
        var stored = Resource.CreateStored(
            ProjectFileId.New(), ResourceKind.Document, "Setup", "setup.exe", "Schoolwork/setup.exe", Now);

        var failure = AssertTheFailureIsLogged(FailedOpen(stored, stream), stored, stream, "notes.txt");

        Assert.Equal("(other)", PropertyOf(failure, "Extension"));
    }

    /// <summary>A dot in a folder above the file is not the file's: the extension is read from its name alone.</summary>
    [Fact]
    public void AFailedLaunchOfANameWithNoExtension_UnderADottedFolder_LogsNone()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"beboosted-open-{Guid.NewGuid():N}");
        var folder = System.IO.Path.Combine(root, "a.b");
        var path = System.IO.Path.Combine(folder, "README");
        System.IO.Directory.CreateDirectory(folder);
        System.IO.File.WriteAllText(path, "bytes");
        try
        {
            var stored = Resource.CreateStored(
                ProjectFileId.New(), ResourceKind.Document, "Course reading", "README", "Schoolwork/README", Now);

            var failure = AssertTheFailureIsLogged(FailedOpen(stored, path), stored, path, "a.b", "README");

            Assert.Equal("(none)", PropertyOf(failure, "Extension"));
        }
        finally
        {
            System.IO.Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AFailedFolderItemReveal_NamesItsSourceAsAMirroredFolder_AndItsExtension()
    {
        using var disk = new ResourceOpenPathTests.TempFile("setup.exe");
        var item = ResourceOpenPathTests.FolderItem(ProjectFileId.New(), "Installer", disk.Path);
        var opener = new ResourceOpener(new FailingReveal());

        var logged = Logged(
            () => Assert.Equal(OpenOutcome.CouldNotReveal, opener.Reveal(item, storedAbsolutePath: null).Outcome));

        var failure = AssertTheFailureIsLogged(logged, item, disk.Path, "setup.exe", "Installer");
        Assert.Equal("mirrored folder", PropertyOf(failure, "Source"));
        Assert.Equal("exe", PropertyOf(failure, "Extension"));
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
