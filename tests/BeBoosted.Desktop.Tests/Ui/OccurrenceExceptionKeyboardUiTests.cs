using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
/// H1e, items R1 and R4, with real key presses on the Week grid. A keyboard step never restores
/// a moved occurrence: a step that would land exactly on the series' own place for it takes one
/// more step in the same direction, so a held key never ends up editing the whole series. And a
/// key press acts on the block that holds focus, whichever occurrence of its series that is.
/// Today is Tuesday, August 11, 2026; the visible week runs Monday, August 10 to Sunday, August 16.
/// </summary>
public sealed class OccurrenceExceptionKeyboardUiTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Monday = Tuesday.AddDays(-1);     // Mon Aug 10
    private static readonly DateOnly Wednesday = Tuesday.AddDays(1);   // Wed Aug 12
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);    // Thu Aug 13
    private static readonly DateOnly Friday = Tuesday.AddDays(3);      // Fri Aug 14
    private static readonly DateOnly NextTuesday = Tuesday.AddDays(7); // Tue Aug 18
    private static readonly TimeOnly Four = new(16, 0);
    private static readonly TimeOnly Five = new(17, 0);

    /// <summary>One shell over one exception store and one repeating session, the Week shown.</summary>
    private sealed class Scene : IDisposable
    {
        public Scene(TimeOnly start, TimeOnly end, params DayOfWeek[] days)
        {
            var clock = new FakeClock(Tuesday);
            Blocks.Tasks = Tasks;
            Exceptions = new InMemoryOccurrenceExceptionRepository(Blocks);
            var task = TaskItem.Create("Morning run — 5 km", clock.Now);
            Tasks.Add(task);
            Series = CalendarBlock.CreateTaskSession(
                task.Id, Monday.AddDays(-7), start, end, clock.Now, RecurrenceRule.Weekly(1, days));
            Blocks.Add(Series);
            Shell = TestShell.Create(tasks: Tasks, blocks: Blocks, exceptions: Exceptions);
            Shell.Calendar.ViewKind = CalendarViewKind.Week;
            Window = new MainWindow { DataContext = Shell, Width = 1280, Height = 800 };
            Window.Show();
            Render();
        }

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public ShellViewModel Shell { get; }

        public MainWindow Window { get; }

        public CalendarBlock Series { get; }

        public CalendarBlock Stored => Blocks.GetById(Series.Id) ?? throw new InvalidOperationException("gone");

        public void MoveStored(DateOnly original, DateOnly date, TimeOnly start, TimeOnly end)
        {
            Exceptions.Upsert(OccurrenceException.Move(Series, original, date, start, end));
            Shell.Calendar.Reload();
            Render();
        }

        public void Render()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        /// <summary>The series' block view whose occurrence has this original date.</summary>
        public CalendarBlockView BlockView(DateOnly original)
            => Window.GetVisualDescendants().OfType<CalendarBlockView>()
                .Single(view => view.IsEffectivelyVisible
                    && view.DataContext is CalendarBlockViewModel block
                    && block.Id == Series.Id && block.OriginalDate == original);

        public void FocusBlock(DateOnly original)
        {
            BlockView(original).Focus();
            Dispatcher.UIThread.RunJobs();
        }

        /// <summary>The block view that holds focus, if any.</summary>
        public CalendarBlockViewModel? FocusedBlock()
        {
            var focused = TopLevel.GetTopLevel(Window)?.FocusManager?.GetFocusedElement() as Visual;
            var view = focused as CalendarBlockView
                ?? focused?.GetVisualAncestors().OfType<CalendarBlockView>().FirstOrDefault();
            return view?.DataContext as CalendarBlockViewModel;
        }

        public void Press(Key key, RawInputModifiers modifiers, PhysicalKey physical)
        {
            Window.KeyPress(key, modifiers, physical, null);
            // The reload rebuilds every block; focus comes back after layout, posted.
            Render();
        }

        public OccurrenceException? Exception(DateOnly original) => Exceptions.Get(Series.Id, original);

        public void Dispose() => Window.Close();
    }

    // ---- R1: a keyboard step never restores a moved occurrence ----

    [AvaloniaFact]
    public void HoldingUp_OnAMovedOccurrence_PassesTheSeriesTimeWithoutStopping_AndTheSeriesNeverChanges()
    {
        using var scene = new Scene(Four, Five, DayOfWeek.Tuesday);
        scene.MoveStored(Tuesday, Tuesday, Five, new TimeOnly(18, 0));
        scene.FocusBlock(Tuesday);

        var starts = new List<TimeOnly?>();
        for (var press = 0; press < 6; press++)
        {
            scene.Press(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp);

            var moved = scene.Exception(Tuesday);
            Assert.Equal(OccurrenceExceptionKind.Moved, moved?.Kind);
            Assert.Equal((Four, Five), (scene.Stored.StartTime, scene.Stored.EndTime));
            Assert.Equal((Tuesday, true), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));
            starts.Add(moved?.MovedStart);
        }

        Assert.Equal(
            new TimeOnly?[] { new TimeOnly(16, 45), new TimeOnly(16, 30), new TimeOnly(16, 15), new TimeOnly(15, 45), new TimeOnly(15, 30), new TimeOnly(15, 15) },
            starts);
    }

    [AvaloniaFact]
    public void ShiftUp_OnAMovedOccurrence_PassesTheSeriesLengthWithoutStopping()
    {
        using var scene = new Scene(Four, Five, DayOfWeek.Tuesday);
        scene.MoveStored(Tuesday, Tuesday, Four, new TimeOnly(17, 30));
        scene.FocusBlock(Tuesday);

        var ends = new List<TimeOnly?>();
        for (var press = 0; press < 3; press++)
        {
            scene.Press(Key.Up, RawInputModifiers.Shift, PhysicalKey.ArrowUp);

            var moved = scene.Exception(Tuesday);
            Assert.Equal((OccurrenceExceptionKind.Moved, Four), (moved?.Kind, moved?.MovedStart));
            Assert.Equal((Four, Five), (scene.Stored.StartTime, scene.Stored.EndTime));
            Assert.Equal((Tuesday, true), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));
            ends.Add(moved?.MovedEnd);
        }

        Assert.Equal(new TimeOnly?[] { new TimeOnly(17, 15), new TimeOnly(16, 45), new TimeOnly(16, 30) }, ends);
    }

    [AvaloniaFact]
    public void ShiftDown_OnAMovedOccurrence_PassesTheSeriesLengthWithoutStopping()
    {
        using var scene = new Scene(Four, Five, DayOfWeek.Tuesday);
        scene.MoveStored(Tuesday, Tuesday, Four, new TimeOnly(16, 30));
        scene.FocusBlock(Tuesday);

        var ends = new List<TimeOnly?>();
        for (var press = 0; press < 3; press++)
        {
            scene.Press(Key.Down, RawInputModifiers.Shift, PhysicalKey.ArrowDown);

            var moved = scene.Exception(Tuesday);
            Assert.Equal((OccurrenceExceptionKind.Moved, Four), (moved?.Kind, moved?.MovedStart));
            Assert.Equal((Four, Five), (scene.Stored.StartTime, scene.Stored.EndTime));
            Assert.Equal((Tuesday, true), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));
            ends.Add(moved?.MovedEnd);
        }

        Assert.Equal(new TimeOnly?[] { new TimeOnly(16, 45), new TimeOnly(17, 15), new TimeOnly(17, 30) }, ends);
    }

    [AvaloniaFact]
    public void LeftAndRight_OnAMovedOccurrence_PassTheSeriesDayWithoutStopping()
    {
        using var scene = new Scene(Four, Five, DayOfWeek.Tuesday);
        scene.MoveStored(Tuesday, Thursday, Four, Five);
        scene.FocusBlock(Tuesday);

        var dates = new List<DateOnly?>();
        foreach (var (key, physical) in new[]
        {
            (Key.Left, PhysicalKey.ArrowLeft),
            (Key.Left, PhysicalKey.ArrowLeft),
            (Key.Right, PhysicalKey.ArrowRight),
        })
        {
            scene.Press(key, RawInputModifiers.None, physical);

            var moved = scene.Exception(Tuesday);
            Assert.Equal((OccurrenceExceptionKind.Moved, Four, Five), (moved?.Kind, moved?.MovedStart, moved?.MovedEnd));
            Assert.Equal((Four, Five), (scene.Stored.StartTime, scene.Stored.EndTime));
            Assert.Equal([DayOfWeek.Tuesday], scene.Stored.Recurrence?.DaysOfWeek);
            Assert.Equal((Tuesday, true), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));
            dates.Add(moved?.MovedDate);
        }

        Assert.Equal(new DateOnly?[] { Wednesday, Monday, Wednesday }, dates);
    }

    // ---- From the H1e review (M2 and N1): Down, the steps that do not fit, and a short occurrence ----

    [AvaloniaFact]
    public void HoldingDown_OnAMovedOccurrence_PassesTheSeriesTimeWithoutStopping_AndTheSeriesNeverChanges()
    {
        using var scene = new Scene(Four, Five, DayOfWeek.Tuesday);
        scene.MoveStored(Tuesday, Tuesday, new TimeOnly(15, 0), Four);
        scene.FocusBlock(Tuesday);

        var starts = new List<TimeOnly?>();
        for (var press = 0; press < 4; press++)
        {
            scene.Press(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown);

            var moved = scene.Exception(Tuesday);
            Assert.Equal(OccurrenceExceptionKind.Moved, moved?.Kind);
            Assert.Equal((Four, Five), (scene.Stored.StartTime, scene.Stored.EndTime));
            Assert.Equal((Tuesday, true), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));
            starts.Add(moved?.MovedStart);
        }

        Assert.Equal(
            new TimeOnly?[] { new TimeOnly(15, 15), new TimeOnly(15, 30), new TimeOnly(15, 45), new TimeOnly(16, 15) },
            starts);
    }

    /// <summary>
    /// Up would land the occurrence on its series' place at midnight, and the extra step would
    /// leave the day: nothing happens, and nothing is reported.
    /// </summary>
    [AvaloniaFact]
    public void Up_WhoseExtraStepWouldLeaveTheDay_DoesNothing()
    {
        using var scene = new Scene(TimeOnly.MinValue, new TimeOnly(0, 15), DayOfWeek.Tuesday);
        scene.MoveStored(Tuesday, Tuesday, new TimeOnly(0, 15), new TimeOnly(0, 30));
        scene.FocusBlock(Tuesday);

        scene.Press(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp);

        var moved = scene.Exception(Tuesday);
        Assert.Equal((Tuesday, new TimeOnly(0, 15), new TimeOnly(0, 30)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal((TimeOnly.MinValue, new TimeOnly(0, 15)), (scene.Stored.StartTime, scene.Stored.EndTime));
        Assert.Null(scene.Shell.Failures.Message);
    }

    /// <summary>
    /// Shift+Up would give the occurrence its series' own length, and the extra step would make
    /// its end reach its start: nothing happens, and nothing is reported.
    /// </summary>
    [AvaloniaFact]
    public void ShiftUp_WhoseExtraStepWouldEndTheOccurrenceAtItsStart_DoesNothing()
    {
        using var scene = new Scene(Four, new TimeOnly(16, 15), DayOfWeek.Tuesday);
        scene.MoveStored(Tuesday, Tuesday, Four, new TimeOnly(16, 30));
        scene.FocusBlock(Tuesday);

        scene.Press(Key.Up, RawInputModifiers.Shift, PhysicalKey.ArrowUp);

        var moved = scene.Exception(Tuesday);
        Assert.Equal((Tuesday, Four, new TimeOnly(16, 30)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Null(scene.Shell.Failures.Message);
    }

    /// <summary>
    /// A two-minute occurrence of a five-minute series, moved to Wednesday. Left would land it on
    /// Tuesday, where the move stretches it to the five minutes a block may not go under: that is
    /// the series' own place, so Left takes the extra step to Monday instead of restoring it.
    /// </summary>
    [AvaloniaFact]
    public void Left_OnAnOccurrenceShorterThanFiveMinutes_DoesNotRestoreIt()
    {
        using var scene = new Scene(Four, new TimeOnly(16, 5), DayOfWeek.Tuesday);
        scene.MoveStored(Tuesday, Wednesday, Four, new TimeOnly(16, 2));
        scene.FocusBlock(Tuesday);

        scene.Press(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft);

        var moved = scene.Exception(Tuesday);
        Assert.Equal((OccurrenceExceptionKind.Moved, Monday), (moved?.Kind, moved?.MovedDate));
        Assert.Equal((Four, new TimeOnly(16, 5)), (scene.Stored.StartTime, scene.Stored.EndTime));
    }

    // ---- R4: a key press acts on the block that holds focus ----

    /// <summary>Morning run on Mon, Wed and Fri, 6:30 to 7:15; Wednesday's is moved to Thursday, 7:00 to 7:45.</summary>
    private static Scene MorningRunWithWednesdayOnThursday()
    {
        var scene = new Scene(
            new TimeOnly(6, 30), new TimeOnly(7, 15), DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday);
        scene.MoveStored(Wednesday, Thursday, new TimeOnly(7, 0), new TimeOnly(7, 45));
        return scene;
    }

    /// <summary>
    /// Friday's block is not the first of its series in the week, so focus coming back to the
    /// first block with the session's id would land on Monday's.
    /// </summary>
    [AvaloniaFact]
    public void DownTwice_OnAnOrdinaryBlockThatIsNotTheFirstOfItsSeries_MovesTheSeries_AndKeepsFocusOnThatBlock()
    {
        using var scene = MorningRunWithWednesdayOnThursday();
        scene.FocusBlock(Friday);

        scene.Press(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown);

        Assert.Equal(new TimeOnly(6, 45), scene.Stored.StartTime);
        Assert.Equal((Friday, false), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));

        scene.Press(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown);

        Assert.Equal((new TimeOnly(7, 0), new TimeOnly(7, 45)), (scene.Stored.StartTime, scene.Stored.EndTime));
        var moved = scene.Exception(Wednesday);
        Assert.Equal((Thursday, new TimeOnly(7, 0), new TimeOnly(7, 45)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal((Friday, false), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));
    }

    /// <summary>
    /// Two blocks of one session in one column: Tuesday's own at 16:00, and next Tuesday's moved
    /// there at 9:00. Two presses on each act on that one, and focus stays on it between them.
    /// </summary>
    [AvaloniaFact]
    public void TwoBlocksOfOneSessionInOneColumn_KeyPressesOnEach_ActOnThatOne()
    {
        using var scene = new Scene(Four, Five, DayOfWeek.Tuesday);
        scene.MoveStored(NextTuesday, Tuesday, new TimeOnly(9, 0), new TimeOnly(9, 45));

        scene.FocusBlock(Tuesday);
        scene.Press(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown);
        scene.Press(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown);

        Assert.Equal((new TimeOnly(16, 30), new TimeOnly(17, 30)), (scene.Stored.StartTime, scene.Stored.EndTime));
        var moved = scene.Exception(NextTuesday);
        Assert.Equal((Tuesday, new TimeOnly(9, 0), new TimeOnly(9, 45)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal((Tuesday, false), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));

        scene.FocusBlock(NextTuesday);
        scene.Press(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown);
        scene.Press(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown);

        moved = scene.Exception(NextTuesday);
        Assert.Equal((Tuesday, new TimeOnly(9, 30), new TimeOnly(10, 15)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal((new TimeOnly(16, 30), new TimeOnly(17, 30)), (scene.Stored.StartTime, scene.Stored.EndTime));
        Assert.Equal((NextTuesday, true), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));
    }
}
