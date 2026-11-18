using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.Tests.ViewModels;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The project sort as rendered (Task E3, part 2): the Week action under the header, pressed
/// with the pointer; the overlay on the Priority Sort surface with accent-edged project cards;
/// the tiered result. Design date: Tuesday 11 August 2026.
/// </summary>
public sealed class ProjectSortUiTests
{
    private static readonly DateOnly Monday = new(2026, 8, 10);

    private sealed record Shown(MainWindow Window, ShellProjectSortTests.Scene Scene);

    private static Shown Show(ShellProjectSortTests.Scene scene, int width = 1440, int height = 960)
    {
        var window = new MainWindow { DataContext = scene.Shell, Width = width, Height = height };
        window.Show();
        Render(window);
        return new Shown(window, scene);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A real press and release over the control's centre.</summary>
    private static void Click(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.NotNull(centre);
        window.MouseDown(centre.Value, MouseButton.Left);
        window.MouseUp(centre.Value, MouseButton.Left);
        Render(window);
    }

    private static Button WeekAction(Window window)
        => window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SortProjectsButton");

    private static PrioritySortView ProjectOverlay(Window window)
        => window.GetVisualDescendants().OfType<PrioritySortView>()
            .Single(view => view.DataContext is ProjectSortViewModel);

    private static IEnumerable<TextBlock> VisibleText(Control root)
        => root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible);

