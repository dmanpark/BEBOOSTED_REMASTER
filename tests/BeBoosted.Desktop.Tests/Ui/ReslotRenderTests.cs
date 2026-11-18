using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Prioritization;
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

    /// <summary>
    /// The "stays in your Inbox" sentence is information, so it is shown in the calendar's
    /// neutral toast, uncovered, from a Today row and from a Week block alike, and the failure
    /// bar stays hidden. (The Desk covers this toast and repeats it: DeskViewModelTests.)
    /// </summary>
    [AvaloniaTheory]
    [InlineData(CalendarViewKind.Today)]
    [InlineData(CalendarViewKind.Week)]
    public void WithADraftOpen_TheSentenceShowsInTheNeutralToast_NotTheFailureBar(CalendarViewKind view)
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var now = new FakeClock(Today).Now;
        var paper = TaskItem.Create("Read 1 paper", now, estimatedDuration: TimeSpan.FromMinutes(60));
        tasks.Add(paper);
        tasks.Add(TaskItem.Create("Email Ms. Rivera", now, estimatedDuration: TimeSpan.FromMinutes(15)));
        var session = CalendarBlock.CreateTaskSession(
            paper.Id, Today, new TimeOnly(12, 30), new TimeOnly(13, 30), now);
        blocks.Add(session);
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.Calendar.CreateDraft(PlanningPeriod.ForToday(Today));
        Assert.True(shell.Calendar.HasDraft);
        shell.Calendar.ViewKind = view;

        if (view == CalendarViewKind.Week)
        {
            var block = shell.Calendar.Days.SelectMany(day => day.Blocks)
                .Single(candidate => !candidate.IsProposal && candidate.Id == session.Id);
            block.RemainingMinutes = 40;
            block.RecordNeedsMoreTimeCommand.Execute(null);
        }
        else
        {
            var row = shell.Calendar.Daily.ScheduledRows.Single(candidate => candidate.BlockId == session.Id);
            row.RemainingMinutes = 40;
            row.RecordNeedsMoreTimeCommand.Execute(null);
        }

        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();

        const string Sentence = "A plan draft is open, so the remaining 40 min stays in your Inbox.";
        var text = window.GetVisualDescendants().OfType<TextBlock>().Single(candidate => candidate.Text == Sentence);
        Assert.True(text.IsEffectivelyVisible);
        var toast = text.GetVisualAncestors().OfType<Border>().First();
        var centre = text.TranslatePoint(new Point(text.Bounds.Width / 2, text.Bounds.Height / 2), window)!.Value;
        var hit = ((Visual)window).GetVisualsAt(centre).FirstOrDefault();
        Assert.True(
            hit is not null && (ReferenceEquals(hit, toast) || hit.GetVisualAncestors().Contains(toast)),
            $"the toast's own centre reached {hit?.GetType().Name} #{(hit as Control)?.Name}, so something covers it");
        Assert.False(shell.Calendar.IsUndoAvailable);
        var bar = window.GetVisualDescendants().OfType<Control>().First(control => control.Name == "FailureBar");
        Assert.False(bar.IsEffectivelyVisible);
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
