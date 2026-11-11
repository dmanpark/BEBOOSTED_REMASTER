using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The coverage rule and its label as they render: both segments and the exact label for
/// an underfunded task, one plain rule for a covered one, nothing without coverage.
/// Design date: Tuesday 11 August 2026, so "Fri" is the 14th.
/// </summary>
public sealed class CoverageRenderTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;
    private static readonly DateOnly Friday = Today.AddDays(3);

    private sealed record Scenario(MainWindow Window, ShellViewModel Shell);

    private static Scenario CreateScenario(int width, int height, bool scheduleToday)
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var now = new FakeClock(Today).Now;

        TaskItem Add(string title, int? minutes, DateOnly? deadline)
        {
            var task = TaskItem.Create(
                title, now,
                estimatedDuration: minutes is { } m ? TimeSpan.FromMinutes(m) : null,
                deadline: deadline);
            tasks.Add(task);
            return task;
        }

        var draft = Add("Draft §2.1", 300, Friday);
        var lab = Add("Lab app", 45, Friday);
        var run = Add("Morning run — 5 km", 45, Friday);
        Add("Email Ms. Rivera", 75, Today.AddDays(6));
        Add("Read for pleasure", null, null);
        Add("Thesis chapter", 600, Today.AddDays(60));

        if (scheduleToday)
        {
            blocks.Add(CalendarBlock.CreateTaskSession(
                draft.Id, Today, new TimeOnly(16, 0), new TimeOnly(18, 0), now));
            blocks.Add(CalendarBlock.CreateTaskSession(
                lab.Id, Today, new TimeOnly(18, 30), new TimeOnly(19, 15), now));
        }
        else
        {
            // A Done session leaves nothing remaining: covered, though still in the Inbox.
            var done = CalendarBlock.CreateTaskSession(
                run.Id, Today.AddDays(-1), new TimeOnly(7, 0), new TimeOnly(7, 45), now);
            done.RecordOutcome(BlockOutcome.Done, now);
            blocks.Add(done);
        }

        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        return new Scenario(window, shell);
    }

    private static IReadOnlyList<CoverageRuleView> VisibleRules(Window window)
        => window.GetVisualDescendants().OfType<CoverageRuleView>()
            .Where(view => view.IsEffectivelyVisible).ToList();

    private static Border Part(CoverageRuleView view, string name) => Part<Border>(view, name);

    private static T Part<T>(CoverageRuleView view, string name)
        where T : Control
        => view.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static TextBlock Label(CoverageRuleView view)
        => view.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Name == "CoverageLabel");

    private static CoverageRuleView RuleFor<TRow>(Window window, string text)
        where TRow : class, ICoverageRow
        => VisibleRules(window).Single(
            view => view.DataContext is TRow { CoverageText: var t } && t == text);

    [AvaloniaFact]
    public void AnUnderfundedInboxRow_RendersBothSegmentsAndTheExactLabel()
    {
        var scenario = CreateScenario(1280, 800, scheduleToday: false);
        scenario.Shell.ToggleInboxCommand.Execute(null);
        scenario.Window.CaptureRenderedFrame();

        var view = RuleFor<TaskRowViewModel>(scenario.Window, "0 min of 5 h before Fri");

        Assert.True(Part(view, "CoveredShare").IsEffectivelyVisible);
        Assert.True(Part(view, "Shortfall").IsEffectivelyVisible);
        Assert.True(Label(view).IsEffectivelyVisible);
        Assert.Equal("0 min of 5 h before Fri", Label(view).Text);
        scenario.Window.Close();
    }

    [AvaloniaFact]
    public void ACoveredInboxRow_RendersOneSegmentAndNoLabel()
    {
        var scenario = CreateScenario(1280, 800, scheduleToday: false);
        scenario.Shell.ToggleInboxCommand.Execute(null);
        scenario.Window.CaptureRenderedFrame();

        var covered = VisibleRules(scenario.Window)
            .Single(view => view.DataContext is TaskRowViewModel { Title: "Morning run — 5 km" });

        var share = Part(covered, "CoveredShare");
        Assert.True(share.IsEffectivelyVisible);
        Assert.True(share.Bounds.Width > 0);
        Assert.False(Part(covered, "Shortfall").IsEffectivelyVisible);
        Assert.False(Label(covered).IsEffectivelyVisible);
        scenario.Window.Close();
    }

    [AvaloniaFact]
    public void AnInboxRowWithoutCoverage_RendersItsRuleHidden_WhereAnUnderfundedRowRendersItVisible()
    {
        var scenario = CreateScenario(1280, 800, scheduleToday: false);
        scenario.Shell.ToggleInboxCommand.Execute(null);
        scenario.Window.CaptureRenderedFrame();

        // The same query for both rows: the rule view hosted by that task's Inbox row.
        CoverageRuleView RuleOf(string title) => scenario.Window.GetVisualDescendants()
            .OfType<CoverageRuleView>()
            .Single(view => view.DataContext is TaskRowViewModel row && row.Title == title);

        Assert.True(RuleOf("Draft §2.1").IsEffectivelyVisible);
        Assert.False(RuleOf("Read for pleasure").IsEffectivelyVisible);
        scenario.Window.Close();
    }

    [AvaloniaFact]
    public void AFarDeadlineInboxRow_RendersBothSegmentsButNoLabel()
    {
        var scenario = CreateScenario(1280, 800, scheduleToday: false);
        scenario.Shell.ToggleInboxCommand.Execute(null);
        scenario.Window.CaptureRenderedFrame();

        var far = VisibleRules(scenario.Window)
            .Single(view => view.DataContext is TaskRowViewModel { Title: "Thesis chapter" });

        Assert.True(Part(far, "Shortfall").IsEffectivelyVisible);
        Assert.False(Label(far).IsEffectivelyVisible);
        scenario.Window.Close();
    }

    [AvaloniaFact]
    public void ADailySessionRow_SplitsTheRuleByTheScheduledShare()
    {
        var scenario = CreateScenario(1440, 960, scheduleToday: true);
        scenario.Window.CaptureRenderedFrame();

        var view = RuleFor<DailyRowViewModel>(scenario.Window, "2 h of 5 h before Fri");

        var share = Part(view, "CoveredShare");
        var shortfall = Part(view, "Shortfall");
        Assert.True(share.Bounds.Width > 0 && shortfall.Bounds.Width > 0);
        var total = share.Bounds.Width + shortfall.Bounds.Width;
        Assert.Equal(0.4, share.Bounds.Width / total, 2);
        Assert.Equal(2, share.Bounds.Height);
        scenario.Window.Close();
    }

    [AvaloniaFact]
    public void TheAccessibleSentenceIsTheRulesNameAndNothingElseInTheViewIsExposed()
    {
        var scenario = CreateScenario(1280, 800, scheduleToday: false);
        scenario.Shell.ToggleInboxCommand.Execute(null);
        scenario.Window.CaptureRenderedFrame();

        // An underfunded row (label shown), a covered row and a far-deadline row (no label):
        // each exposes its sentence exactly once, as the name of the rule host.
        foreach (var title in new[] { "Draft §2.1", "Morning run — 5 km", "Thesis chapter" })
        {
            var view = scenario.Window.GetVisualDescendants().OfType<CoverageRuleView>()
                .Single(v => v.DataContext is TaskRowViewModel row && row.Title == title);
            var row = Assert.IsType<TaskRowViewModel>(view.DataContext);
            var host = Part<Panel>(view, "RuleHost");

            Assert.False(string.IsNullOrEmpty(row.CoverageAccessibleText));
            Assert.Equal(row.CoverageAccessibleText, AutomationProperties.GetName(host));
            Assert.Equal(AccessibilityView.Content, AutomationProperties.GetAccessibilityView(host));

            // Nothing else carries the name, and the decorative parts are raw-view only.
            Assert.Null(AutomationProperties.GetName(view.GetVisualDescendants().OfType<StackPanel>().First()));
            Assert.Equal(AccessibilityView.Raw, AutomationProperties.GetAccessibilityView(Label(view)));
            Assert.Equal(AccessibilityView.Raw, AutomationProperties.GetAccessibilityView(Part(view, "CoveredShare")));
            Assert.Equal(AccessibilityView.Raw, AutomationProperties.GetAccessibilityView(Part(view, "Shortfall")));
        }

        scenario.Window.Close();
    }

    [AvaloniaFact]
    public void CaptureCoverageReferenceScreens()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var inbox = CreateScenario(width, height, scheduleToday: false);
            inbox.Shell.ToggleInboxCommand.Execute(null);
            Capture(inbox.Window, directory!, $"inbox-coverage-{width}x{height}.png");
            inbox.Window.Close();

            var daily = CreateScenario(width, height, scheduleToday: true);
            Capture(daily.Window, directory!, $"daily-coverage-{width}x{height}.png");
            daily.Window.Close();
        }
    }

    private static void Capture(MainWindow window, string directory, string fileName)
    {
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, fileName), new PngBitmapEncoderOptions());
    }
}