    private static Button CardButton(PrioritySortView overlay, string title)
        => new[] { "LeftCardButton", "RightCardButton" }
            .Select(name => overlay.FindControl<Button>(name))
            .OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == title);

    [AvaloniaFact]
    public void TheWeekAction_OpensTheProjectSort_OnARealClick()
    {
        var shown = Show(ShellProjectSortTests.Create());
        var action = WeekAction(shown.Window);
        Assert.True(action.IsEffectivelyVisible);
        Assert.True(action.IsEffectivelyEnabled);
        Assert.Contains(VisibleText(action), t => t.Text == "Sort projects");

        Click(shown.Window, action);

        Assert.NotNull(shown.Scene.Shell.ActiveProjectSort);
        var overlay = ProjectOverlay(shown.Window);
        Assert.True(overlay.IsEffectivelyVisible);
        Assert.Contains(VisibleText(overlay), t => t.Text == "If only one project moves forward this week,\nwhich should it be?");
        Assert.Contains(VisibleText(overlay), t => t.Text == "Project Sort · This week · Comparison 1");
        shown.Window.Close();
    }

    [AvaloniaFact]
    public void TheWeekAction_IsShownOnWeekOnly()
    {
        var shown = Show(ShellProjectSortTests.Create(week: false));

        Assert.False(WeekAction(shown.Window).IsEffectivelyVisible);

        shown.Scene.Shell.Calendar.ViewKind = CalendarViewKind.Week;
        Render(shown.Window);
        Assert.True(WeekAction(shown.Window).IsEffectivelyVisible);
        shown.Window.Close();
    }

    [AvaloniaFact]
    public void ClickingACard_AnswersIt_AndTheOverlayShowsTheTieredResult()
    {
        var shown = Show(ShellProjectSortTests.Create());
        Click(shown.Window, WeekAction(shown.Window));
        var overlay = ProjectOverlay(shown.Window);

        Click(shown.Window, CardButton(overlay, "Thesis"));

        var sort = shown.Scene.Shell.ActiveProjectSort;
        Assert.NotNull(sort);
        Assert.True(sort.IsFinished);
        var text = VisibleText(overlay).Select(t => t.Text).ToList();
        Assert.Contains("Protect now", text);
        Assert.Contains("Advance next", text);
        Assert.True(text.IndexOf("Thesis") < text.IndexOf("DECA"), "Thesis won, so it is listed first");

        Click(shown.Window, overlay.GetVisualDescendants().OfType<Button>()
            .Single(b => b.IsEffectivelyVisible && b.Content as string == "Done"));
        Assert.Null(shown.Scene.Shell.ActiveProjectSort);
        var action = WeekAction(shown.Window);
        Assert.True(action.IsEffectivelyEnabled); // nothing new, but the week can be re-sorted from scratch
        Assert.Contains(VisibleText(action), t => t.Text == "Re-sort projects");
        shown.Window.Close();
    }

    [AvaloniaFact]
    public void TheProjectCards_DrawTheAccentEdge_AndMonoMetadata()
    {
        var scene = ShellProjectSortTests.Create();
        var slides = scene.Tasks.GetAll().Single(t => t.Title == "DECA slides");
        scene.Blocks.Add(CalendarBlock.CreateTaskSession(
            slides.Id, Monday, new TimeOnly(9, 0), new TimeOnly(15, 0), scene.Clock.Now));
        var shown = Show(scene);
        Click(shown.Window, WeekAction(shown.Window));
        var overlay = ProjectOverlay(shown.Window);

        var deca = CardButton(overlay, "DECA");
        var edge = deca.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "AccentEdge");
        Assert.True(edge.IsEffectivelyVisible);
        Assert.True(edge.Bounds.Width > 0 && edge.Bounds.Height > 0);
        Assert.Equal(Color.Parse("#C2803F"), Assert.IsAssignableFrom<ISolidColorBrush>(edge.Background).Color);
        var metadata = deca.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "ProjectMetadata");
        Assert.Equal("1 open task · 6 h scheduled", metadata.Text);
        Assert.Contains("IBM Plex Mono", metadata.FontFamily.ToString(), StringComparison.Ordinal);
        Assert.True(metadata.FontSize >= 11);

        var thesis = CardButton(overlay, "Thesis");
        var thesisEdge = thesis.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "AccentEdge");
        Assert.Equal(Color.Parse("#7B8FA6"), Assert.IsAssignableFrom<ISolidColorBrush>(thesisEdge.Background).Color);
        Assert.Equal(
            "1 open task · nothing scheduled",
            thesis.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "ProjectMetadata").Text);

        // A project card carries none of the task card's markup.
        Assert.DoesNotContain(VisibleText(deca), t => t.Text == "Due");
        shown.Window.Close();
    }

    [AvaloniaFact]
    public void TheProjectOverlay_OffersNoBuildMyPlanNow_AndKeepsTheTie()
    {
        var shown = Show(ShellProjectSortTests.Create());
        Click(shown.Window, WeekAction(shown.Window));
        var overlay = ProjectOverlay(shown.Window);

        var buttons = overlay.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();
        Assert.DoesNotContain(buttons, b => AutomationProperties.GetName(b) == "Build my plan now (finish early)");
        var tie = Assert.Single(buttons, b => AutomationProperties.GetName(b) == "Too tough to decide (records a tie)");

        Click(shown.Window, tie);

        Assert.True(shown.Scene.Shell.ActiveProjectSort?.IsFinished);
        shown.Window.Close();
    }

    [AvaloniaFact]
    public void D_IsIgnored_WhileTheProjectSortIsOpen()
    {
        // Focus stays behind the overlay, so a block focused before the sort opened still
        // receives the key: the Desk must not open over the sort.
        var scene = ShellProjectSortTests.Create();
        var slides = scene.Tasks.GetAll().Single(t => t.Title == "DECA slides");
        var session = CalendarBlock.CreateTaskSession(
            slides.Id, TestShell.DesignDate, new TimeOnly(15, 0), new TimeOnly(16, 0), scene.Clock.Now);
        scene.Blocks.Add(session);
        scene.Shell.Calendar.Reload();
        var shown = Show(scene);
        var block = shown.Window.GetVisualDescendants().OfType<CalendarBlockView>()
            .Single(view => view.DataContext is CalendarBlockViewModel { IsProposal: false } b && b.Id == session.Id);
        Assert.True(Assert.IsType<CalendarBlockViewModel>(block.DataContext).CanOpenDesk);
        block.Focus();
        Render(shown.Window);
        scene.Shell.StartProjectSortCommand.Execute(null);
        Render(shown.Window);
        Assert.NotNull(scene.Shell.ActiveProjectSort);
        Assert.Same(block, shown.Window.FocusManager?.GetFocusedElement());

        shown.Window.KeyPress(Key.D, RawInputModifiers.None, PhysicalKey.D, "d");
        Render(shown.Window);

        Assert.Null(scene.Shell.ActiveDesk);
        Assert.False(scene.Shell.IsDeskActive);
        Assert.NotNull(scene.Shell.ActiveProjectSort);
        shown.Window.Close();
    }

    [AvaloniaFact]
    public void TheTaskSortCards_StillRenderTheTaskMarkup()
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var shell = TestShell.Create(tasks: TestShell.SeededTasks(clock));
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.StartPrioritySortCommand.Execute(null);
        Render(window);

        var overlay = window.GetVisualDescendants().OfType<PrioritySortView>()
            .Single(view => view.DataContext is PrioritySortViewModel);
        var left = overlay.FindControl<Button>("LeftCardButton");
        Assert.NotNull(left);
        var sort = shell.ActiveSort;
        Assert.NotNull(sort);
        Assert.Equal(sort.LeftCard?.Title, AutomationProperties.GetName(left));
        Assert.Contains(VisibleText(left), t => t.Text == sort.LeftCard?.Title);
        Assert.Contains(VisibleText(left), t => t.Text == sort.LeftCard?.DurationText);
        Assert.DoesNotContain(left.GetVisualDescendants().OfType<Border>(), b => b.Name == "AccentEdge");
        window.Close();
    }

    [AvaloniaFact]
    public void CaptureProjectSortScreens()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800), (1100, 720) })
        {
            var scene = ShellProjectSortTests.Create();
            var now = scene.Clock.Now;
            var slides = scene.Tasks.GetAll().Single(t => t.Title == "DECA slides");
            scene.Blocks.Add(CalendarBlock.CreateTaskSession(
                slides.Id, Monday, new TimeOnly(9, 0), new TimeOnly(12, 0), now));
            scene.Blocks.Add(CalendarBlock.CreateTaskSession(
                slides.Id, Monday.AddDays(2), new TimeOnly(14, 0), new TimeOnly(17, 0), now));
            foreach (var title in new[] { "DECA script", "DECA rehearsal", "DECA binder" })
            {
                scene.Tasks.Add(TaskItem.Create(title, now, projectId: scene.Deca.Id));
            }

            var thesisTask = scene.Tasks.GetAll().Single(t => t.Title == "Thesis §2.1");
            scene.Blocks.Add(CalendarBlock.CreateTaskSession(
                thesisTask.Id, Monday.AddDays(3), new TimeOnly(10, 0), new TimeOnly(12, 0), now));
            scene.Tasks.Add(TaskItem.Create("Thesis §2.2", now, projectId: scene.Thesis.Id));
            scene.Tasks.Add(TaskItem.Create("Thesis figures", now, projectId: scene.Thesis.Id));
            scene.Shell.Calendar.NotifyTasksMutated();

            var shown = Show(scene, width, height);
            Capture(shown.Window, directory!, $"project-sort-week-{width}x{height}.png");
            Click(shown.Window, WeekAction(shown.Window));
            Capture(shown.Window, directory!, $"project-sort-{width}x{height}.png");

            if (width == 1280)
            {
                Click(shown.Window, CardButton(ProjectOverlay(shown.Window), "DECA"));
                Capture(shown.Window, directory!, "project-sort-result-1280x800.png");
            }

            shown.Window.Close();
        }
    }

    private static void Capture(Window window, string directory, string fileName)
    {
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, fileName), new PngBitmapEncoderOptions());
    }
}
