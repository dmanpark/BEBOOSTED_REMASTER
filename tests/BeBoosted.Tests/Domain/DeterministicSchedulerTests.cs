using System.Collections;
using System.Globalization;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Tests.Domain;

public sealed class DeterministicSchedulerTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 11, 14, 10, 0, TimeSpan.FromHours(-7));
    private static readonly DateOnly Today = new(2026, 8, 11);
    private static readonly TimeOnly NowTime = new(14, 10);

    private static TaskItem Task(string title, int minutes, DateOnly? deadline = null, SchedulingConstraints? constraints = null)
        => TaskItem.Create(title, Now, estimatedDuration: TimeSpan.FromMinutes(minutes), deadline: deadline, constraints: constraints);

    private static TaskItem ProjectTask(string title, int minutes, ProjectId? projectId)
        => TaskItem.Create(
            title, Now, estimatedDuration: TimeSpan.FromMinutes(minutes), projectId: projectId);

    private static SchedulerResult Plan(
        IReadOnlyList<TaskItem> tasks,
        IReadOnlyList<BlockOccurrence>? existing = null,
        IReadOnlyDictionary<TaskId, PriorityRank>? ranks = null,
        DateOnly? start = null,
        DateOnly? end = null,
        IReadOnlyDictionary<ProjectId?, double>? calibration = null,
        Func<TaskId, string?>? projectNameFor = null)
        => DeterministicScheduler.Plan(
            tasks,
            existing ?? [],
            ranks ?? new Dictionary<TaskId, PriorityRank>(),
            start ?? Today,
            end ?? Today.AddDays(5),
            Today,
            NowTime,
            calibration,
            projectNameFor);

    private static BlockOccurrence Fixed(DateOnly date, int fromHour, int fromMin, int toHour, int toMin)
    {
        var block = CalendarBlock.CreateTaskSession(
            TaskId.New(), date, new TimeOnly(fromHour, fromMin), new TimeOnly(toHour, toMin), Now);
        return new BlockOccurrence(block, date);
    }

    [Theory]
    [InlineData(30, new[] { 30 })]
    [InlineData(90, new[] { 90 })]
    [InlineData(180, new[] { 90, 90 })]
    [InlineData(200, new[] { 90, 90, 20 })]
    [InlineData(100, new[] { 100 })] // 10-minute remainder folds into the last session
    public void SplitIntoSessions_CapsAt90AndFoldsTinyRemainders(int total, int[] expected)
        => Assert.Equal(
            expected.Select(m => TimeSpan.FromMinutes(m)),
            DeterministicScheduler.SplitIntoSessions(TimeSpan.FromMinutes(total)));

    [Fact]
    public void Plan_NeverStartsBeforeNowOnToday_AndSnapsToQuarterHours()
    {
        var result = Plan([Task("First", 60)]);

        var block = result.Blocks.Single();
        Assert.Equal(Today, block.Date);
        Assert.Equal(new TimeOnly(14, 15), block.StartTime); // now 14:10 snapped up
    }

    [Fact]
    public void Plan_SkipsBusyTime_FirstFit()
    {
        var busy = new[]
        {
            Fixed(Today, 14, 15, 16, 0),
            Fixed(Today, 16, 30, 17, 0),
        };

        var result = Plan([Task("Work", 60)], busy);

        var block = result.Blocks.Single();
        // 14:15–16:00 busy; 16:00–16:30 gap is too short for 60 min; next fit is 17:00.
        Assert.Equal(new TimeOnly(17, 0), block.StartTime);
    }

    [Fact]
    public void Plan_SchedulesHigherRankedTasksFirst()
    {
        var high = Task("High", 60);
        var low = Task("Low", 60);
        var ranks = new Dictionary<TaskId, PriorityRank>
        {
            [low.Id] = new(low.Id, 2, PlanningTier.AdvanceNext),
            [high.Id] = new(high.Id, 1, PlanningTier.ProtectNow),
        };

        var result = Plan([low, high], ranks: ranks);

        Assert.Equal("High", TitleOf(result, 0, [low, high]));
        Assert.True(result.Blocks[0].StartTime < result.Blocks[1].StartTime);
        Assert.Contains("Rank #1", result.Blocks[0].Why.Priority);
        Assert.Contains("above Low", result.Blocks[0].Why.Priority);
    }

    [Fact]
    public void Plan_SplitsLongTasksIntoLabeledSessions_WithoutOverlap()
    {
        var result = Plan([Task("Big project", 180)]);

        Assert.Equal(2, result.Blocks.Count);
        Assert.Equal("Session 1 of 2", result.Blocks[0].SessionLabel);
        Assert.Equal("Session 2 of 2", result.Blocks[1].SessionLabel);
        Assert.True(result.Blocks[0].EndTime <= result.Blocks[1].StartTime
            || result.Blocks[0].Date != result.Blocks[1].Date);
    }

    [Fact]
    public void Plan_RespectsDeadlines_AndReportsUnplacedWithReason()
    {
        // Fill today completely after "now"; deadline is today, so nothing fits.
        var busy = new[] { Fixed(Today, 8, 0, 21, 0) };
        var result = Plan([Task("Urgent", 60, deadline: Today)], busy);

        Assert.Empty(result.Blocks);
        var unplaced = Assert.Single(result.Unplaced);
        Assert.Equal("Urgent", unplaced.Title);
        Assert.Contains("no open slot before", unplaced.Reason);
        Assert.Contains("1\u00A0h", unplaced.Reason);
    }

    [Theory]
    [InlineData(30, "30\u00A0min")]
    [InlineData(60, "1\u00A0h")]
    [InlineData(90, "1\u00A0h\u00A030")]
    [InlineData(150, "2\u00A0h\u00A030")]
    public void Plan_UnplacedReason_WritesItsDurationWithTheSharedFormatter(int minutes, string duration)
    {
        var busy = new[] { Fixed(Today, 8, 0, 21, 0) };

        var result = Plan([Task("Urgent", minutes, deadline: Today)], busy);

        var day = Today.ToString("ddd", CultureInfo.CurrentCulture);
        Assert.Equal($"no open slot before {day} fits {duration}", Assert.Single(result.Unplaced).Reason);
    }

    [Fact]
    public void Plan_UnplacedReasonWithNoDeadline_WritesItsDurationWithTheSharedFormatter()
    {
        var busy = new[] { Fixed(Today, 8, 0, 21, 0) };

        var result = Plan([Task("Essay draft", 90)], busy, end: Today);

        Assert.Equal("no open slot fits 1\u00A0h\u00A030", Assert.Single(result.Unplaced).Reason);
    }

    [Fact]
    public void Plan_RespectsTimeOfDayConstraints()
    {
        var constrained = Task(
            "Evening only", 60,
            constraints: new SchedulingConstraints(earliestTime: new TimeOnly(18, 0)));

        var result = Plan([constrained]);

        Assert.Equal(new TimeOnly(18, 0), result.Blocks.Single().StartTime);
    }

    [Fact]
    public void Plan_OverflowsToTheNextDayWhenTodayIsFull()
    {
        var busy = new[] { Fixed(Today, 8, 0, 21, 0) };
        var result = Plan([Task("Flexible", 60)], busy);

        var block = result.Blocks.Single();
        Assert.Equal(Today.AddDays(1), block.Date);
        Assert.Equal(new TimeOnly(8, 0), block.StartTime);
    }

    [Fact]
    public void Plan_IsDeterministic()
    {
        var tasks = new[] { Task("A", 45), Task("B", 90), Task("C", 30) };
        var busy = new[] { Fixed(Today, 15, 0, 16, 0) };

        var first = Plan(tasks, busy);
        var second = Plan(tasks, busy);

        Assert.Equal(
            first.Blocks.Select(b => (b.TaskId, b.Date, b.StartTime, b.EndTime)),
            second.Blocks.Select(b => (b.TaskId, b.Date, b.StartTime, b.EndTime)));
    }

    [Fact]
    public void Plan_PlainWhyLine_WritesASingleSessionWithTheSharedFormatter()
    {
        var result = Plan([Task("Essay draft", 90)]);

        Assert.Equal("1\u00A0h\u00A030", Assert.Single(result.Blocks).Why.Duration);
    }

    [Fact]
    public void Plan_PlainWhyLine_WritesTheMultiSessionTotalWithTheSharedFormatter()
    {
        // 120 minutes splits into 90 + 30.
        var result = Plan([Task("Big project", 120)]);

        Assert.Equal(2, result.Blocks.Count);
        Assert.All(result.Blocks, block => Assert.Equal("2 sessions · 2\u00A0h total", block.Why.Duration));
    }

    [Fact]
    public void Plan_UsesProjectCalibrationAndExplainsTheAdjustedDuration()
    {
        var projectId = ProjectId.New();
        var task = ProjectTask("Research notes", 90, projectId);
        var calibration = new CalibrationLookup((projectId, 1.3));

        var result = Plan(
            [task], calibration: calibration,
            projectNameFor: id => id == task.Id ? "Schoolwork" : null);

        Assert.Equal(120, result.Blocks.Sum(block => (int)block.Duration.TotalMinutes));
        Assert.All(result.Blocks, block => Assert.Equal(
            "Planned 2\u00A0h for a 1\u00A0h\u00A030 estimate · your Schoolwork sessions run about 1.3× estimate",
            block.Why.Duration));
    }

    [Fact]
    public void Plan_LeavesDurationsBelowTheCalibrationThresholdUnchanged()
    {
        var projectId = ProjectId.New();
        var task = ProjectTask("Research notes", 90, projectId);

        var result = Plan([task], calibration: new CalibrationLookup((projectId, 1.1)));

        Assert.Equal(90, result.Blocks.Sum(block => (int)block.Duration.TotalMinutes));
        Assert.Equal("1\u00A0h\u00A030", Assert.Single(result.Blocks).Why.Duration);
    }

    [Fact]
    public void Plan_LeavesTheEstimateAtExactlyTheCalibrationThreshold()
    {
        var projectId = ProjectId.New();
        var task = ProjectTask("Research notes", 90, projectId);

        var result = Plan([task], calibration: new CalibrationLookup((projectId, 1.15)));

        Assert.Equal(90, result.Blocks.Sum(block => (int)block.Duration.TotalMinutes));
        Assert.Equal("1\u00A0h\u00A030", Assert.Single(result.Blocks).Why.Duration);
    }

    [Fact]
    public void Plan_NeverShortensAnEstimate_EvenForARatioBelowOne()
    {
        var projectId = ProjectId.New();
        var task = ProjectTask("Research notes", 90, projectId);

        var result = Plan(
            [task], calibration: new CalibrationLookup((projectId, 0.5)),
            projectNameFor: id => id == task.Id ? "Schoolwork" : null);

        Assert.Equal(90, result.Blocks.Sum(block => (int)block.Duration.TotalMinutes));
        Assert.Equal("1\u00A0h\u00A030", Assert.Single(result.Blocks).Why.Duration);
    }

    [Fact]
    public void Plan_LengthensJustAboveTheCalibrationThreshold()
    {
        // 90 min × 1.16 = 104.4, which rounds to 105 on the 15-minute grid.
        var projectId = ProjectId.New();
        var task = ProjectTask("Research notes", 90, projectId);

        var result = Plan(
            [task], calibration: new CalibrationLookup((projectId, 1.16)),
            projectNameFor: id => id == task.Id ? "Schoolwork" : null);

        Assert.Equal(105, result.Blocks.Sum(block => (int)block.Duration.TotalMinutes));
        Assert.All(result.Blocks, block => Assert.Equal(
            "Planned 1\u00A0h\u00A045 for a 1\u00A0h\u00A030 estimate · your Schoolwork sessions run about 1.2× estimate",
            block.Why.Duration));
    }

    [Fact]
    public void Plan_WhenRoundingAbsorbsTheCalibration_GivesThePlainWhyLine()
    {
        // 45 min × 1.16 = 52.2, which rounds to 45 on the 15-minute grid: nothing changed.
        var projectId = ProjectId.New();
        var task = ProjectTask("Research notes", 45, projectId);

        var result = Plan(
            [task], calibration: new CalibrationLookup((projectId, 1.16)),
            projectNameFor: id => id == task.Id ? "Schoolwork" : null);

        var block = Assert.Single(result.Blocks);
        Assert.Equal(45, (int)block.Duration.TotalMinutes);
        Assert.Equal("45\u00A0min", block.Why.Duration);
    }

    [Fact]
    public void Plan_WhenRoundingWouldCutTheEstimate_PlansExactlyAsIfUncalibrated()
    {
        // 31 min × 1.16 = 35.96, which rounds down to 30 on the 15-minute grid.
        var projectId = ProjectId.New();
        var task = ProjectTask("Research notes", 31, projectId);
        var uncalibrated = Assert.Single(Plan([task]).Blocks);

        var result = Plan(
            [task], calibration: new CalibrationLookup((projectId, 1.16)),
            projectNameFor: id => id == task.Id ? "Schoolwork" : null);

        var block = Assert.Single(result.Blocks);
        Assert.Equal(uncalibrated.Duration, block.Duration);
        Assert.Equal(31, (int)block.Duration.TotalMinutes);
        Assert.Equal(uncalibrated.Why.Duration, block.Why.Duration);
        Assert.Equal("31\u00A0min", block.Why.Duration);
    }

    [Fact]
    public void Plan_StillLengthensWhenRoundingLandsAboveTheEstimate()
    {
        // 40 min × 1.2 = 48, which rounds to 45: still longer than the estimate.
        var projectId = ProjectId.New();
        var task = ProjectTask("Research notes", 40, projectId);

        var result = Plan(
            [task], calibration: new CalibrationLookup((projectId, 1.2)),
            projectNameFor: id => id == task.Id ? "Schoolwork" : null);

        var block = Assert.Single(result.Blocks);
        Assert.Equal(45, (int)block.Duration.TotalMinutes);
        Assert.Equal(
            "Planned 45\u00A0min for a 40\u00A0min estimate · your Schoolwork sessions run about 1.2× estimate",
            block.Why.Duration);
    }

    [Fact]
    public void Plan_CapsCalibrationAtThreeTimesTheEstimate()
    {
        var projectId = ProjectId.New();
        var task = ProjectTask("Research notes", 90, projectId);

        var result = Plan([task], calibration: new CalibrationLookup((projectId, 4.0)));

        Assert.Equal(270, result.Blocks.Sum(block => (int)block.Duration.TotalMinutes));
    }

    [Fact]
    public void Plan_UsesTheNullBucketOnlyForTasksWithoutAProject()
    {
        var projectTask = ProjectTask("Project task", 90, ProjectId.New());
        var unassigned = ProjectTask("Unassigned task", 90, null);
        var calibration = new CalibrationLookup(((ProjectId?)null, 1.3));

        var result = Plan([projectTask, unassigned], calibration: calibration);

        Assert.Equal(
            90,
            result.Blocks.Where(block => block.TaskId == projectTask.Id)
                .Sum(block => (int)block.Duration.TotalMinutes));
        var unassignedBlocks = result.Blocks.Where(block => block.TaskId == unassigned.Id).ToList();
        Assert.Equal(120, unassignedBlocks.Sum(block => (int)block.Duration.TotalMinutes));
        Assert.All(unassignedBlocks, block => Assert.Equal(
            "Planned 2\u00A0h for a 1\u00A0h\u00A030 estimate · your sessions run about 1.3× estimate",
            block.Why.Duration));
    }

    [Fact]
    public void Plan_RemainsDeterministicWithCalibration()
    {
        var projectId = ProjectId.New();
        var tasks = new[]
        {
            ProjectTask("A", 45, projectId),
            ProjectTask("B", 90, projectId),
        };
        var calibration = new CalibrationLookup((projectId, 1.3));

        var first = Plan(tasks, calibration: calibration);
        var second = Plan(tasks, calibration: calibration);

        Assert.Equal(
            first.Blocks.Select(block => (block.TaskId, block.Date, block.StartTime, block.EndTime)),
            second.Blocks.Select(block => (block.TaskId, block.Date, block.StartTime, block.EndTime)));
    }

    [Fact]
    public void Plan_ProposalsNeverOverlapEachOther()
    {
        var tasks = Enumerable.Range(0, 6).Select(i => Task($"T{i}", 90)).ToList();
        var result = Plan(tasks);

        var byDay = result.Blocks.GroupBy(b => b.Date);
        foreach (var day in byDay)
        {
            var ordered = day.OrderBy(b => b.StartTime).ToList();
            for (var i = 1; i < ordered.Count; i++)
            {
                Assert.True(ordered[i].StartTime >= ordered[i - 1].EndTime);
            }
        }
    }

    private static string TitleOf(SchedulerResult result, int index, IReadOnlyList<TaskItem> tasks)
        => tasks.First(t => t.Id == result.Blocks[index].TaskId).Title;

    private static readonly DateOnly Friday = Today.AddDays(3);

    private static Coverage Short(int shortfallMinutes, DateOnly deadline)
        => new(PendingMinutes: 0, RemainingMinutes: shortfallMinutes, Deadline: deadline);

    private static List<string> PlannedOrder(SchedulerResult result, IReadOnlyList<TaskItem> tasks)
        => result.Blocks
            .Select(block => tasks.First(task => task.Id == block.TaskId).Title)
            .ToList();

    private static SchedulerResult PlanOneAtATime(
        IReadOnlyList<TaskItem> tasks,
        IReadOnlyDictionary<TaskId, PriorityRank>? ranks = null,
        IReadOnlyDictionary<TaskId, Coverage>? coverage = null)
        => DeterministicScheduler.Plan(
            tasks, [], ranks ?? new Dictionary<TaskId, PriorityRank>(),
            Today, Today.AddDays(5), Today, NowTime,
            coverage: coverage);

    [Fact]
    public void Plan_OrdersUnrankedTasksWithEqualDeadlinesByLargerShortfallFirst()
    {
        var small = Task("Small shortfall", 60, Friday);
        var large = Task("Large shortfall", 60, Friday);
        var coverage = new Dictionary<TaskId, Coverage>
        {
            [small.Id] = Short(30, Friday),
            [large.Id] = Short(240, Friday),
        };

        var result = PlanOneAtATime([small, large], coverage: coverage);

        Assert.Equal(["Large shortfall", "Small shortfall"], PlannedOrder(result, [small, large]));
    }

    [Fact]
    public void Plan_KeepsARankedTaskAheadOfAnUnrankedTaskWithALargerShortfall()
    {
        var ranked = Task("Ranked", 60, Friday);
        var unranked = Task("Unranked", 60, Friday);
        var ranks = new Dictionary<TaskId, PriorityRank>
        {
            [ranked.Id] = new(ranked.Id, 1, PlanningTier.ProtectNow),
        };
        var coverage = new Dictionary<TaskId, Coverage>
        {
            [ranked.Id] = Short(15, Friday),
            [unranked.Id] = Short(600, Friday),
        };

        var result = PlanOneAtATime([unranked, ranked], ranks, coverage);

        Assert.Equal(["Ranked", "Unranked"], PlannedOrder(result, [ranked, unranked]));
    }

    [Fact]
    public void Plan_KeepsAnUnrankedTaskDueSoonerAheadOfOneDueLaterWithALargerShortfall()
    {
        var soon = Task("Due tomorrow", 30, Today.AddDays(1));
        var later = Task("Due in three weeks", 600, Today.AddDays(21));
        var coverage = new Dictionary<TaskId, Coverage>
        {
            [soon.Id] = Short(30, Today.AddDays(1)),
            [later.Id] = Short(600, Today.AddDays(21)),
        };

        var result = PlanOneAtATime([later, soon], coverage: coverage);

        Assert.Equal("Due tomorrow", PlannedOrder(result, [soon, later])[0]);
    }

    [Fact]
    public void Plan_DoesNotReorderTasksThatShareARankByCoverage()
    {
        var first = Task("First", 60, Friday);
        var second = Task("Second", 60, Friday);
        var ranks = new Dictionary<TaskId, PriorityRank>
        {
            [first.Id] = new(first.Id, 1, PlanningTier.ProtectNow),
            [second.Id] = new(second.Id, 1, PlanningTier.ProtectNow),
        };
        var coverage = new Dictionary<TaskId, Coverage>
        {
            [first.Id] = Short(15, Friday),
            [second.Id] = Short(900, Friday),
        };

        var without = PlannedOrder(PlanOneAtATime([first, second], ranks), [first, second]);
        var with = PlannedOrder(PlanOneAtATime([first, second], ranks, coverage), [first, second]);

        Assert.Equal(["First", "Second"], without);
        Assert.Equal(without, with);
    }

    [Fact]
    public void Plan_WithNullOrEmptyCoverageIsIdenticalToPlanningWithoutIt()
    {
        var rankedLate = Task("Ranked late", 45, Friday.AddDays(1));
        var rankedEarly = Task("Ranked early", 90, Friday);
        var unrankedSoon = Task("Unranked soon", 30, Today.AddDays(1));
        var unrankedNone = Task("Unranked none", 120);
        var unrankedLater = Task("Unranked later", 60, Friday);
        var tasks = new[] { unrankedNone, rankedLate, unrankedLater, unrankedSoon, rankedEarly };
        var ranks = new Dictionary<TaskId, PriorityRank>
        {
            [rankedLate.Id] = new(rankedLate.Id, 2, PlanningTier.AdvanceNext),
            [rankedEarly.Id] = new(rankedEarly.Id, 1, PlanningTier.ProtectNow),
        };

        var today = PlanOneAtATime(tasks, ranks);
        var withNull = PlanOneAtATime(tasks, ranks, coverage: null);
        var withEmpty = PlanOneAtATime(tasks, ranks, new Dictionary<TaskId, Coverage>());

        static IEnumerable<(TaskId, DateOnly, TimeOnly, TimeOnly)> Shape(SchedulerResult result)
            => result.Blocks.Select(block => (block.TaskId, block.Date, block.StartTime, block.EndTime));

        Assert.Equal(
            ["Ranked early", "Ranked late", "Unranked soon", "Unranked later", "Unranked none"],
            PlannedOrder(today, tasks).Distinct().ToList());
        Assert.Equal(Shape(today), Shape(withNull));
        Assert.Equal(Shape(today), Shape(withEmpty));
    }

    [Fact]
    public void Plan_TreatsAnUnrankedTaskMissingFromTheLookupAsShortfallZero()
    {
        var missing = Task("Missing", 60, Friday);
        var covered = Task("Small shortfall", 60, Friday);
        var large = Task("Large shortfall", 60, Friday);
        var coverage = new Dictionary<TaskId, Coverage>
        {
            [covered.Id] = Short(15, Friday),
            [large.Id] = Short(240, Friday),
        };

        var result = PlanOneAtATime([missing, covered, large], coverage: coverage);

        Assert.Equal(
            ["Large shortfall", "Small shortfall", "Missing"],
            PlannedOrder(result, [missing, covered, large]));
    }

    // ---- Project tier: a tie-break after rank, before deadline and coverage ----

    private static readonly ProjectId Deca = ProjectId.New();
    private static readonly ProjectId Thesis = ProjectId.New();
    private static readonly ProjectId Spanish = ProjectId.New();

    private static TaskItem InProject(string title, ProjectId? projectId, DateOnly? deadline = null)
        => TaskItem.Create(
            title, Now, estimatedDuration: TimeSpan.FromMinutes(60), deadline: deadline, projectId: projectId);

    private static string? ProjectName(ProjectId? projectId)
        => projectId == Deca ? "DECA"
            : projectId == Thesis ? "Thesis"
                : projectId == Spanish ? "Spanish"
                    : null;

    private static SchedulerResult PlanTiered(
        IReadOnlyList<TaskItem> tasks,
        IReadOnlyDictionary<ProjectId, PlanningTier>? tiers,
        IReadOnlyDictionary<TaskId, PriorityRank>? ranks = null,
        IReadOnlyDictionary<TaskId, Coverage>? coverage = null)
        => DeterministicScheduler.Plan(
            tasks, [], ranks ?? new Dictionary<TaskId, PriorityRank>(),
            Today, Today.AddDays(5), Today, NowTime,
            projectNameFor: id => ProjectName(tasks.First(task => task.Id == id).ProjectId),
            coverage: coverage,
            projectTiers: tiers);

    private static Dictionary<ProjectId, PlanningTier> Tiers(
        params (ProjectId ProjectId, PlanningTier Tier)[] tiers)
        => tiers.ToDictionary(t => t.ProjectId, t => t.Tier);

    private static string? PriorityLine(SchedulerResult result, TaskItem task)
        => result.Blocks.First(block => block.TaskId == task.Id).Why.Priority;

    [Fact]
    public void Plan_TierSplitsTasksThatShareARank()
    {
        var spanish = InProject("Spanish vocab", Spanish);
        var deca = InProject("DECA slides", Deca);
        var ranks = new Dictionary<TaskId, PriorityRank>
        {
            [spanish.Id] = new(spanish.Id, 1, PlanningTier.ProtectNow),
            [deca.Id] = new(deca.Id, 1, PlanningTier.ProtectNow),
        };
        var tiers = Tiers((Spanish, PlanningTier.CanWait), (Deca, PlanningTier.ProtectNow));

        var result = PlanTiered([spanish, deca], tiers, ranks);

        Assert.Equal(["DECA slides", "Spanish vocab"], PlannedOrder(result, [spanish, deca]));
    }

    [Fact]
    public void Plan_TierSplitsTheUnrankedSetAheadOfDeadline()
    {
        var dueTomorrow = InProject("Due tomorrow", null, Today.AddDays(1));
        var dueFriday = InProject("Thesis §2.1", Thesis, Friday);

        var result = PlanTiered([dueTomorrow, dueFriday], Tiers((Thesis, PlanningTier.AdvanceNext)));

        Assert.Equal(["Thesis §2.1", "Due tomorrow"], PlannedOrder(result, [dueTomorrow, dueFriday]));
    }

    [Fact]
    public void Plan_TierPrecedesCoverageShortfallAmongUnrankedTasks()
    {
        var large = InProject("Large shortfall", null, Friday);
        var small = InProject("DECA slides", Deca, Friday);
        var coverage = new Dictionary<TaskId, Coverage>
        {
            [large.Id] = Short(600, Friday),
            [small.Id] = Short(15, Friday),
        };

        var result = PlanTiered([large, small], Tiers((Deca, PlanningTier.CanWait)), coverage: coverage);

        Assert.Equal(["DECA slides", "Large shortfall"], PlannedOrder(result, [large, small]));
    }

    [Fact]
    public void Plan_OrdersAnUnrankedSetByTier_ProtectThenAdvanceThenCanWaitThenNone()
    {
        var none = InProject("No project", null);
        var canWait = InProject("Spanish vocab", Spanish);
        var advance = InProject("Thesis §2.1", Thesis);
        var protect = InProject("DECA slides", Deca);
        var tasks = new[] { none, canWait, advance, protect };
        var tiers = Tiers(
            (Deca, PlanningTier.ProtectNow), (Thesis, PlanningTier.AdvanceNext), (Spanish, PlanningTier.CanWait));

        var result = PlanTiered(tasks, tiers);

        Assert.Equal(
            ["DECA slides", "Thesis §2.1", "Spanish vocab", "No project"],
            PlannedOrder(result, tasks));
    }

    /// <summary>The test that matters most: a user's rank always outranks a project's tier.</summary>
    [Fact]
    public void Plan_TierNeverMovesARankedTaskBelowALowerRankedOne()
    {
        var first = InProject("Spanish vocab", Spanish);
        var second = InProject("DECA slides", Deca);
        var unranked = InProject("Thesis §2.1", Deca);
        var ranks = new Dictionary<TaskId, PriorityRank>
        {
            [first.Id] = new(first.Id, 1, PlanningTier.ProtectNow),
            [second.Id] = new(second.Id, 2, PlanningTier.AdvanceNext),
        };
        var tiers = Tiers((Spanish, PlanningTier.CanWait), (Deca, PlanningTier.ProtectNow));

        var result = PlanTiered([unranked, second, first], tiers, ranks);

        Assert.Equal(
            ["Spanish vocab", "DECA slides", "Thesis §2.1"],
            PlannedOrder(result, [unranked, second, first]));
        Assert.Equal("Rank #1 · above DECA slides", PriorityLine(result, first));
        Assert.Equal("Rank #2", PriorityLine(result, second));
    }

    [Fact]
    public void Plan_WithNullOrEmptyTiersIsIdenticalToPlanningWithoutThem()
    {
        var rankedLate = InProject("Ranked late", Spanish, Friday.AddDays(1));
        var rankedEarly = InProject("Ranked early", Deca, Friday);
        var tiedA = InProject("Tied A", Thesis, Friday);
        var tiedB = InProject("Tied B", null, Today.AddDays(1));
        var unrankedSoon = InProject("Unranked soon", Spanish, Today.AddDays(1));
        var unrankedNone = InProject("Unranked none", Deca);
        var unrankedLater = InProject("Unranked later", null, Friday);
        var tasks = new[] { unrankedNone, tiedA, rankedLate, unrankedLater, tiedB, unrankedSoon, rankedEarly };
        var ranks = new Dictionary<TaskId, PriorityRank>
        {
            [rankedEarly.Id] = new(rankedEarly.Id, 1, PlanningTier.ProtectNow),
            [tiedA.Id] = new(tiedA.Id, 2, PlanningTier.AdvanceNext),
            [tiedB.Id] = new(tiedB.Id, 2, PlanningTier.AdvanceNext),
            [rankedLate.Id] = new(rankedLate.Id, 3, PlanningTier.CanWait),
        };

        var without = Plan(tasks, ranks: ranks, projectNameFor: id => ProjectName(tasks.First(t => t.Id == id).ProjectId));
        var withNull = PlanTiered(tasks, null, ranks);
        var withEmpty = PlanTiered(tasks, new Dictionary<ProjectId, PlanningTier>(), ranks);

        static IEnumerable<(TaskId, DateOnly, TimeOnly, TimeOnly, WhyEvidence)> Shape(SchedulerResult result)
            => result.Blocks.Select(block => (block.TaskId, block.Date, block.StartTime, block.EndTime, block.Why));

        Assert.Equal(
            ["Ranked early", "Tied B", "Tied A", "Ranked late", "Unranked soon", "Unranked later", "Unranked none"],
            PlannedOrder(without, tasks));
        Assert.Equal(Shape(without), Shape(withNull));
        Assert.Equal(Shape(without), Shape(withEmpty));
    }

    [Fact]
    public void Why_NamesTheProject_WhenTheTierSplitASharedRank()
    {
        var deca = InProject("DECA slides", Deca);
        var loose = InProject("Email Ms. Rivera", null);
        var next = InProject("Read 1 paper", null);
        var ranks = new Dictionary<TaskId, PriorityRank>
        {
            [loose.Id] = new(loose.Id, 1, PlanningTier.ProtectNow),
            [deca.Id] = new(deca.Id, 1, PlanningTier.ProtectNow),
            [next.Id] = new(next.Id, 2, PlanningTier.CanWait),
        };

        var result = PlanTiered([loose, deca, next], Tiers((Deca, PlanningTier.ProtectNow)), ranks);

        Assert.Equal("DECA protected this week", PriorityLine(result, deca));
        Assert.Equal("Rank #1 · above Read 1 paper", PriorityLine(result, loose));
        Assert.Equal("Rank #2", PriorityLine(result, next));
    }

    [Fact]
    public void Why_NamesEachProject_WhenTiersSplitTheUnrankedSet()
    {
        var thesis = InProject("Thesis §2.1", Thesis);
        var deca = InProject("DECA slides", Deca);

        var result = PlanTiered(
            [thesis, deca], Tiers((Deca, PlanningTier.ProtectNow), (Thesis, PlanningTier.AdvanceNext)));

        Assert.Equal("DECA protected this week", PriorityLine(result, deca));
        Assert.Equal("Thesis advancing this week", PriorityLine(result, thesis));
    }

    [Fact]
    public void Why_KeepsTheExistingLine_ForACanWaitTaskThatWinsOverAnUntieredOne()
    {
        var loose = InProject("Email Ms. Rivera", null);
        var spanish = InProject("Spanish vocab", Spanish);

        var result = PlanTiered([loose, spanish], Tiers((Spanish, PlanningTier.CanWait)));

        Assert.Equal(["Spanish vocab", "Email Ms. Rivera"], PlannedOrder(result, [loose, spanish]));
        Assert.Null(PriorityLine(result, spanish));
        Assert.Null(PriorityLine(result, loose));
    }

    [Fact]
    public void Why_KeepsTheExistingLine_WhenTheTierDidNotDecide()
    {
        // Same rank, same tier: capture order decided, not the tier.
        var decaA = InProject("DECA slides", Deca);
        var decaB = InProject("DECA script", Deca);
        // Alone in its rank: nothing to split.
        var thesis = InProject("Thesis §2.1", Thesis);
        // Unranked, alone in the unranked set with a tier.
        var spanish = InProject("Spanish vocab", Spanish);
        var ranks = new Dictionary<TaskId, PriorityRank>
        {
            [decaA.Id] = new(decaA.Id, 1, PlanningTier.ProtectNow),
            [decaB.Id] = new(decaB.Id, 1, PlanningTier.ProtectNow),
            [thesis.Id] = new(thesis.Id, 2, PlanningTier.CanWait),
        };
        var tiers = Tiers(
            (Deca, PlanningTier.ProtectNow), (Thesis, PlanningTier.ProtectNow), (Spanish, PlanningTier.AdvanceNext));

        var result = PlanTiered([decaA, decaB, thesis, spanish], tiers, ranks);

        Assert.Equal("Rank #1 · above Thesis §2.1", PriorityLine(result, decaA));
        Assert.Equal("Rank #1 · above Thesis §2.1", PriorityLine(result, decaB));
        Assert.Equal("Rank #2", PriorityLine(result, thesis));
        Assert.Null(PriorityLine(result, spanish));
    }

    private sealed class CalibrationLookup(params (ProjectId? ProjectId, double Ratio)[] items)
        : IReadOnlyDictionary<ProjectId?, double>
    {
        public double this[ProjectId? key]
            => items.Single(item => item.ProjectId == key).Ratio;

        public IEnumerable<ProjectId?> Keys => items.Select(item => item.ProjectId);

        public IEnumerable<double> Values => items.Select(item => item.Ratio);

        public int Count => items.Length;

        public bool ContainsKey(ProjectId? key)
            => items.Any(item => item.ProjectId == key);

        public bool TryGetValue(ProjectId? key, out double value)
        {
            foreach (var item in items)
            {
                if (item.ProjectId == key)
                {
                    value = item.Ratio;
                    return true;
                }
            }

            value = default;
            return false;
        }

        public IEnumerator<KeyValuePair<ProjectId?, double>> GetEnumerator()
            => items.Select(item => new KeyValuePair<ProjectId?, double>(item.ProjectId, item.Ratio))
                .GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
