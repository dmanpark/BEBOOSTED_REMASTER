using System.Globalization;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// The coverage rule and label on Inbox and Daily rows, through the real list view models
/// over the in-memory doubles. Design date: Tuesday 11 August 2026, so Friday is the 14th.
/// </summary>
public sealed class CoverageRowTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;
    private static readonly DateOnly Friday = Today.AddDays(3);

    private sealed record Rig(
        BeBoosted.Desktop.ViewModels.ShellViewModel Shell,
        InMemoryTaskRepository Tasks,
        InMemoryCalendarBlockRepository Blocks,
        FakeClock Clock);

    private static Rig CreateRig()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        return new Rig(shell, tasks, blocks, new FakeClock(Today));
    }

    private static TaskItem AddTask(Rig rig, string title, int? minutes, DateOnly? deadline)
    {
        var task = TaskItem.Create(
            title, rig.Clock.Now,
            estimatedDuration: minutes is { } m ? TimeSpan.FromMinutes(m) : null,
            deadline: deadline);
        rig.Tasks.Add(task);
        return task;
    }

    private static CalendarBlock AddSession(
        Rig rig, TaskItem task, DateOnly date, int minutes, BlockOutcome outcome = BlockOutcome.None)
    {
        var block = CalendarBlock.CreateTaskSession(
            task.Id, date, new TimeOnly(16, 0), new TimeOnly(16, 0).AddMinutes(minutes), rig.Clock.Now);
        if (outcome != BlockOutcome.None)
        {
            block.RecordOutcome(outcome, rig.Clock.Now);
        }

        rig.Blocks.Add(block);
        return block;
    }

    private static TaskRowViewModel InboxRow(Rig rig, TaskItem task)
    {
        rig.Shell.Inbox.Reload();
        return Assert.Single(rig.Shell.Inbox.Tasks, row => row.Task.Id == task.Id);
    }

    private static DailyRowViewModel DailyRow(
        Rig rig, TaskItem task, Func<DailyListViewModel, IEnumerable<DailyRowViewModel>> section)
    {
        rig.Shell.Calendar.Reload();
        return Assert.Single(section(rig.Shell.Calendar.Daily), row => row.TaskId == task.Id);
    }

    [Fact]
    public void AnInboxRowWhoseDeadlineIsNearAndNotCovered_ShowsTheRuleTheShortfallAndTheLabel()
    {
        var rig = CreateRig();
        var task = AddTask(rig, "Draft §2.1", 300, Friday);

        var row = InboxRow(rig, task);

        Assert.True(row.ShowCoverageRule);
        Assert.True(row.ShowCoverageShortfall);
        Assert.True(row.ShowCoverageLabel);
        Assert.Equal(0, row.CoverageFraction);
        Assert.Equal("0 min of 5 h before Fri", row.CoverageText);
        Assert.Equal("0 minutes of 5 hours scheduled before Friday", row.CoverageAccessibleText);
    }

    [Fact]
    public void AnInboxRowWhoseDeadlineIsFarAndNotCovered_ShowsTheRuleButNoLabel()
    {
        var rig = CreateRig();
        var task = AddTask(rig, "Thesis chapter", 300, Today.AddDays(40));

        var row = InboxRow(rig, task);

        Assert.True(row.ShowCoverageRule);
        Assert.True(row.ShowCoverageShortfall);
        Assert.False(row.ShowCoverageLabel);
    }

    [Fact]
    public void ACoveredInboxRow_ShowsOnePlainFullRuleAndNoLabel()
    {
        var rig = CreateRig();
        var task = AddTask(rig, "Email Ms. Rivera", 60, Friday);
        AddSession(rig, task, Today.AddDays(-1), 60, BlockOutcome.Done);

        var row = InboxRow(rig, task);

        Assert.True(row.ShowCoverageRule);
        Assert.False(row.ShowCoverageShortfall);
        Assert.False(row.ShowCoverageLabel);
        Assert.Equal(1, row.CoverageFraction);
    }

    [Fact]
    public void AnInboxRowWithoutADeadlineOrWithoutAnEstimate_ShowsNeither()
    {
        var rig = CreateRig();
        var noDeadline = AddTask(rig, "No deadline", 60, null);
        var noEstimate = AddTask(rig, "No estimate", null, Friday);

        foreach (var task in new[] { noDeadline, noEstimate })
        {
            var row = InboxRow(rig, task);

            Assert.Null(row.Coverage);
            Assert.False(row.ShowCoverageRule);
            Assert.False(row.ShowCoverageLabel);
        }
    }

    [Fact]
    public void AnUnscheduledDailyRowThatIsUnderfunded_ShowsTheRuleAndTheLabel()
    {
        var rig = CreateRig();
        var task = AddTask(rig, "Lab app", 120, Friday);

        var row = DailyRow(rig, task, daily => daily.UnscheduledRows);

        Assert.True(row.ShowCoverageRule);
        Assert.True(row.ShowCoverageLabel);
        Assert.Equal("0 min of 2 h before Fri", row.CoverageText);
    }

    [Fact]
    public void APendingSessionRow_ShowsThePendingShareOfTheRemainingWork()
    {
        var rig = CreateRig();
        var task = AddTask(rig, "Draft §2.1", 300, Friday);
        AddSession(rig, task, Today, 120);

        var row = DailyRow(rig, task, daily => daily.ScheduledRows);

        Assert.Equal(DailyRowKind.Session, row.Kind);
        Assert.True(row.ShowCoverageRule);
        Assert.True(row.ShowCoverageShortfall);
        Assert.True(row.ShowCoverageLabel);
        Assert.Equal(0.4, row.CoverageFraction, 3);
        Assert.Equal("2 h of 5 h before Fri", row.CoverageText);
        Assert.Equal("2 hours of 5 hours scheduled before Friday", row.CoverageAccessibleText);
    }

    [Fact]
    public void ACoveredSessionRow_ShowsOnePlainFullRuleAndNoLabel()
    {
        var rig = CreateRig();
        var task = AddTask(rig, "Lab app", 120, Friday);
        AddSession(rig, task, Today, 120);

        var row = DailyRow(rig, task, daily => daily.ScheduledRows);

        Assert.True(row.ShowCoverageRule);
        Assert.False(row.ShowCoverageShortfall);
        Assert.False(row.ShowCoverageLabel);
    }

    [Fact]
    public void AResolvedSessionRow_ShowsNoRule()
    {
        var rig = CreateRig();
        var task = AddTask(rig, "Draft §2.1", 300, Friday);
        AddSession(rig, task, Today, 60, BlockOutcome.DidntHappen);

        var row = DailyRow(rig, task, daily => daily.CompletedRows);

        Assert.False(row.ShowCoverageRule);
        Assert.False(row.ShowCoverageLabel);
    }

    [Fact]
    public void ADoneSessionRow_ShowsNoRule()
    {
        var rig = CreateRig();
        var task = AddTask(rig, "Draft §2.1", 300, Friday);
        AddSession(rig, task, Today, 60, BlockOutcome.Done);

        var row = DailyRow(rig, task, daily => daily.CompletedRows);

        Assert.Equal(DailyRowKind.Session, row.Kind);
        Assert.False(row.ShowCoverageRule);
        Assert.False(row.ShowCoverageLabel);
    }

    [Fact]
    public void ACompletedTasksRow_ShowsNoRule()
    {
        var rig = CreateRig();
        var task = AddTask(rig, "Lab app", 120, Friday);
        task.Complete(rig.Clock.Now);
        rig.Tasks.Update(task);

        var row = DailyRow(rig, task, daily => daily.CompletedRows);

        Assert.Equal(DailyRowKind.Task, row.Kind);
        Assert.False(row.ShowCoverageRule);
        Assert.False(row.ShowCoverageLabel);
    }

    [Fact]
    public void AProposalRow_ShowsNoRule()
    {
        var rig = CreateRig();
        var task = AddTask(rig, "Draft §2.1", 60, Friday);
        rig.Shell.Calendar.CreateDraft(BeBoosted.Domain.Prioritization.PlanningPeriod.ForToday(Today));

        var row = DailyRow(rig, task, daily => daily.ScheduledRows);

        Assert.Equal(DailyRowKind.Proposal, row.Kind);
        Assert.False(row.ShowCoverageRule);
        Assert.False(row.ShowCoverageLabel);
    }

    // ---- The label's day, and overdue work ----

    /// <summary>"Fri" and "Aug 21" are culture-formatted; read them in en-US.</summary>
    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    /// <summary>Inside the label, today and tomorrow are words in a sentence, not headings.</summary>
    [Theory]
    [InlineData(0, "0 min of 45 min before today", "0 minutes of 45 minutes scheduled before today")]
    [InlineData(1, "0 min of 45 min before tomorrow", "0 minutes of 45 minutes scheduled before tomorrow")]
    public void TheLabel_WritesTodayAndTomorrowInLowerCase(int daysAhead, string text, string spoken)
    {
        var rig = CreateRig();
        var task = AddTask(rig, "Lab app", 45, Today.AddDays(daysAhead));

        var row = InboxRow(rig, task);

        Assert.True(row.ShowCoverageLabel);
        Assert.Equal(text, row.CoverageText);
        Assert.Equal(spoken, row.CoverageAccessibleText);
    }

    [Fact]
    public void TheLabel_KeepsTheWeekdayAndTheDateAsTheyWere()
    {
        using var english = new EnglishCulture();
        var rig = CreateRig();
        var friday = AddTask(rig, "Lab app", 45, Friday);
        var later = AddTask(rig, "Thesis chapter", 45, Today.AddDays(10));

        Assert.Equal("0 min of 45 min before Fri", InboxRow(rig, friday).CoverageText);
        Assert.Equal("0 min of 45 min before Aug 21", InboxRow(rig, later).CoverageText);
    }

    /// <summary>
    /// The row already says the task is overdue, and "before" a day that has passed means
    /// nothing: no rule, no label. Display only — the coverage itself is still known.
    /// </summary>
    [Fact]
    public void AnOverdueTask_ShowsNoRuleAndNoLabel()
    {
        var rig = CreateRig();
        var task = AddTask(rig, "Read 1 paper", 60, Today.AddDays(-1));

        ICoverageRow[] rows = [InboxRow(rig, task), DailyRow(rig, task, daily => daily.UnscheduledRows)];

        foreach (var row in rows)
        {
            Assert.NotNull(row.Coverage);
            Assert.False(row.ShowCoverageRule);
            Assert.False(row.ShowCoverageShortfall);
            Assert.False(row.ShowCoverageLabel);
            Assert.Equal(string.Empty, row.CoverageText);
            Assert.Equal(string.Empty, row.CoverageAccessibleText);
        }
    }

    [Fact]
    public void ATaskDueToday_IsNotOverdue_AndKeepsItsRule()
    {
        var rig = CreateRig();
        var task = AddTask(rig, "Lab app", 45, Today);

        var row = DailyRow(rig, task, daily => daily.UnscheduledRows);

        Assert.True(row.ShowCoverageRule);
        Assert.True(row.ShowCoverageShortfall);
        Assert.True(row.ShowCoverageLabel);
        Assert.Equal("0 min of 45 min before today", row.CoverageText);
    }

    [Fact]
    public void ADisplayBuiltFromNoCoverage_ShowsNothing()
    {
        var display = new CoverageDisplay(null, Today);

        Assert.Null(display.Coverage);
        Assert.False(display.ShowCoverageRule);
        Assert.False(display.ShowCoverageShortfall);
        Assert.False(display.ShowCoverageLabel);
        Assert.Equal(string.Empty, display.CoverageText);
        Assert.Equal(string.Empty, display.CoverageAccessibleText);
    }

    [Theory]
    [InlineData(45, "45 minutes")]
    [InlineData(60, "1 hour")]
    [InlineData(120, "2 hours")]
    [InlineData(90, "1 hour 30 minutes")]
    [InlineData(0, "0 minutes")]
    public void SpokenDurations_AreWrittenOut(int minutes, string expected)
        => Assert.Equal(expected, CoverageDisplay.SpokenDuration(minutes));
}
