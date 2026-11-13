using System.Globalization;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Settings;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// The Horizon in the shell: the chip, the drawer state, Escape, and the count following
/// every path that changes a deadline. Today is Thursday 12 November 2026 (ISO week 46).
/// </summary>
public sealed class ShellHorizonTests
{
    private static readonly DateOnly Today = new(2026, 11, 12);
    private static readonly DateOnly ThisMonday = new(2026, 11, 9);
    private static readonly DateOnly NextFriday = new(2026, 11, 20);

    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    /// <summary>
    /// The Horizon's task source: the store, until a test arms <see cref="Failure"/>. Only the
    /// Horizon reads open tasks through it, so the Inbox and the Calendar still read the store.
    /// </summary>
    private sealed class FailingOpenReads(ITaskRepository inner) : ITaskRepository
    {
        public Exception? Failure { get; set; }

        public void Add(TaskItem task) => inner.Add(task);

        public void Update(TaskItem task) => inner.Update(task);

        public void Delete(TaskId id) => inner.Delete(id);

        public TaskItem? GetById(TaskId id) => inner.GetById(id);

        public IReadOnlyList<TaskItem> GetAll() => inner.GetAll();

        public IReadOnlyList<TaskItem> GetOpen() => Failure is { } failure ? throw failure : inner.GetOpen();
    }

    private sealed class Scene
    {
        public Scene(CalendarViewKind view = CalendarViewKind.Week, Action<Scene>? seed = null)
        {
            seed?.Invoke(this);
            HorizonTasks = new FailingOpenReads(Tasks);
            Shell = TestShell.Create(tasks: Tasks, blocks: Blocks, today: Today, deskTasks: HorizonTasks);
            Shell.Calendar.ViewKind = view;
        }

        public InMemoryTaskRepository Tasks { get; } = new();

        public FailingOpenReads HorizonTasks { get; }

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public FakeClock Clock { get; } = new(Today);

        public ShellViewModel Shell { get; }

        public TaskItem AddTask(string title, DateOnly? deadline, int? minutes = 60)
        {
            var task = TaskItem.Create(
                title, Clock.Now,
                estimatedDuration: minutes is { } m ? TimeSpan.FromMinutes(m) : null,
                deadline: deadline);
            Tasks.Add(task);
            return task;
        }
    }

    private static IEnumerable<DateOnly> EightMondaysFrom(DateOnly monday)
        => Enumerable.Range(0, 8).Select(i => monday.AddDays(i * 7));

    // ---- The eight weeks follow the visible date ----

    [Fact]
    public void InTheTodayView_TheEightWeeksStartOnTheMondayOfTheVisibleDay()
    {
        var scene = new Scene(CalendarViewKind.Today);

        scene.Shell.Calendar.VisibleDate = new DateOnly(2026, 11, 22); // a Sunday

        Assert.Equal(EightMondaysFrom(new DateOnly(2026, 11, 16)), scene.Shell.Horizon.Weeks.Select(w => w.Monday));
    }

    [Fact]
    public void InTheWeekView_TheEightWeeksStartOnTheVisibleWeeksMonday()
    {
        var scene = new Scene(CalendarViewKind.Week);
        Assert.Equal(EightMondaysFrom(ThisMonday), scene.Shell.Horizon.Weeks.Select(w => w.Monday));

        scene.Shell.Calendar.GoNextCommand.Execute(null);

        Assert.Equal(EightMondaysFrom(ThisMonday.AddDays(7)), scene.Shell.Horizon.Weeks.Select(w => w.Monday));
    }

    // ---- The chip ----

    [Theory]
    [InlineData(0, "Wk 46 · no deadlines", "Open the Horizon, no deadlines")]
    [InlineData(1, "Wk 46 · 1 deadline", "Open the Horizon, 1 deadline")]
    [InlineData(4, "Wk 46 · 4 deadlines", "Open the Horizon, 4 deadlines")]
    public void TheChip_CountsTheDeadlinesInTheEightWeeks(int count, string text, string accessibleName)
    {
        using var culture = new EnglishCulture();
        var scene = new Scene(seed: s =>
        {
            for (var i = 0; i < count; i++)
            {
                s.AddTask($"Task {i}", Today.AddDays(i * 9));
            }

            s.AddTask("Beyond the eight weeks", new DateOnly(2027, 1, 4));
        });

        Assert.Equal(text, scene.Shell.HorizonChipText);
        Assert.Equal(accessibleName, scene.Shell.HorizonChipAccessibleName);
    }

