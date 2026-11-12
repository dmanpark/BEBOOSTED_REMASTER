using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The Week allocation bar as rendered (Task E4): a 4px bar in the row the Sort projects
/// action already holds under the Week header, its segments end to end in the project
/// accents, No project in graphite, mono pencil-gray labels beneath. Design date: Tuesday
/// 11 August 2026; the visible week runs Monday 10 to Sunday 16 August.
/// </summary>
public sealed class WeekAllocationUiTests
{
    private static readonly DateOnly Monday = new(2026, 8, 10);

    private sealed record Scene(ShellViewModel Shell, MainWindow Window);

    /// <summary>
    /// DECA, Thesis and Lab plus unfiled work, each scheduled for the given minutes this week
    /// (zero schedules nothing). The window opens on the Week.
    /// </summary>
    private static Scene Show(
        int deca = 360, int thesis = 240, int lab = 120, int noProject = 120,
        int width = 1440, int height = 960)
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var now = clock.Now;
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var projects = new InMemoryProjectRepository();
        var day = 0;

        void Add(string title, Project? project, int minutes)
        {
            var task = TaskItem.Create(title, now, projectId: project?.Id);
            tasks.Add(task);
            // Sessions of up to three hours, one a day across the week, from 9 AM.
            for (var left = minutes; left > 0; left -= 180)
            {
                var start = new TimeOnly(9, 0);
                blocks.Add(CalendarBlock.CreateTaskSession(
                    task.Id, Monday.AddDays(day++ % 7), start, start.AddMinutes(Math.Min(left, 180)), now));
            }
        }

        foreach (var (name, accent, minutes) in new[]
            { ("DECA", "#C2803F", deca), ("Thesis", "#7B8FA6", thesis), ("Lab", "#8B9B6E", lab) })
        {
            var project = Project.Create(name, accent, now);
            projects.Add(project);
            Add($"{name} work", project, minutes);
        }

