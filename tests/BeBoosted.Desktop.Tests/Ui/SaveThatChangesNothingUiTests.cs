using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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
/// H3e with real input on the window and a clock that moves between gestures, as the app's does:
/// a re-slot proposal dragged away and back onto its own place writes nothing, so a real Ctrl+Z
/// still takes back Needs more time and its draft (R-M1); and Today's Change time saved as it was
/// puts focus back on the row, as a change does (R-N1). Today is Tuesday 11 August 2026; en-US.
/// </summary>
public sealed class SaveThatChangesNothingUiTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;   // Tue Aug 11

    private const double HourHeight = 56;

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    /// <summary>A clock the test moves by hand, within today.</summary>
    private sealed class HandClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(Tuesday.ToDateTime(At(14, 10)));

        public DateOnly Today => Tuesday;
    }

    /// <summary>The window over in-memory stores, with "Read chapter" (60 minutes) in the Inbox; en-US.</summary>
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

        /// <summary>The Week's one plan-draft block.</summary>
        public CalendarBlockView ProposalView()
            => Window.GetVisualDescendants().OfType<CalendarBlockView>()
                .Single(view => view.IsEffectivelyVisible && view.DataContext is CalendarBlockViewModel { IsProposal: true });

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

        public object? Focused => TopLevel.GetTopLevel(Window)?.FocusManager?.GetFocusedElement();

        public void Dispose()
        {
            _window?.Close();
            CultureInfo.CurrentCulture = _previous;
        }
    }

    // ---- R-M1 ----

    [AvaloniaFact]
    public void AReslotProposalDraggedBackOntoItsOwnPlace_WritesNothing_AndARealCtrlZTakesBackNeedsMoreTime()
    {
        using var scene = new Scene(CalendarViewKind.Week);
        var session = CalendarBlock.CreateTaskSession(scene.Reading.Id, Tuesday, At(9), At(10), scene.Clock.Now);
        scene.Blocks.Add(session);
        scene.Shell.Calendar.RecordOutcome(session.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(40));
        scene.Render();
        Assert.True(scene.Shell.Calendar.HasDraft, "no re-slot draft was made");
        var proposal = Assert.IsType<CalendarBlockViewModel>(scene.ProposalView().DataContext);
        var place = (proposal.Date, proposal.StartTime, proposal.EndTime);
        scene.Later();

        scene.DragAwayAndBack(scene.ProposalView());

        var after = Assert.IsType<CalendarBlockViewModel>(scene.ProposalView().DataContext);
        Assert.Equal(place, (after.Date, after.StartTime, after.EndTime));

        scene.CtrlZ();

        Assert.Null(scene.Shell.Failures.Message);
        Assert.Equal(BlockOutcome.None, scene.Session.Outcome);
        Assert.Equal(TimeSpan.FromMinutes(60), scene.Tasks.GetById(scene.Reading.Id)?.EstimatedDuration);
        Assert.False(scene.Shell.Calendar.HasDraft, "the re-slot draft is still on the card");
        Assert.Empty(scene.Entries);
    }

    // ---- R-N1 ----

    [AvaloniaFact]
    public void TodaysChangeTimeSavedUnchanged_PutsFocusBackOnTheRow()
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

        // Change time opens from the row's own button, so that is where focus is when Save is pressed.
        var changeTime = scene.Window.GetVisualDescendants().OfType<Button>()
            .Single(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == row.ChangeTimeActionName);
        Assert.True(changeTime.Focus(), "the Change time button took no focus");
        scene.Render();

        Assert.True(Assert.IsType<ScheduleFlyoutViewModel>(row.ScheduleEditor).Confirm());
        scene.Render();

        Assert.Equal(stamped, scene.Session.ModifiedAt);
        Assert.True(
            scene.Focused is Border { DataContext: DailyRowViewModel focused } && focused.TaskId == scene.Reading.Id,
            $"expected the row to hold focus, got {scene.Focused?.GetType().Name ?? "nothing"}");
    }
}
