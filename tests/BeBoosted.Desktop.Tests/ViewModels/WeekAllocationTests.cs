using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Settings;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Task E4: the Week allocation bar's numbers. The visible week's scheduled minutes per
/// project, from the occurrences the Week already loads; tasks without a project are one
/// "No project" bucket, always last. Design date: Tuesday 11 August 2026, so the visible
/// week runs Monday 10 to Sunday 16 August.
/// </summary>
public sealed class WeekAllocationTests
{
    private static readonly DateOnly Monday = new(2026, 8, 10);

    private sealed record Rig(
        CalendarViewModel Calendar,
        InMemoryTaskRepository Tasks,
        InMemoryCalendarBlockRepository Blocks,
        InMemoryPlanningProposalRepository Proposals,
        FakeClock Clock,
        Project Deca,
        Project Thesis);

    private static Rig Create()
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository { Tasks = tasks };
        var completions = new InMemoryOccurrenceCompletionRepository();
        var proposals = new InMemoryPlanningProposalRepository();
        var mutations = new InMemoryCalendarMutations(blocks, completions, tasks, proposals);
        var service = new CalendarService(blocks, completions, mutations, tasks, clock, mutations.Notes);
        var ranks = new InMemoryPrioritizationRepository();
        var planning = new PlanningService(
            proposals, new InboxQueryService(tasks, blocks), ranks, service, mutations, clock);
        var projects = new InMemoryProjectRepository();
        var deca = Project.Create("DECA", "#C2803F", clock.Now);
        var thesis = Project.Create("Thesis", "#7B8FA6", clock.Now);
        projects.Add(deca);
        projects.Add(thesis);
        var calendar = TestShell.CreateCalendarViewModel(
            new InMemorySettingsStore(), clock, tasks, blocks, projects, service, planning, ranks);
        calendar.ViewKind = CalendarViewKind.Week;
        return new Rig(calendar, tasks, blocks, proposals, clock, deca, thesis);
    }

    private static TaskItem AddTask(Rig rig, string title, Project? project = null)
    {
        var task = TaskItem.Create(title, rig.Clock.Now, projectId: project?.Id);
        rig.Tasks.Add(task);
        return task;
    }

    private static CalendarBlock Schedule(
        Rig rig, TaskItem task, DateOnly date, int startHour, int minutes, RecurrenceRule? recurrence = null)
    {
        var start = new TimeOnly(startHour, 0);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, date, start, start.AddMinutes(minutes), rig.Clock.Now, recurrence);
        rig.Blocks.Add(block);
        return block;
    }

    private static CalendarBlock ExternalEvent(Rig rig, DateOnly date, TaskId? taskId = null)
        => CalendarBlock.Rehydrate(
            CalendarBlockId.New(), taskId, "Imported standup", date,
            new TimeOnly(13, 0), new TimeOnly(16, 0), BlockKind.ExternalEvent, null,
            "google", "evt-1", 0, BlockOutcome.None, null, rig.Clock.Now, rig.Clock.Now);

    private static IEnumerable<(string Name, int Minutes)> Segments(Rig rig)
        => rig.Calendar.WeekAllocation.Select(s => (s.Name, s.Minutes));

    [Fact]
    public void TheSegments_SumToTheWeeksScheduledMinutes_PerProject()
    {
        var rig = Create();
        var slides = AddTask(rig, "DECA slides", rig.Deca);
        var script = AddTask(rig, "DECA script", rig.Deca);
        var chapter = AddTask(rig, "Thesis §2.1", rig.Thesis);
        var laundry = AddTask(rig, "Laundry");
        Schedule(rig, slides, Monday, 9, 180);
        Schedule(rig, script, Monday.AddDays(2), 14, 180);
        Schedule(rig, chapter, Monday.AddDays(3), 10, 240);
        Schedule(rig, laundry, Monday.AddDays(5), 10, 120);

        rig.Calendar.Reload();

        Assert.True(rig.Calendar.HasWeekAllocation);
        Assert.Equal(
            [("DECA", 360), ("Thesis", 240), ("No project", 120)],
            Segments(rig));
        Assert.Equal(720, rig.Calendar.WeekAllocation.Sum(s => s.Minutes));
        Assert.Equal(
            ["DECA 6 h", "Thesis 4 h", "No project 2 h"],
            rig.Calendar.WeekAllocation.Select(s => s.Label));
        Assert.Equal([0.5, 240d / 720, 120d / 720], rig.Calendar.WeekAllocation.Select(s => s.Share));
        // The view lays the segments end to end: each starts where the last ended, the last ends the bar.
        Assert.Equal([0d, 0.5, 600d / 720], rig.Calendar.WeekAllocation.Select(s => s.Start));
        Assert.Equal(1d, rig.Calendar.WeekAllocation[^1].End);
    }

    [Fact]
    public void ProjectSegments_WearTheProjectAccent()
    {
        var rig = Create();
        Schedule(rig, AddTask(rig, "DECA slides", rig.Deca), Monday, 9, 60);

        rig.Calendar.Reload();

        var segment = Assert.Single(rig.Calendar.WeekAllocation);
        var brush = Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(segment.Brush);
        Assert.Equal(Avalonia.Media.Color.Parse("#C2803F"), brush.Color);
        Assert.False(segment.IsNoProject);
    }

    [Fact]
    public void TasksWithoutAProject_FormOneGraphiteSegment_LabeledNoProject()
    {
        var rig = Create();
        Schedule(rig, AddTask(rig, "Laundry"), Monday, 9, 60);
        Schedule(rig, AddTask(rig, "Groceries"), Monday.AddDays(1), 9, 45);

        rig.Calendar.Reload();

        var segment = Assert.Single(rig.Calendar.WeekAllocation);
        Assert.Equal("No project", segment.Name);
        Assert.Equal(105, segment.Minutes);
        Assert.Equal("No project 1 h 45", segment.Label);
        Assert.True(segment.IsNoProject);
        // No project carries no accent; the view paints it BrushGraphite (a token, not a colour here).
        Assert.Null(segment.Brush);
    }

    [Fact]
    public void TheBar_IsAbsentOnToday()
    {
        var rig = Create();
        Schedule(rig, AddTask(rig, "DECA slides", rig.Deca), TestShell.DesignDate, 9, 60);
        rig.Calendar.Reload();
        Assert.True(rig.Calendar.HasWeekAllocation);

        rig.Calendar.ViewKind = CalendarViewKind.Today;

        Assert.False(rig.Calendar.HasWeekAllocation);
        Assert.Empty(rig.Calendar.WeekAllocation);
        Assert.Equal(string.Empty, rig.Calendar.WeekAllocationAccessibleName);

        rig.Calendar.ViewKind = CalendarViewKind.Week;

        Assert.True(rig.Calendar.HasWeekAllocation);
    }

    [Fact]
    public void TheBar_IsAbsentOnAnEmptyWeek()
    {
        var rig = Create();
        var slides = AddTask(rig, "DECA slides", rig.Deca);
        // Scheduled, but the week before and the week after the visible one.
        Schedule(rig, slides, Monday.AddDays(-1), 9, 60);
        Schedule(rig, slides, Monday.AddDays(7), 9, 60);

        rig.Calendar.Reload();

        Assert.False(rig.Calendar.HasWeekAllocation);
        Assert.Empty(rig.Calendar.WeekAllocation);
        Assert.Equal(string.Empty, rig.Calendar.WeekAllocationAccessibleName);
    }

    [Fact]
    public void ExternalEventsAndPendingProposals_AreNotCounted()
    {
        var rig = Create();
        var slides = AddTask(rig, "DECA slides", rig.Deca);
        var chapter = AddTask(rig, "Thesis §2.1", rig.Thesis);
        Schedule(rig, slides, Monday, 9, 60);
        rig.Blocks.Add(ExternalEvent(rig, Monday.AddDays(1)));
        // Even an imported event that names a project task is not the user's scheduled work.
        rig.Blocks.Add(ExternalEvent(rig, Monday.AddDays(4), slides.Id));
        rig.Proposals.Save(PlanningProposal.CreateDraft(
            PlanningPeriod.ForWeek(TestShell.DesignDate),
            [
                new ProposedBlock(
                    CalendarBlockId.New(), chapter.Id, Monday.AddDays(2), new TimeOnly(9, 0), new TimeOnly(13, 0),
                    new WhyEvidence(null, "4 h", null, "open 9 AM–1 PM", null)),
                new ProposedBlock(
                    CalendarBlockId.New(), slides.Id, Monday.AddDays(3), new TimeOnly(9, 0), new TimeOnly(11, 0),
                    new WhyEvidence(null, "2 h", null, "open 9–11 AM", null)),
            ],
            rig.Clock.Now));

        rig.Calendar.Reload();

        Assert.True(rig.Calendar.HasDraft); // the proposals are on the Week, just not in the bar
        Assert.Equal([("DECA", 60)], Segments(rig));
    }

    [Fact]
    public void ARepeatingSession_CountsEachOccurrenceInTheVisibleWeek()
    {
        var rig = Create();
        var reading = AddTask(rig, "Thesis reading", rig.Thesis);
        // Began the week before; Monday, Wednesday and Friday fall in the visible week.
        Schedule(rig, reading, Monday.AddDays(-7), 8, 60,
            RecurrenceRule.Weekly(1, DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday));

        rig.Calendar.Reload();

        Assert.Equal([("Thesis", 180)], Segments(rig));
    }

    [Fact]
    public void SessionsWithAnOutcome_StillCount_BecauseTheyWereScheduled()
    {
        var rig = Create();
        var done = Schedule(rig, AddTask(rig, "DECA slides", rig.Deca), Monday, 9, 60);
        done.RecordOutcome(BlockOutcome.Done, rig.Clock.Now);
        rig.Blocks.Update(done);
        var missed = Schedule(rig, AddTask(rig, "DECA script", rig.Deca), Monday, 13, 30);
        missed.RecordOutcome(BlockOutcome.DidntHappen, rig.Clock.Now);
        rig.Blocks.Update(missed);
        var finished = AddTask(rig, "DECA binder", rig.Deca);
        Schedule(rig, finished, Monday.AddDays(1), 9, 30);
        finished.Complete(rig.Clock.Now);
        rig.Tasks.Update(finished);

        rig.Calendar.Reload();

        Assert.Equal([("DECA", 120)], Segments(rig));
    }

    [Fact]
    public void Segments_RunByMinutesDescending_WithNoProjectAlwaysLast()
    {
        var rig = Create();
        Schedule(rig, AddTask(rig, "Laundry"), Monday, 8, 300);
        Schedule(rig, AddTask(rig, "DECA slides", rig.Deca), Monday.AddDays(1), 9, 60);
        Schedule(rig, AddTask(rig, "Thesis §2.1", rig.Thesis), Monday.AddDays(2), 9, 120);

        rig.Calendar.Reload();

        Assert.Equal([("Thesis", 120), ("DECA", 60), ("No project", 300)], Segments(rig));
    }

    [Fact]
    public void TheAccessibleName_SpellsOutEverySegment()
    {
        var rig = Create();
        Schedule(rig, AddTask(rig, "DECA slides", rig.Deca), Monday, 9, 360);
        Schedule(rig, AddTask(rig, "Thesis §2.1", rig.Thesis), Monday.AddDays(1), 9, 240);
        Schedule(rig, AddTask(rig, "Laundry"), Monday.AddDays(2), 9, 120);

        rig.Calendar.Reload();

        Assert.Equal(
            "Scheduled hours by project: DECA 6 hours, Thesis 4 hours, no project 2 hours",
            rig.Calendar.WeekAllocationAccessibleName);
    }

    [Fact]
    public void TheAccessibleName_UsesTheSingular_AndMinutesOnly_AndMixedDurations()
    {
        var rig = Create();
        Schedule(rig, AddTask(rig, "DECA slides", rig.Deca), Monday, 9, 90);
        Schedule(rig, AddTask(rig, "Thesis §2.1", rig.Thesis), Monday.AddDays(1), 9, 60);
        Schedule(rig, AddTask(rig, "Laundry"), Monday.AddDays(2), 9, 45);

        rig.Calendar.Reload();

        Assert.Equal(
            "Scheduled hours by project: DECA 1 hour 30 minutes, Thesis 1 hour, no project 45 minutes",
            rig.Calendar.WeekAllocationAccessibleName);
    }

    [Fact]
    public void TheBar_IsRecomputedOnEveryReload()
    {
        var rig = Create();
        var slides = AddTask(rig, "DECA slides", rig.Deca);
        Schedule(rig, slides, Monday, 9, 60);
        rig.Calendar.Reload();
        Assert.Equal([("DECA", 60)], Segments(rig));

        Schedule(rig, slides, Monday.AddDays(1), 9, 60);
        rig.Calendar.Reload();
        Assert.Equal([("DECA", 120)], Segments(rig));

        rig.Calendar.VisibleDate = Monday.AddDays(7); // the next week has nothing
        Assert.False(rig.Calendar.HasWeekAllocation);
    }
}
