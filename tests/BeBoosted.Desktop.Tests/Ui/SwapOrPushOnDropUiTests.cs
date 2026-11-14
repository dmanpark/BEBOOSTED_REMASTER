using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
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

        public void Upsert(OccurrenceException exception) => inner.Upsert(exception);

        public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate) => inner.Remove(blockId, occurrenceDate);

        public OccurrenceException? Get(CalendarBlockId blockId, DateOnly occurrenceDate)
        {
            Reads++;
            return inner.Get(blockId, occurrenceDate);
        }

        public IReadOnlyList<OccurrenceException> GetForBlock(CalendarBlockId blockId)
        {
            Reads++;
            return inner.GetForBlock(blockId);
        }

        public IReadOnlyList<OccurrenceException> GetBetween(DateOnly from, DateOnly to)
        {
            Reads++;
            return inner.GetBetween(from, to);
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

        scene.Shell.Calendar.UndoLastApprovalCommand.Execute(null);   // the toast's Undo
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

        scene.Shell.Calendar.UndoLastApprovalCommand.Execute(null);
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

        scene.Shell.Calendar.UndoLastApprovalCommand.Execute(null);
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

        scene.Shell.Calendar.UndoLastApprovalCommand.Execute(null);
        scene.Render();

        Assert.DoesNotContain(scene.Blocks.GetAll(), block => block.TaskId == paper.Id);
        Assert.Equal((Tuesday, At(16), At(17)), scene.PlaceOf(lab));
    }

    [AvaloniaFact]
    public void KeepTheOverlap_MovesAsToday_AndRecordsNoUndo()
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
        Assert.Empty(scene.Shell.Calendar.UndoEntries);
        Assert.True(((CalendarBlockViewModel)scene.View(paper, Tuesday).DataContext!).IsConflicted);
    }

    [AvaloniaFact]
    public void KeepTheOverlap_FromTheInbox_SchedulesAsToday_AndRecordsNoUndo()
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
        Assert.Empty(scene.Shell.Calendar.UndoEntries);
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
        scene.Shell.Calendar.UndoLastApprovalCommand.Execute(null);
        scene.Render();

        Assert.Equal("Those sessions have changed since, so the move can't be undone.", scene.Failure);
        Assert.Empty(scene.Shell.Calendar.UndoEntries);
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

    // ---- Captures ----

    /// <summary>
    /// The mockup's moment: "Read 1 paper" dragged onto "Lab app" at 2 PM on Thursday, the flyout
    /// open at the drop point, the displaced ghost at 3 PM. The design seed fills the rest of the week.
    /// </summary>
    [AvaloniaFact]
    public void CaptureSwapOrPush()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);
        var thursday = Tuesday.AddDays(2);

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            using var scene = new Scene();
            TestShell.SeedDesignCalendar(scene.Tasks, scene.Blocks, new FakeClock(Tuesday));
            var paper = scene.Session("Read 1 paper", thursday, At(10), At(11));
            scene.Session("Lab app", thursday, At(14), At(15));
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
