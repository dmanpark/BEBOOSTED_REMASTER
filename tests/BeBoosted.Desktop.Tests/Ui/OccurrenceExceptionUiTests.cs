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
/// H1d, rendered: the session editor's THIS OCCURRENCE section in its three states, the move
/// fields revealed by a real click, Skip by a real click, the Week block's `moved` chip, and a
/// moved occurrence dragged and resized with the real pointer pipeline. Today is Tuesday,
/// August 11, 2026; the visible week runs Monday, August 10 to Sunday, August 16.
/// </summary>
public sealed class OccurrenceExceptionUiTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Monday = Tuesday.AddDays(-1);     // Mon Aug 10
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);    // Thu Aug 13
    private static readonly DateOnly Friday = Tuesday.AddDays(3);      // Fri Aug 14
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly NineFortyFive = new(9, 45);

    /// <summary>One shell over one exception store; a series on Mondays and Tuesdays, 16:00 to 17:00.</summary>
    private sealed class Scene : IDisposable
    {
        public Scene(double width = 1280, double height = 800)
        {
            var clock = new FakeClock(Tuesday);
            Blocks.Tasks = Tasks;
            Exceptions = new InMemoryOccurrenceExceptionRepository(Blocks);
            Task = TaskItem.Create("Morning run — 5 km", clock.Now);
            Tasks.Add(Task);
            Series = CalendarBlock.CreateTaskSession(
                Task.Id, Monday.AddDays(-7), new TimeOnly(16, 0), new TimeOnly(17, 0), clock.Now,
                RecurrenceRule.Weekly(1, DayOfWeek.Monday, DayOfWeek.Tuesday));
            Blocks.Add(Series);
            Shell = TestShell.Create(tasks: Tasks, blocks: Blocks, exceptions: Exceptions);
            Window = new MainWindow { DataContext = Shell, Width = width, Height = height };
            Window.Show();
            Window.CaptureRenderedFrame();
        }

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public ShellViewModel Shell { get; }

        public MainWindow Window { get; }

        public TaskItem Task { get; }

        public CalendarBlock Series { get; }

        public CalendarBlock Stored => Blocks.GetById(Series.Id) ?? throw new InvalidOperationException("gone");

        public void MoveStored(DateOnly original, DateOnly date, TimeOnly start, TimeOnly end)
        {
            Exceptions.Upsert(OccurrenceException.Move(Series, original, date, start, end));
            Shell.Calendar.Reload();
            Render();
        }

        public void SkipStored(DateOnly original)
        {
            Exceptions.Upsert(OccurrenceException.Skip(Series, original));
            Shell.Calendar.Reload();
            Render();
        }

        public void Render()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
        }

        public T Find<T>(string name) where T : Control
            => Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

        public IReadOnlyList<CalendarBlockView> SeriesBlocksOn(DateOnly date)
            => Window.GetVisualDescendants().OfType<CalendarBlockView>()
                .Where(view => view.IsEffectivelyVisible
                    && view.DataContext is CalendarBlockViewModel block
                    && block.Id == Series.Id && block.Date == date)
                .ToList();

        public void ShowWeek(double offsetY)
        {
            Shell.Calendar.ViewKind = CalendarViewKind.Week;
            Render();
            var surface = Window.GetVisualDescendants().OfType<TimelineSurfaceView>().First();
            surface.FindControl<ScrollViewer>("Scroller")!.Offset = new Vector(0, offsetY);
            Render();
        }

        public void Dispose() => Window.Close();
    }

    private static Point CenterOf(Visual visual, MainWindow window)
        => visual.TranslatePoint(new Point(visual.Bounds.Width / 2, visual.Bounds.Height / 2), window)!.Value;

    private static void Click(Scene scene, Control control)
    {
        var point = CenterOf(control, scene.Window);
        scene.Window.MouseDown(point, MouseButton.Left);
        scene.Window.MouseUp(point, MouseButton.Left);
        scene.Render();
    }

    private static bool IsShown(Control control) => control.IsEffectivelyVisible;

    // ---- The session editor ----

    [AvaloniaFact]
    public void TheEditorOfAMovedOccurrence_DrawsTheChipUpperCase_NamesItLowerCase_AndShowsTheStoredMove()
    {
        using var scene = new Scene();
        scene.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);
        scene.Shell.Calendar.OpenSessionEditorForBlock(scene.Series.Id, Tuesday);
        scene.Render();

        var card = scene.Find<Border>("SessionEditorCard");
        var label = card.GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.IsEffectivelyVisible && t.Text == "THIS OCCURRENCE · TUE, AUG 11");
        var chip = scene.Find<Border>("OccurrenceChip");
        Assert.True(chip.IsEffectivelyVisible);
        Assert.Equal("moved", AutomationProperties.GetName(chip));
        var chipText = chip.GetVisualDescendants().OfType<TextBlock>().Single();
        Assert.Equal("MOVED", chipText.Text);
        Assert.Equal(11, chipText.FontSize);
        Assert.Contains("Mono", chipText.FontFamily.Name, StringComparison.OrdinalIgnoreCase);
        // Beside the section label, on its line.
        var labelTop = label.TranslatePoint(default, card)!.Value.Y;
        var chipTop = chip.TranslatePoint(default, card)!.Value.Y;
        Assert.True(Math.Abs((labelTop + (label.Bounds.Height / 2)) - (chipTop + (chip.Bounds.Height / 2))) < 4);
        Assert.True(chip.TranslatePoint(default, card)!.Value.X > label.TranslatePoint(default, card)!.Value.X);

        var moveBox = scene.Find<CheckBox>("SessionMoveBox");
        Assert.True(moveBox.IsChecked);
        Assert.Equal("Move only this occurrence", AutomationProperties.GetName(moveBox));
        Assert.True(IsShown(scene.Find<DatePicker>("MoveDatePicker")));
        Assert.Equal(
            new DateTimeOffset(Thursday.ToDateTime(TimeOnly.MinValue)),
            scene.Find<DatePicker>("MoveDatePicker").SelectedDate);
        Assert.Equal(Nine.ToTimeSpan(), scene.Find<TimePicker>("MoveStartPicker").SelectedTime);
        Assert.Equal(NineFortyFive.ToTimeSpan(), scene.Find<TimePicker>("MoveEndPicker").SelectedTime);
        Assert.True(IsShown(scene.Find<Button>("SessionSkipLink")));
        Assert.False(IsShown(scene.Find<Button>("SessionRestoreLink")));
        Assert.True(IsShown(scene.Find<CheckBox>("SessionOccurrenceBox")));
    }

    [AvaloniaFact]
    public void AnOrdinaryOccurrence_HidesTheMoveFieldsUntilTheBoxIsClicked_ThenFillsThemFromTheSeries()
    {
        using var scene = new Scene();
        scene.Shell.Calendar.OpenSessionEditorForBlock(scene.Series.Id, Tuesday);
        scene.Render();

        Assert.False(scene.Find<Border>("OccurrenceChip").IsEffectivelyVisible);
        Assert.False(IsShown(scene.Find<DatePicker>("MoveDatePicker")));
        Assert.False(IsShown(scene.Find<TimePicker>("MoveStartPicker")));
        Assert.False(IsShown(scene.Find<TimePicker>("MoveEndPicker")));

        Click(scene, scene.Find<CheckBox>("SessionMoveBox"));

        Assert.True(scene.Find<CheckBox>("SessionMoveBox").IsChecked);
        Assert.True(IsShown(scene.Find<DatePicker>("MoveDatePicker")));
        Assert.Equal(
            new DateTimeOffset(Tuesday.ToDateTime(TimeOnly.MinValue)),
            scene.Find<DatePicker>("MoveDatePicker").SelectedDate);
        Assert.Equal(new TimeSpan(16, 0, 0), scene.Find<TimePicker>("MoveStartPicker").SelectedTime);
        Assert.Equal(new TimeSpan(17, 0, 0), scene.Find<TimePicker>("MoveEndPicker").SelectedTime);
        // The labels are the existing ones, inside the section.
        var section = scene.Find<Border>("OccurrenceSection");
        var labels = section.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("DATE", labels);
        Assert.Contains("START", labels);
        Assert.Contains("END", labels);
    }

    [AvaloniaFact]
    public void TheEditorOfASkippedOccurrence_ShowsTheSkippedChip_AndRestoreWhereSkipWas_WithoutCompletionOrMove()
    {
        using var scene = new Scene();
        scene.SkipStored(Tuesday);
        scene.Shell.Calendar.OpenSessionEditorForBlock(scene.Series.Id, Tuesday);
        scene.Render();

        var chip = scene.Find<Border>("OccurrenceChip");
        Assert.True(chip.IsEffectivelyVisible);
        Assert.Equal("skipped", AutomationProperties.GetName(chip));
        Assert.Equal("SKIPPED", chip.GetVisualDescendants().OfType<TextBlock>().Single().Text);
        Assert.False(IsShown(scene.Find<CheckBox>("SessionOccurrenceBox")));
        Assert.False(IsShown(scene.Find<CheckBox>("SessionMoveBox")));
        Assert.False(IsShown(scene.Find<Button>("SessionSkipLink")));
        var restore = scene.Find<Button>("SessionRestoreLink");
        Assert.True(IsShown(restore));
        Assert.Equal("Restore to the schedule", AutomationProperties.GetName(restore));

        Click(scene, restore);

        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.Null(scene.Exceptions.Get(scene.Series.Id, Tuesday));
    }

    [AvaloniaFact]
    public void ClickingSkip_OnACleanEditor_ClosesIt_AndTheOccurrenceLeavesTheWeek()
    {
        using var scene = new Scene();
        scene.ShowWeek(820);
        Assert.Single(scene.SeriesBlocksOn(Tuesday));
        scene.Shell.Calendar.OpenSessionEditorForBlock(scene.Series.Id, Tuesday);
        scene.Render();

        var skip = scene.Find<Button>("SessionSkipLink");
        Assert.Equal("Skip this occurrence", AutomationProperties.GetName(skip));
        Click(scene, skip);

        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.Equal(OccurrenceExceptionKind.Skip, scene.Exceptions.Get(scene.Series.Id, Tuesday)?.Kind);
        Assert.Empty(scene.SeriesBlocksOn(Tuesday));
        Assert.Single(scene.SeriesBlocksOn(Monday));
    }

    // ---- The Week block ----

    [AvaloniaFact]
    public void AMovedBlock_WearsTheMovedChip_InTheNeedsOutcomeTreatment_AndASkippedOccurrenceIsNotDrawn()
    {
        using var scene = new Scene(1440, 960);
        scene.SkipStored(Monday);
        scene.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);
        scene.ShowWeek(420);

        Assert.Empty(scene.SeriesBlocksOn(Monday));
        Assert.Empty(scene.SeriesBlocksOn(Tuesday));
        var block = Assert.Single(scene.SeriesBlocksOn(Thursday));
        var chip = block.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "MovedChip");
        Assert.True(chip.IsEffectivelyVisible);
        Assert.Equal("moved", AutomationProperties.GetName(chip));
        var text = chip.GetVisualDescendants().OfType<TextBlock>().Single();
        Assert.Equal("moved", text.Text);
        Assert.Contains("meta", text.Classes);
        Assert.Equal(Color.Parse("#F2EEDB"), ((ISolidColorBrush)chip.Background!).Color);      // BrushWorkbenchCream
        Assert.Equal(Color.Parse("#3320231F"), ((ISolidColorBrush)chip.BorderBrush!).Color);   // BrushBorderDefault
        Assert.Equal(new CornerRadius(3), chip.CornerRadius);
        // The chip sits inside the block it belongs to.
        var right = chip.TranslatePoint(new Point(chip.Bounds.Width, 0), block)!.Value.X;
        Assert.True(right <= block.Bounds.Width + 0.5);
        // The block is drawn at its own 9:00 to 9:45: 45 minutes at 56 px an hour.
        Assert.Equal(42, block.Bounds.Height, 0);
    }

    [AvaloniaFact]
    public void AnOrdinaryBlock_WearsNoMovedChip()
    {
        using var scene = new Scene(1440, 960);
        scene.ShowWeek(820);

        var block = Assert.Single(scene.SeriesBlocksOn(Tuesday));
        Assert.False(block.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "MovedChip").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void DraggingAMovedBlock_ToAnotherDay_MovesOnlyThatOccurrence()
    {
        using var scene = new Scene(1440, 960);
        scene.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);
        scene.ShowWeek(420);
        var surface = scene.Window.GetVisualDescendants().OfType<TimelineSurfaceView>().First();
        var block = Assert.Single(scene.SeriesBlocksOn(Thursday));
        var start = CenterOf(block, scene.Window);
        var target = new Point(start.X + surface.ColumnWidth, start.Y + 28); // a day later, 30 minutes later

        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(target);
        // While held, the moved occurrence previews in the next column, as a one-off does.
        Assert.NotEmpty(surface.FindControl<Canvas>("DragPreviewCanvas")!.Children);
        scene.Window.MouseUp(target, MouseButton.Left);
        scene.Render();

        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
        var moved = scene.Exceptions.Get(scene.Series.Id, Tuesday);
        Assert.Equal((Friday, new TimeOnly(9, 30), new TimeOnly(10, 15)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal((new TimeOnly(16, 0), new TimeOnly(17, 0)), (scene.Stored.StartTime, scene.Stored.EndTime));
        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Tuesday], scene.Stored.Recurrence?.DaysOfWeek);
        Assert.Single(scene.SeriesBlocksOn(Friday));
        Assert.Empty(scene.SeriesBlocksOn(Thursday));
        Assert.Single(scene.SeriesBlocksOn(Monday));
    }

    [AvaloniaFact]
    public void ResizingAMovedBlock_WithItsGrip_ChangesOnlyThatOccurrence()
    {
        using var scene = new Scene(1440, 960);
        scene.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);
        scene.ShowWeek(420);
        var block = Assert.Single(scene.SeriesBlocksOn(Thursday));
        var grip = CenterOf(block.FindControl<Border>("ResizeGrip")!, scene.Window);

        scene.Window.MouseDown(grip, MouseButton.Left);
        scene.Window.MouseMove(new Point(grip.X, grip.Y + 28));
        scene.Window.MouseUp(new Point(grip.X, grip.Y + 28), MouseButton.Left);
        scene.Render();

        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
        var moved = scene.Exceptions.Get(scene.Series.Id, Tuesday);
        Assert.Equal((Thursday, Nine, new TimeOnly(10, 15)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal((new TimeOnly(16, 0), new TimeOnly(17, 0)), (scene.Stored.StartTime, scene.Stored.EndTime));
    }

    [AvaloniaFact]
    public void ClickingAMovedBlock_OpensTheEditorOnItsOriginalDate()
    {
        using var scene = new Scene(1440, 960);
        scene.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);
        scene.ShowWeek(420);

        Click(scene, Assert.Single(scene.SeriesBlocksOn(Thursday)));

        var editor = Assert.IsType<SessionEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.Equal(Tuesday, editor.OccurrenceDate);
        Assert.True(scene.Find<Border>("OccurrenceChip").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void TwoOccurrencesOfOneSession_InOneColumn_AreBothDrawn_EachAtItsOwnTime()
    {
        using var scene = new Scene(1440, 960);
        scene.MoveStored(Tuesday.AddDays(7), Tuesday, Nine, NineFortyFive); // next Tuesday's, onto this one
        scene.ShowWeek(420);

        var both = scene.SeriesBlocksOn(Tuesday);
        Assert.Equal(2, both.Count);
        var tops = both.Select(view => view.TranslatePoint(default, scene.Window)!.Value.Y).OrderBy(y => y).ToList();
        Assert.Equal(7 * 56, tops[1] - tops[0], 0); // 9:00 and 16:00, seven hours apart
    }

    // ---- Captures (opt-in) ----

    /// <summary>
    /// The H1 mockup's state: a moved occurrence's editor, the move ticked with its own date
    /// and times. Runs only when BEBOOSTED_SCREENSHOT_DIR is set.
    /// </summary>
    [AvaloniaFact]
    public void CaptureOccurrenceExceptionEditor()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800), (1100, 720) })
        {
            var clock = new FakeClock(Tuesday);
            var tasks = new InMemoryTaskRepository();
            var blocks = new InMemoryCalendarBlockRepository();
            blocks.Tasks = tasks;
            var exceptions = new InMemoryOccurrenceExceptionRepository(blocks);
            var task = TaskItem.Create("Morning run — 5 km", clock.Now);
            tasks.Add(task);
            var series = CalendarBlock.CreateTaskSession(
                task.Id, Monday.AddDays(-7), new TimeOnly(6, 30), new TimeOnly(7, 15), clock.Now,
                RecurrenceRule.Weekly(
                    1, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Friday));
            blocks.Add(series);
            exceptions.Upsert(OccurrenceException.Move(
                series, Tuesday, Tuesday.AddDays(1), new TimeOnly(7, 0), new TimeOnly(7, 45)));
            var shell = TestShell.Create(tasks: tasks, blocks: blocks, exceptions: exceptions);
            var window = new MainWindow { DataContext = shell, Width = width, Height = height };
            window.Show();
            shell.Calendar.ViewKind = CalendarViewKind.Week;
            window.CaptureRenderedFrame();
            shell.Calendar.OpenTaskEditorForBlock(series.Id, Tuesday);
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame();
            var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(
                Path.Combine(directory!, $"occurrence-exception-editor-{width}x{height}.png"),
                new PngBitmapEncoderOptions());
            window.Close();
        }
    }
}
