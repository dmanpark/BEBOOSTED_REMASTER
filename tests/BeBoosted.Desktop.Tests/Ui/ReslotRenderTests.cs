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
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The re-slot proposal as the Today list renders it: the usual proposal row carrying the
/// "Re-slot · 40 min left" label, and a Why that names the Needs-more-time it came from.
/// Design date: Tuesday 11 August 2026, the clock at 14:10.
/// </summary>
public sealed class ReslotRenderTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;
    private static readonly DateOnly Friday = Today.AddDays(3);

    private sealed record Scenario(MainWindow Window, ShellViewModel Shell);

    /// <summary>
    /// A Today list in the shape of the reference frame: two pending sessions, two Inbox
    /// tasks, and "Read 1 paper" whose lunchtime session was just recorded "Needs more
    /// time" with 40 minutes left, through its own row.
    /// </summary>
    private static Scenario CreateScenario(int width, int height)
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var now = new FakeClock(Today).Now;

        TaskItem Add(string title, int minutes, DateOnly? deadline)
        {
            var task = TaskItem.Create(
                title, now, estimatedDuration: TimeSpan.FromMinutes(minutes), deadline: deadline);
            tasks.Add(task);
            return task;
        }

        var paper = Add("Read 1 paper", 60, null);
        var draft = Add("Draft §2.1", 300, Friday);
        var lab = Add("Lab app", 45, Friday);
        Add("Morning run — 5 km", 45, Friday);
        Add("Email Ms. Rivera", 75, Today.AddDays(6));
        var session = CalendarBlock.CreateTaskSession(
            paper.Id, Today, new TimeOnly(12, 30), new TimeOnly(13, 30), now);
        blocks.Add(session);
        blocks.Add(CalendarBlock.CreateTaskSession(
            draft.Id, Today, new TimeOnly(15, 0), new TimeOnly(16, 30), now));
        blocks.Add(CalendarBlock.CreateTaskSession(
            lab.Id, Today, new TimeOnly(17, 0), new TimeOnly(17, 45), now));

        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();

        var row = shell.Calendar.Daily.ScheduledRows.Single(candidate => candidate.BlockId == session.Id);
        row.RemainingMinutes = 40;
        row.RecordNeedsMoreTimeCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        return new Scenario(window, shell);
    }

    [AvaloniaFact]
    public void TheTodayProposalsWhy_NamesTheNeedsMoreTimeItCameFrom()
    {
        var scenario = CreateScenario(1440, 960);
        var window = scenario.Window;
        var actions = window.GetVisualDescendants().OfType<Button>().Single(button =>
            button.IsEffectivelyVisible
            && AutomationProperties.GetName(button) == "Proposal actions for Read 1 paper");

        var point = actions.TranslatePoint(
            new Point(actions.Bounds.Width / 2, actions.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        var flyout = Assert.IsType<Flyout>(actions.Flyout);
        Assert.True(flyout.IsOpen, "The proposal's actions did not open.");
        var content = Assert.IsAssignableFrom<Control>(flyout.Content);
        TopLevel.GetTopLevel(content)?.CaptureRenderedFrame();

        var visibleTexts = content.GetVisualDescendants().OfType<TextBlock>()
            .Where(block => block.IsEffectivelyVisible)
            .Select(block => block.Text)
            .ToList();
        Assert.Contains("SOURCE", visibleTexts);
        Assert.Contains("Needs more time on Tue · 40 min left", visibleTexts);
        flyout.Hide();
        window.Close();
    }

    [AvaloniaFact]
    public void CaptureReslotReferenceScreens()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scenario = CreateScenario(width, height);
            var frame = scenario.Window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(
                Path.Combine(directory!, $"daily-reslot-{width}x{height}.png"),
                new PngBitmapEncoderOptions());
            scenario.Window.Close();
        }
    }
}
