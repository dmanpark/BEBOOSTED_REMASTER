using System.Globalization;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// The Horizon's read model on its own, over the in-memory doubles, in en-US. Today is
/// Thursday 12 November 2026, so the visible week runs Monday 9 to Sunday 15 November (ISO
/// week 46), and eight weeks end on Sunday 3 January 2027 (ISO week 53 of 2026).
/// </summary>
public sealed class HorizonViewModelTests
{
    private static readonly DateOnly Today = new(2026, 11, 12);
    private static readonly DateOnly Monday = new(2026, 11, 9);

    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    /// <summary>Counts every task read; arms one failing open-task read on request.</summary>
    private sealed class CountingTasks(ITaskRepository inner) : ITaskRepository
    {
        public int OpenReads { get; private set; }

        public int OtherReads { get; private set; }

        public Exception? FailNextOpenRead { get; set; }

        public void ResetCounts() => (OpenReads, OtherReads) = (0, 0);

        public void Add(TaskItem task) => inner.Add(task);

        public void Update(TaskItem task) => inner.Update(task);

        public void Delete(TaskId id) => inner.Delete(id);

        public TaskItem? GetById(TaskId id)
        {
            OtherReads++;
            return inner.GetById(id);
        }

        public IReadOnlyList<TaskItem> GetAll()
        {
            OtherReads++;
            return inner.GetAll();
        }

        public IReadOnlyList<TaskItem> GetOpen()
        {
            if (FailNextOpenRead is { } failure)
            {
                FailNextOpenRead = null;
                throw failure;
            }

            OpenReads++;
            return inner.GetOpen();
        }
    }

    /// <summary>Counts the coverage reads: <see cref="CoverageService.For"/> reads each task's blocks once.</summary>
    private sealed class CountingBlocks(InMemoryCalendarBlockRepository inner) : ICalendarBlockRepository
    {
        public List<TaskId> ForTaskReads { get; } = [];

        public void Add(CalendarBlock block) => inner.Add(block);

        public void Update(CalendarBlock block) => inner.Update(block);

        public void Delete(CalendarBlockId id) => inner.Delete(id);

        public CalendarBlock? GetById(CalendarBlockId id) => inner.GetById(id);

        public IReadOnlyList<CalendarBlock> GetAll() => inner.GetAll();

        public IReadOnlyList<CalendarBlock> GetCandidatesBetween(DateOnly from, DateOnly to)
            => inner.GetCandidatesBetween(from, to);

        public IReadOnlyList<CalendarBlock> GetForTask(TaskId taskId)
        {
            ForTaskReads.Add(taskId);
            return inner.GetForTask(taskId);
        }

        public IReadOnlyList<CalendarBlock> GetElapsedWithoutOutcome(DateOnly today, TimeOnly now)
            => inner.GetElapsedWithoutOutcome(today, now);

        public IReadOnlySet<TaskId> GetTaskIdsWithPendingBlocks() => inner.GetTaskIdsWithPendingBlocks();
    }

    private sealed class CountingProjects(IProjectRepository inner) : IProjectRepository
    {
        public int Reads { get; private set; }

        public void Add(Project project) => inner.Add(project);

        public void Update(Project project) => inner.Update(project);

        public void Delete(ProjectId id) => inner.Delete(id);

        public Project? GetById(ProjectId id)
        {
            Reads++;
            return inner.GetById(id);
        }

        public IReadOnlyList<Project> GetAll()
        {
            Reads++;
            return inner.GetAll();
        }
    }

    private sealed class Rig
    {
        private InMemoryOccurrenceExceptionRepository? _exceptions;

        public Rig(DateOnly? today = null) => Clock = new FakeClock(today ?? Today);

        public FakeClock Clock { get; }

        public InMemoryTaskRepository Store { get; } = new();

