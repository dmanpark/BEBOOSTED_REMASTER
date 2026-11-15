using System.Globalization;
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
/// H3c with real input on the window: arrow keys on the Week grid make one entry per run of
/// presses (ruling 5), a drag makes one, and a real Ctrl+Z after each kind of change returns the
/// store and what the Week or Today shows to exactly where they were. Today is Tuesday 11 August
/// 2026 at 2:10 PM (the week runs Monday 10 to Sunday 16 August); en-US.
/// </summary>
public sealed class ChangeEntryUiTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Monday = Tuesday.AddDays(-1);
    private static readonly DateOnly Wednesday = Tuesday.AddDays(1);
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);
    private static readonly DateOnly Friday = Tuesday.AddDays(3);

    private const double HourHeight = 56;

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    /// <summary>
    /// The window over in-memory stores, in en-US: "Essay" today 2–3 PM, "Lab report" Thursday 4–5
    /// PM and Friday 9–10 AM, "Gym" on Tuesdays and Thursdays 4–5 PM with today's moved to 6–7 PM,
    /// and "Read chapter" in the Inbox. Disposing closes the window and restores the culture.
    /// </summary>
    private sealed class Scene : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;
        private readonly FakeClock _clock = new(Tuesday);
        private readonly MainWindow? _window;

        public Scene(CalendarViewKind view = CalendarViewKind.Week)
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            try
            {
                Blocks.Tasks = Tasks;
                Exceptions = new InMemoryOccurrenceExceptionRepository(Blocks);
                Notes = new InMemorySessionNoteRepository(Blocks);
                Essay = Session(Task("Essay"), Tuesday, At(14), At(15));
                var lab = Task("Lab report");
                Lab = Session(lab, Thursday, At(16), At(17));
                Session(lab, Friday, At(9), At(10));
                Gym = Session(
                    Task("Gym"), Monday.AddDays(-7), At(16), At(17),
                    RecurrenceRule.Weekly(1, DayOfWeek.Tuesday, DayOfWeek.Thursday));
                Exceptions.Upsert(OccurrenceException.Move(Gym, Tuesday, Tuesday, At(18), At(19)));
                Reading = Task("Read chapter");
                Shell = TestShell.Create(
                    tasks: Tasks, blocks: Blocks, completions: Completions, outcomeLedger: Outcomes,
                    notes: Notes, exceptions: Exceptions, clock: _clock);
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

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public InMemorySessionOutcomeLedger Outcomes { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public InMemorySessionNoteRepository Notes { get; }

        public ShellViewModel Shell { get; }

        public CalendarViewModel Calendar => Shell.Calendar;

        public MainWindow Window => _window ?? throw new InvalidOperationException("The scene has no window.");

        public CalendarBlock Essay { get; }

        public CalendarBlock Lab { get; }

        public CalendarBlock Gym { get; }

        public TaskItem Reading { get; }

        public List<IUndoEntry> Entries => [.. Calendar.Ledger.Entries.Select(recorded => recorded.Entry)];

        public TaskItem TaskOf(CalendarBlock session)
            => Tasks.GetAll().Single(task => task.Id == session.TaskId);

        public void Render()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        /// <summary>The Week's block view for this session's occurrence (its original date).</summary>
        public CalendarBlockView View(CalendarBlock session, DateOnly original)
            => Window.GetVisualDescendants().OfType<CalendarBlockView>()
                .Single(view => view.IsEffectivelyVisible
                    && view.DataContext is CalendarBlockViewModel { IsProposal: false } block
                    && block.Id == session.Id && block.OriginalDate == original);

        public CalendarBlockViewModel Block(CalendarBlock session, DateOnly original)
            => Assert.IsType<CalendarBlockViewModel>(View(session, original).DataContext);

        public DailyRowViewModel Row(CalendarBlock session)
            => Calendar.Daily.ScheduledRows.Concat(Calendar.Daily.CompletedRows).Single(row => row.BlockId == session.Id);

        public void Focus(CalendarBlock session, DateOnly original)
        {
            View(session, original).Focus();
            Dispatcher.UIThread.RunJobs();
        }

        /// <summary>A real key press on the window; the reload rebuilds the blocks and focus returns posted.</summary>
        public void Press(Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.KeyPress(key, modifiers, physical, null);
            Render();
            Window.KeyRelease(key, modifiers, physical, null);
            Render();
        }

        public void CtrlZ()
        {
            Window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, keySymbol: "z");
            Render();
        }

        /// <summary>A real press on the block's centre, a move by <paramref name="dy"/> in two steps, and the release.</summary>
        public void Drag(CalendarBlockView view, double dy)
        {
            var start = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), Window)!.Value;
            var target = new Point(start.X, start.Y + dy);
            Window.MouseMove(start);
            Window.MouseDown(start, MouseButton.Left);
            Window.MouseMove(new Point(start.X, start.Y + (dy / 2)));
            Render();
            Window.MouseMove(target);
            Render();
            Window.MouseUp(target, MouseButton.Left);
            Render();
        }

        public (DateOnly, TimeOnly, TimeOnly) PlaceOf(CalendarBlock session)
        {
            var stored = Blocks.GetById(session.Id) ?? throw new InvalidOperationException("The session is gone.");
            return (stored.Date, stored.StartTime, stored.EndTime);
        }

        /// <summary>Every row the stores hold for these tasks and sessions, one line each, sorted.</summary>
        public List<string> Dump()
        {
            var lines = new List<string>();
            foreach (var task in Tasks.GetAll())
            {
                lines.Add($"task {task.Id} {task.Title} {task.EstimatedDuration} {task.Deadline} {task.IsCompleted} {task.CompletedAt:O} {task.ModifiedAt:O}");
                lines.AddRange(Outcomes.GetForTask(task.Id).Select(row => $"ledger {row}"));
                lines.AddRange(Notes.GetForTask(task.Id).Select(note => $"note {note}"));
            }

            foreach (var block in Blocks.GetAll())
            {
                var days = block.Recurrence is { } rule ? string.Join(',', rule.DaysOfWeek.Order()) : "-";
                lines.Add(
                    $"block {block.Id} {block.TaskId} {block.Title} {block.Date} {block.StartTime} {block.EndTime} "
                    + $"{days} {block.Outcome} {block.OutcomeRecordedAt:O} {block.CreatedAt:O} {block.ModifiedAt:O}");
            }

            lines.AddRange(Completions.GetBetween(DateOnly.MinValue, DateOnly.MaxValue).Select(row => $"completion {row}"));
            lines.AddRange(Exceptions.GetBetween(DateOnly.MinValue, DateOnly.MaxValue).Select(row => $"exception {row}"));
            lines.Sort(StringComparer.Ordinal);
            return lines;
        }

        /// <summary>What the window shows: the Week's blocks, or Today's rows, one line each, sorted.</summary>
        public List<string> Shown()
        {
            var lines = Window.GetVisualDescendants().OfType<CalendarBlockView>()
                .Where(view => view.IsEffectivelyVisible)
                .Select(view => view.DataContext).OfType<CalendarBlockViewModel>()
                .Select(block => $"block {block.Title} {block.Date} {block.StartTime} {block.EndTime} "
                    + $"{block.IsProposal} {block.IsDone} {block.IsMoved} {block.NeedsOutcome}")
                .Concat(Window.GetVisualDescendants().OfType<Control>()
                    .Where(control => control.IsEffectivelyVisible)
                    .Select(control => control.DataContext).OfType<DailyRowViewModel>().Distinct()
                    .Select(row => $"row {row.Kind} {row.Title} {row.TimeText} {row.IsDone} {row.StatusText}"))
                .ToList();
            lines.Sort(StringComparer.Ordinal);
            return lines;
        }

        public void Dispose()
        {
            _window?.Close();
            CultureInfo.CurrentCulture = _previous;
        }

        private TaskItem Task(string title)
        {
            var task = TaskItem.Create(title, _clock.Now, estimatedDuration: TimeSpan.FromMinutes(60));
            Tasks.Add(task);
            return task;
        }

        private CalendarBlock Session(
            TaskItem task, DateOnly date, TimeOnly start, TimeOnly end, RecurrenceRule? recurrence = null)
        {
            var session = CalendarBlock.CreateTaskSession(task.Id, date, start, end, _clock.Now, recurrence);
            Blocks.Add(session);
            return session;
        }
    }

    // ---- Ruling 5: a run of key presses is one entry; a drag is one ----

    [AvaloniaFact]
    public void ThreeDownPresses_MakeOneEntry_AndARealCtrlZPutsTheSessionBack_OnTheGridAndInTheStore()
    {
        using var scene = new Scene();
        var shown = scene.Shown();
        scene.Focus(scene.Essay, Tuesday);

        for (var press = 0; press < 3; press++)
        {
            scene.Press(Key.Down, PhysicalKey.ArrowDown);
        }

        Assert.Equal((Tuesday, At(14, 45), At(15, 45)), scene.PlaceOf(scene.Essay));
        Assert.Equal("Moved “Essay” to Tue 2:45 PM", Assert.IsType<MoveUndoEntry>(Assert.Single(scene.Entries)).Description);
        Assert.Equal("Moved “Essay” to Tue 2:45 PM", scene.Calendar.UndoToastText);

        scene.CtrlZ();

        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(scene.Essay));
        Assert.Equal(At(14), scene.Block(scene.Essay, Tuesday).StartTime);
        Assert.Equal(shown, scene.Shown());
        Assert.Empty(scene.Entries);
        Assert.Null(scene.Shell.Failures.Message);
    }

    [AvaloniaFact]
    public void ANudge_ThenAnotherSessionsNudge_MakeTwoEntries()
    {
        using var scene = new Scene();
        scene.Focus(scene.Essay, Tuesday);
        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        scene.Focus(scene.Lab, Thursday);
        scene.Press(Key.Down, PhysicalKey.ArrowDown);

        Assert.Equal(
            ["Moved “Lab report” to Thu 4:15 PM", "Moved “Essay” to Tue 2:15 PM"],
            scene.Entries.Select(entry => entry.Description));
    }

    [AvaloniaFact]
    public void Nudges_ThenAShiftResize_MakeTwoEntries_AndTwoCtrlZsPutTheSessionBack()
    {
        using var scene = new Scene();
        scene.Focus(scene.Essay, Tuesday);
        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        scene.Press(Key.Down, PhysicalKey.ArrowDown, RawInputModifiers.Shift);

        Assert.Equal((Tuesday, At(14, 30), At(15, 45)), scene.PlaceOf(scene.Essay));
        Assert.Equal(
            ["Resized “Essay” to 1 h 15", "Moved “Essay” to Tue 2:30 PM"],
            scene.Entries.Select(entry => entry.Description));

        scene.CtrlZ();
        scene.CtrlZ();

        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(scene.Essay));
        Assert.Empty(scene.Entries);
    }

    [AvaloniaFact]
    public void ADrag_MakesOneEntry()
    {
        using var scene = new Scene();

        scene.Drag(scene.View(scene.Essay, Tuesday), 2 * HourHeight);

        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(scene.Essay));
        Assert.Equal("Moved “Essay” to Tue 4:00 PM", Assert.IsType<MoveUndoEntry>(Assert.Single(scene.Entries)).Description);
    }

    // ---- A real Ctrl+Z after each kind of change ----

    private static readonly string[] ShownOnToday =
        ["Needs more time", "Didn't happen", "Today's Schedule", "Change time", "Move an occurrence", "Restore an occurrence"];

    [AvaloniaTheory]
    [InlineData("Inbox drop")]
    [InlineData("Move")]
    [InlineData("Resize")]
    [InlineData("Unschedule")]
    [InlineData("Done")]
    [InlineData("Occurrence done")]
    [InlineData("Needs more time")]
    [InlineData("Didn't happen")]
    [InlineData("Today's Schedule")]
    [InlineData("Change time")]
    [InlineData("Move an occurrence")]
    [InlineData("Restore an occurrence")]
    [InlineData("Skip an occurrence")]
    [InlineData("Remove a session")]
    [InlineData("Remove the repeating schedule")]
    [InlineData("Unschedule all")]
    [InlineData("Delete task")]
    public void ARealCtrlZ_AfterEachKindOfChange_ReturnsTheStoreAndTheViewToExactlyWhereTheyWere(string change)
    {
        using var scene = new Scene(ShownOnToday.Contains(change) ? CalendarViewKind.Today : CalendarViewKind.Week);
        var store = scene.Dump();
        var shown = scene.Shown();

        Make(scene, change);
        // An editor left open keeps Ctrl+Z off (its own Undo is the text's); closing it writes nothing.
        scene.Calendar.CloseActiveEditor();
        scene.Render();
        Assert.Single(scene.Entries);
        Assert.NotEqual(store, scene.Dump());

        scene.CtrlZ();

        Assert.Equal(store, scene.Dump());
        Assert.Equal(shown, scene.Shown());
        Assert.Empty(scene.Entries);
        Assert.Null(scene.Shell.Failures.Message);
    }

    private static void Make(Scene scene, string change)
    {
        var calendar = scene.Calendar;
        switch (change)
        {
            case "Inbox drop":
                calendar.ScheduleTask(scene.Reading.Id, Wednesday, At(10));
                break;
            case "Move":
                scene.Block(scene.Essay, Tuesday).MoveTo(Thursday, At(12));
                break;
            case "Resize":
                scene.Block(scene.Essay, Tuesday).ResizeTo(At(15, 30));
                break;
            case "Unschedule":
                scene.Block(scene.Lab, Thursday).UnscheduleCommand.Execute(null);
                break;
            case "Done":
                var essay = scene.Block(scene.Essay, Tuesday);
                essay.HandoffDraft = "stopped at the conclusion";
                essay.ToggleSessionDoneCommand.Execute(null);
                break;
            case "Occurrence done":
                scene.Block(scene.Gym, Thursday).ToggleOccurrenceDoneCommand.Execute(null);
                break;
            case "Needs more time":
                var row = scene.Row(scene.Essay);
                row.RemainingMinutes = 40;
                row.HandoffDraft = "outline done";
                row.RecordNeedsMoreTimeCommand.Execute(null);
                break;
            case "Didn't happen":
                scene.Row(scene.Essay).RecordDidntHappenCommand.Execute(null);
                break;
            case "Today's Schedule":
                var schedule = Assert.IsType<ScheduleFlyoutViewModel>(
                    calendar.Daily.UnscheduledRows.Single(r => r.TaskId == scene.Reading.Id).ScheduleEditor);
                schedule.Start = new TimeSpan(16, 0, 0);
                Assert.True(schedule.Confirm());
                break;
            case "Change time":
                var changeTime = Assert.IsType<ScheduleFlyoutViewModel>(scene.Row(scene.Essay).ScheduleEditor);
                changeTime.Start = new TimeSpan(17, 0, 0);
                Assert.True(changeTime.Confirm());
                break;
            case "Move an occurrence":
                var moveOne = Assert.IsType<ScheduleFlyoutViewModel>(scene.Row(scene.Gym).ScheduleEditor);
                moveOne.Date = new DateTimeOffset(Wednesday.ToDateTime(TimeOnly.MinValue));
                moveOne.Start = new TimeSpan(7, 0, 0);
                Assert.True(moveOne.Confirm());
                break;
            case "Restore an occurrence":
                scene.Row(scene.Gym).RestoreOccurrenceCommand.Execute(null);
                break;
            case "Skip an occurrence":
                calendar.OpenTaskEditorForBlock(scene.Gym.Id, Thursday);
                Assert.IsType<SessionEditorViewModel>(calendar.ActiveTaskEditor).SkipOccurrenceCommand.Execute(null);
                break;
            case "Remove a session":
                calendar.OpenTaskEditorForTask(scene.Lab.TaskId!.Value);
                var parent = Assert.IsType<WholeTaskEditorViewModel>(calendar.ActiveTaskEditor);
                parent.RequestRemoveRow(parent.Sessions.Single(r => r.Data.Id == scene.Lab.Id));
                parent.ConfirmPromptCommand.Execute(null);
                break;
            case "Remove the repeating schedule":
                calendar.OpenTaskEditorForBlock(scene.Gym.Id, Thursday);
                var series = Assert.IsType<SessionEditorViewModel>(calendar.ActiveTaskEditor);
                series.RequestRemoveCommand.Execute(null);
                series.ConfirmPromptCommand.Execute(null);
                break;
            case "Unschedule all":
                calendar.OpenTaskEditorForTask(scene.Lab.TaskId!.Value);
                var all = Assert.IsType<WholeTaskEditorViewModel>(calendar.ActiveTaskEditor);
                all.RequestUnscheduleAllCommand.Execute(null);
                all.ConfirmPromptCommand.Execute(null);
                break;
            case "Delete task":
                calendar.OpenTaskEditorForTask(scene.Gym.TaskId!.Value);
                var gym = Assert.IsType<WholeTaskEditorViewModel>(calendar.ActiveTaskEditor);
                gym.RequestDeleteCommand.Execute(null);
                gym.ConfirmPromptCommand.Execute(null);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change), change, "No such change.");
        }

        scene.Render();
    }
}
