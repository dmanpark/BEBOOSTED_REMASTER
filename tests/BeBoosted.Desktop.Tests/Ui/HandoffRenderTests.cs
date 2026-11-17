using System.Globalization;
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
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The NOTE tab and the "Where I stopped" field as the two surfaces render them. The tab
/// sits inside the top edge of the block or row whose task has a note waiting — never above
/// it, where adjacent timeline blocks touch — and the field heads the secondary outcome
/// flyout. Design date: Tuesday 11 August 2026, the clock at 14:10.
/// </summary>
public sealed class HandoffRenderTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;
    private static readonly DateOnly Monday = Today.AddDays(-1);
    private static readonly DateOnly Wednesday = Today.AddDays(1);

    private const string Stopped = "stopped at §2.3, the proof needs the lemma";
    private const string TabName = "Note from Mon, Aug 10: " + Stopped;
    private const string Placeholder = "Where I stopped (optional)";

    private sealed record Scenario(
        MainWindow Window,
        ShellViewModel Shell,
        CalendarBlock Draft,
        CalendarBlock ExperimentPrep,
        CalendarBlock DataCleaning,
        CalendarBlock LabApp,
        CalendarBlock Email);

    /// <summary>"FROM {Tue, Nov 4}" is culture-formatted; these tests read it in en-US.</summary>
    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    /// <summary>
    /// A week in the shape of the reference frame: "Draft §2.1" finished on Monday with a
    /// note and picked up again this afternoon for 90 minutes, right under "Data cleaning",
    /// which it touches; "Experiment prep" the same way in one-hour sessions and "Email Ms.
    /// Rivera" in half-hour ones; other sessions with no note. Today's sessions are all
    /// still ahead of 14:10, so no "Needs outcome" chip crowds the titles.
    /// </summary>
    private static Scenario CreateScenario(CalendarViewKind view, int width, int height)
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var now = new FakeClock(Today).Now;

        CalendarBlock Session(TaskItem task, DateOnly date, int startHour, int startMinute, int minutes)
        {
            var start = new TimeOnly(startHour, startMinute);
            var block = CalendarBlock.CreateTaskSession(task.Id, date, start, start.AddMinutes(minutes), now);
            blocks.Add(block);
            return block;
        }

        TaskItem Add(string title)
        {
            var task = TaskItem.Create(title, now, estimatedDuration: TimeSpan.FromMinutes(90));
            tasks.Add(task);
            return task;
        }

        Session(Add("Literature review"), Monday, 8, 0, 60);
        var draft = Add("Draft §2.1");
        var mondayDraft = Session(draft, Monday, 9, 0, 90);
        Session(Add("Methods outline"), Monday, 10, 30, 60);
        var experiment = Add("Experiment prep");
        var mondayExperiment = Session(experiment, Monday, 12, 0, 60);
        var email = Add("Email Ms. Rivera");
        var mondayEmail = Session(email, Monday, 13, 0, 30);
        var dataCleaning = Session(Add("Data cleaning"), Today, 14, 0, 60);
        var tuesdayDraft = Session(draft, Today, 15, 0, 90);
        var tuesdayEmail = Session(email, Today, 16, 30, 30);
        var tuesdayExperiment = Session(experiment, Today, 17, 0, 60);
        Session(Add("Read & annotate"), Wednesday, 8, 0, 60);
        var labApp = Session(Add("Lab app"), Wednesday, 9, 0, 60);

        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        shell.Calendar.ViewKind = view;
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        shell.Calendar.RecordOutcome(mondayDraft.Id, BlockOutcome.Done, null, Stopped);
        shell.Calendar.RecordOutcome(mondayEmail.Id, BlockOutcome.Done, null, "asked about the deadline");
        shell.Calendar.RecordOutcome(mondayExperiment.Id, BlockOutcome.Done, null, "reagents ordered");
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        if (view == CalendarViewKind.Week)
        {
            // The timeline opens 90 minutes before "now" (14:10); the morning is the frame.
            var surface = window.GetVisualDescendants().OfType<TimelineSurfaceView>().Single();
            surface.FindControl<ScrollViewer>("Scroller")!.Offset =
                new Vector(0, 7.5 * TimelineSurfaceView.DefaultHourHeight);
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame();
        }

        return new Scenario(window, shell, tuesdayDraft, tuesdayExperiment, dataCleaning, labApp, tuesdayEmail);
    }

    private static CalendarBlockView BlockView(Window window, CalendarBlock session, DateOnly date)
        => window.GetVisualDescendants().OfType<CalendarBlockView>()
            .Single(view => view.DataContext is CalendarBlockViewModel { IsProposal: false } block
                && block.Id == session.Id && block.Date == date);

    private static Border RowView(Window window, CalendarBlock session)
        => window.GetVisualDescendants().OfType<Border>()
            .Single(border => border.Classes.Contains("dailyRow")
                && border.DataContext is DailyRowViewModel row && row.BlockId == session.Id);

    private static Border? VisibleTab(Visual within)
        => within.GetVisualDescendants().OfType<Border>()
            .SingleOrDefault(border => border.Classes.Contains("indexTab") && border.IsEffectivelyVisible);

    private static Rect BoundsIn(Visual visual, Visual relativeTo)
    {
        var topLeft = visual.TranslatePoint(new Point(0, 0), relativeTo)!.Value;
        return new Rect(topLeft, visual.Bounds.Size);
    }

    // ---- The tab ----

    [AvaloniaFact]
    public void AWeekBlockWithANoteWaiting_RendersTheNoteTab_InsideItsTopEdge_AndOneWithoutDoesNot()
    {
        using var culture = new EnglishCulture();
        var scenario = CreateScenario(CalendarViewKind.Week, 1440, 960);

        var tab = AssertTheTabClearsTheTitleAndTime(BlockView(scenario.Window, scenario.Draft, Today));
        Assert.Equal("NOTE", Assert.Single(tab.GetVisualDescendants().OfType<TextBlock>()).Text);
        Assert.Equal(TabName, AutomationProperties.GetName(tab));
        Assert.False(tab.Focusable);
        AssertTheTooltipReadsTheNote(tab, "FROM Mon, Aug 10", Stopped);

        // A one-hour block is the shortest that keeps the tab; it still holds both lines.
        AssertTheTabClearsTheTitleAndTime(BlockView(scenario.Window, scenario.ExperimentPrep, Today));

        Assert.Null(VisibleTab(BlockView(scenario.Window, scenario.DataCleaning, Today)));
        Assert.Null(VisibleTab(BlockView(scenario.Window, scenario.LabApp, Wednesday)));
        scenario.Window.Close();
    }

    /// <summary>
    /// Inside the block's top edge, inset 8px, its top on the block's own border — never
    /// above it — and clear of the title and the time, measured at their natural heights.
    /// </summary>
    private static Border AssertTheTabClearsTheTitleAndTime(CalendarBlockView view)
    {
        var block = view.FindControl<Border>("BlockBorder")!;
        var tab = VisibleTab(view);
        Assert.NotNull(tab);
        var tabBounds = BoundsIn(tab, block);
        Assert.Equal(0, tabBounds.Top, 1);
        Assert.Equal(8, tabBounds.Left, 1);
        Assert.Equal(18, tabBounds.Height, 1);

        var title = view.FindControl<TextBlock>("TitleText")!;
        var time = view.FindControl<TextBlock>("TimeText")!;
        var titleTop = BoundsIn(title, block).Top;
        var timeTop = BoundsIn(time, block).Top;
        var context = $"block {block.Bounds.Height}px, tab {tabBounds}, title at {titleTop} "
            + $"({title.TextLayout.Height}px), time at {timeTop} ({time.TextLayout.Height}px)";
        Assert.True(titleTop >= tabBounds.Bottom, "the tab covers the title: " + context);
        Assert.True(timeTop >= titleTop + title.TextLayout.Height, "the time overlaps the title: " + context);
        Assert.True(
            timeTop + time.TextLayout.Height <= block.Bounds.Height - 1,
            "the time runs out of the block: " + context);
        return tab;
    }

    /// <summary>
    /// The tab's tooltip, opened: the FROM line on one line and the note beneath it, read
    /// off the two TextBlocks of the element-syntax tip once its bindings have resolved.
    /// </summary>
    private static void AssertTheTooltipReadsTheNote(Border tab, string fromText, string noteText)
    {
        ToolTip.SetIsOpen(tab, true);
        Dispatcher.UIThread.RunJobs();
        try
        {
            var tip = Assert.IsType<StackPanel>(ToolTip.GetTip(tab));
            Assert.Equal(
                new string?[] { fromText, noteText },
                tip.Children.OfType<TextBlock>().Select(text => text.Text).ToArray());
        }
        finally
        {
            ToolTip.SetIsOpen(tab, false);
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>
    /// A half-hour block cannot hold the tab, its title and its time: the tab hides there,
    /// and the block a keyboard reaches still names the note.
    /// </summary>
    [AvaloniaFact]
    public void AWeekBlockTooShortForTheTab_HidesIt_AndItsNameStillCarriesTheNote()
    {
        using var culture = new EnglishCulture();
        var scenario = CreateScenario(CalendarViewKind.Week, 1440, 960);
        var view = BlockView(scenario.Window, scenario.Email, Today);
        var block = (CalendarBlockViewModel)view.DataContext!;

        Assert.True(block.HasHandoffWaiting);
        Assert.Null(VisibleTab(view));
        Assert.EndsWith(
            ", Note from Mon, Aug 10: asked about the deadline",
            AutomationProperties.GetName(view),
            StringComparison.Ordinal);
        Assert.True(view.FindControl<TextBlock>("TitleText")!.IsEffectivelyVisible);
        scenario.Window.Close();
    }

    [AvaloniaFact]
    public void ADailyRowWithANoteWaiting_RendersTheNoteTab_InsideTheRow_AndOneWithoutDoesNot()
    {
        using var culture = new EnglishCulture();
        var scenario = CreateScenario(CalendarViewKind.Today, 1440, 960);
        var row = RowView(scenario.Window, scenario.Draft);

        var tab = VisibleTab(row);
        Assert.NotNull(tab);
        Assert.Equal("NOTE", Assert.Single(tab.GetVisualDescendants().OfType<TextBlock>()).Text);
        Assert.Equal(TabName, AutomationProperties.GetName(tab));
        Assert.False(tab.Focusable);

        // At the row's top-left, inside its bounds, clear of the title and the time.
        var tabBounds = BoundsIn(tab, row);
        Assert.Equal(0, tabBounds.Top, 1);
        Assert.Equal(8, tabBounds.Left, 1);
        Assert.Equal(18, tabBounds.Height, 1);
        // Both found first, so a renamed title or a reformatted time cannot leave this
        // check with nothing to compare.
        var visibleTexts = row.GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.IsEffectivelyVisible)
            .ToList();
        var title = Assert.Single(visibleTexts, text => text.Text == "Draft §2.1");
        var time = Assert.Single(visibleTexts, text => text.Text == "3:00 PM");
        foreach (var text in new[] { title, time })
        {
            Assert.False(
                BoundsIn(text, row).Intersects(tabBounds),
                $"the tab ({tabBounds}) covers \"{text.Text}\" ({BoundsIn(text, row)})");
        }

        AssertTheTooltipReadsTheNote(tab, "FROM Mon, Aug 10", Stopped);

        // The half-hour session wears its tab here: a row always has the room.
        Assert.NotNull(VisibleTab(RowView(scenario.Window, scenario.Email)));
        Assert.Null(VisibleTab(RowView(scenario.Window, scenario.DataCleaning)));
        scenario.Window.Close();
    }

    // ---- The field ----

    private static (Flyout Flyout, Control Content) OpenFlyout(Window window, Button button)
    {
        var centre = button.TranslatePoint(
            new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        var flyout = Assert.IsType<Flyout>(button.Flyout);
        Assert.True(flyout.IsOpen, "The outcome flyout did not open.");
        var content = Assert.IsAssignableFrom<Control>(flyout.Content);
        TopLevel.GetTopLevel(content)?.CaptureRenderedFrame();
        return (flyout, content);
    }

    private static void AssertTheFieldHeadsTheFlyout(Control content)
    {
        var field = Assert.Single(
            content.GetVisualDescendants().OfType<TextBox>(), box => box.PlaceholderText == Placeholder);
        Assert.True(field.IsEffectivelyVisible);
        Assert.Equal(SessionNote.MaxLength, field.MaxLength);
        Assert.False(field.AcceptsReturn);

        var fieldTop = BoundsIn(field, content).Top;
        var buttons = content.GetVisualDescendants().OfType<Button>()
            .Where(button => button.IsEffectivelyVisible)
            .ToList();
        Assert.NotEmpty(buttons);
        Assert.All(buttons, button => Assert.True(
            BoundsIn(button, content).Top > fieldTop,
            $"\"{button.Content}\" sits above the Where I stopped field"));
    }

    [AvaloniaFact]
    public void TheWeekOutcomeFlyout_HasTheWhereIStoppedField_AboveItsButtons()
    {
        var scenario = CreateScenario(CalendarViewKind.Week, 1440, 960);
        var view = BlockView(scenario.Window, scenario.LabApp, Wednesday);
        var (flyout, content) = OpenFlyout(scenario.Window, view.FindControl<Button>("OutcomeButton")!);

        AssertTheFieldHeadsTheFlyout(content);
        content.GetVisualDescendants().OfType<TextBox>().Single(box => box.PlaceholderText == Placeholder)
            .Text = Stopped;
        Assert.Equal(Stopped, ((CalendarBlockViewModel)view.DataContext!).HandoffDraft);
        flyout.Hide();
        scenario.Window.Close();
    }

    [AvaloniaFact]
    public void TheTodayOutcomeFlyout_HasTheWhereIStoppedField_AboveItsButtons()
    {
        var scenario = CreateScenario(CalendarViewKind.Today, 1440, 960);
        var button = scenario.Window.GetVisualDescendants().OfType<Button>().Single(candidate =>
            candidate.IsEffectivelyVisible
            && AutomationProperties.GetName(candidate) == "Record outcome for Draft §2.1");
        var (flyout, content) = OpenFlyout(scenario.Window, button);

        AssertTheFieldHeadsTheFlyout(content);
        content.GetVisualDescendants().OfType<TextBox>().Single(box => box.PlaceholderText == Placeholder)
            .Text = Stopped;
        Assert.Equal(
            Stopped,
            scenario.Shell.Calendar.Daily.ScheduledRows.Single(row => row.BlockId == scenario.Draft.Id).HandoffDraft);
        flyout.Hide();
        scenario.Window.Close();
    }

    /// <summary>
    /// The block underneath answers Space and Enter by finishing the session, and a press
    /// by starting a drag that ends in the editor. Typing a note in its flyout must reach
    /// the field and nothing else: the flyout stays open, the session stays open.
    /// </summary>
    [AvaloniaFact]
    public void TypingInTheWeekFlyoutsField_NeitherClosesItNorFinishesTheSession()
    {
        var scenario = CreateScenario(CalendarViewKind.Week, 1440, 960);
        var window = scenario.Window;
        var view = BlockView(window, scenario.LabApp, Wednesday);
        var (flyout, content) = OpenFlyout(window, view.FindControl<Button>("OutcomeButton")!);
        var field = content.GetVisualDescendants().OfType<TextBox>().Single(box => box.PlaceholderText == Placeholder);

        var centre = field.TranslatePoint(new Point(field.Bounds.Width / 2, field.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.KeyTextInput("stopped");
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, keySymbol: " ");
        window.KeyTextInput(" ");
        window.KeyTextInput("here");
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, keySymbol: null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(flyout.IsOpen, "typing in the field closed the flyout");
        Assert.Null(scenario.Shell.Calendar.ActiveTaskEditor);
        var block = (CalendarBlockViewModel)BlockView(window, scenario.LabApp, Wednesday).DataContext!;
        Assert.Equal(BlockOutcome.None, block.Block.Outcome);
        Assert.False(block.IsDone);
        Assert.Equal("stopped here", block.HandoffDraft);
        flyout.Hide();
        window.Close();
    }

    // ---- Reference captures (opt-in) ----

    [AvaloniaFact]
    public void CaptureNoteTabReferenceScreens()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);
        using var culture = new EnglishCulture();

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var week = CreateScenario(CalendarViewKind.Week, width, height);
            var view = BlockView(week.Window, week.LabApp, Wednesday);
            var (flyout, _) = OpenFlyout(week.Window, view.FindControl<Button>("OutcomeButton")!);
            var weekFrame = week.Window.CaptureRenderedFrame();
            Assert.NotNull(weekFrame);
            weekFrame.Save(
                Path.Combine(directory!, $"week-note-tab-{width}x{height}.png"),
                new PngBitmapEncoderOptions());
            flyout.Hide();
            week.Window.Close();

            var today = CreateScenario(CalendarViewKind.Today, width, height);
            var todayFrame = today.Window.CaptureRenderedFrame();
            Assert.NotNull(todayFrame);
            todayFrame.Save(
                Path.Combine(directory!, $"daily-note-tab-{width}x{height}.png"),
                new PngBitmapEncoderOptions());
            today.Window.Close();
        }
    }
}
