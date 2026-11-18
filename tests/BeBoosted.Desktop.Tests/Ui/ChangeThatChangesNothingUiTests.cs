using System.Globalization;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// H3c fix round 1, I1, with real input on the window and a clock that moves between gestures, as
/// the app's does: a drag released on the block's own place, and Today's Change time saved as it
/// was, write nothing, so the entry before them still undoes with a real Ctrl+Z. Today is Tuesday
/// 11 August 2026; en-US.
/// </summary>
public sealed class ChangeThatChangesNothingUiTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Wednesday = Tuesday.AddDays(1);

    private const double HourHeight = 56;

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    /// <summary>A clock the test moves by hand, within today.</summary>
    private sealed class HandClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(Tuesday.ToDateTime(At(14, 10)));

        public DateOnly Today => Tuesday;
    }

    /// <summary>The window over in-memory stores, with "Read chapter" in the Inbox; en-US.</summary>
    private sealed class Scene : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;
        private readonly MainWindow? _window;

        public Scene(CalendarViewKind view)
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            try
            {
                Blocks.Tasks = Tasks;
                Reading = TaskItem.Create("Read chapter", Clock.Now, estimatedDuration: TimeSpan.FromMinutes(60));
                Tasks.Add(Reading);
                Shell = TestShell.Create(tasks: Tasks, blocks: Blocks, clock: Clock);
                Shell.Calendar.ViewKind = view;
                Shell.Calendar.Reload();
                _window = new MainWindow { DataContext = Shell, Width = 1440, Height = 960 };
                _window.Show();
                Render();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public HandClock Clock { get; } = new();

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public TaskItem Reading { get; }

        public ShellViewModel Shell { get; }

        public MainWindow Window => _window ?? throw new InvalidOperationException("The scene has no window.");

        public List<IUndoEntry> Entries => [.. Shell.Calendar.Ledger.Entries.Select(recorded => recorded.Entry)];

        public CalendarBlock Session => Assert.Single(Blocks.GetForTask(Reading.Id));

        public void Later() => Clock.Now = Clock.Now.AddMinutes(1);

        public void Render()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public CalendarBlockView View(CalendarBlock session)
            => Window.GetVisualDescendants().OfType<CalendarBlockView>()
                .Single(view => view.IsEffectivelyVisible
                    && view.DataContext is CalendarBlockViewModel { IsProposal: false } block
                    && block.Id == session.Id);

        /// <summary>
        /// A real press on the block, a drag well past the threshold, back to a point a few pixels
        /// from where it started (inside the same snapped slot), and the release there.
        /// </summary>
        public void DragAwayAndBack(CalendarBlockView view)
        {
            var start = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), Window)!.Value;
            var home = new Point(start.X, start.Y + 6);
            Window.MouseMove(start);
            Window.MouseDown(start, MouseButton.Left);
            Window.MouseMove(new Point(start.X, start.Y + HourHeight));
            Render();
            Window.MouseMove(home);
            Render();
            Window.MouseUp(home, MouseButton.Left);
            Render();
        }

        public void CtrlZ()
        {
            Window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, keySymbol: "z");
            Render();
        }

        public void Dispose()
        {
            _window?.Close();
            CultureInfo.CurrentCulture = _previous;
        }
    }

    [AvaloniaFact]
    public void ADragReleasedOnItsOwnPlace_WritesNothing_AndARealCtrlZStillUndoesTheScheduleBeforeIt()
    {
        using var scene = new Scene(CalendarViewKind.Week);
        scene.Shell.Calendar.ScheduleTask(scene.Reading.Id, Wednesday, At(14));
        scene.Render();
        var stamped = scene.Session.ModifiedAt;
        scene.Later();

        scene.DragAwayAndBack(scene.View(scene.Session));

        Assert.Equal((Wednesday, At(14), stamped), (scene.Session.Date, scene.Session.StartTime, scene.Session.ModifiedAt));
        Assert.IsType<ScheduleUndoEntry>(Assert.Single(scene.Entries));

        scene.CtrlZ();

        Assert.Empty(scene.Blocks.GetForTask(scene.Reading.Id));
        Assert.Empty(scene.Entries);
        Assert.Null(scene.Shell.Failures.Message);
    }

    [AvaloniaFact]
    public void ADragReleasedOnItsOwnPlace_AfterAMove_LeavesTheMoveUndoable_WithARealCtrlZ()
    {
        using var scene = new Scene(CalendarViewKind.Week);
        scene.Shell.Calendar.ScheduleTask(scene.Reading.Id, Wednesday, At(14));
        scene.Render();
        scene.Later();
        scene.Shell.Calendar.MoveBlock(scene.Session.Id, Wednesday, At(15));
        scene.Render();
        scene.Later();

        scene.DragAwayAndBack(scene.View(scene.Session));

        Assert.Equal(At(15), scene.Session.StartTime);
        Assert.IsType<MoveUndoEntry>(scene.Entries[0]);

        scene.CtrlZ();

        Assert.Equal((Wednesday, At(14)), (scene.Session.Date, scene.Session.StartTime));
        Assert.IsType<ScheduleUndoEntry>(Assert.Single(scene.Entries));
        Assert.Null(scene.Shell.Failures.Message);
    }

    [AvaloniaFact]
    public void TodaysChangeTimeSavedUnchanged_WritesNothing_AndARealCtrlZStillUndoesTheScheduleBeforeIt()
    {
        using var scene = new Scene(CalendarViewKind.Today);
        var schedule = Assert.IsType<ScheduleFlyoutViewModel>(
            scene.Shell.Calendar.Daily.UnscheduledRows.Single(row => row.TaskId == scene.Reading.Id).ScheduleEditor);
        schedule.Start = new TimeSpan(16, 0, 0);
        Assert.True(schedule.Confirm());
        scene.Render();
        var stamped = scene.Session.ModifiedAt;
        scene.Later();

        var row = scene.Shell.Calendar.Daily.ScheduledRows.Single(r => r.BlockId == scene.Session.Id);
        Assert.True(Assert.IsType<ScheduleFlyoutViewModel>(row.ScheduleEditor).Confirm());
        scene.Render();

        Assert.Equal(stamped, scene.Session.ModifiedAt);

        scene.CtrlZ();

        Assert.Empty(scene.Blocks.GetForTask(scene.Reading.Id));
        Assert.Empty(scene.Entries);
        Assert.Null(scene.Shell.Failures.Message);
    }
}