    [Fact]
    public void TheChipsWeekNumber_FollowsTheVisibleDate_AndTheChipSaysSo()
    {
        using var culture = new EnglishCulture();
        var scene = new Scene(CalendarViewKind.Week);
        var raised = new List<string?>();
        scene.Shell.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        scene.Shell.Calendar.GoNextCommand.Execute(null);

        Assert.Equal("Wk 47 · no deadlines", scene.Shell.HorizonChipText);
        Assert.Contains(nameof(ShellViewModel.HorizonChipText), raised);
        Assert.Contains(nameof(ShellViewModel.HorizonChipAccessibleName), raised);

        scene.Shell.Calendar.ViewKind = CalendarViewKind.Today;
        scene.Shell.Calendar.VisibleDate = new DateOnly(2026, 11, 30);

        Assert.Equal("Wk 49 · no deadlines", scene.Shell.HorizonChipText);

        scene.Shell.Calendar.GoToTodayCommand.Execute(null);

        Assert.Equal("Wk 46 · no deadlines", scene.Shell.HorizonChipText);
    }

    [Fact]
    public void TheChipsTextAndName_AreRaised_WhenOnlyTheCountChanges_AndWhenOnlyTheWeekChanges()
    {
        using var culture = new EnglishCulture();
        var scene = new Scene(CalendarViewKind.Week, s => s.AddTask("Lab report", NextFriday));
        var raised = new List<string?>();
        scene.Shell.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        // Only the count: a deadline added inside the eight weeks, and no navigation.
        scene.Shell.Chat.AcceptDrafts(
            [new ExtractedTaskDraft("Finish DECA presentation", TimeSpan.FromMinutes(90), NextFriday, null, "from your message")]);

        Assert.Equal("Wk 46 · 2 deadlines", scene.Shell.HorizonChipText);
        Assert.Contains(nameof(ShellViewModel.HorizonChipText), raised);
        Assert.Contains(nameof(ShellViewModel.HorizonChipAccessibleName), raised);

        // Only the week: both deadlines are still inside the eight weeks a week on.
        raised.Clear();
        scene.Shell.Calendar.GoNextCommand.Execute(null);

        Assert.Equal("Wk 47 · 2 deadlines", scene.Shell.HorizonChipText);
        Assert.Contains(nameof(ShellViewModel.HorizonChipText), raised);
        Assert.Contains(nameof(ShellViewModel.HorizonChipAccessibleName), raised);
    }

    // ---- The count follows every path that changes a deadline ----

    [Fact]
    public void TheCount_FollowsADeadlineEditInTheTaskEditor()
    {
        using var culture = new EnglishCulture();
        TaskItem? task = null;
        var scene = new Scene(seed: s => task = s.AddTask("Draft §2.1", NextFriday));
        Assert.NotNull(task);
        Assert.Equal("Wk 46 · 1 deadline", scene.Shell.HorizonChipText);

        scene.Shell.Calendar.OpenTaskEditorForTask(task.Id);
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        editor.Deadline = new DateTimeOffset(new DateOnly(2027, 2, 5).ToDateTime(TimeOnly.MinValue));
        editor.SaveCommand.Execute(null);

        Assert.Equal(new DateOnly(2027, 2, 5), scene.Tasks.GetById(task.Id)?.Deadline);
        Assert.Equal("Wk 46 · no deadlines", scene.Shell.HorizonChipText);
    }

    [Fact]
    public void TheCount_FollowsCompletingATask()
    {
        using var culture = new EnglishCulture();
        TaskItem? task = null;
        var scene = new Scene(seed: s =>
        {
            task = s.AddTask("Draft §2.1", NextFriday);
            s.AddTask("Lab report", NextFriday);
        });
        Assert.NotNull(task);
        Assert.Equal("Wk 46 · 2 deadlines", scene.Shell.HorizonChipText);

        scene.Shell.Inbox.Tasks.Single(row => row.Task.Id == task.Id).CompleteCommand.Execute(null);

        Assert.Equal("Wk 46 · 1 deadline", scene.Shell.HorizonChipText);
    }

