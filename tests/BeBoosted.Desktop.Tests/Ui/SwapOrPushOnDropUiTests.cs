using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Controls;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// H2b, on the Week grid with real pointer input and real keys: a session moved onto another, or
/// an Inbox task dropped on one, opens a small flyout at the drop point offering Swap, Push, Keep
/// the overlap and Cancel by case; each choice is one write, one reload and one announcement, and
/// Swap and Push each leave one undo entry. Today is Tuesday, August 11, 2026, at 14:10; the
/// visible week runs Monday, August 10, to Sunday, August 16, and an hour is 56px tall.
/// </summary>
public sealed class SwapOrPushOnDropUiTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;    // Tue Aug 11
    private static readonly DateOnly Monday = Tuesday.AddDays(-1);      // Mon Aug 10
    private static readonly DateOnly Wednesday = Tuesday.AddDays(1);    // Wed Aug 12
    private const double HourHeight = 56;

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    /// <summary>The exception store, counting its reads: every read of the calendar's occurrences reads it.</summary>
    private sealed class CountingExceptions(IOccurrenceExceptionRepository inner) : IOccurrenceExceptionRepository
    {
        public int Reads { get; private set; }

        /// <summary>
        /// How many more reads succeed before every read throws, as a store that has started
        /// failing (locked, or a disk error) does; null, the default, never fails, and setting it
        /// back to null mends the store. Writes pass through either way.
        /// </summary>
        public int? ReadsUntilFailure { get; set; }

        public void Upsert(OccurrenceException exception) => inner.Upsert(exception);

        public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate) => inner.Remove(blockId, occurrenceDate);

        public OccurrenceException? Get(CalendarBlockId blockId, DateOnly occurrenceDate)
        {
            Read();
            return inner.Get(blockId, occurrenceDate);
        }

        public IReadOnlyList<OccurrenceException> GetForBlock(CalendarBlockId blockId)
        {
            Read();
            return inner.GetForBlock(blockId);
        }

        public IReadOnlyList<OccurrenceException> GetBetween(DateOnly from, DateOnly to)
        {
            Read();
            return inner.GetBetween(from, to);
        }

        private void Read()
        {
            Reads++;
            if (ReadsUntilFailure is { } left)
            {
                if (left == 0)
                {
                    throw new SqliteException("SQLite Error 5: 'database is locked'.", 5);
                }

                ReadsUntilFailure = left - 1;
            }
        }
    }

    /// <summary>The Week, over in-memory stores the test seeds before it shows the window.</summary>
    private sealed class Scene : IDisposable
    {
        private readonly FakeClock _clock = new(Tuesday);
        private ShellViewModel? _shell;
        private MainWindow? _window;

        public Scene()
        {
            Blocks.Tasks = Tasks;
            Exceptions = new InMemoryOccurrenceExceptionRepository(Blocks);
            Store = new CountingExceptions(Exceptions);
        }

        /// <summary>The exception store the shell reads and writes, which counts its reads.</summary>
        public CountingExceptions Store { get; }

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public ShellViewModel Shell => _shell ?? throw new InvalidOperationException("not shown");

        public MainWindow Window => _window ?? throw new InvalidOperationException("not shown");

        /// <summary>How many times the Calendar announced a change since the window was shown.</summary>
        public int Announcements { get; set; }

        public CalendarBlock Session(
            string title, DateOnly date, TimeOnly start, TimeOnly end, RecurrenceRule? recurrence = null)
        {
            var task = TaskItem.Create(title, _clock.Now);
            Tasks.Add(task);
            var block = CalendarBlock.CreateTaskSession(task.Id, date, start, end, _clock.Now, recurrence);
            Blocks.Add(block);
            return block;
        }

        public TaskItem InboxTask(string title, int minutes)
        {
            var task = TaskItem.Create(title, _clock.Now, estimatedDuration: TimeSpan.FromMinutes(minutes));
            Tasks.Add(task);
            return task;
        }

        public CalendarBlock External(string title, DateOnly date, TimeOnly start, TimeOnly end)
        {
            var block = CalendarBlock.Rehydrate(
                CalendarBlockId.New(), null, title, date, start, end, BlockKind.ExternalEvent, null,
                "google", "evt-" + title, 0, BlockOutcome.None, null, _clock.Now, _clock.Now);
            Blocks.Add(block);
            return block;
        }

        public void Show(double width = 1440, double height = 960)
        {
            _shell = TestShell.Create(tasks: Tasks, blocks: Blocks, completions: Completions, exceptions: Store);
            _window = new MainWindow { DataContext = _shell, Width = width, Height = height };
            _window.Show();
            _shell.Calendar.ViewKind = CalendarViewKind.Week;
            _shell.Calendar.Reload();
            Render();
            _shell.Calendar.DataChanged += () => Announcements++;
        }

        public void Render()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public TimelineSurfaceView Surface => Window.GetVisualDescendants().OfType<TimelineSurfaceView>().First();

        /// <summary>Scrolls the grid so <paramref name="top"/> is at the top of the view.</summary>
        public void ScrollTo(TimeOnly top)
        {
            Surface.FindControl<ScrollViewer>("Scroller")!.Offset =
                new Vector(0, top.ToTimeSpan().TotalMinutes / 60 * HourHeight);
            Render();
        }

        /// <summary>The block view for this session on this date.</summary>
        public CalendarBlockView View(CalendarBlock session, DateOnly date)
            => Window.GetVisualDescendants().OfType<CalendarBlockView>()
                .Single(view => view.IsEffectivelyVisible
                    && view.DataContext is CalendarBlockViewModel { IsProposal: false } block
                    && block.Id == session.Id && block.Date == date);

        /// <summary>The day's lane of timeline chrome, which draws the drop previews.</summary>
        public TimelineDecorations Lane(DateOnly date)
            => Surface.GetVisualDescendants().OfType<TimelineDecorations>()
                .OrderBy(lane => lane.TranslatePoint(default, Surface)?.X ?? 0)
                .ElementAt(date.DayNumber - Monday.DayNumber);

        public Point Centre(Visual visual)
            => visual.TranslatePoint(new Point(visual.Bounds.Width / 2, visual.Bounds.Height / 2), Window)!.Value;

        /// <summary>A point in the window over <paramref name="date"/>'s lane, at <paramref name="time"/>.</summary>
        public Point PointAt(DateOnly date, TimeOnly time)
        {
            var lane = Lane(date);
            var y = time.ToTimeSpan().TotalMinutes / 60 * HourHeight;
            return lane.TranslatePoint(new Point(lane.Bounds.Width / 2, y + 2), Window)!.Value;
        }

        /// <summary>
        /// A real press on the block's centre, a move by (<paramref name="dx"/>, <paramref name="dy"/>)
        /// in two steps with a render between, and, unless told not to, the release there.
        /// </summary>
        public Point Drag(CalendarBlockView view, double dx, double dy, bool release = true)
        {
            var start = Centre(view);
            var target = new Point(start.X + dx, start.Y + dy);
            Window.MouseMove(start);
            Window.MouseDown(start, MouseButton.Left);
            Window.MouseMove(new Point(start.X + (dx / 2), start.Y + (dy / 2)));
            Render();
            Window.MouseMove(target);
            Render();
            if (release)
            {
                Window.MouseUp(target, MouseButton.Left);
                Render();
            }

            return target;
        }

        /// <summary>A task dragged from the Inbox over the grid to a point, and dropped there unless told not to.</summary>
        public void DragFromInbox(TaskItem task, Point point, bool drop = true)
        {
            var minutes = (int)(task.EstimatedDuration?.TotalMinutes ?? 30);
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.Create(TaskDragData.Format, TaskDragData.Serialize(task.Id, minutes)));
            Window.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Move, RawInputModifiers.None);
            Render();
            Window.DragDrop(point, RawDragEventType.DragOver, transfer, DragDropEffects.Move, RawInputModifiers.None);
            Render();
            if (drop)
            {
                Window.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Move, RawInputModifiers.None);
                Render();
            }
        }

        /// <summary>
        /// One more raw event of an Inbox drag already under way, with the task's own payload: a
        /// move on to <paramref name="point"/> (<see cref="RawDragEventType.DragOver"/>) or the drop there.
        /// </summary>
        public void InboxDragEvent(TaskItem task, Point point, RawDragEventType type)
        {
            var minutes = (int)(task.EstimatedDuration?.TotalMinutes ?? 30);
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.Create(TaskDragData.Format, TaskDragData.Serialize(task.Id, minutes)));
            Window.DragDrop(point, type, transfer, DragDropEffects.Move, RawInputModifiers.None);
            Render();
        }

        /// <summary>Every day's lane of timeline chrome.</summary>
        public List<TimelineDecorations> Lanes() => Surface.GetVisualDescendants().OfType<TimelineDecorations>().ToList();

        /// <summary>The flyout's items, top to bottom, while it is open; empty when none is open.</summary>
        public List<Button> Choices()
            => Window.GetVisualDescendants().OfType<FlyoutPresenter>()
                .SelectMany(presenter => presenter.GetVisualDescendants().OfType<Button>())
                .Where(button => button.IsEffectivelyVisible)
                .ToList();

        public List<string> ChoiceTexts() => Choices().Select(button => button.Content as string ?? "?").ToList();

        public Button Choice(string text) => Assert.Single(Choices(), button => button.Content as string == text);

        /// <summary>A real press and release over the control's centre.</summary>
        public void Click(Control control)
        {
            var centre = Centre(control);
            Window.MouseDown(centre, MouseButton.Left);
            Window.MouseUp(centre, MouseButton.Left);
            Render();
        }

        public void Press(Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.KeyPress(key, modifiers, physical, null);
            Render();
        }

        /// <summary>A whole key press: the key goes down and comes back up.</summary>
        public void Tap(Key key, PhysicalKey physical)
        {
            Window.KeyPress(key, RawInputModifiers.None, physical, null);
            Render();
            Window.KeyRelease(key, RawInputModifiers.None, physical, null);
            Render();
        }

        public object? Focused => TopLevel.GetTopLevel(Window)?.FocusManager?.GetFocusedElement();

        public CalendarBlock Stored(CalendarBlock block) => Blocks.GetById(block.Id) ?? throw new InvalidOperationException("gone");

        public (DateOnly, TimeOnly, TimeOnly) PlaceOf(CalendarBlock block)
        {
            var stored = Stored(block);
            return (stored.Date, stored.StartTime, stored.EndTime);
        }

        /// <summary>Where the block view's presenter lays it out now, in minutes since midnight.</summary>
        public static double LaidOutStart(CalendarBlockView view)
            => TimelinePanel.GetStartMinutes((ContentPresenter)view.Parent!);

        public string? Failure => Shell.Failures.Message;

        public void Dispose() => _window?.Close();
    }

    // ---- The flyout's items, by case ----

    [AvaloniaFact]
    public void ASessionDroppedOnExactlyOneOther_OffersSwapPushKeepAndCancel_WithFocusOnTheFirst_AndWritesNothingYet()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();
        var view = scene.View(paper, Tuesday);

        scene.Drag(view, 0, 2 * HourHeight);

        Assert.Equal(["Swap with Lab app", "Push Lab app later", "Keep the overlap", "Cancel"], scene.ChoiceTexts());
        Assert.Same(scene.Choice("Swap with Lab app"), scene.Focused);
        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
        Assert.Equal(16 * 60, Scene.LaidOutStart(view));
        Assert.Equal(0, scene.Announcements);
    }

    [AvaloniaFact]
    public void ASessionDroppedOnSeveral_OffersNoSwap_AndPushNamesHowManyWouldMove()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(15, 30), At(16));
        scene.Session("Email Ms. Rivera", Tuesday, At(16), At(16, 30));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 1.5 * HourHeight);

        Assert.Equal(["Push 2 sessions later", "Keep the overlap", "Cancel"], scene.ChoiceTexts());
    }

    [AvaloniaFact]
    public void PushCountsTheWholeChain_SoOneOverlappedSessionCanReadTwoSessions()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(16, 30), At(17, 30));
        scene.Session("Email Ms. Rivera", Tuesday, At(17, 45), At(18, 15));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);

        Assert.Equal(["Swap with Lab app", "Push 2 sessions later", "Keep the overlap", "Cancel"], scene.ChoiceTexts());
    }

    [AvaloniaFact]
    public void AnInboxTaskDroppedOnASession_OffersPushKeepAndCancel_ButNoSwap_AndSchedulesNothingYet()
    {
        using var scene = new Scene();
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        var paper = scene.InboxTask("Read 1 paper", 60);
        scene.Show();

        scene.DragFromInbox(paper, scene.PointAt(Tuesday, At(15, 30)));

        Assert.Equal(["Push Lab app later", "Keep the overlap", "Cancel"], scene.ChoiceTexts());
        Assert.Same(scene.Choice("Push Lab app later"), scene.Focused);
        Assert.DoesNotContain(scene.Blocks.GetAll(), block => block.TaskId == paper.Id);
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
    }

    [AvaloniaFact]
    public void ASessionDroppedOnNothing_MovesAtOnce_WithNoFlyout()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(18), At(19));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);

        Assert.Empty(scene.Choices());
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.Equal(1, scene.Announcements);
    }

    [AvaloniaFact]
    public void ASessionDroppedOnlyOnWhatIsNeverMoved_MovesAtOnce_WithNoFlyout_AndTheOverlapIsHatched()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.External("Dentist", Tuesday, At(16), At(16, 30));
        var done = scene.Session("Lab app", Tuesday, At(16, 30), At(17));
        var stored = scene.Stored(done);
        stored.RecordOutcome(BlockOutcome.Done, DateTimeOffset.Now);
        scene.Blocks.Update(stored);
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);

        Assert.Empty(scene.Choices());
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.True(((CalendarBlockViewModel)scene.View(paper, Tuesday).DataContext!).IsConflicted);
    }

    [AvaloniaFact]
    public void AnInboxTaskDroppedOnNothing_IsScheduledAtOnce_WithNoFlyout()
    {
        using var scene = new Scene();
        var paper = scene.InboxTask("Read 1 paper", 60);
        scene.Show();

        scene.DragFromInbox(paper, scene.PointAt(Tuesday, At(15, 30)));

        Assert.Empty(scene.Choices());
        var created = Assert.Single(scene.Blocks.GetAll(), block => block.TaskId == paper.Id);
        Assert.Equal((Tuesday, At(15, 30), At(16, 30)), (created.Date, created.StartTime, created.EndTime));
    }

    // ---- Each choice, pressed with a real click ----

    [AvaloniaFact]
    public void Swap_ExchangesTheTwo_AnnouncesOnce_AndOffersOneUndo_InItsOwnWords_ThatPutsBothBack()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Wednesday, At(16), At(17, 30));
        scene.Show();
        // The toast's time held, so it never goes on real time mid-test (H7 commit 4).
        scene.Shell.Calendar.UndoToastTime = UndoToastTimes.Held;

        scene.Drag(scene.View(paper, Tuesday), scene.Surface.ColumnWidth, 2 * HourHeight);
        scene.Click(scene.Choice("Swap with Lab app"));

        Assert.Empty(scene.Choices());
        Assert.Equal((Wednesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(14), At(15, 30)), scene.PlaceOf(lab));
        Assert.Equal(1, scene.Announcements);
        Assert.Null(scene.Failure);
        Assert.True(ToolTip.GetServiceEnabled(scene.Surface));
        var entry = Assert.Single(scene.Shell.Calendar.UndoEntries);
        Assert.Equal("Swapped “Read 1 paper” with “Lab app”", entry.Description);
        Assert.True(scene.Shell.Calendar.IsUndoToastVisible);
        Assert.Equal("Swapped “Read 1 paper” with “Lab app”", scene.Shell.Calendar.UndoToastText);
        Assert.Empty(scene.Surface.FindControl<Canvas>("DragPreviewCanvas")!.Children);

        scene.Shell.Calendar.UndoNewestEntryCommand.Execute(null);   // the toast's Undo
        scene.Render();

        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(paper));
        Assert.Equal((Wednesday, At(16), At(17, 30)), scene.PlaceOf(lab));
        Assert.Empty(scene.Shell.Calendar.UndoEntries);
        Assert.Equal(2, scene.Announcements);
    }

    [AvaloniaFact]
    public void Push_PutsTheDraggedSessionAtTheDropPoint_AndTheOtherAfterIt_WithOneUndo_ThatPutsBothBack()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(16, 30), At(17, 30));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);
        scene.Click(scene.Choice("Push Lab app later"));

        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(17), At(18)), scene.PlaceOf(lab));
        Assert.Equal(1, scene.Announcements);
        var entry = Assert.Single(scene.Shell.Calendar.UndoEntries);
        Assert.Equal("Pushed “Lab app” later", entry.Description);
        Assert.Equal("Pushed “Lab app” later", scene.Shell.Calendar.UndoToastText);

        scene.Shell.Calendar.UndoNewestEntryCommand.Execute(null);
        scene.Render();

        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(16, 30), At(17, 30)), scene.PlaceOf(lab));
    }

    [AvaloniaFact]
    public void PushOfAChain_SaysHowManyItMoved_AndUndoPutsEveryOneBack()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(16, 30), At(17, 30));
        var email = scene.Session("Email Ms. Rivera", Tuesday, At(17, 45), At(18, 15));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);
        scene.Click(scene.Choice("Push 2 sessions later"));

        Assert.Equal((Tuesday, At(17), At(18)), scene.PlaceOf(lab));
        Assert.Equal((Tuesday, At(18), At(18, 30)), scene.PlaceOf(email));
        Assert.Equal("Pushed 2 sessions later", Assert.Single(scene.Shell.Calendar.UndoEntries).Description);
        Assert.Equal("Pushed 2 sessions later", scene.Shell.Calendar.UndoToastText);

        scene.Shell.Calendar.UndoNewestEntryCommand.Execute(null);
        scene.Render();

        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(16, 30), At(17, 30)), scene.PlaceOf(lab));
        Assert.Equal((Tuesday, At(17, 45), At(18, 15)), scene.PlaceOf(email));
    }

    [AvaloniaFact]
    public void PushFromTheInbox_CreatesTheSessionAndPushesTheOther_AndUndoRemovesWhatTheDropCreated()
    {
        using var scene = new Scene();
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        var paper = scene.InboxTask("Read 1 paper", 60);
        scene.Show();

        scene.DragFromInbox(paper, scene.PointAt(Tuesday, At(15, 30)));
        scene.Click(scene.Choice("Push Lab app later"));

        var created = Assert.Single(scene.Blocks.GetAll(), block => block.TaskId == paper.Id);
        Assert.Equal((Tuesday, At(15, 30), At(16, 30)), (created.Date, created.StartTime, created.EndTime));
        Assert.Equal((Tuesday, At(16, 30), At(17, 30)), scene.PlaceOf(lab));
        Assert.Equal(1, scene.Announcements);
        Assert.Equal("Pushed “Lab app” later", Assert.Single(scene.Shell.Calendar.UndoEntries).Description);

        scene.Shell.Calendar.UndoNewestEntryCommand.Execute(null);
        scene.Render();

        Assert.DoesNotContain(scene.Blocks.GetAll(), block => block.TaskId == paper.Id);
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
    }

    [AvaloniaFact]
    public void KeepTheOverlap_MovesAsToday_AndRecordsTheMove()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);
        scene.Click(scene.Choice("Keep the overlap"));

        Assert.Empty(scene.Choices());
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
        Assert.Equal(1, scene.Announcements);
        // H3c (ruling 6): Keep the overlap is a plain move, and a plain move is an entry.
        Assert.Equal(
            UndoEntryText.Moved("Read 1 paper", Tuesday, At(16)),
            Assert.IsType<MoveUndoEntry>(Assert.Single(scene.Shell.Calendar.UndoEntries)).Description);
        Assert.True(((CalendarBlockViewModel)scene.View(paper, Tuesday).DataContext!).IsConflicted);
    }

    [AvaloniaFact]
    public void KeepTheOverlap_FromTheInbox_SchedulesAsToday_AndRecordsTheSchedule()
    {
        using var scene = new Scene();
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        var paper = scene.InboxTask("Read 1 paper", 60);
        scene.Show();

        scene.DragFromInbox(paper, scene.PointAt(Tuesday, At(15, 30)));
        scene.Click(scene.Choice("Keep the overlap"));

        var created = Assert.Single(scene.Blocks.GetAll(), block => block.TaskId == paper.Id);
        Assert.Equal((Tuesday, At(15, 30), At(16, 30)), (created.Date, created.StartTime, created.EndTime));
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
        // H3c (ruling 6): Keep the overlap on an Inbox drop is a plain schedule, and an entry.
        var entry = Assert.IsType<ScheduleUndoEntry>(Assert.Single(scene.Shell.Calendar.UndoEntries));
        Assert.Equal(UndoEntryText.Scheduled("Read 1 paper", Tuesday, At(15, 30)), entry.Description);
        Assert.Equal(created.Id, entry.Scheduled.Session.Id);
    }

    [AvaloniaFact]
    public void Cancel_PutsTheDroppedSessionBack_AndWritesNothing()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();
        var view = scene.View(paper, Tuesday);

        scene.Drag(view, 0, 2 * HourHeight);
        scene.Click(scene.Choice("Cancel"));

        Assert.Empty(scene.Choices());
        Assert.Equal(14 * 60, Scene.LaidOutStart(view));
        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
        Assert.Equal(0, scene.Announcements);
        Assert.Empty(scene.Shell.Calendar.UndoEntries);
    }

    [AvaloniaFact]
    public void Escape_PutsASessionDroppedOnAnotherDayBack_AndWritesNothing()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Wednesday, At(16), At(17));
        scene.Show();
        var view = scene.View(paper, Tuesday);

        scene.Drag(view, scene.Surface.ColumnWidth, 2 * HourHeight);
        Assert.NotEmpty(scene.Choices());
        scene.Press(Key.Escape, PhysicalKey.Escape);

        Assert.Empty(scene.Choices());
        Assert.True(ToolTip.GetServiceEnabled(scene.Surface));
        Assert.Equal(14 * 60, Scene.LaidOutStart(view));
        Assert.Equal(1, view.Opacity);
        Assert.Empty(scene.Surface.FindControl<Canvas>("DragPreviewCanvas")!.Children);
        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(paper));
        Assert.Equal(0, scene.Announcements);
    }

    [AvaloniaFact]
    public void AClickAway_PutsTheDroppedSessionBack_AndWritesNothing()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();
        var view = scene.View(paper, Tuesday);

        scene.Drag(view, 0, 2 * HourHeight);
        var away = scene.PointAt(Monday.AddDays(5), At(15));
        scene.Window.MouseDown(away, MouseButton.Left);
        scene.Window.MouseUp(away, MouseButton.Left);
        scene.Render();

        Assert.Empty(scene.Choices());
        Assert.True(ToolTip.GetServiceEnabled(scene.Surface));
        Assert.Equal(14 * 60, Scene.LaidOutStart(view));
        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(paper));
        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.Equal(0, scene.Announcements);
    }

    [AvaloniaFact]
    public void CancelAndEscape_OnAnInboxDrop_ScheduleNothing()
    {
        using var scene = new Scene();
        scene.Session("Lab app", Tuesday, At(16), At(17));
        var paper = scene.InboxTask("Read 1 paper", 60);
        scene.Show();

        scene.DragFromInbox(paper, scene.PointAt(Tuesday, At(15, 30)));
        scene.Click(scene.Choice("Cancel"));
        scene.DragFromInbox(paper, scene.PointAt(Tuesday, At(15, 30)));
        scene.Press(Key.Escape, PhysicalKey.Escape);

        Assert.Empty(scene.Choices());
        Assert.DoesNotContain(scene.Blocks.GetAll(), block => block.TaskId == paper.Id);
        Assert.True(scene.Lane(Tuesday).PreviewStartMinutes < 0);
        Assert.True(scene.Lane(Tuesday).DisplacedStartMinutes < 0);
        Assert.Equal(0, scene.Announcements);
    }

    /// <summary>
    /// The Week reloads while the flyout is open (the controller's ruling on N4): Lab app's task is
    /// completed elsewhere, as a chat reply can complete it, and the change is announced. The
    /// flyout closes as Cancel does: nothing is written, the tooltips are back on, and the rebuilt
    /// grid draws the session where it is, with focus on it.
    /// </summary>
    [AvaloniaFact]
    public void AReloadWhileTheFlyoutIsOpen_ClosesItAsCancel_AndWritesNothing()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);
        Assert.NotEmpty(scene.Choices());

        var labTask = scene.Tasks.GetById(lab.TaskId ?? throw new InvalidOperationException("no task"))
            ?? throw new InvalidOperationException("no task");
        labTask.Complete(DateTimeOffset.Now);
        scene.Tasks.Update(labTask);
        scene.Shell.Calendar.NotifyTasksMutated();
        scene.Render();

        Assert.Empty(scene.Choices());
        Assert.True(ToolTip.GetServiceEnabled(scene.Surface));
        Assert.All(scene.Lanes(), lane => Assert.True(lane.DisplacedStartMinutes < 0));
        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
        var rebuilt = scene.View(paper, Tuesday);
        Assert.Equal(14 * 60, Scene.LaidOutStart(rebuilt));
        Assert.Same(rebuilt, scene.Focused);
        Assert.Empty(scene.Shell.Calendar.UndoEntries);
        Assert.Null(scene.Failure);
    }

    // ---- Refusals reach the notice sink ----

    /// <summary>
    /// The bottom of the day (the H2a re-review's case): a one-hour session dragged to 23:00 onto
    /// a session at 23:15 to 23:45. The flyout appears; a swap would cross midnight, so it is not
    /// offered; Push is, named from what the drop overlaps, and choosing it shows the refusal with
    /// nothing changed.
    /// </summary>
    [AvaloniaFact]
    public void PushAtTheBottomOfTheDay_IsOffered_AndItsRefusalReachesTheNoticeSink_WithNothingChanged()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(22), At(23));
        var late = scene.Session("Lab app", Tuesday, At(23, 15), At(23, 45));
        scene.Show();
        scene.ScrollTo(At(19));

        scene.Drag(scene.View(paper, Tuesday), 0, HourHeight);

        Assert.Equal(["Push Lab app later", "Keep the overlap", "Cancel"], scene.ChoiceTexts());
        Assert.True(scene.Lane(Tuesday).DisplacedStartMinutes < 0);

        scene.Click(scene.Choice("Push Lab app later"));

        Assert.Equal("Not enough room before midnight to push these sessions.", scene.Failure);
        Assert.True(ToolTip.GetServiceEnabled(scene.Surface));
        Assert.Equal((Tuesday, At(22), At(23)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(23, 15), At(23, 45)), scene.PlaceOf(late));
        Assert.Empty(scene.Shell.Calendar.UndoEntries);
        Assert.Equal(0, scene.Announcements);
    }

    /// <summary>
    /// A repeating target moves as that one occurrence. Restoring it afterwards (Today's Restore)
    /// puts it back on top of the session that pushed it, so the undo refuses with its sentence,
    /// which reaches the notice sink, and the entry leaves the stack.
    /// </summary>
    [AvaloniaFact]
    public void PushingAnOccurrence_MovesThatOccurrenceOnly_AndAfterARestore_TheUndoIsRefused()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var series = scene.Session(
            "Lab app", Monday.AddDays(-7), At(16), At(17), RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);
        scene.Click(scene.Choice("Push Lab app later"));
        var push = Assert.IsType<SwapOrPushUndoEntry>(Assert.Single(scene.Shell.Calendar.UndoEntries));

        var moved = scene.Exceptions.Get(series.Id, Tuesday);
        Assert.Equal(
            (OccurrenceExceptionKind.Moved, Tuesday, At(17), At(18)),
            (moved?.Kind, moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal((Monday.AddDays(-7), At(16), At(17)), scene.PlaceOf(series));
        Assert.True(((CalendarBlockViewModel)scene.View(series, Tuesday).DataContext!).IsMoved);

        scene.Shell.Calendar.ViewKind = CalendarViewKind.Today;
        scene.Render();
        var row = Assert.Single(scene.Shell.Calendar.Daily.ScheduledRows, r => r.BlockId == series.Id);
        row.RestoreOccurrenceCommand.Execute(null);
        scene.Render();
        // H3c: the Restore is an entry of its own now, the newest, so the push's is undone directly.
        scene.Shell.Calendar.UndoEntry(push);
        scene.Render();

        Assert.Equal("Those sessions have changed since, so the move can't be undone.", scene.Failure);
        Assert.IsType<OccurrenceUndoEntry>(Assert.Single(scene.Shell.Calendar.UndoEntries));
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.Null(scene.Exceptions.Get(series.Id, Tuesday));
    }

    // ---- What keeps today's behavior ----

    [AvaloniaFact]
    public void AnOrdinaryRepeatingOccurrenceDraggedOntoASession_MovesItsSeries_WithNoFlyout()
    {
        using var scene = new Scene();
        var series = scene.Session(
            "Morning run", Monday.AddDays(-7), At(14), At(15), RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();

        scene.Drag(scene.View(series, Tuesday), 0, 2 * HourHeight);

        Assert.Empty(scene.Choices());
        Assert.Equal((Monday.AddDays(-7), At(16), At(17)), scene.PlaceOf(series));
        Assert.Null(scene.Exceptions.Get(series.Id, Tuesday));
    }

    [AvaloniaFact]
    public void AKeyboardNudgeOntoAnotherSession_MovesAsToday_WithNoFlyout()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(15, 15), At(16, 15));
        scene.Session("Lab app", Tuesday, At(16, 30), At(17, 30));
        scene.Show();
        scene.View(paper, Tuesday).Focus();
        Dispatcher.UIThread.RunJobs();

        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        scene.Press(Key.Down, PhysicalKey.ArrowDown);

        Assert.Empty(scene.Choices());
        Assert.Equal((Tuesday, At(15, 45), At(16, 45)), scene.PlaceOf(paper));
    }

    [AvaloniaFact]
    public void AResizeOntoAnotherSession_ResizesAsToday_WithNoFlyout()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(15, 30), At(16, 30));
        scene.Show();
        var view = scene.View(paper, Tuesday);
        var grip = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height - 3), scene.Window)!.Value;

        scene.Window.MouseMove(grip);
        scene.Window.MouseDown(grip, MouseButton.Left);
        scene.Window.MouseMove(new Point(grip.X, grip.Y + HourHeight));
        scene.Render();
        scene.Window.MouseUp(new Point(grip.X, grip.Y + HourHeight), MouseButton.Left);
        scene.Render();

        Assert.Empty(scene.Choices());
        Assert.Equal((Tuesday, At(14), At(16)), scene.PlaceOf(paper));
    }

    /// <summary>
    /// A drag released where the session already is moved nothing, so it asks nothing (the
    /// controller's ruling on N1): no flyout, even though the session already overlaps another. It
    /// is dragged past the threshold and an hour down, over Lab app, then back into its own
    /// 15-minute slot, and released there.
    /// </summary>
    [AvaloniaFact]
    public void ASessionDraggedBackToItsOwnPlace_OpensNoFlyout_EvenWhenItAlreadyOverlapsAnother()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(14, 30), At(15, 30));
        scene.Show();
        var start = scene.Centre(scene.View(paper, Tuesday));
        var home = new Point(start.X, start.Y + 6);

        scene.Window.MouseMove(start);
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(new Point(start.X, start.Y + HourHeight));
        scene.Render();
        scene.Window.MouseMove(home);
        scene.Render();
        scene.Window.MouseUp(home, MouseButton.Left);
        scene.Render();

        Assert.Empty(scene.Choices());
        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(14, 30), At(15, 30)), scene.PlaceOf(lab));
        Assert.True(scene.Lane(Tuesday).DisplacedStartMinutes < 0);
        Assert.Empty(scene.Shell.Calendar.UndoEntries);
        Assert.Null(scene.Failure);
    }

    /// <summary>
    /// A moved occurrence is dragged on its own, so it gets the flyout; dropped on another
    /// occurrence of its own series, that one is still another session, and Swap moves each
    /// through its own exception.
    /// </summary>
    [AvaloniaFact]
    public void AMovedOccurrenceDroppedOnAnotherOccurrenceOfItsSeries_OffersSwap_AndSwapMovesEachOnItsOwn()
    {
        using var scene = new Scene();
        var series = scene.Session(
            "Morning run", Monday.AddDays(-7), At(16), At(17), RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        scene.Exceptions.Upsert(OccurrenceException.Move(series, Tuesday.AddDays(7), Wednesday, At(14), At(15, 30)));
        scene.Show();

        scene.Drag(scene.View(series, Wednesday), -scene.Surface.ColumnWidth, 2 * HourHeight);

        Assert.Equal(["Swap with Morning run", "Push Morning run later", "Keep the overlap", "Cancel"], scene.ChoiceTexts());

        scene.Click(scene.Choice("Swap with Morning run"));

        var dragged = scene.Exceptions.Get(series.Id, Tuesday.AddDays(7));
        var target = scene.Exceptions.Get(series.Id, Tuesday);
        Assert.Equal((Tuesday, At(16), At(17, 30)), (dragged?.MovedDate, dragged?.MovedStart, dragged?.MovedEnd));
        Assert.Equal((Wednesday, At(14), At(15)), (target?.MovedDate, target?.MovedStart, target?.MovedEnd));
        Assert.Equal((Monday.AddDays(-7), At(16), At(17)), scene.PlaceOf(series));
        Assert.Equal("Swapped “Morning run” with “Morning run”", Assert.Single(scene.Shell.Calendar.UndoEntries).Description);
    }

    // ---- The displaced ghost while a drag hovers ----

    [AvaloniaFact]
    public void HoveringASessionOverAnother_DrawsTheDisplacedGhostWhereAPushWouldPutIt_AndTheReleaseKeepsItUnderTheFlyout()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();
        var view = scene.View(paper, Tuesday);

        var target = scene.Drag(view, 0, 2 * HourHeight, release: false);

        var lane = scene.Lane(Tuesday);
        Assert.Equal((17 * 60.0, 60.0), (lane.DisplacedStartMinutes, lane.DisplacedDurationMinutes));

        scene.Window.MouseUp(target, MouseButton.Left);
        scene.Render();

        Assert.NotEmpty(scene.Choices());
        Assert.Equal(17 * 60.0, lane.DisplacedStartMinutes);

        scene.Click(scene.Choice("Cancel"));

        Assert.True(lane.DisplacedStartMinutes < 0);
    }

    /// <summary>
    /// The hover asks the service again only when the snapped date or start changes: moves that
    /// stay in one 15-minute slot read nothing more.
    /// </summary>
    [AvaloniaFact]
    public void AHover_AsksAgainOnlyWhenTheSnappedSlotChanges()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();

        var target = scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight, release: false);
        var reads = scene.Store.Reads;
        scene.Window.MouseMove(new Point(target.X + 3, target.Y + 2));
        scene.Render();
        scene.Window.MouseMove(new Point(target.X - 3, target.Y - 2));
        scene.Render();

        Assert.Equal(reads, scene.Store.Reads);

        scene.Window.MouseMove(new Point(target.X, target.Y + (HourHeight / 4)));
        scene.Render();

        Assert.True(scene.Store.Reads > reads, "a new slot is asked about");
        Assert.Equal(17 * 60 + 15.0, scene.Lane(Tuesday).DisplacedStartMinutes);
        scene.Window.MouseUp(new Point(target.X, target.Y + (HourHeight / 4)), MouseButton.Left);
        scene.Render();
    }

    /// <summary>
    /// Over its own place a drag moves nothing, so it displaces nothing: no ghost there, as its
    /// release there opens no flyout (the controller's ruling with N1). "Read 1 paper" already
    /// overlaps "Lab app"; dragged past the threshold within its own slot it draws no ghost, an
    /// hour down it does, and back on its own place the ghost goes again.
    /// </summary>
    [AvaloniaFact]
    public void HoveringASessionOverItsOwnPlace_DrawsNoDisplacedGhost_EvenWhenItAlreadyOverlapsAnother()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(14, 30), At(15, 30));
        scene.Show();
        var start = scene.Centre(scene.View(paper, Tuesday));
        var home = new Point(start.X, start.Y + 6);

        scene.Window.MouseMove(start);
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(home);
        scene.Render();
        Assert.All(scene.Lanes(), lane => Assert.True(lane.DisplacedStartMinutes < 0));

        scene.Window.MouseMove(new Point(start.X, start.Y + HourHeight));
        scene.Render();
        Assert.Equal(16 * 60.0, scene.Lane(Tuesday).DisplacedStartMinutes);

        scene.Window.MouseMove(home);
        scene.Render();
        Assert.All(scene.Lanes(), lane => Assert.True(lane.DisplacedStartMinutes < 0));

        scene.Window.MouseUp(home, MouseButton.Left);
        scene.Render();
        Assert.Empty(scene.Choices());
    }

    [AvaloniaFact]
    public void HoveringASessionOverNothing_DrawsNoDisplacedGhost()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(18), At(19));
        scene.Show();

        var target = scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight, release: false);

        Assert.True(scene.Lane(Tuesday).DisplacedStartMinutes < 0);
        scene.Window.MouseUp(target, MouseButton.Left);
        scene.Render();
    }

    [AvaloniaFact]
    public void HoveringAnInboxTaskOverASession_DrawsTheDisplacedGhost_AndLeavingTheGridClearsIt()
    {
        using var scene = new Scene();
        scene.Session("Lab app", Tuesday, At(16), At(17));
        var paper = scene.InboxTask("Read 1 paper", 60);
        scene.Show();

        scene.DragFromInbox(paper, scene.PointAt(Tuesday, At(15, 30)), drop: false);

        var lane = scene.Lane(Tuesday);
        Assert.Equal((15 * 60 + 30.0, 60.0), (lane.PreviewStartMinutes, lane.PreviewDurationMinutes));
        Assert.Equal((16 * 60 + 30.0, 60.0), (lane.DisplacedStartMinutes, lane.DisplacedDurationMinutes));

        scene.DragFromInbox(paper, scene.PointAt(Tuesday, At(19)), drop: false);

        Assert.Equal(19 * 60.0, lane.PreviewStartMinutes);
        Assert.True(lane.DisplacedStartMinutes < 0);

        // Back over the session, then off the grid onto the time gutter beside it: the grid's own
        // drag-leave clears both previews.
        var over = scene.PointAt(Tuesday, At(15, 30));
        scene.InboxDragEvent(paper, over, RawDragEventType.DragOver);
        Assert.Equal(16 * 60 + 30.0, lane.DisplacedStartMinutes);
        var gutter = scene.Surface.FindControl<TimeGutter>("Gutter") ?? throw new InvalidOperationException("no gutter");
        scene.InboxDragEvent(paper, new Point(scene.Centre(gutter).X, over.Y), RawDragEventType.DragOver);

        Assert.True(lane.PreviewStartMinutes < 0);
        Assert.True(lane.DisplacedStartMinutes < 0);
    }

    /// <summary>
    /// On a partial overlap the displaced ghost is drawn above the blocks (N3). "Read 1 paper" held
    /// at 16:00 over "Lab app" at 16:30 to 18:00 puts the ghost at 17:00 to 18:30, its time centred
    /// at 17:45, and Lab app's own block, laid out half as wide beside the dragged one, lies over
    /// the ghost's top and over its time on that side. How it is asserted: two rendered frames,
    /// the ghost shown and then hidden, differ along every 10px of the ghost's outline and over its
    /// time where Lab app's block lies, so the ghost's own ink is on top there (drawn under the
    /// blocks, Lab app's opaque block hid those parts and the frames did not differ there); and a
    /// hit test on the time still lands on Lab app's block, so the ghost takes no input and
    /// nothing that does lies over it.
    /// </summary>
    [AvaloniaFact]
    public void OnAPartialOverlap_TheDisplacedGhostAndItsTime_AreDrawnAboveTheBlocks()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(16, 30), At(18));
        scene.Show();

        var target = scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight, release: false);
        var lane = scene.Lane(Tuesday);
        Assert.Equal((17 * 60.0, 90.0), (lane.DisplacedStartMinutes, lane.DisplacedDurationMinutes));

        // In window pixels: the ghost's rectangle as the lane lays it out (4px in from each side),
        // Lab app's block, where they cross, and where the ghost's time crosses Lab app's block.
        var ghost = new Rect(
            lane.TranslatePoint(new Point(4, 17 * HourHeight), scene.Window) ?? default,
            new Size(lane.Bounds.Width - 8, 1.5 * HourHeight));
        var labView = scene.View(lab, Tuesday);
        var labBlock = new Rect(labView.TranslatePoint(default, scene.Window) ?? default, labView.Bounds.Size);
        var crossed = ghost.Intersect(labBlock).Deflate(3);
        Assert.True(crossed.Width > 30 && crossed.Height > 40, $"Lab app's block lies over the ghost's top ({crossed})");
        var timeCrossed = new Rect(ghost.Center.X - 40, ghost.Center.Y - 8, 80, 16).Intersect(crossed);
        Assert.True(timeCrossed.Width > 20, $"Lab app's block lies over half of the ghost's time ({timeCrossed})");

        var hit = Assert.IsAssignableFrom<Visual>(scene.Window.InputHitTest(timeCrossed.Center));
        Assert.Contains(labView, hit.GetSelfAndVisualAncestors());

        var shown = Frame(scene.Window);
        lane.DisplacedStartMinutes = -1;
        var hidden = Frame(scene.Window);

        foreach (var run in OutlineRuns(ghost))
        {
            Assert.True(Differences(shown, hidden, run) > 0, $"the ghost's outline shows at {run}");
        }

        Assert.True(Differences(shown, hidden, timeCrossed) >= 20, "the ghost's time shows where Lab app's block lies");

        scene.Window.MouseUp(target, MouseButton.Left);
        scene.Render();
        scene.Press(Key.Escape, PhysicalKey.Escape);
    }

    /// <summary>
    /// The outline of <paramref name="rect"/> in 10px runs, each 4px across the edge, its rounded
    /// corners left aside: a dash and the gap after it are shorter than one run.
    /// </summary>
    private static IEnumerable<Rect> OutlineRuns(Rect rect)
    {
        for (var x = rect.Left + 6; x + 10 <= rect.Right - 6; x += 10)
        {
            yield return new Rect(x, rect.Top - 2, 10, 4);
            yield return new Rect(x, rect.Bottom - 2, 10, 4);
        }

        for (var y = rect.Top + 6; y + 10 <= rect.Bottom - 6; y += 10)
        {
            yield return new Rect(rect.Left - 2, y, 4, 10);
            yield return new Rect(rect.Right - 2, y, 4, 10);
        }
    }

    /// <summary>A freshly rendered frame: its pixels, four bytes each, and the bytes in a row.</summary>
    private static (byte[] Pixels, int Stride) Frame(MainWindow window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame");
        using var buffer = frame.Lock();
        var pixels = new byte[buffer.RowBytes * buffer.Size.Height];
        Marshal.Copy(buffer.Address, pixels, 0, pixels.Length);
        return (pixels, buffer.RowBytes);
    }

    /// <summary>How many pixels inside <paramref name="area"/> (window pixels) differ between two frames.</summary>
    private static int Differences((byte[] Pixels, int Stride) a, (byte[] Pixels, int Stride) b, Rect area)
    {
        var count = 0;
        for (var y = (int)area.Top; y < (int)Math.Ceiling(area.Bottom); y++)
        {
            for (var x = (int)area.Left; x < (int)Math.Ceiling(area.Right); x++)
            {
                var at = (y * a.Stride) + (x * 4);
                if (a.Pixels[at] != b.Pixels[at] || a.Pixels[at + 1] != b.Pixels[at + 1] || a.Pixels[at + 2] != b.Pixels[at + 2])
                {
                    count++;
                }
            }
        }

        return count;
    }

    // ---- The flyout by keyboard, and a press on it that is not on an item ----

    [AvaloniaFact]
    public void TheFlyoutsItems_AreReachedByTheArrowKeysAndTab_AndEnterChoosesOne()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);
        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        Assert.Same(scene.Choice("Push Lab app later"), scene.Focused);
        scene.Press(Key.Tab, PhysicalKey.Tab);
        Assert.Same(scene.Choice("Keep the overlap"), scene.Focused);
        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        Assert.Same(scene.Choice("Cancel"), scene.Focused);
        scene.Press(Key.Up, PhysicalKey.ArrowUp);
        Assert.Same(scene.Choice("Keep the overlap"), scene.Focused);

        scene.Press(Key.Enter, PhysicalKey.Enter);

        Assert.Empty(scene.Choices());
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
    }

    /// <summary>
    /// A second Enter reaches the flyout before its posted close: the drop is resolved once, so
    /// the swap is not swapped back by its own echo.
    /// </summary>
    [AvaloniaFact]
    public void AChoicePressedTwiceBeforeTheFlyoutCloses_RunsOnce()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);
        Assert.Same(scene.Choice("Swap with Lab app"), scene.Focused);
        scene.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        scene.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        scene.Render();

        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(lab));
        Assert.Single(scene.Shell.Calendar.UndoEntries);
        Assert.Equal(1, scene.Announcements);
    }

    [AvaloniaFact]
    public void APressOnTheFlyoutAwayFromItsItems_DoesNothing()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);
        var presenter = scene.Window.GetVisualDescendants().OfType<FlyoutPresenter>().Single();
        var cancel = scene.Choice("Cancel");
        var keep = scene.Choice("Keep the overlap");
        var between = presenter.TranslatePoint(
            new Point(presenter.Bounds.Width / 2, 0), scene.Window)!.Value;
        var gap = new Point(
            between.X,
            (scene.Centre(keep).Y + (keep.Bounds.Height / 2) + scene.Centre(cancel).Y - (cancel.Bounds.Height / 2)) / 2);
        scene.Window.MouseDown(gap, MouseButton.Left);
        scene.Window.MouseUp(gap, MouseButton.Left);
        scene.Render();

        Assert.NotEmpty(scene.Choices());
        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(paper));
        Assert.Equal(0, scene.Announcements);
    }

    /// <summary>
    /// The arrow keys step from the item the key came from (N5). In the app the flyout is a popup
    /// window of its own, whose focus manager need not report the item that has the key; headless
    /// popups share the window's, so the key is raised on "Keep the overlap" while the window still
    /// reports "Swap with Lab app" focused, and Down goes to the item after the one it came from.
    /// </summary>
    [AvaloniaFact]
    public void TheArrowKeys_StepFromTheItemTheKeyCameFrom()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);
        Assert.Same(scene.Choice("Swap with Lab app"), scene.Focused);
        scene.Choice("Keep the overlap").RaiseEvent(
            new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
        scene.Render();

        Assert.Same(scene.Choice("Cancel"), scene.Focused);
    }

    // ---- Focus once the flyout has closed (N2) ----

    /// <summary>
    /// After Escape, Cancel or a click away, focus is back on the dragged block, so the next arrow
    /// key moves it as it moves any focused block.
    /// </summary>
    [AvaloniaFact]
    public void OnceTheFlyoutClosesWithNothingChosen_FocusIsBackOnTheDraggedBlock()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();
        var view = scene.View(paper, Tuesday);

        scene.Drag(view, 0, 2 * HourHeight);
        Assert.Same(scene.Choice("Swap with Lab app"), scene.Focused);
        scene.Press(Key.Escape, PhysicalKey.Escape);
        Assert.Empty(scene.Choices());
        Assert.Same(view, scene.Focused);

        // Cancel, by the keys: Up wraps from the first item to Cancel, and Enter presses it.
        scene.Drag(view, 0, 2 * HourHeight);
        scene.Press(Key.Up, PhysicalKey.ArrowUp);
        Assert.Same(scene.Choice("Cancel"), scene.Focused);
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.Empty(scene.Choices());
        Assert.Same(view, scene.Focused);

        // A click away.
        scene.Drag(view, 0, 2 * HourHeight);
        var away = scene.PointAt(Monday.AddDays(5), At(15));
        scene.Window.MouseDown(away, MouseButton.Left);
        scene.Window.MouseUp(away, MouseButton.Left);
        scene.Render();
        Assert.Empty(scene.Choices());
        Assert.Same(view, scene.Focused);

        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        Assert.Equal((Tuesday, At(14, 15), At(15, 15)), scene.PlaceOf(paper));
    }

    /// <summary>
    /// After a choice the reload has rebuilt the grid, and focus goes to the dragged session's new
    /// block, found by its id and original date: here one occurrence of a daily series, moved off
    /// it, so every other day's occurrence has the same id. A real Down then moves that occurrence.
    /// </summary>
    [AvaloniaFact]
    public void AfterAChoice_FocusIsOnTheDraggedSessionsRebuiltBlock_FoundByItsIdAndOriginalDate()
    {
        using var scene = new Scene();
        var series = scene.Session("Morning run", Monday, At(9), At(10), RecurrenceRule.Daily());
        scene.Exceptions.Upsert(OccurrenceException.Move(series, Wednesday, Wednesday, At(14), At(15)));
        var lab = scene.Session("Lab app", Wednesday, At(16), At(17));
        scene.Show();

        scene.Drag(scene.View(series, Wednesday), 0, 2 * HourHeight);
        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        Assert.Same(scene.Choice("Push Lab app later"), scene.Focused);
        scene.Tap(Key.Enter, PhysicalKey.Enter);

        Assert.Equal((Wednesday, At(17), At(18)), scene.PlaceOf(lab));
        Assert.Same(scene.View(series, Wednesday), scene.Focused);

        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        var moved = scene.Exceptions.Get(series.Id, Wednesday);
        Assert.Equal((Wednesday, At(16, 15), At(17, 15)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal((Monday, At(9), At(10)), scene.PlaceOf(series));
    }

    /// <summary>
    /// An Inbox drop's flyout gives focus back where it was on the grid: here Lab app's block. After
    /// a choice that rebuilt the grid, that block is found again, and a real Down moves it.
    /// </summary>
    [AvaloniaFact]
    public void AnInboxDropsFlyout_GivesFocusBackWhereItWasOnTheGrid()
    {
        using var scene = new Scene();
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        var paper = scene.InboxTask("Read 1 paper", 60);
        scene.Show();
        var labView = scene.View(lab, Tuesday);
        labView.Focus();
        Dispatcher.UIThread.RunJobs();

        scene.DragFromInbox(paper, scene.PointAt(Tuesday, At(15, 30)));
        Assert.Same(scene.Choice("Push Lab app later"), scene.Focused);
        scene.Press(Key.Escape, PhysicalKey.Escape);
        Assert.Empty(scene.Choices());
        Assert.Same(labView, scene.Focused);

        scene.DragFromInbox(paper, scene.PointAt(Tuesday, At(15, 30)));
        scene.Tap(Key.Enter, PhysicalKey.Enter);

        Assert.Equal((Tuesday, At(16, 30), At(17, 30)), scene.PlaceOf(lab));
        var rebuilt = scene.View(lab, Tuesday);
        Assert.NotSame(labView, rebuilt);
        Assert.Same(rebuilt, scene.Focused);

        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        Assert.Equal((Tuesday, At(16, 45), At(17, 45)), scene.PlaceOf(lab));
    }

    // ---- After a choice made with a key, focus waits for that key's release (the controller's ruling) ----

    /// <summary>
    /// "Read 1 paper" dropped on "Lab app", and Swap chosen with Enter held: the key repeats before
    /// it is released. Nothing else runs and nothing is marked done, because focus is not given
    /// back while the key is down. Once it is released, focus is on the dragged session's rebuilt
    /// block, and the next Enter acts on it as on any focused open session: it marks it done.
    /// </summary>
    [AvaloniaFact]
    public void EnterHeldOnAChoice_DoesNothingMore_AndOnceReleasedFocusIsOnTheBlock_WhoseNextEnterActsOnIt()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);
        Assert.Same(scene.Choice("Swap with Lab app"), scene.Focused);
        for (var repeat = 0; repeat < 4; repeat++)
        {
            scene.Press(Key.Enter, PhysicalKey.Enter);
        }

        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(lab));
        Assert.Equal(BlockOutcome.None, scene.Stored(paper).Outcome);
        Assert.Single(scene.Shell.Calendar.UndoEntries);
        Assert.Equal(1, scene.Announcements);
        Assert.NotSame(scene.View(paper, Tuesday), scene.Focused);

        scene.Window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        scene.Render();

        Assert.Same(scene.View(paper, Tuesday), scene.Focused);
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.Equal(BlockOutcome.Done, scene.Stored(paper).Outcome);
        Assert.Equal(2, scene.Announcements);
    }

    /// <summary>
    /// The release of the key that chose never comes (it was let go while another window had
    /// focus): focus is not left nowhere. Another key gives it back, and that key itself does not
    /// act on the block; the next one does.
    /// </summary>
    [AvaloniaFact]
    public void WhenTheChoosingKeysReleaseNeverComes_AnotherKeyGivesFocusBack()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(16, 30), At(17, 30));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);
        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        Assert.Same(scene.Choice("Push Lab app later"), scene.Focused);
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.NotSame(scene.View(paper, Tuesday), scene.Focused);

        scene.Press(Key.Down, PhysicalKey.ArrowDown);

        Assert.Same(scene.View(paper, Tuesday), scene.Focused);
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        Assert.Equal((Tuesday, At(16, 15), At(17, 15)), scene.PlaceOf(paper));
    }

    /// <summary>
    /// The release of the key that chose never comes, and the next thing is a press in the window
    /// on something that takes no focus (a day's heading): focus goes back to the dragged block.
    /// </summary>
    [AvaloniaFact]
    public void WhenTheChoosingKeysReleaseNeverComes_APressInTheWindowGivesFocusBack()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.NotSame(scene.View(paper, Tuesday), scene.Focused);

        var heading = scene.Surface.GetVisualDescendants().OfType<Border>()
            .First(border => border.Classes.Contains("dayHeaderChip"));
        scene.Click(heading);

        Assert.Same(scene.View(paper, Tuesday), scene.Focused);
        Assert.Equal(BlockOutcome.None, scene.Stored(paper).Outcome);
    }

    /// <summary>
    /// The release of the key that chose never comes, and the window is activated again (the person
    /// comes back to it): focus goes back to the dragged block.
    /// </summary>
    [AvaloniaFact]
    public void WhenTheChoosingKeysReleaseNeverComes_TheWindowActivatedAgainGivesFocusBack()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();

        scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.NotSame(scene.View(paper, Tuesday), scene.Focused);

        scene.Window.Activate();
        scene.Render();

        Assert.Same(scene.View(paper, Tuesday), scene.Focused);
        Assert.Equal(BlockOutcome.None, scene.Stored(paper).Outcome);
    }

    // ---- Whatever closed the flyout, a key still down on it reaches nothing (H2b fix round 2) ----

    /// <summary>
    /// "Read 1 paper" dropped on "Lab app", and Cancel chosen with Enter held (I1): the key repeats
    /// before it is released. Cancel rebuilds nothing, so the dragged block survives, and the
    /// repeats still run nothing and mark nothing done. Once the key is released, focus is on the
    /// block.
    /// </summary>
    [AvaloniaFact]
    public void CancelChosenWithEnterHeld_MarksNothingDone_AndOnceReleasedFocusIsOnTheBlock()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();
        var view = scene.View(paper, Tuesday);

        scene.Drag(view, 0, 2 * HourHeight);
        scene.Tap(Key.Up, PhysicalKey.ArrowUp);
        Assert.Same(scene.Choice("Cancel"), scene.Focused);
        for (var repeat = 0; repeat < 4; repeat++)
        {
            scene.Press(Key.Enter, PhysicalKey.Enter);
        }

        Assert.Empty(scene.Choices());
        Assert.Equal(BlockOutcome.None, scene.Stored(paper).Outcome);
        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
        Assert.Equal(0, scene.Announcements);
        Assert.Empty(scene.Shell.Calendar.UndoEntries);
        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);

        scene.Window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        scene.Render();

        Assert.Same(view, scene.Focused);
        Assert.Equal(BlockOutcome.None, scene.Stored(paper).Outcome);
    }

    /// <summary>
    /// The Horizon is open, and Escape closes the flyout and is held (I1). Its repeats do not reach
    /// the window's Escape, which would close the Horizon. Once the key is released, focus is on
    /// the dragged block, and Escape is the window's again: a new press closes the Horizon.
    /// </summary>
    [AvaloniaFact]
    public void EscapeHeldAfterItClosesTheFlyout_LeavesAnOpenHorizonOpen()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();
        scene.Shell.IsHorizonOpen = true;
        scene.Render();
        var view = scene.View(paper, Tuesday);

        scene.Drag(view, 0, 2 * HourHeight);
        Assert.NotEmpty(scene.Choices());
        for (var repeat = 0; repeat < 4; repeat++)
        {
            scene.Press(Key.Escape, PhysicalKey.Escape);
        }

        Assert.Empty(scene.Choices());
        Assert.True(scene.Shell.IsHorizonOpen);
        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(paper));
        Assert.Equal(0, scene.Announcements);

        scene.Window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        scene.Render();

        Assert.Same(view, scene.Focused);
        Assert.True(scene.Shell.IsHorizonOpen);
        scene.Tap(Key.Escape, PhysicalKey.Escape);
        Assert.False(scene.Shell.IsHorizonOpen);
    }

    /// <summary>
    /// A key raised on the dragged block's old view, after the reload of a choice discarded it, does
    /// nothing (N1). In the app keys can still go to that view once the popup window has closed. A
    /// discarded view usually loses its view model with its container, which silences it already;
    /// this one keeps it, set on the view itself, so only its being detached keeps Enter from
    /// marking the session done.
    /// </summary>
    [AvaloniaFact]
    public void AKeyRaisedOnTheBlockViewAChoicesReloadDiscarded_DoesNothing()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();
        var old = scene.View(paper, Tuesday);
        old.DataContext = Assert.IsType<CalendarBlockViewModel>(old.DataContext);

        scene.Drag(old, 0, 2 * HourHeight);
        Assert.Same(scene.Choice("Swap with Lab app"), scene.Focused);
        scene.Tap(Key.Enter, PhysicalKey.Enter);
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.False(old.IsAttachedToVisualTree());
        Assert.IsType<CalendarBlockViewModel>(old.DataContext);
        Assert.Equal(1, scene.Announcements);

        old.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        scene.Render();

        Assert.Equal(BlockOutcome.None, scene.Stored(paper).Outcome);
        Assert.Equal(1, scene.Announcements);
    }

    // ---- A read that fails never escapes a handler (M1) ----
    // The exception store the shell reads starts failing, as a locked or broken database does: the
    // overlap query, the swap's check and the push preview all read it. Each fact below throws out
    // of the real input call (the pointer move, the release, the drag-over or the drop) when the
    // guard it pins is removed.

    /// <summary>What a guarded write reports when it was saved and the reload after it failed.</summary>
    private const string RefreshFailed =
        "Your change was saved, but this view could not be updated. Move away and back to see the current state.";

    /// <summary>A session hovered over another while the store fails: no ghost, and the gesture goes on.</summary>
    [AvaloniaFact]
    public void AHoverWhileTheStoreFailsToRead_DrawsNoGhost_AndTheGridWorksOnceItReadsAgain()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();
        scene.Store.ReadsUntilFailure = 0;

        var target = scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight, release: false);

        Assert.All(scene.Lanes(), lane => Assert.True(lane.DisplacedStartMinutes < 0));
        Assert.Empty(scene.Choices());

        // Mended, the next slot asks and draws the ghost, the release opens the flyout, and Escape
        // leaves everything where it was.
        scene.Store.ReadsUntilFailure = null;
        var next = new Point(target.X, target.Y + (HourHeight / 4));
        scene.Window.MouseMove(next);
        scene.Render();
        Assert.Equal(17 * 60 + 15.0, scene.Lane(Tuesday).DisplacedStartMinutes);
        scene.Window.MouseUp(next, MouseButton.Left);
        scene.Render();
        Assert.NotEmpty(scene.Choices());
        scene.Press(Key.Escape, PhysicalKey.Escape);

        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
        Assert.Equal(0, scene.Announcements);
        Assert.Null(scene.Failure);
    }

    /// <summary>
    /// A session released on another while the store fails: the overlap query throws, so the drop
    /// takes the path it took before H2, with no flyout and no ghost. That path's own write
    /// (only reads fail here) moves the session, and its own guard reports the reload that failed
    /// after it; the session it landed on and the undo list are untouched.
    /// </summary>
    [AvaloniaFact]
    public void AReleaseOnAnotherSessionWhileTheStoreFailsToRead_TakesTodaysPath_WithNoFlyout()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();

        var target = scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight, release: false);
        Assert.Equal(17 * 60.0, scene.Lane(Tuesday).DisplacedStartMinutes);
        scene.Store.ReadsUntilFailure = 0;
        scene.Window.MouseUp(target, MouseButton.Left);
        scene.Render();

        Assert.Empty(scene.Choices());
        Assert.All(scene.Lanes(), lane => Assert.True(lane.DisplacedStartMinutes < 0));
        Assert.True(ToolTip.GetServiceEnabled(scene.Surface));
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
        // H3c: the move committed, so it is recorded, though the reload after it failed.
        Assert.IsType<MoveUndoEntry>(Assert.Single(scene.Shell.Calendar.UndoEntries));
        Assert.Equal(RefreshFailed, scene.Failure);

        // Mended, and moved away and back (a reload), the grid takes the next drop as usual.
        scene.Store.ReadsUntilFailure = null;
        scene.Shell.Calendar.Reload();
        scene.Render();
        scene.Drag(scene.View(paper, Tuesday), 0, HourHeight / 2);
        Assert.NotEmpty(scene.Choices());
        scene.Press(Key.Escape, PhysicalKey.Escape);
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
    }

    /// <summary>An Inbox task dragged over a session while the store fails: the drop preview, no ghost.</summary>
    [AvaloniaFact]
    public void AnInboxDragOverASessionWhileTheStoreFailsToRead_DrawsNoGhost_AndTheGridWorksOnceItReadsAgain()
    {
        using var scene = new Scene();
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        var paper = scene.InboxTask("Read 1 paper", 60);
        scene.Show();
        scene.Store.ReadsUntilFailure = 0;

        scene.DragFromInbox(paper, scene.PointAt(Tuesday, At(15, 30)), drop: false);

        var lane = scene.Lane(Tuesday);
        Assert.Equal(15 * 60 + 30.0, lane.PreviewStartMinutes);
        Assert.All(scene.Lanes(), each => Assert.True(each.DisplacedStartMinutes < 0));

        scene.Store.ReadsUntilFailure = null;
        var next = scene.PointAt(Tuesday, At(15, 45));
        scene.InboxDragEvent(paper, next, RawDragEventType.DragOver);
        Assert.Equal(16 * 60 + 45.0, lane.DisplacedStartMinutes);
        scene.InboxDragEvent(paper, next, RawDragEventType.Drop);
        Assert.NotEmpty(scene.Choices());
        scene.Press(Key.Escape, PhysicalKey.Escape);

        Assert.DoesNotContain(scene.Blocks.GetAll(), block => block.TaskId == paper.Id);
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
        Assert.Null(scene.Failure);
    }

    /// <summary>
    /// An Inbox task dropped on a session while the store fails: the overlap query throws, so the
    /// drop schedules it at once, as before H2, with no flyout and no ghost. That path's own write
    /// creates the session, and its own guard reports the reload that failed after it; the session
    /// it landed on is untouched, and the schedule is on the undo list (H3c: it committed).
    /// </summary>
    [AvaloniaFact]
    public void AnInboxDropOnASessionWhileTheStoreFailsToRead_TakesTodaysPath_WithNoFlyout()
    {
        using var scene = new Scene();
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        var paper = scene.InboxTask("Read 1 paper", 60);
        scene.Show();
        var point = scene.PointAt(Tuesday, At(15, 30));

        scene.DragFromInbox(paper, point, drop: false);
        Assert.Equal(16 * 60 + 30.0, scene.Lane(Tuesday).DisplacedStartMinutes);
        scene.Store.ReadsUntilFailure = 0;
        scene.InboxDragEvent(paper, point, RawDragEventType.Drop);

        Assert.Empty(scene.Choices());
        Assert.All(scene.Lanes(), lane => Assert.True(lane.DisplacedStartMinutes < 0 && lane.PreviewStartMinutes < 0));
        var created = Assert.Single(scene.Blocks.GetAll(), block => block.TaskId == paper.Id);
        Assert.Equal((Tuesday, At(15, 30), At(16, 30)), (created.Date, created.StartTime, created.EndTime));
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
        Assert.Equal(
            created.Id,
            Assert.IsType<ScheduleUndoEntry>(Assert.Single(scene.Shell.Calendar.UndoEntries)).Scheduled.Session.Id);
        Assert.Equal(RefreshFailed, scene.Failure);

        // Mended, and moved away and back, the grid takes the next Inbox drop as usual.
        scene.Store.ReadsUntilFailure = null;
        scene.Shell.Calendar.Reload();
        scene.Render();
        var email = scene.InboxTask("Email Ms. Rivera", 30);
        scene.DragFromInbox(email, scene.PointAt(Tuesday, At(16, 15)));
        Assert.NotEmpty(scene.Choices());
        scene.Press(Key.Escape, PhysicalKey.Escape);
        Assert.DoesNotContain(scene.Blocks.GetAll(), block => block.TaskId == email.Id);
    }

    /// <summary>
    /// The store fails once the overlap query has read it (it reads the day's exceptions once), so
    /// the swap's check (the target occurrence's own exception) and the push preview (the day's
    /// exceptions again) throw. The flyout still opens: no Swap, Push named from what the drop
    /// overlaps, and no ghost.
    /// </summary>
    [AvaloniaFact]
    public void TheSwapsCheckAndThePushPreviewFailingToRead_OpenTheFlyoutWithoutSwap_AndWithNoGhost()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var series = scene.Session(
            "Lab app", Monday.AddDays(-7), At(16), At(17), RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        scene.Show();

        var target = scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight, release: false);
        Assert.Equal(17 * 60.0, scene.Lane(Tuesday).DisplacedStartMinutes);
        scene.Store.ReadsUntilFailure = 1;
        scene.Window.MouseUp(target, MouseButton.Left);
        scene.Render();

        Assert.Equal(["Push Lab app later", "Keep the overlap", "Cancel"], scene.ChoiceTexts());
        Assert.All(scene.Lanes(), lane => Assert.True(lane.DisplacedStartMinutes < 0));

        scene.Store.ReadsUntilFailure = null;
        scene.Press(Key.Escape, PhysicalKey.Escape);
        Assert.Empty(scene.Choices());
        Assert.Equal((Tuesday, At(14), At(15)), scene.PlaceOf(paper));
        Assert.Null(scene.Exceptions.Get(series.Id, Tuesday));
        Assert.Equal(0, scene.Announcements);
    }

    /// <summary>
    /// The flyout cannot open (its presenter throws while ShowAt lays it out to place it): the drop
    /// takes the path it took before H2, the move, with the tooltips back on and no ghost.
    /// </summary>
    [AvaloniaFact]
    public void AFlyoutThatCannotOpen_LeavesTheDropToTodaysPath()
    {
        using var scene = new Scene();
        var paper = scene.Session("Read 1 paper", Tuesday, At(14), At(15));
        var lab = scene.Session("Lab app", Tuesday, At(16), At(17));
        scene.Show();

        static void CannotOpen(FlyoutPresenter presenter, TemplateAppliedEventArgs e)
        {
            if (presenter.Content is DropResolutionFlyout)
            {
                throw new InvalidOperationException("The drop's flyout cannot open.");
            }
        }

        using (TemplatedControl.TemplateAppliedEvent.AddClassHandler<FlyoutPresenter>(CannotOpen))
        {
            scene.Drag(scene.View(paper, Tuesday), 0, 2 * HourHeight);
        }

        Assert.Empty(scene.Choices());
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(paper));
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
        Assert.Equal(1, scene.Announcements);
        // H3c: today's path is a plain move, and a plain move is an entry.
        Assert.IsType<MoveUndoEntry>(Assert.Single(scene.Shell.Calendar.UndoEntries));
        Assert.True(ToolTip.GetServiceEnabled(scene.Surface));
        Assert.All(scene.Lanes(), lane => Assert.True(lane.DisplacedStartMinutes < 0));
    }

    // ---- Captures ----

    /// <summary>
    /// The mockup's moment: "Read 1 paper" dragged onto "Lab app" at 2 PM on Thursday, the flyout
    /// open at the drop point, the displaced ghost at 3 PM. The design seed fills the rest of the
    /// week. At 1440x960 Lab app sits at 2:30 instead, a partial overlap: its block, beside the
    /// dropped one, then lies over the top of the ghost, which is drawn above it (N3).
    /// </summary>
    [AvaloniaFact]
    public void CaptureSwapOrPush()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);
        var thursday = Tuesday.AddDays(2);

        foreach (var (width, height, labStart) in new[] { (1440, 960, At(14, 30)), (1280, 800, At(14)) })
        {
            using var scene = new Scene();
            TestShell.SeedDesignCalendar(scene.Tasks, scene.Blocks, new FakeClock(Tuesday));
            var paper = scene.Session("Read 1 paper", thursday, At(10), At(11));
            scene.Session("Lab app", thursday, labStart, labStart.AddHours(1));
            scene.Show(width, height);
            scene.ScrollTo(At(9));

            scene.Drag(scene.View(paper, thursday), 0, 4 * HourHeight);
            Assert.Equal(["Swap with Lab app", "Push Lab app later", "Keep the overlap", "Cancel"], scene.ChoiceTexts());
            Assert.Equal(15 * 60.0, scene.Lane(thursday).DisplacedStartMinutes);

            scene.Render();
            var frame = scene.Window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(
                Path.Combine(directory!, $"swap-or-push-{width}x{height}.png"),
                new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
    }

    // ---- Tooltips stay paused while the flyout is open ----

    [AvaloniaFact]
    public void WhileTheFlyoutIsOpen_TheDroppedCompactCardOpensNoTip_AndOnceItClosesTipsComeBack()
    {
        using var scene = new Scene();
        var email = scene.Session("Email Ms. Rivera", Tuesday, At(14), At(14, 30));
        var lab = scene.Session("Lab app", Tuesday, At(18), At(18, 30));
        scene.Show();
        var view = scene.View(email, Tuesday);
        var border = view.FindControl<Border>("BlockBorder")!;
        ToolTip.SetShowDelay(border, 0);

        var target = scene.Drag(view, 0, 4 * HourHeight);
        Assert.NotEmpty(scene.Choices());
        scene.Window.MouseMove(new Point(target.X, target.Y + 1));
        scene.Render();

        // The flyout's light-dismiss layer also keeps the pointer off the card; the switch is
        // what holds against a repaint or a pointer the layer lets through.
        Assert.False(ToolTip.GetIsOpen(border), "no tip opens on the dropped card while the flyout is open");
        Assert.False(ToolTip.GetServiceEnabled(scene.Surface), "the tooltips stay off while the flyout is open");

        scene.Click(scene.Choice("Cancel"));
        Assert.True(ToolTip.GetServiceEnabled(scene.Surface), "the flyout's close turns them back on");
        var labBorder = scene.View(lab, Tuesday).FindControl<Border>("BlockBorder")!;
        ToolTip.SetShowDelay(labBorder, 0);
        scene.Window.MouseMove(new Point(target.X, target.Y + 100));
        scene.Render();
        scene.Window.MouseMove(scene.Centre(scene.View(lab, Tuesday)));
        Dispatcher.UIThread.RunJobs();

        Assert.True(ToolTip.GetIsOpen(labBorder), "hovering a compact card opens its tip once the flyout has closed");
    }
}