        public InMemoryCalendarBlockRepository BlockStore { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public InMemoryProjectRepository ProjectStore { get; } = new();

        public DateOnly VisibleDate { get; set; } = Today;

        public List<TaskId> Opened { get; } = [];

        /// <summary>Each drop the Horizon handed the shell: the task, the date it showed, the target week.</summary>
        public List<(TaskId TaskId, DateOnly Shown, DateOnly Week)> Moves { get; } = [];

        /// <summary>What the shell's move answers.</summary>
        public bool MoveResult { get; set; } = true;

        /// <summary>The rig's one exception store, read by every coverage it builds.</summary>
        public InMemoryOccurrenceExceptionRepository Exceptions => _exceptions ??= new(BlockStore);

        public CoverageService Coverage => new(BlockStore, Completions, Exceptions, Clock);

        public TaskItem AddTask(
            string title, DateOnly? deadline, int? minutes = null, ProjectId? projectId = null)
        {
            var task = TaskItem.Create(
                title, Clock.Now,
                estimatedDuration: minutes is { } m ? TimeSpan.FromMinutes(m) : null,
                deadline: deadline,
                projectId: projectId);
            Store.Add(task);
            return task;
        }

        public HorizonViewModel Create(
            ITaskRepository? tasks = null, ICalendarBlockRepository? blocks = null, IProjectRepository? projects = null)
            => new(
                tasks ?? Store,
                projects ?? ProjectStore,
                new CoverageService(blocks ?? BlockStore, Completions, Exceptions, Clock),
                Clock,
                () => VisibleDate,
                Opened.Add,
                (taskId, shown, week) =>
                {
                    Moves.Add((taskId, shown, week));
                    return MoveResult;
                },
                movesAllowed: () => true);
    }

    private static List<string> Titles(HorizonWeekViewModel week) => [.. week.Deadlines.Select(d => d.Title)];

    private static HorizonDeadlineViewModel Single(HorizonViewModel horizon, TaskItem task)
        => Assert.Single(horizon.Weeks.SelectMany(week => week.Deadlines), d => d.TaskId == task.Id);

    // ---- The eight weeks ----

    [Fact]
    public void TheWeeks_AreEightMondayStartWeeks_FromTheWeekHoldingTheVisibleDate()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig { VisibleDate = new DateOnly(2026, 11, 15) }; // a Sunday: still Monday the 9th's week

        var horizon = rig.Create();

        Assert.Equal(
            Enumerable.Range(0, 8).Select(i => Monday.AddDays(i * 7)),
            horizon.Weeks.Select(week => week.Monday));
        Assert.All(horizon.Weeks, week => Assert.Equal(week.Monday.AddDays(6), week.Sunday));
    }

    [Fact]
    public void TheLabels_WriteTheIsoWeekAndTheRange_InsideAMonth_AcrossMonths_AndIntoTheNextYear()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();

        var horizon = rig.Create();

