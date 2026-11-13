using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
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
/// H1d, by keyboard and by screen reader: the THIS OCCURRENCE controls are Tab stops in visual
/// order, a keyboard nudge or resize of a moved occurrence keeps focus on that occurrence, and
/// the `moved` / `skipped` chips expose their lower-case word. Today is Tuesday, August 11,
/// 2026; the visible week runs Monday, August 10 to Sunday, August 16.
/// </summary>
public sealed class OccurrenceExceptionAccessUiTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Monday = Tuesday.AddDays(-1);     // Mon Aug 10
    private static readonly DateOnly Wednesday = Tuesday.AddDays(1);   // Wed Aug 12
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);    // Thu Aug 13
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly NineFortyFive = new(9, 45);

    private const string Occurrence = "Mark this occurrence complete";
    private const string Skip = "Skip this occurrence";
    private const string Restore = "Restore to the schedule";
    private const string Move = "Move only this occurrence";

    /// <summary>One shell over one exception store and one repeating session.</summary>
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
            Window = new MainWindow { DataContext = Shell, Width = 1280, Height = 800 };
            Window.Show();
            Window.CaptureRenderedFrame();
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

        public void SkipStored(DateOnly original)
        {
            Exceptions.Upsert(OccurrenceException.Skip(Series, original));
            Shell.Calendar.Reload();
            Render();
        }

        public void OpenEditor(DateOnly original)
        {
            Assert.NotNull(Shell.Calendar.OpenSessionEditorForBlock(Series.Id, original));
            Render();
        }

        public void ShowWeek()
        {
            Shell.Calendar.ViewKind = CalendarViewKind.Week;
            Render();
        }

        public void Render()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public T Find<T>(string name) where T : Control
            => Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

        /// <summary>The series' block view whose occurrence has this original date.</summary>
        public CalendarBlockView BlockView(DateOnly original)
            => Window.GetVisualDescendants().OfType<CalendarBlockView>()
                .Single(view => view.IsEffectivelyVisible
                    && view.DataContext is CalendarBlockViewModel block
                    && block.Id == Series.Id && block.OriginalDate == original);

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

        public void Dispose() => Window.Close();
    }

    // ---- The Tab order ----

    /// <summary>
    /// The authored control owning the focus (never a template part), by its accessible name,
    /// else its name: the same reading as the editor's own tab-order test.
    /// </summary>
    private static string FocusStop(Scene scene)
    {
        var focused = TopLevel.GetTopLevel(scene.Window)!.FocusManager!.GetFocusedElement() as Visual;
        for (var visual = focused; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is Control { TemplatedParent: null } control
                && (AutomationProperties.GetName(control) is not null || control.Name is not null))
            {
                return AutomationProperties.GetName(control) ?? control.Name!;
            }
        }

        return "null";
    }

    /// <summary>Real Tab or Shift+Tab presses from <paramref name="start"/>, one stop per press.</summary>
    private static List<string> TabStops(Scene scene, Control start, int count, bool backwards)
    {
        start.Focus();
        Dispatcher.UIThread.RunJobs();
        var stops = new List<string>();
        for (var i = 0; i < count; i++)
        {
            scene.Window.KeyPress(
                Key.Tab, backwards ? RawInputModifiers.Shift : RawInputModifiers.None, PhysicalKey.Tab, null);
            Dispatcher.UIThread.RunJobs();
            stops.Add(FocusStop(scene));
        }

        return stops;
    }

    /// <summary>Forward from the series' END to Repeats, and back from Repeats to END.</summary>
    private static void AssertSectionStops(Scene scene, IReadOnlyList<string> section)
    {
        var forward = section.Append("Repeats").ToList();
        Assert.Equal(forward, TabStops(scene, scene.Find<TimePicker>("SessionEndPicker"), forward.Count, backwards: false));

        var backward = Enumerable.Reverse(section).Append("End time").ToList();
        Assert.Equal(backward, TabStops(scene, scene.Find<CheckBox>("SessionRepeatsBox"), backward.Count, backwards: true));
    }

    [AvaloniaFact]
    public void TabOrder_AnOrdinaryOccurrence_WithMoveUnticked_StopsOnSkipAndMove()
    {
        using var scene = new Scene(new TimeOnly(16, 0), new TimeOnly(17, 0), DayOfWeek.Monday, DayOfWeek.Tuesday);
        scene.OpenEditor(Tuesday);

        AssertSectionStops(scene, [Occurrence, Skip, Move]);
    }

    [AvaloniaFact]
    public void TabOrder_WithMoveTicked_StopsOnTheThreeMoveFields_InOrder()
    {
        using var scene = new Scene(new TimeOnly(16, 0), new TimeOnly(17, 0), DayOfWeek.Monday, DayOfWeek.Tuesday);
        scene.OpenEditor(Tuesday);
        ((SessionEditorViewModel)scene.Shell.Calendar.ActiveTaskEditor!).IsMovingOccurrence = true;
        scene.Render();

        AssertSectionStops(scene, [Occurrence, Skip, Move, "MoveDatePicker", "MoveStartPicker", "MoveEndPicker"]);
    }

    [AvaloniaFact]
    public void TabOrder_AMovedOccurrence_OpensTicked_AndStopsOnTheMoveFields()
    {
        using var scene = new Scene(new TimeOnly(16, 0), new TimeOnly(17, 0), DayOfWeek.Monday, DayOfWeek.Tuesday);
        scene.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);
        scene.OpenEditor(Tuesday);

        AssertSectionStops(scene, [Occurrence, Skip, Move, "MoveDatePicker", "MoveStartPicker", "MoveEndPicker"]);
    }

    [AvaloniaFact]
    public void TabOrder_ASkippedOccurrence_StopsOnRestore_AndNotOnTheHiddenCompletionOrMove()
    {
        using var scene = new Scene(new TimeOnly(16, 0), new TimeOnly(17, 0), DayOfWeek.Monday, DayOfWeek.Tuesday);
        scene.SkipStored(Tuesday);
        scene.OpenEditor(Tuesday);

        AssertSectionStops(scene, [Restore]);
    }

    /// <summary>
    /// A control clicked with the mouse holds focus, and Tab goes on from it to the next stop
    /// in the order, never back to the first.
    /// </summary>
    [AvaloniaFact]
    public void TabFromTheClickedMoveBox_GoesToTheNextStop_EitherWay()
    {
        using var scene = new Scene(new TimeOnly(16, 0), new TimeOnly(17, 0), DayOfWeek.Monday, DayOfWeek.Tuesday);
        scene.OpenEditor(Tuesday);
        var moveBox = scene.Find<CheckBox>("SessionMoveBox");

        Click(scene, moveBox);   // ticks it: the fields follow it
        Assert.True(moveBox.IsChecked);
        scene.Window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("MoveDatePicker", FocusStop(scene));

        Click(scene, moveBox);   // unticks it
        Assert.False(moveBox.IsChecked);
        scene.Window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Skip, FocusStop(scene));
    }

    private static void Click(Scene scene, Control control)
    {
        var point = control.TranslatePoint(
            new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), scene.Window)!.Value;
        scene.Window.MouseDown(point, MouseButton.Left);
        scene.Window.MouseUp(point, MouseButton.Left);
        scene.Render();
    }

    // ---- Focus after a keyboard nudge or resize (review I1) ----

    /// <summary>Morning run on Mon, Wed and Fri, 6:30 to 7:15; Wednesday's is moved to Thursday, 7:00 to 7:45.</summary>
    private static Scene MorningRunWithWednesdayOnThursday()
    {
        var scene = new Scene(
            new TimeOnly(6, 30), new TimeOnly(7, 15), DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday);
        scene.MoveStored(Wednesday, Thursday, new TimeOnly(7, 0), new TimeOnly(7, 45));
        scene.ShowWeek();
        return scene;
    }

    [AvaloniaFact]
    public void DownTwice_OnAMovedBlock_MovesThatOccurrenceTwice_AndKeepsFocusOnIt()
    {
        using var scene = MorningRunWithWednesdayOnThursday();
        scene.BlockView(Wednesday).Focus();
        Dispatcher.UIThread.RunJobs();

        scene.Press(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown);

        Assert.Equal(new TimeOnly(7, 15), scene.Exceptions.Get(scene.Series.Id, Wednesday)?.MovedStart);
        Assert.Equal((Wednesday, true), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));

        scene.Press(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown);

        var moved = scene.Exceptions.Get(scene.Series.Id, Wednesday);
        Assert.Equal((Thursday, new TimeOnly(7, 30), new TimeOnly(8, 15)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal((new TimeOnly(6, 30), new TimeOnly(7, 15)), (scene.Stored.StartTime, scene.Stored.EndTime));
        Assert.Equal((Wednesday, true), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));
    }

    [AvaloniaFact]
    public void ShiftDownTwice_OnAMovedBlock_ResizesThatOccurrenceTwice_AndKeepsFocusOnIt()
    {
        using var scene = MorningRunWithWednesdayOnThursday();
        scene.BlockView(Wednesday).Focus();
        Dispatcher.UIThread.RunJobs();

        scene.Press(Key.Down, RawInputModifiers.Shift, PhysicalKey.ArrowDown);

        Assert.Equal(new TimeOnly(8, 0), scene.Exceptions.Get(scene.Series.Id, Wednesday)?.MovedEnd);
        Assert.Equal((Wednesday, true), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));

        scene.Press(Key.Down, RawInputModifiers.Shift, PhysicalKey.ArrowDown);

        var moved = scene.Exceptions.Get(scene.Series.Id, Wednesday);
        Assert.Equal((Thursday, new TimeOnly(7, 0), new TimeOnly(8, 15)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal((new TimeOnly(6, 30), new TimeOnly(7, 15)), (scene.Stored.StartTime, scene.Stored.EndTime));
        Assert.Equal((Wednesday, true), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));
    }

    [AvaloniaFact]
    public void DownTwice_OnAnOrdinaryBlock_MovesTheSeriesTwice_AndKeepsFocusOnThatBlock()
    {
        using var scene = MorningRunWithWednesdayOnThursday();
        scene.BlockView(Monday).Focus();
        Dispatcher.UIThread.RunJobs();

        scene.Press(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown);

        Assert.Equal(new TimeOnly(6, 45), scene.Stored.StartTime);
        Assert.Equal((Monday, false), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));

        scene.Press(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown);

        Assert.Equal((new TimeOnly(7, 0), new TimeOnly(7, 45)), (scene.Stored.StartTime, scene.Stored.EndTime));
        var moved = scene.Exceptions.Get(scene.Series.Id, Wednesday);
        Assert.Equal((Thursday, new TimeOnly(7, 0), new TimeOnly(7, 45)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal((Monday, false), (scene.FocusedBlock()?.OriginalDate, scene.FocusedBlock()?.IsMoved));
    }

    // ---- What a screen reader gets from the chips (review M2) ----

    /// <summary>The names of the content-view peers in the chip and everything inside it.</summary>
    private static List<string> ContentViewNames(Control chip)
        => new[] { chip }.Concat(chip.GetVisualDescendants().OfType<Control>())
            .Select(ControlAutomationPeer.CreatePeerForElement)
            .Where(peer => peer.IsContentElement())
            .Select(peer => peer.GetName())
            .ToList();

    [AvaloniaTheory]
    [InlineData(false, "moved", "MOVED")]
    [InlineData(true, "skipped", "SKIPPED")]
    public void TheEditorChip_ReadsItsLowerCaseWord_ThroughItsPeer(bool skipped, string word, string drawn)
    {
        using var scene = new Scene(new TimeOnly(16, 0), new TimeOnly(17, 0), DayOfWeek.Monday, DayOfWeek.Tuesday);
        if (skipped)
        {
            scene.SkipStored(Tuesday);
        }
        else
        {
            scene.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);
        }

        scene.OpenEditor(Tuesday);
        var chip = scene.Find<Border>("OccurrenceChip");
        Assert.True(chip.IsEffectivelyVisible);
        Assert.Equal(drawn, chip.GetVisualDescendants().OfType<TextBlock>().Single().Text);

        var names = ContentViewNames(chip);

        Assert.Equal([word], names);
        Assert.DoesNotContain(drawn, names);
    }

    [AvaloniaFact]
    public void TheWeekBlocksMovedChip_ReadsMoved_ThroughItsPeer()
    {
        using var scene = MorningRunWithWednesdayOnThursday();
        var chip = scene.BlockView(Wednesday).GetVisualDescendants().OfType<Border>().Single(b => b.Name == "MovedChip");
        Assert.True(chip.IsEffectivelyVisible);

        var names = ContentViewNames(chip);

        Assert.Equal(["moved"], names);
        Assert.DoesNotContain("MOVED", names);
    }
}