        Add("Laundry", null, noProject);
        var shell = TestShell.Create(tasks: tasks, blocks: blocks, projects: projects, clock: clock);
        shell.Calendar.ViewKind = CalendarViewKind.Week;
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        Render(window);
        return new Scene(shell, window);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    private static Control Bar(Window window)
        => window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "WeekAllocationBar");

    private static Button WeekAction(Window window)
        => window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SortProjectsButton");

    private static List<Border> Segments(Window window)
        => Bar(window).GetVisualDescendants().OfType<Border>().Where(b => b.Name == "AllocationSegment").ToList();

    private static List<TextBlock> Labels(Window window)
        => Bar(window).GetVisualDescendants().OfType<TextBlock>().Where(t => t.Name == "SegmentLabel").ToList();

    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    /// <summary>A label counts as shown only when it is visible and drawn (not faded out).</summary>
    private static bool IsShown(TextBlock label) => label.IsEffectivelyVisible && label.Opacity > 0;

    [AvaloniaFact]
    public void TheBar_SitsInTheSortProjectsRow_LeftOfTheAction()
    {
        var scene = Show();
        var bar = Bar(scene.Window);
        var action = WeekAction(scene.Window);
        Assert.True(bar.IsEffectivelyVisible);
        Assert.True(action.IsEffectivelyVisible);

        // One row, not a second one: the row that holds the action is a direct child of the
        // Calendar's dock, holds the bar too, and the two sit side by side on the same line.
        var row = action.GetVisualAncestors().OfType<Border>().First(b => b.IsVisualAncestorOf(bar));
        Assert.IsType<DockPanel>(row.GetVisualParent());
        var barTop = bar.TranslatePoint(new Point(0, 0), scene.Window);
        var actionTop = action.TranslatePoint(new Point(0, 0), scene.Window);
        Assert.NotNull(barTop);
        Assert.NotNull(actionTop);
        Assert.True(
            barTop.Value.Y < actionTop.Value.Y + action.Bounds.Height
                && actionTop.Value.Y < barTop.Value.Y + bar.Bounds.Height,
            "the bar and the action share one line");
        var barRight = bar.TranslatePoint(new Point(bar.Bounds.Width, 0), scene.Window);
        var actionLeft = action.TranslatePoint(new Point(0, 0), scene.Window);
        Assert.NotNull(barRight);
        Assert.NotNull(actionLeft);
        Assert.True(barRight.Value.X <= actionLeft.Value.X, "the action sits at the bar's right");
        Assert.True(bar.Bounds.Width > 600, "the bar fills the row's width beside the action");
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheSegments_FillTheBar_InProportion_InTheProjectAccents_AndGraphite()
    {
        var scene = Show();
        var segments = Segments(scene.Window);
        var host = segments[0].GetVisualAncestors().OfType<ItemsControl>().First();

        Assert.Equal(4, segments.Count);
        Assert.All(segments, s => Assert.Equal(4, s.Bounds.Height));
        Assert.Equal(host.Bounds.Width, segments.Sum(s => s.Bounds.Width), 3);
        var expected = new[] { 360d, 240, 120, 120 }.Select(m => m / 840 * host.Bounds.Width).ToList();
        for (var i = 0; i < segments.Count; i++)
        {
            Assert.InRange(segments[i].Bounds.Width, expected[i] - 1, expected[i] + 1);
        }

        // End to end, no gaps: each segment starts where the previous one ends.
        var lefts = segments.Select(s => s.TranslatePoint(new Point(0, 0), host)?.X ?? double.NaN).ToList();
        Assert.Equal(0, lefts[0], 3);
        for (var i = 1; i < segments.Count; i++)
        {
            Assert.Equal(lefts[i - 1] + segments[i - 1].Bounds.Width, lefts[i], 3);
        }

        Assert.Equal(
            [Color.Parse("#C2803F"), Color.Parse("#7B8FA6"), Color.Parse("#8B9B6E"), Color.Parse("#20231F")],
            segments.Select(s => ColorOf(s.Background)));
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheLabels_AreMonoPencilGray_AtTheMetaSize_UnderTheirSegments()
    {
        var scene = Show();
        var segments = Segments(scene.Window);
        var labels = Labels(scene.Window);

        Assert.Equal(
            ["DECA 6 h", "Thesis 4 h", "Lab 2 h", "No project 2 h"],
            labels.Select(l => l.Text));
        Assert.All(labels, label =>
        {
            Assert.True(IsShown(label));
            Assert.Contains("IBM Plex Mono", label.FontFamily.ToString(), StringComparison.Ordinal);
            Assert.Equal(11, label.FontSize);
            Assert.Equal(Color.Parse("#73776E"), ColorOf(label.Foreground));
        });
        for (var i = 0; i < labels.Count; i++)
        {
            var segment = segments[i].TranslatePoint(new Point(0, segments[i].Bounds.Height), scene.Window);
            var label = labels[i].TranslatePoint(new Point(0, 0), scene.Window);
            Assert.NotNull(segment);
            Assert.NotNull(label);
            Assert.Equal(segment.Value.X, label.Value.X, 3);
            Assert.True(label.Value.Y > segment.Value.Y, "the label sits beneath its segment");
        }

        scene.Window.Close();
    }

    [AvaloniaFact]
    public void ANarrowSegment_HidesItsLabel_ButTheAccessibleNameStillListsIt()
    {
        var scene = Show(deca: 1200, thesis: 600, lab: 15, noProject: 60);
        var labels = Labels(scene.Window);
        var lab = labels.Single(l => l.Text == "Lab 15 min");
        var labSegment = Segments(scene.Window)[2];

        Assert.True(labSegment.Bounds.Width > 0, "the segment itself is still drawn");
        Assert.True(labSegment.Bounds.Width < lab.Bounds.Width, "the segment is narrower than its label");
        Assert.False(IsShown(lab));
        Assert.True(IsShown(labels.Single(l => l.Text == "DECA 20 h")));
        Assert.Equal(
            "Scheduled hours by project: DECA 20 hours, Thesis 10 hours, Lab 15 minutes, no project 1 hour",
            AutomationProperties.GetName(Bar(scene.Window)));
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheBar_CarriesTheAccessibleName_AndItsPartsAreRawView()
    {
        var scene = Show();
        var bar = Bar(scene.Window);

        Assert.Equal(
            "Scheduled hours by project: DECA 6 hours, Thesis 4 hours, Lab 2 hours, no project 2 hours",
            AutomationProperties.GetName(bar));
        Assert.Equal(AccessibilityView.Content, AutomationProperties.GetAccessibilityView(bar));
        // Through the peer a screen reader actually reaches, not just the attached properties.
        var peer = ControlAutomationPeer.CreatePeerForElement(bar);
        Assert.True(peer.IsContentElement(), "the bar is exposed as a content element");
        Assert.Equal(
            "Scheduled hours by project: DECA 6 hours, Thesis 4 hours, Lab 2 hours, no project 2 hours",
            peer.GetName());
        Assert.All(Segments(scene.Window), s => Assert.Equal(AccessibilityView.Raw, AutomationProperties.GetAccessibilityView(s)));
        Assert.All(Labels(scene.Window), l => Assert.Equal(AccessibilityView.Raw, AutomationProperties.GetAccessibilityView(l)));
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void OnAnEmptyWeek_TheBarIsAbsent_AndTheRowStillHoldsTheAction()
    {
        var scene = Show(deca: 0, thesis: 0, lab: 0, noProject: 0);

        Assert.False(Bar(scene.Window).IsEffectivelyVisible);
        Assert.True(WeekAction(scene.Window).IsEffectivelyVisible);
        scene.Window.Close();
    }

    /// <summary>The row under the Week header that holds the Sort projects action (and the bar).</summary>
    private static Border WeekRow(Window window)
        => WeekAction(window).GetVisualAncestors().OfType<Border>().First(b => b.GetVisualParent() is DockPanel);

    [AvaloniaFact]
    public void TheRow_KeepsOneHeight_WithAndWithoutTheBar_SoTheWeekCanvasDoesNotJump()
    {
        var empty = Show(deca: 0, thesis: 0, lab: 0, noProject: 0);
        var emptyRow = WeekRow(empty.Window);
        var emptyBottom = emptyRow.TranslatePoint(new Point(0, emptyRow.Bounds.Height), empty.Window);
        Assert.False(Bar(empty.Window).IsEffectivelyVisible);

        var scheduled = Show();
        var scheduledRow = WeekRow(scheduled.Window);
        var scheduledBottom = scheduledRow.TranslatePoint(new Point(0, scheduledRow.Bounds.Height), scheduled.Window);
        Assert.True(Bar(scheduled.Window).IsEffectivelyVisible);

        Assert.NotNull(emptyBottom);
        Assert.NotNull(scheduledBottom);
        // The row is the E3 action-only row on both weeks: what follows it starts at the same y.
        Assert.Equal(emptyRow.Bounds.Height, scheduledRow.Bounds.Height, 3);
        Assert.Equal(emptyBottom.Value.Y, scheduledBottom.Value.Y, 3);
        // And the labels are whole inside it: none is clipped by the row.
        var rowBottom = scheduledBottom.Value.Y - scheduledRow.Padding.Bottom;
        Assert.All(Labels(scheduled.Window), label =>
        {
            var labelBottom = label.TranslatePoint(new Point(0, label.Bounds.Height), scheduled.Window);
            Assert.NotNull(labelBottom);
            Assert.True(labelBottom.Value.Y <= rowBottom + 0.001, $"label bottom {labelBottom.Value.Y} within row content bottom {rowBottom}");
        });
        empty.Window.Close();
        scheduled.Window.Close();
    }

    [AvaloniaFact]
    public void CaptureWeekAllocationScreens()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scene = Show(width: width, height: height);
            var frame = scene.Window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(Path.Combine(directory!, $"week-allocation-{width}x{height}.png"), new PngBitmapEncoderOptions());
            scene.Window.Close();
        }
    }
}