    [Fact]
    public void TheCount_FollowsDeletingATask()
    {
        using var culture = new EnglishCulture();
        TaskItem? task = null;
        var scene = new Scene(seed: s => task = s.AddTask("Draft §2.1", NextFriday));
        Assert.NotNull(task);

        scene.Shell.Inbox.Tasks.Single(row => row.Task.Id == task.Id).DeleteCommand.Execute(null);

        Assert.Equal("Wk 46 · no deadlines", scene.Shell.HorizonChipText);
        Assert.True(scene.Shell.Horizon.IsEmpty);
    }

    [Fact]
    public void TheCount_FollowsACaptureWithADeadline()
    {
        using var culture = new EnglishCulture();
        var scene = new Scene();
        Assert.Equal("Wk 46 · no deadlines", scene.Shell.HorizonChipText);

        scene.Shell.Chat.AcceptDrafts(
            [new ExtractedTaskDraft("Finish DECA presentation", TimeSpan.FromMinutes(90), NextFriday, null, "from your message")]);

        Assert.Equal("Wk 46 · 1 deadline", scene.Shell.HorizonChipText);
        var deadline = Assert.Single(scene.Shell.Horizon.Weeks[1].Deadlines);
        Assert.Equal("Finish DECA presentation", deadline.Title);
    }

