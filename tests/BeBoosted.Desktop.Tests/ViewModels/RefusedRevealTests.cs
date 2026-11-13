using System.Collections.Concurrent;
using System.Diagnostics;
using BeBoosted.Desktop.Platform;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Show in folder when Explorer has no full path to start from: the Windows folder lookup came
/// back empty, so the reveal service refuses the bare name. The user reads one plain sentence,
/// the same on the File view and on the Desk, and never the refusal's own words; the detail goes
/// to the log. These tests replace the process-wide logger to read what was logged.
/// </summary>
[Collection(GlobalLoggerCollection.Name)]
public sealed class RefusedRevealTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 11, 14, 10, 0, TimeSpan.Zero);

    private sealed class CapturingSink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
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

    private static void AssertTheLogHasTheDetail(List<LogEvent> logged)
    {
        var refusal = Assert.Single(logged, e => e.Level == LogEventLevel.Error);
        var text = refusal.RenderMessage();
        Assert.Contains("explorer.exe", text, StringComparison.Ordinal);
        Assert.Contains("Windows folder lookup", text, StringComparison.Ordinal);
    }

    [Fact]
    public void OnTheFileView_ARevealWithNoWindowsFolder_ShowsItsSentence_AndTheLogHasTheDetail()
    {
        using var disk = new ResourceOpenPathTests.TempFile("setup.exe");
        var (reveal, started) = WithNoWindowsFolder();
        var resources = new InMemoryResourceRepository();
        var shell = TestShell.Create(reveal: reveal, resources: resources);
        shell.Projects.NewProjectName = "English Literature";
        shell.Projects.TryCreateProject();
        shell.Projects.Detail!.NewFileTitle = "Jane Eyre";
        shell.Projects.Detail.TryCreateFile();
        var file = shell.Projects.FileDetail!;
        var item = ResourceOpenPathTests.FolderItem(file.File.Id, "setup.exe", disk.Path);
        resources.Add(item);
        file.Refresh();
        var row = file.Resources.Single(r => r.Resource.Id == item.Id);

        var logged = Logged(() => row.RevealInFolderCommand.Execute(null));

        Assert.Equal("Couldn't show 'setup.exe' in its folder.", row.OpenNotice);
        Assert.Empty(started);
        AssertTheLogHasTheDetail(logged);
    }

    [Fact]
    public void OnTheDesk_ARevealWithNoWindowsFolder_ShowsTheSameSentence_AndTheLogHasTheDetail()
    {
        using var disk = new ResourceOpenPathTests.TempFile("setup.exe");
        var (reveal, started) = WithNoWindowsFolder();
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
        resources.Add(ResourceOpenPathTests.FolderItem(file.Id, "setup.exe", disk.Path));
        var task = TaskItem.Create("Read", Now, estimatedDuration: TimeSpan.FromMinutes(90), projectId: project.Id);
        tasks.Add(task);
        var session = CalendarBlock.CreateTaskSession(
            task.Id, TestShell.DesignDate, new TimeOnly(9, 0), new TimeOnly(10, 30), Now);
        blocks.Add(session);
        shell.OpenDesk(session.Id, TestShell.DesignDate);
        var desk = Assert.IsType<DeskViewModel>(shell.ActiveDesk);
        desk.OpenMaterialCommand.Execute(desk.Materials.Single());
        var row = Assert.Single(desk.OpenFile!.Resources);
        Assert.True(row.CanRevealInFolder);

        var logged = Logged(() => row.RevealInFolderCommand.Execute(null));

        Assert.Equal("Couldn't show 'setup.exe' in its folder.", row.OpenNotice);
        Assert.Empty(started);
        AssertTheLogHasTheDetail(logged);
    }
}
