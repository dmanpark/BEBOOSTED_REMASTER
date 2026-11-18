using System.Globalization;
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
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// H1e, rendered on Today with real pointer and keyboard input: the `moved` and `skipped` chips,
/// a skipped row muted with Restore as its only action, Restore by a real click and where focus
/// goes after it, Change time on a repeating row through its flyout, and two rows of one session
/// on one day, each acting on its own occurrence with focus coming back to it. Today is Tuesday,
/// August 11, 2026; the series runs on Tuesdays from August 4, 16:00 to 17:00.
/// </summary>
public sealed class OccurrenceExceptionTodayUiTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;        // Tue Aug 11
    private static readonly DateOnly NextTuesday = Tuesday.AddDays(7);      // Tue Aug 18
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly NineFortyFive = new(9, 45);

    private const string Restore = "Restore to the schedule";

    /// <summary>The row names are culture-formatted; read them in en-US.</summary>
    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    /// <summary>One shell over one exception store; "Morning run — 5 km" on Tuesdays, 16:00 to 17:00. Today is shown.</summary>
    private sealed class Scene : IDisposable
    {
        public Scene()
        {
            Blocks.Tasks = Tasks;
            Exceptions = new InMemoryOccurrenceExceptionRepository(Blocks);
            Series = AddSeries("Morning run — 5 km", new TimeOnly(16, 0), new TimeOnly(17, 0));
            Shell = TestShell.Create(tasks: Tasks, blocks: Blocks, completions: Completions, exceptions: Exceptions);
            Window = new MainWindow { DataContext = Shell, Width = 1280, Height = 800 };
            Window.Show();
            Render();
        }

        public FakeClock Clock { get; } = new(Tuesday);

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public ShellViewModel Shell { get; }

        public MainWindow Window { get; }

        public CalendarBlock Series { get; }

        public CalendarBlock AddSeries(string title, TimeOnly start, TimeOnly end)
        {
            var task = TaskItem.Create(title, Clock.Now);
            Tasks.Add(task);
            var series = CalendarBlock.CreateTaskSession(
                task.Id, Tuesday.AddDays(-7), start, end, Clock.Now, RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
            Blocks.Add(series);
            return series;
        }

        public void MoveStored(CalendarBlock series, DateOnly original, DateOnly date, TimeOnly start, TimeOnly end)
        {
            Exceptions.Upsert(OccurrenceException.Move(series, original, date, start, end));
            Shell.Calendar.Reload();
            Render();
        }

        public void SkipStored(CalendarBlock series, DateOnly original)
        {
            Exceptions.Upsert(OccurrenceException.Skip(series, original));
            Shell.Calendar.Reload();
            Render();
        }

        public void Render()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        /// <summary>The row of <paramref name="series"/> for the occurrence the series puts on <paramref name="original"/>.</summary>
        public Border Row(CalendarBlock series, DateOnly original)
            => Window.GetVisualDescendants().OfType<Border>()
                .Single(border => border.Classes.Contains("dailyRow") && border.IsEffectivelyVisible
                    && border.DataContext is DailyRowViewModel row
                    && row.BlockId == series.Id && row.OriginalDate == original);

        public Border Row(DateOnly original) => Row(Series, original);

        /// <summary>The buttons a row offers: shown and enabled.</summary>
        public static List<Button> Actions(Border row)
            => row.GetVisualDescendants().OfType<Button>()
                .Where(button => button.IsEffectivelyVisible && button.IsEffectivelyEnabled)
                .ToList();

        public static Button Action(Border row, string name)
            => Assert.Single(Actions(row), button => AutomationProperties.GetName(button) == name);

        public static Button Circle(Border row)
            => Assert.Single(Actions(row), button => button.Classes.Contains("dailyCheck"));

        public void Click(Control control)
        {
            var point = control.TranslatePoint(
                new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)!.Value;
            Window.MouseDown(point, MouseButton.Left);
            Window.MouseUp(point, MouseButton.Left);
            Render();
        }

        /// <summary>The row whose own border holds focus, if any.</summary>
        public DailyRowViewModel? FocusedRow()
            => TopLevel.GetTopLevel(Window)?.FocusManager?.GetFocusedElement() is Border border
                && border.Classes.Contains("dailyRow")
                    ? border.DataContext as DailyRowViewModel
                    : null;

        /// <summary>The row a focused control sits in, if any.</summary>
        public DailyRowViewModel? RowOfFocus()
            => (TopLevel.GetTopLevel(Window)?.FocusManager?.GetFocusedElement() as Visual)?
                .GetSelfAndVisualAncestors().OfType<Border>()
                .FirstOrDefault(border => border.Classes.Contains("dailyRow"))?.DataContext as DailyRowViewModel;

        public void Dispose() => Window.Close();
    }

    // ---- The chips, and a skipped row's one action ----

    [AvaloniaFact]
    public void TheChips_WearTheNeedsOutcomeTreatment_AndASkippedRowIsMuted_WithRestoreAsItsOnlyAction()
    {
        using var culture = new EnglishCulture();
        using var scene = new Scene();
        var piano = scene.AddSeries("Piano practice", new TimeOnly(12, 0), new TimeOnly(12, 30));
        scene.MoveStored(scene.Series, Tuesday, Tuesday, new TimeOnly(18, 0), new TimeOnly(18, 45));
        scene.SkipStored(piano, Tuesday);

        var moved = scene.Row(Tuesday);
        var skipped = scene.Row(piano, Tuesday);
        foreach (var (row, word) in new[] { (moved, "moved"), (skipped, "skipped") })
        {
            var chip = row.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "RowOccurrenceChip");
            Assert.True(chip.IsEffectivelyVisible);
            var text = chip.GetVisualDescendants().OfType<TextBlock>().Single();
            Assert.Equal(word, text.Text);
            Assert.Contains("meta", text.Classes);
            Assert.Equal(11, text.FontSize);
            Assert.Contains("Mono", text.FontFamily.Name, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(Color.Parse("#F2EEDB"), ((ISolidColorBrush)chip.Background!).Color);      // BrushWorkbenchCream
            Assert.Equal(Color.Parse("#3320231F"), ((ISolidColorBrush)chip.BorderBrush!).Color);   // BrushBorderDefault
            Assert.Equal(new CornerRadius(3), chip.CornerRadius);
            var restore = Scene.Action(row, Restore);
            Assert.Equal(Restore, ToolTip.GetTip(restore));
            Assert.True(Avalonia.Application.Current!.TryGetResource("IconRepeat", null, out var glyph));
            Assert.Same(glyph, restore.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single().Data);
        }

        Assert.Equal(CompletedOpacity, EffectiveOpacity(RowTitle(skipped), skipped), 3);
        Assert.Equal(CompletedOpacity, EffectiveOpacity(RowTime(skipped), skipped), 3);
        Assert.Equal(1, EffectiveOpacity(RowChip(skipped), skipped), 3);
        Assert.Equal(1, EffectiveOpacity(Scene.Action(skipped, Restore), skipped), 3);
        Assert.Equal(1, moved.Opacity);
        Assert.Equal([Restore], Scene.Actions(skipped).Select(AutomationProperties.GetName));
        Assert.Contains(Scene.Actions(moved), b => AutomationProperties.GetName(b) == "Change time for Morning run — 5 km");
        Assert.Contains(Scene.Actions(moved), b => b.Classes.Contains("dailyCheck"));
        Assert.Equal("Piano practice, August 11, 12:00 – 12:30 PM, repeating task, skipped", AutomationProperties.GetName(skipped));
    }

    // ---- The muted skipped row (the owner's ruling of 2026-11-13) ----

    /// <summary>The Completed list's opacity, which a skipped row's title and time keep.</summary>
    private const double CompletedOpacity = 0.62;

    /// <summary>The opacity a control is drawn at within its row: its own, times every ancestor's up to the row's border.</summary>
    private static double EffectiveOpacity(Visual control, Border row)
    {
        var opacity = 1.0;
        for (Visual? visual = control; visual is not null; visual = visual.GetVisualParent())
        {
            opacity *= visual.Opacity;
            if (ReferenceEquals(visual, row))
            {
                break;
            }
        }

        return opacity;
    }

    private static TextBlock RowTitle(Border row)
        => row.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.IsEffectivelyVisible && text.Classes.Contains("rowTitle"));

    private static TextBlock RowTime(Border row)
        => row.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.IsEffectivelyVisible && text.Text == ((DailyRowViewModel)row.DataContext!).TimeText);

    private static Border RowChip(Border row)
        => row.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "RowOccurrenceChip");

    /// <summary>
    /// On a skipped row the title and the time keep the Completed list's opacity, while the
    /// `skipped` chip (the one thing that says why the row is muted) and Restore (its one action)
    /// are at full opacity at rest, with the pointer away and focus elsewhere. A moved row's
    /// Restore still rests as its other actions do.
    /// </summary>
    [AvaloniaFact]
    public void ASkippedRow_KeepsItsTitleAndTimeMuted_AndItsChipAndRestoreAtFullOpacityAtRest()
    {
        using var scene = new Scene();
        var piano = scene.AddSeries("Piano practice", new TimeOnly(12, 0), new TimeOnly(12, 30));
        scene.MoveStored(scene.Series, Tuesday, Tuesday, new TimeOnly(18, 0), new TimeOnly(18, 45));
        scene.SkipStored(piano, Tuesday);
        scene.Window.MouseMove(new Point(1, 1));
        scene.Render();

        var skipped = scene.Row(piano, Tuesday);
        Assert.False(skipped.IsPointerOver);
        Assert.False(skipped.IsKeyboardFocusWithin);
        Assert.Equal(CompletedOpacity, EffectiveOpacity(RowTitle(skipped), skipped), 3);
        Assert.Equal(CompletedOpacity, EffectiveOpacity(RowTime(skipped), skipped), 3);
        Assert.Equal(1, EffectiveOpacity(RowChip(skipped), skipped), 3);
        Assert.Equal(1, EffectiveOpacity(Scene.Action(skipped, Restore), skipped), 3);

        var moved = scene.Row(Tuesday);
        var restore = EffectiveOpacity(Scene.Action(moved, Restore), moved);
        var changeTime = EffectiveOpacity(Scene.Action(moved, "Change time for Morning run — 5 km"), moved);
        Assert.True(restore < 1, "a moved row's actions are dimmed at rest");
        Assert.Equal(changeTime, restore, 3);
        Assert.Equal(1, EffectiveOpacity(RowTitle(moved), moved), 3);
    }

    /// <summary>
    /// The owner's ruling of 2026-11-13: "Nothing scheduled for this day." does not show while a
    /// skipped row is listed under the heading. The count stays as it is: the skipped row counts
    /// toward nothing. A day with nothing listed still says it.
    /// </summary>
    [AvaloniaFact]
    public void ADayWhoseOnlyRowIsSkipped_DoesNotSayNothingIsScheduled_AndItsCountStaysNought()
    {
        using var scene = new Scene();
        scene.SkipStored(scene.Series, Tuesday);

        Assert.True(scene.Row(Tuesday).IsEffectivelyVisible);
        Assert.False(NothingScheduled(scene).IsEffectivelyVisible);
        Assert.Equal(0, scene.Shell.Calendar.Daily.ScheduledCount);

        scene.Shell.Calendar.VisibleDate = Tuesday.AddDays(1);
        scene.Render();

        Assert.True(NothingScheduled(scene).IsEffectivelyVisible);
    }

    private static TextBlock NothingScheduled(Scene scene)
        => scene.Window.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Text == "Nothing scheduled for this day.");

    // ---- Restore by a real click, and where focus goes ----

    [AvaloniaFact]
    public void ClickingRestore_OnAMovedRow_PutsItBack_AndFocusStaysOnTheRow()
    {
        using var scene = new Scene();
        scene.MoveStored(scene.Series, Tuesday, Tuesday, new TimeOnly(18, 0), new TimeOnly(18, 45));

        scene.Click(Scene.Action(scene.Row(Tuesday), Restore));

        Assert.Null(scene.Exceptions.Get(scene.Series.Id, Tuesday));
        var focused = scene.FocusedRow();
        Assert.Equal((scene.Series.Id, Tuesday, false), (focused?.BlockId, focused?.OriginalDate, focused?.IsMoved));
    }

    [AvaloniaFact]
    public void ClickingRestore_OnARowMovedInFromAnotherDay_SendsItBack_AndFocusesTheNearestRow()
    {
        using var scene = new Scene();
        scene.MoveStored(scene.Series, NextTuesday, Tuesday, Nine, NineFortyFive);

        scene.Click(Scene.Action(scene.Row(NextTuesday), Restore));

        Assert.Null(scene.Exceptions.Get(scene.Series.Id, NextTuesday));
        Assert.Single(scene.Shell.Calendar.Daily.ScheduledRows);
        var focused = scene.FocusedRow();
        Assert.Equal((scene.Series.Id, Tuesday), (focused?.BlockId, focused?.OriginalDate));
    }

    [AvaloniaFact]
    public void ClickingRestore_OnASkippedRow_BringsItBack_AndFocusStaysOnTheRow()
    {
        using var scene = new Scene();
        scene.SkipStored(scene.Series, Tuesday);

        scene.Click(Scene.Action(scene.Row(Tuesday), Restore));

        Assert.Null(scene.Exceptions.Get(scene.Series.Id, Tuesday));
        var focused = scene.FocusedRow();
        Assert.Equal((scene.Series.Id, Tuesday, false), (focused?.BlockId, focused?.OriginalDate, focused?.IsSkipped));
        Assert.Contains(Scene.Actions(scene.Row(Tuesday)), b => b.Classes.Contains("dailyCheck"));
    }

    // ---- Change time on a repeating row, through its flyout ----

    [AvaloniaFact]
    public void ChangeTime_OnARepeatingRow_ByRealClicks_MovesThatOccurrenceOnly_AndFocusStaysOnItsRow()
    {
        using var scene = new Scene();
        var button = Scene.Action(scene.Row(Tuesday), "Change time for Morning run — 5 km");
        scene.Click(button);
        var flyout = Assert.IsType<Flyout>(button.Flyout);
        Assert.True(flyout.IsOpen);
        var editor = Assert.IsType<ScheduleFlyoutViewModel>(Assert.IsAssignableFrom<Control>(flyout.Content).DataContext);
        editor.Start = new TimeSpan(18, 0, 0);
        scene.Render();

        scene.Click(scene.Window.GetVisualDescendants().OfType<Button>()
            .Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Change time Morning run — 5 km"));

        Assert.False(flyout.IsOpen);
        var moved = scene.Exceptions.Get(scene.Series.Id, Tuesday);
        Assert.Equal((Tuesday, new TimeOnly(18, 0), new TimeOnly(19, 0)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        var stored = scene.Blocks.GetById(scene.Series.Id);
        Assert.Equal((new TimeOnly(16, 0), new TimeOnly(17, 0)), (stored?.StartTime, stored?.EndTime));
        var focused = scene.FocusedRow();
        Assert.Equal((scene.Series.Id, Tuesday, true), (focused?.BlockId, focused?.OriginalDate, focused?.IsMoved));
    }

    // ---- Two rows of one session on one day ----

    [AvaloniaFact]
    public void TwoRowsOfOneSession_EachRowsDesk_OpensOnItsOwnOccurrence_AndFocusComesBackToThatRow()
    {
        using var scene = new Scene();
        scene.MoveStored(scene.Series, NextTuesday, Tuesday, Nine, NineFortyFive);

        foreach (var original in new[] { Tuesday, NextTuesday })
        {
            scene.Row(original).Focus();
            Dispatcher.UIThread.RunJobs();
            scene.Window.KeyPress(Key.D, RawInputModifiers.None, PhysicalKey.D, "d");
            scene.Render();

            Assert.Equal((scene.Series.Id, original), (scene.Shell.ActiveDesk?.BlockId, scene.Shell.ActiveDesk?.OccurrenceDate));

            scene.Shell.CloseDesk();
            scene.Render();

            var focused = scene.FocusedRow();
            Assert.Equal((scene.Series.Id, original), (focused?.BlockId, focused?.OriginalDate));
        }
    }

    [AvaloniaFact]
    public void TwoRowsOfOneSession_TheirCirclesAreToldApartByTime_AndEachCompletesItsOwnOccurrence()
    {
        using var culture = new EnglishCulture();
        using var scene = new Scene();
        scene.MoveStored(scene.Series, NextTuesday, Tuesday, Nine, NineFortyFive);
        var movedCircle = Scene.Circle(scene.Row(NextTuesday));
        Assert.Equal("Complete Morning run — 5 km, 9:00 – 9:45 AM", AutomationProperties.GetName(movedCircle));
        Assert.Equal(
            "Complete Morning run — 5 km, 4:00 – 5:00 PM",
            AutomationProperties.GetName(Scene.Circle(scene.Row(Tuesday))));

        scene.Click(movedCircle);

        Assert.NotNull(scene.Completions.Get(scene.Series.Id, NextTuesday));
        Assert.Null(scene.Completions.Get(scene.Series.Id, Tuesday));
    }

    /// <summary>
    /// The second row opens the task editor; saving rebuilds the list, so focus comes back by the
    /// row's identity, which must tell the two rows apart.
    /// </summary>
    [AvaloniaFact]
    public void TwoRowsOfOneSession_FocusComesBackToTheRowTheEditorWasOpenedFrom()
    {
        using var scene = new Scene();
        scene.MoveStored(scene.Series, NextTuesday, Tuesday, Nine, NineFortyFive);

        Scene.Action(scene.Row(Tuesday), "Edit Morning run — 5 km").Focus();
        Dispatcher.UIThread.RunJobs();
        scene.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        scene.Render();
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        editor.SaveCommand.Execute(null);
        scene.Render();

        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
        var row = scene.RowOfFocus();
        Assert.Equal((scene.Series.Id, Tuesday), (row?.BlockId, row?.OriginalDate));
    }

    // ---- Captures (opt-in) ----

    /// <summary>
    /// The design seed, plus "Morning run — 5 km" on Mon, Tue, Wed and Fri at 6:30 to 7:15 with
    /// Tuesday's moved to 6:00 to 6:45 (clear of the seeded 7:10 reading, so nothing overlaps it),
    /// and AP Economics skipped today.
    /// </summary>
    private static ShellViewModel CaptureShell()
    {
        var clock = new FakeClock(Tuesday);
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        blocks.Tasks = tasks;
        var exceptions = new InMemoryOccurrenceExceptionRepository(blocks);
        TestShell.SeedDesignCalendar(tasks, blocks, clock);
        var run = TaskItem.Create("Morning run — 5 km", clock.Now);
        tasks.Add(run);
        var series = CalendarBlock.CreateTaskSession(
            run.Id, Tuesday.AddDays(-8), new TimeOnly(6, 30), new TimeOnly(7, 15), clock.Now,
            RecurrenceRule.Weekly(1, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Friday));
        blocks.Add(series);
        exceptions.Upsert(OccurrenceException.Move(series, Tuesday, Tuesday, new TimeOnly(6, 0), new TimeOnly(6, 45)));
        var economics = blocks.GetAll().Single(b => b.Recurrence is not null && b.Id != series.Id);
        exceptions.Upsert(OccurrenceException.Skip(economics, Tuesday));
        return TestShell.Create(tasks: tasks, blocks: blocks, exceptions: exceptions);
    }

    [AvaloniaFact]
    public void CaptureOccurrenceExceptionToday()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var shell = CaptureShell();
            var window = new MainWindow { DataContext = shell, Width = width, Height = height };
            window.Show();
            window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(
                Path.Combine(directory!, $"occurrence-exception-today-{width}x{height}.png"),
                new PngBitmapEncoderOptions());
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CaptureOccurrenceExceptionWeek()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        var shell = CaptureShell();
        shell.Calendar.ViewKind = CalendarViewKind.Week;
        var window = new MainWindow { DataContext = shell, Width = 1280, Height = 800 };
        window.Show();
        window.CaptureRenderedFrame();
        var surface = window.GetVisualDescendants().OfType<TimelineSurfaceView>().First();
        surface.FindControl<ScrollViewer>("Scroller")!.Offset = new Vector(0, 5.5 * 56);   // 5:30 at the top
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory!, "occurrence-exception-week-1280x800.png"), new PngBitmapEncoderOptions());
        window.Close();
    }
}