    /// <summary>
    /// The Inbox's capture box takes a title only, so an Inbox capture never adds a deadline.
    /// It still announces through the same chain, and the Horizon reads again exactly once.
    /// </summary>
    [Fact]
    public void AnInboxCapture_ReachesTheHorizon_OnceThroughTheSameAnnouncement()
    {
        var scene = new Scene();
        var reloads = 0;
        scene.Shell.Horizon.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(HorizonViewModel.Weeks))
            {
                reloads++;
            }
        };

        scene.Shell.Inbox.CaptureText = "Email Ms. Rivera";
        scene.Shell.Inbox.CaptureCommand.Execute(null);

        Assert.Equal(1, reloads);
    }

    [Fact]
    public void TheCount_FollowsNavigationByAWeek()
    {
        using var culture = new EnglishCulture();
        var scene = new Scene(CalendarViewKind.Week, s =>
        {
            s.AddTask("This week", new DateOnly(2026, 11, 13));
            s.AddTask("Ninth week", new DateOnly(2027, 1, 6));
            s.AddTask("Ninth week too", new DateOnly(2027, 1, 8));
        });
        Assert.Equal("Wk 46 · 1 deadline", scene.Shell.HorizonChipText);

        scene.Shell.Calendar.GoNextCommand.Execute(null);

        Assert.Equal("Wk 47 · 2 deadlines", scene.Shell.HorizonChipText);
    }

    // ---- The drawer ----

    [Fact]
    public void TheToggleOpensAndClosesTheHorizon_AndCloseClosesIt()
    {
        var scene = new Scene();
        Assert.False(scene.Shell.IsHorizonOpen);

        scene.Shell.ToggleHorizonCommand.Execute(null);
        Assert.True(scene.Shell.IsHorizonOpen);

        scene.Shell.ToggleHorizonCommand.Execute(null);
        Assert.False(scene.Shell.IsHorizonOpen);

        scene.Shell.ToggleHorizonCommand.Execute(null);
        scene.Shell.CloseHorizonCommand.Execute(null);
        Assert.False(scene.Shell.IsHorizonOpen);
    }

    [Fact]
    public void OpeningTheHorizon_ClosesTheDesk_AndLeavesTheInboxOpen()
    {
        CalendarBlock? session = null;
        var scene = new Scene(seed: s =>
        {
            var task = s.AddTask("Read", null);
            session = CalendarBlock.CreateTaskSession(
                task.Id, Today, new TimeOnly(9, 0), new TimeOnly(10, 30), s.Clock.Now);
            s.Blocks.Add(session);
        });
        Assert.NotNull(session);
        scene.Shell.IsInboxOpen = true;
        scene.Shell.OpenDesk(session.Id, Today);
        Assert.NotNull(scene.Shell.ActiveDesk);

        scene.Shell.ToggleHorizonCommand.Execute(null);

        Assert.Null(scene.Shell.ActiveDesk);
        Assert.True(scene.Shell.IsHorizonOpen);
        Assert.True(scene.Shell.IsInboxOpen);

        scene.Shell.IsHorizonOpen = false;
        scene.Shell.OpenDesk(session.Id, Today);
        scene.Shell.IsHorizonOpen = true; // the chip's toggle binds IsHorizonOpen directly

        Assert.Null(scene.Shell.ActiveDesk);
    }

    [Fact]
    public void OpeningTheHorizon_ReadsAgain_AndAnnouncesNothing()
    {
        using var culture = new EnglishCulture();
        var scene = new Scene();
        var announced = 0;
        scene.Shell.Calendar.DataChanged += () => announced++;
        scene.AddTask("Written by another window", NextFriday); // no announcement reaches this shell
        Assert.Equal("Wk 46 · no deadlines", scene.Shell.HorizonChipText);

        scene.Shell.ToggleHorizonCommand.Execute(null);

        Assert.Equal("Wk 46 · 1 deadline", scene.Shell.HorizonChipText);
        Assert.Equal(0, announced);
    }

    [Fact]
    public void Escape_ClosesTheExpandedChat_ThenTheHorizon_ThenTheInbox_OneAPress()
    {
        var scene = new Scene();
        scene.Shell.IsInboxOpen = true;
        scene.Shell.ToggleHorizonCommand.Execute(null);
        scene.Shell.Chat.IsExpanded = true;

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.False(scene.Shell.Chat.IsExpanded);
        Assert.True(scene.Shell.IsHorizonOpen);
        Assert.True(scene.Shell.IsInboxOpen);

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.False(scene.Shell.IsHorizonOpen);
        Assert.True(scene.Shell.IsInboxOpen);

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.False(scene.Shell.IsInboxOpen);
    }

    [Fact]
    public void ADeadlinesOpenCommand_OpensTheWholeTaskEditorForItsTask()
    {
        TaskItem? task = null;
        var scene = new Scene(seed: s => task = s.AddTask("Draft §2.1", NextFriday));
        Assert.NotNull(task);

        Assert.Single(scene.Shell.Horizon.Weeks[1].Deadlines).OpenCommand.Execute(null);

        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.Equal(task.Id, editor.TaskId);
    }

    // ---- The chip's entry point on the Calendar (G2) ----
    // The chip sits in the Calendar header, whose data context is the calendar; the shell owns
    // the drawer. As with the project sort, the calendar hosts the entry point and the shell
    // keeps it in step.

    [Fact]
    public void TheCalendarHostsTheChip_WithTheShellsToggleAndText_KeptInStep()
    {
        using var culture = new EnglishCulture();
        var scene = new Scene(seed: s => s.AddTask("Draft §2.1", NextFriday));
        var calendar = scene.Shell.Calendar;

        Assert.Same(scene.Shell.ToggleHorizonCommand, calendar.HorizonCommand);
        Assert.Equal("Wk 46 · 1 deadline", calendar.HorizonChipText);
        Assert.Equal("Open the Horizon, 1 deadline", calendar.HorizonChipAccessibleName);

        var raised = new List<string?>();
        calendar.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        calendar.GoNextCommand.Execute(null);

        Assert.Equal("Wk 47 · 1 deadline", calendar.HorizonChipText);
        Assert.Contains(nameof(CalendarViewModel.HorizonChipText), raised);

        calendar.GoNextCommand.Execute(null);

        Assert.Equal("Wk 48 · no deadlines", calendar.HorizonChipText);
        Assert.Equal("Open the Horizon, no deadlines", calendar.HorizonChipAccessibleName);
        Assert.Contains(nameof(CalendarViewModel.HorizonChipAccessibleName), raised);
    }

    [Fact]
    public void TheCalendarKnowsWhetherTheHorizonIsOpen_AndItsCommandTogglesTheShell()
    {
        var scene = new Scene();
        var calendar = scene.Shell.Calendar;
        Assert.False(calendar.IsHorizonOpen);
        Assert.NotNull(calendar.HorizonCommand);

        calendar.HorizonCommand.Execute(null);

        Assert.True(scene.Shell.IsHorizonOpen);
        Assert.True(calendar.IsHorizonOpen);

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.False(calendar.IsHorizonOpen);

        scene.Shell.IsHorizonOpen = true;
        Assert.True(calendar.IsHorizonOpen);
        scene.Shell.CloseHorizonCommand.Execute(null);
        Assert.False(calendar.IsHorizonOpen);
    }

    // ---- A failed read stays quiet ----
    // The shell reloads the Horizon from three event handlers. A failed read is logged and
    // says nothing; the Horizon keeps what it last showed.

    private static SqliteException Locked() => new("database is locked", 5);

    [Fact]
    public void OpeningTheHorizon_WhileItsReadFails_StillOpensIt_AndSaysSo_AndEscapeClosesIt()
    {
        var scene = new Scene();
        scene.Shell.IsInboxOpen = true;
        var raised = new List<string?>();
        scene.Shell.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        scene.HorizonTasks.Failure = Locked();

        var error = Record.Exception(() => scene.Shell.ToggleHorizonCommand.Execute(null));

        Assert.Null(error);
        Assert.True(scene.Shell.IsHorizonOpen);
        Assert.Contains(nameof(ShellViewModel.IsHorizonOpen), raised);
        Assert.Null(scene.Shell.Failures.Message);

        raised.Clear();
        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.False(scene.Shell.IsHorizonOpen);
        Assert.Contains(nameof(ShellViewModel.IsHorizonOpen), raised);
        Assert.True(scene.Shell.IsInboxOpen);
    }

    [Fact]
    public void ACompletionSaved_WhileTheHorizonsReadFails_IsSaved_TheInboxReloads_AndTheHorizonKeepsItsLastWeeks()
    {
        using var culture = new EnglishCulture();
        TaskItem? task = null;
        var scene = new Scene(seed: s =>
        {
            task = s.AddTask("Draft §2.1", NextFriday);
            s.AddTask("Lab report", NextFriday);
        });
        Assert.NotNull(task);
        var weeks = scene.Shell.Horizon.Weeks;
        scene.Shell.Calendar.OpenTaskEditorForTask(task.Id);
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        editor.IsCompleted = true;
        scene.HorizonTasks.Failure = Locked();

        var error = Record.Exception(() => editor.SaveCommand.Execute(null));

        Assert.Null(error);
        Assert.True(scene.Tasks.GetById(task.Id)?.IsCompleted);
        Assert.Null(editor.Error);
        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.Null(scene.Shell.Failures.Message);
        Assert.DoesNotContain(scene.Shell.Inbox.Tasks, row => row.Task.Id == task.Id);
        Assert.Same(weeks, scene.Shell.Horizon.Weeks);
        Assert.Equal(2, scene.Shell.Horizon.DeadlineCount);
        Assert.Equal("Wk 46 · 2 deadlines", scene.Shell.HorizonChipText);
    }

    [Fact]
    public void MovingAWeek_WhileTheHorizonsReadFails_ThrowsNothing_AndTheHeaderStillHearsOfIt()
    {
        using var culture = new EnglishCulture();
        var scene = new Scene(CalendarViewKind.Week, s => s.AddTask("This week", new DateOnly(2026, 11, 13)));
        var raised = new List<string?>();
        scene.Shell.Calendar.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        scene.HorizonTasks.Failure = Locked();

        var error = Record.Exception(() => scene.Shell.Calendar.GoNextCommand.Execute(null));

        Assert.Null(error);
        Assert.Equal(Today.AddDays(7), scene.Shell.Calendar.VisibleDate);
        Assert.Contains(nameof(CalendarViewModel.HeaderTitle), raised);
        Assert.Null(scene.Shell.Failures.Message);
        Assert.Equal(ThisMonday, scene.Shell.Horizon.Weeks[0].Monday);
        Assert.Equal("Wk 46 · 1 deadline", scene.Shell.HorizonChipText);
    }

    [Fact]
    public void WhenTheReadWorksAgain_TheNextReloadShowsTheCurrentState()
    {
        using var culture = new EnglishCulture();
        var scene = new Scene(CalendarViewKind.Week, s =>
        {
            s.AddTask("This week", new DateOnly(2026, 11, 13));
            s.AddTask("Ninth week", new DateOnly(2027, 1, 6));
            s.AddTask("Ninth week too", new DateOnly(2027, 1, 8));
        });
        scene.HorizonTasks.Failure = Locked();
        scene.Shell.Calendar.GoNextCommand.Execute(null);
        Assert.Equal("Wk 46 · 1 deadline", scene.Shell.HorizonChipText);

        scene.HorizonTasks.Failure = null;
        scene.Shell.ToggleHorizonCommand.Execute(null);

        Assert.True(scene.Shell.IsHorizonOpen);
        Assert.Equal(EightMondaysFrom(ThisMonday.AddDays(7)), scene.Shell.Horizon.Weeks.Select(w => w.Monday));
        Assert.Equal(2, scene.Shell.Horizon.DeadlineCount);
        Assert.Equal("Wk 47 · 2 deadlines", scene.Shell.HorizonChipText);
    }
}