        Assert.Equal(
            [
                "WK 46 · Nov 9–15",
                "WK 47 · Nov 16–22",
                "WK 48 · Nov 23–29",
                "WK 49 · Nov 30–Dec 6",
                "WK 50 · Dec 7–13",
                "WK 51 · Dec 14–20",
                "WK 52 · Dec 21–27",
                "WK 53 · Dec 28–Jan 3",
            ],
            horizon.Weeks.Select(week => week.LabelText));
        Assert.Equal([46, 47, 48, 49, 50, 51, 52, 53], horizon.Weeks.Select(week => week.IsoWeek));
    }

    [Fact]
    public void TheWeekOf29December2025_IsWeek1_AndItsRangeCrossesTheYear()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig { VisibleDate = new DateOnly(2025, 12, 31) };

        var horizon = rig.Create();

        Assert.Equal(new DateOnly(2025, 12, 29), horizon.Weeks[0].Monday);
        Assert.Equal(1, horizon.Weeks[0].IsoWeek);
        Assert.Equal("WK 1 · Dec 29–Jan 4", horizon.Weeks[0].LabelText);
        Assert.Equal(1, horizon.IsoWeek);
    }

    [Fact]
    public void IsCurrentWeek_MarksOnlyTheWeekThatHoldsToday()
    {
        var rig = new Rig { VisibleDate = Today };
        var horizon = rig.Create();

        Assert.Equal([true, false, false, false, false, false, false, false], horizon.Weeks.Select(w => w.IsCurrentWeek));

        rig.VisibleDate = Today.AddDays(-7); // the week before: today's week is the second
        horizon.Reload();

        Assert.Equal([false, true, false, false, false, false, false, false], horizon.Weeks.Select(w => w.IsCurrentWeek));

        rig.VisibleDate = Today.AddDays(7); // the week after: today's week is not in the eight
        horizon.Reload();

        Assert.DoesNotContain(horizon.Weeks, week => week.IsCurrentWeek);
    }

    // ---- Which deadlines, in which week ----

    [Fact]
    public void Deadlines_LandInTheirMondayStartWeek_AndOnlyTheEightWeeksOfOpenTasksCount()
    {
        var rig = new Rig();
        rig.AddTask("Week one Monday", new DateOnly(2026, 11, 9)); // week 1's Monday, the inclusive lower bound: in
        rig.AddTask("Past Tuesday", new DateOnly(2026, 11, 10)); // earlier in week 1, already past: in
        rig.AddTask("Week two Monday", new DateOnly(2026, 11, 16));
        rig.AddTask("Week two Sunday", new DateOnly(2026, 11, 22));
        rig.AddTask("Last Sunday", new DateOnly(2027, 1, 3)); // week 8's Sunday: in
        rig.AddTask("Monday after", new DateOnly(2027, 1, 4)); // out
        rig.AddTask("Sunday before", new DateOnly(2026, 11, 8)); // before week 1: out
        rig.AddTask("No deadline", null);
        var done = rig.AddTask("Completed", new DateOnly(2026, 11, 13));
        done.Complete(rig.Clock.Now);
        rig.Store.Update(done);

        var horizon = rig.Create();

        Assert.Equal(["Week one Monday", "Past Tuesday"], Titles(horizon.Weeks[0]));
        Assert.Equal(["Week two Monday", "Week two Sunday"], Titles(horizon.Weeks[1]));
        Assert.All(horizon.Weeks.Skip(2).Take(5), week => Assert.Empty(week.Deadlines));
        Assert.Equal(["Last Sunday"], Titles(horizon.Weeks[7]));
        Assert.Equal(5, horizon.DeadlineCount);
        Assert.Equal(
            [true, true, false, false, false, false, false, true],
            horizon.Weeks.Select(week => week.HasDeadlines));
    }

    [Fact]
    public void InsideAWeek_DeadlinesRunByDate_ThenByTitleOrdinallyIgnoringCase_ThenByTaskId()
    {
        var rig = new Rig();
        var friday = new DateOnly(2026, 11, 20);
        rig.AddTask("Zebra", friday);
        rig.AddTask("Éclair", friday); // ordinal: É sorts after Z

        // Equal ignoring case: the task id decides. They go into the store highest id first,
        // so the store's order never agrees with the order the tie-break gives.
        TaskItem[] tied =
        [
            TaskItem.Create("Alpha", rig.Clock.Now, deadline: friday),
            TaskItem.Create("alpha", rig.Clock.Now, deadline: friday),
        ];
        foreach (var task in tied.OrderByDescending(t => t.Id.Value))
        {
            rig.Store.Add(task);
        }

        rig.AddTask("Wednesday", new DateOnly(2026, 11, 18));

        var horizon = rig.Create();

        Assert.Equal(
            ["Wednesday", .. tied.OrderBy(task => task.Id.Value).Select(task => task.Title), "Zebra", "Éclair"],
            Titles(horizon.Weeks[1]));
    }

    [Fact]
    public void WeekdayIndex_IsZeroForMonday_AndSixForSunday()
    {
        var rig = new Rig();
        var monday = rig.AddTask("Monday", new DateOnly(2026, 11, 16));
        var friday = rig.AddTask("Friday", new DateOnly(2026, 11, 20));
        var sunday = rig.AddTask("Sunday", new DateOnly(2026, 11, 22));

        var horizon = rig.Create();

        Assert.Equal(0, Single(horizon, monday).WeekdayIndex);
        Assert.Equal(4, Single(horizon, friday).WeekdayIndex);
        Assert.Equal(6, Single(horizon, sunday).WeekdayIndex);
    }

    // ---- What each deadline carries ----

    [Fact]
    public void EachDeadline_CarriesTheCoverageTheServiceGivesItsTask()
    {
        var rig = new Rig();
        var task = rig.AddTask("Draft §2.1", new DateOnly(2026, 11, 20), minutes: 300);
        rig.BlockStore.Add(CalendarBlock.CreateTaskSession(
            task.Id, new DateOnly(2026, 11, 17), new TimeOnly(16, 0), new TimeOnly(18, 0), rig.Clock.Now));

        var deadline = Single(rig.Create(), task);

        var expected = rig.Coverage.For(task);
        Assert.NotNull(expected);
        Assert.Equal(expected, deadline.Coverage.Coverage);
        Assert.True(deadline.Coverage.ShowCoverageRule);
        Assert.True(deadline.Coverage.ShowCoverageShortfall);
        Assert.Equal(0.4, deadline.Coverage.CoverageFraction, 3);
    }

    [Fact]
    public void AnOverdueDeadlineEarlierInWeekOne_IsListed_ButShowsNoRule()
    {
        var rig = new Rig();
        var task = rig.AddTask("Lab report", new DateOnly(2026, 11, 10), minutes: 60);

        var deadline = Single(rig.Create(), task);

        Assert.NotNull(deadline.Coverage.Coverage);
        Assert.False(deadline.Coverage.ShowCoverageRule);
        Assert.False(deadline.Coverage.ShowCoverageLabel);
    }

    [Fact]
    public void ProjectName_IsTheProjectsName_OrNull_WithoutAProjectOrWhenTheProjectIsGone()
    {
        var rig = new Rig();
        var thesis = Project.Create("Thesis", "#5B8DEF", rig.Clock.Now);
        rig.ProjectStore.Add(thesis);
        var gone = Project.Create("Gone", "#C2803F", rig.Clock.Now); // never stored
        var filed = rig.AddTask("Draft §2.1", new DateOnly(2026, 11, 13), projectId: thesis.Id);
        var loose = rig.AddTask("Email Ms. Rivera", new DateOnly(2026, 11, 13));
        var orphan = rig.AddTask("Old idea", new DateOnly(2026, 11, 13), projectId: gone.Id);

        var horizon = rig.Create();

        Assert.Equal("Thesis", Single(horizon, filed).ProjectName);
        Assert.True(Single(horizon, filed).HasProject);
        Assert.Null(Single(horizon, loose).ProjectName);
        Assert.False(Single(horizon, loose).HasProject);
        Assert.Null(Single(horizon, orphan).ProjectName);
        Assert.False(Single(horizon, orphan).HasProject);
    }

    [Fact]
    public void AccessibleName_ReadsTitleProjectAndDue_AndDropsTheProjectWhenThereIsNone()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();
        var thesis = Project.Create("Thesis", "#5B8DEF", rig.Clock.Now);
        rig.ProjectStore.Add(thesis);
        var filed = rig.AddTask("Draft §2.1", new DateOnly(2026, 11, 13), projectId: thesis.Id);
        var loose = rig.AddTask("Email Ms. Rivera", new DateOnly(2026, 11, 13));

        var horizon = rig.Create();

        Assert.Equal("Draft §2.1, Thesis, due Fri, Nov 13", Single(horizon, filed).AccessibleName);
        Assert.Equal("Email Ms. Rivera, due Fri, Nov 13", Single(horizon, loose).AccessibleName);
        Assert.Equal(new DateOnly(2026, 11, 13), Single(horizon, filed).Deadline);
    }

    [Fact]
    public void OpenCommand_HandsTheTaskIdToTheCallback()
    {
        var rig = new Rig();
        var task = rig.AddTask("Draft §2.1", new DateOnly(2026, 11, 13));
        var horizon = rig.Create();

        Single(horizon, task).OpenCommand.Execute(null);

        Assert.Equal([task.Id], rig.Opened);
    }

    // ---- Moving a deadline (G3) ----

    [Fact]
    public void FindDeadline_FindsAShownDeadlineByItsTask_AndNothingForATaskItDoesNotShow()
    {
        var rig = new Rig();
        var shown = rig.AddTask("Draft §2.1", new DateOnly(2026, 11, 13));
        var undated = rig.AddTask("Someday", null);
        var horizon = rig.Create();

        Assert.Same(Single(horizon, shown), horizon.FindDeadline(shown.Id));
        Assert.Null(horizon.FindDeadline(undated.Id));
        Assert.Null(horizon.FindDeadline(TaskId.New()));
    }

    [Fact]
    public void CanMove_RefusesTheDeadlinesOwnWeek_AndADayBeforeToday_AndAllowsEveryOtherWeek()
    {
        var rig = new Rig(); // today is Thursday 12 November, in week 1
        var friday = rig.AddTask("Friday", new DateOnly(2026, 11, 13));
        var monday = rig.AddTask("Monday", new DateOnly(2026, 11, 23)); // week 3
        var thursday = rig.AddTask("Thursday", new DateOnly(2026, 11, 26)); // week 3
        var horizon = rig.Create();

        // Friday's own week is refused; every later week takes it.
        Assert.Equal(
            [false, true, true, true, true, true, true, true],
            horizon.Weeks.Select(week => horizon.CanMove(Single(horizon, friday), week)));

        // Week 1's Monday is before today; week 3 is its own week.
        Assert.Equal(
            [false, true, false, true, true, true, true, true],
            horizon.Weeks.Select(week => horizon.CanMove(Single(horizon, monday), week)));

        // Week 1's Thursday is today itself, which is not before today.
        Assert.Equal(
            [true, true, false, true, true, true, true, true],
            horizon.Weeks.Select(week => horizon.CanMove(Single(horizon, thursday), week)));
    }

    [Fact]
    public void Move_HandsTheShellTheTask_TheDateTheHorizonShows_AndTheTargetWeek_AndAnswersWithTheShell()
    {
        var rig = new Rig();
        var task = rig.AddTask("Draft §2.1", new DateOnly(2026, 11, 13));
        var horizon = rig.Create();

        Assert.True(horizon.Move(Single(horizon, task), horizon.Weeks[2]));
        rig.MoveResult = false;
        Assert.False(horizon.Move(Single(horizon, task), horizon.Weeks[3]));

        Assert.Equal(
            [
                (task.Id, new DateOnly(2026, 11, 13), new DateOnly(2026, 11, 23)),
                (task.Id, new DateOnly(2026, 11, 13), new DateOnly(2026, 11, 30)),
            ],
            rig.Moves);
    }

    // ---- The empty horizon and the count ----

    [Fact]
    public void WithNoDeadlinesInTheEightWeeks_TheHorizonIsEmpty_AndSaysSo()
    {
        var rig = new Rig();
        rig.AddTask("Too late", new DateOnly(2027, 1, 4));
        rig.AddTask("No deadline", null);

        var horizon = rig.Create();

        Assert.True(horizon.IsEmpty);
        Assert.Equal(0, horizon.DeadlineCount);
        Assert.Equal("No deadlines in the next eight weeks.", horizon.EmptyText);
        Assert.Equal(8, horizon.Weeks.Count);
        Assert.All(horizon.Weeks, week => Assert.False(week.HasDeadlines));
    }

    [Fact]
    public void DeadlineCount_IsTheTotalAcrossTheEightWeeks()
    {
        var rig = new Rig();
        rig.AddTask("One", new DateOnly(2026, 11, 13));
        rig.AddTask("Two", new DateOnly(2026, 11, 13));
        rig.AddTask("Three", new DateOnly(2026, 12, 30));
        rig.AddTask("Outside", new DateOnly(2027, 2, 1));

        var horizon = rig.Create();

        Assert.False(horizon.IsEmpty);
        Assert.Equal(3, horizon.DeadlineCount);
        Assert.Equal(46, horizon.IsoWeek);
    }

    [Fact]
    public void AReload_PicksUpWhatChanged_AndRaisesTheCountAndTheWeeks()
    {
        var rig = new Rig();
        var horizon = rig.Create();
        var raised = new List<string?>();
        horizon.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        rig.AddTask("New", new DateOnly(2026, 11, 20));

        horizon.Reload();

        Assert.Equal(1, horizon.DeadlineCount);
        Assert.Contains(nameof(HorizonViewModel.DeadlineCount), raised);
        Assert.Contains(nameof(HorizonViewModel.IsEmpty), raised);
        Assert.Contains(nameof(HorizonViewModel.Weeks), raised);
        Assert.Contains(nameof(HorizonViewModel.IsoWeek), raised);
    }

    // ---- One read per reload ----

    [Fact]
    public void EachReload_ReadsOpenTasksOnce_RunsOneCoveragePass_AndReadsProjectsOnce()
    {
        var rig = new Rig();
        var thesis = Project.Create("Thesis", "#5B8DEF", rig.Clock.Now);
        rig.ProjectStore.Add(thesis);
        TaskItem[] due =
        [
            rig.AddTask("One", new DateOnly(2026, 11, 13), minutes: 60, projectId: thesis.Id),
            rig.AddTask("Two", new DateOnly(2026, 11, 13), minutes: 60, projectId: thesis.Id),
            rig.AddTask("Three", new DateOnly(2026, 12, 2), minutes: 90),
        ];
        var tasks = new CountingTasks(rig.Store);
        var blocks = new CountingBlocks(rig.BlockStore);
        var projects = new CountingProjects(rig.ProjectStore);
        var horizon = rig.Create(tasks, blocks, projects);
        tasks.ResetCounts();
        blocks.ForTaskReads.Clear();
        var projectReadsBefore = projects.Reads;

        horizon.Reload();

        Assert.Equal(1, tasks.OpenReads);
        Assert.Equal(0, tasks.OtherReads);
        Assert.Equal(1, projects.Reads - projectReadsBefore);

        // One coverage pass: every listed task's blocks are read, and none twice.
        Assert.Equal(blocks.ForTaskReads.Count, blocks.ForTaskReads.Distinct().Count());
        Assert.Subset(blocks.ForTaskReads.ToHashSet(), due.Select(task => task.Id).ToHashSet());
        Assert.Equal(3, horizon.DeadlineCount);
    }

    // ---- A failed read ----

    /// <summary>
    /// Not caught here: the shell's reloads catch and log it, and say nothing (see
    /// <c>ShellHorizonTests</c>). Nothing half-read is published, so the weeks, their labels
    /// and the count still describe one range together.
    /// </summary>
    [Fact]
    public void AFailedRead_ReachesTheCaller_AndLeavesTheLastWeeksAndCountAsTheyWere()
    {
        var rig = new Rig();
        rig.AddTask("This week", new DateOnly(2026, 11, 13));
        var tasks = new CountingTasks(rig.Store);
        var horizon = rig.Create(tasks);
        var weeks = horizon.Weeks;

        rig.VisibleDate = Today.AddDays(7);
        tasks.FailNextOpenRead = new IOException("The tasks table could not be read.");

        Assert.Throws<IOException>(horizon.Reload);
        Assert.Same(weeks, horizon.Weeks);
        Assert.Equal(Monday, horizon.Weeks[0].Monday);
        Assert.Equal(46, horizon.IsoWeek);
        Assert.Equal(1, horizon.DeadlineCount);

        horizon.Reload(); // the store answers again

        Assert.Equal(Monday.AddDays(7), horizon.Weeks[0].Monday);
        Assert.Equal(0, horizon.DeadlineCount);
    }
}
