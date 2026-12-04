using BeBoosted.Application.Ai;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Projects;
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
        ObservedProjects Projects,
        Project Deca,
        Project Thesis);

    /// <summary>
    /// The project repository as the Calendar sees it: counts whole-list reads, and can be
    /// made to fail the way a locked or broken database would.
    /// </summary>
    private sealed class ObservedProjects(InMemoryProjectRepository inner) : IProjectRepository
    {
        public int Reads { get; private set; }

        public bool Fail { get; set; }

        public void Add(Project project) => inner.Add(project);

        public void Update(Project project) => inner.Update(project);

        public void Delete(ProjectId id) => inner.Delete(id);

        public Project? GetById(ProjectId id) => inner.GetById(id);

        public IReadOnlyList<Project> GetAll()
        {
            Reads++;
            return Fail ? throw new InvalidOperationException("database is locked") : inner.GetAll();
        }
    }

    private static Rig Create()
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository { Tasks = tasks };
        var completions = new InMemoryOccurrenceCompletionRepository();
        var proposals = new InMemoryPlanningProposalRepository();
        var mutations = new InMemoryCalendarMutations(blocks, completions, tasks, proposals);
        var service = new CalendarService(blocks, completions, mutations, tasks, clock, mutations.Notes, mutations.Exceptions);
        var ranks = new InMemoryPrioritizationRepository();
        var planning = new PlanningService(
            proposals, new InboxQueryService(tasks, blocks), ranks, service, mutations, clock);
        var inner = new InMemoryProjectRepository();
        var projects = new ObservedProjects(inner);
        var deca = Project.Create("DECA", "#C2803F", clock.Now);
        var thesis = Project.Create("Thesis", "#7B8FA6", clock.Now);
        projects.Add(deca);
        projects.Add(thesis);
        // TestShell.CreateCalendarViewModel, with the observed repository in the Calendar's hands.
        var store = new InMemorySettingsStore();
        var ai = new AiService(
            new BeBoosted.Infrastructure.Ai.LocalHeuristicAiProvider(new InMemoryResourceRepository(), inner),
            new InMemoryAiProvenanceRepository(), tasks, new AiPermissionSettings(store), clock);
        var calendar = new CalendarViewModel(
            new AppSettings(store), clock, service, tasks, planning, projects,
            TestShell.EmptySectionService(projects, tasks, blocks, clock),
            new InboxQueryService(tasks, blocks),
            new PrioritySortService(ranks, clock),
            ai,
            new CoverageService(blocks, completions, mutations.Exceptions, clock),
            new StrictNoticeSink());
        calendar.ViewKind = CalendarViewKind.Week;
        return new Rig(calendar, tasks, blocks, proposals, clock, projects, deca, thesis);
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

    /// <summary>
    /// Plain tests run on pool threads beside the headless UI session. A thread-bound
    /// Avalonia object (a <c>SolidColorBrush</c>) gives the thread that makes it a
    /// dispatcher; made just after the session resets between UI tests, that dispatcher
    /// becomes <c>Dispatcher.UIThread</c>, and the next UI test's setup throws "a different
    /// thread owns it". So a reload, which plain tests run all the time, must not make one.
    /// </summary>
    [Fact]
    public void Reload_OffTheUiThread_GivesThatThreadNoDispatcher()
    {
        Exception? error = null;
        var dispatcherMade = true;
        var worker = new Thread(() =>
        {
            try
            {
                var rig = Create();
                Schedule(rig, AddTask(rig, "DECA slides", rig.Deca), Monday, 9, 60);
                rig.Calendar.Reload();
                Assert.Single(rig.Calendar.WeekAllocation);
                dispatcherMade = Avalonia.Threading.Dispatcher.FromThread(Thread.CurrentThread) is not null;

                // A dispatcher is held weakly; keep the brush's owners alive past the check.
                GC.KeepAlive(rig);
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });

        worker.Start();
        worker.Join();

        Assert.Null(error);
        Assert.False(dispatcherMade);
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

    [Fact]
    public void ProjectsWithEqualMinutes_RunByName_IgnoringCase()
    {
        var rig = Create();
        // Created before "alpha", and first by ordinal comparison: only a case-insensitive
        // name tie-break puts "alpha" ahead.
        var beta = Project.Create("Beta", "#8B9B6E", rig.Clock.Now.AddMinutes(1));
        var alpha = Project.Create("alpha", "#A0705A", rig.Clock.Now.AddMinutes(2));
        rig.Projects.Add(beta);
        rig.Projects.Add(alpha);
        Schedule(rig, AddTask(rig, "Beta work", beta), Monday, 9, 60);
        Schedule(rig, AddTask(rig, "alpha work", alpha), Monday.AddDays(1), 9, 60);
        Schedule(rig, AddTask(rig, "DECA slides", rig.Deca), Monday.AddDays(2), 9, 120);

        rig.Calendar.Reload();

        Assert.Equal([("DECA", 120), ("alpha", 60), ("Beta", 60)], Segments(rig));
    }

    [Fact]
    public void ATaskWhoseProjectNoLongerExists_CountsUnderNoProject()
    {
        var rig = Create();
        // tasks.project_id carries no foreign key: a project row can be gone while a task still names it.
        var orphan = TaskItem.Create("Old club notes", rig.Clock.Now, projectId: ProjectId.New());
        rig.Tasks.Add(orphan);
        Schedule(rig, orphan, Monday, 9, 90);
        Schedule(rig, AddTask(rig, "Laundry"), Monday.AddDays(1), 9, 30);
        Schedule(rig, AddTask(rig, "DECA slides", rig.Deca), Monday.AddDays(2), 9, 60);

        rig.Calendar.Reload();

        Assert.Equal([("DECA", 60), ("No project", 120)], Segments(rig));
        Assert.Equal(1d, rig.Calendar.WeekAllocation[^1].End);
    }

    [Fact]
    public void TheProjects_AreReadOncePerReload_AndNotAtAllWithoutProjectMinutes()
    {
        var rig = Create();
        Schedule(rig, AddTask(rig, "DECA slides", rig.Deca), Monday, 9, 60);
        Schedule(rig, AddTask(rig, "Thesis §2.1", rig.Thesis), Monday.AddDays(1), 9, 60);
        Schedule(rig, AddTask(rig, "Laundry"), Monday.AddDays(7), 9, 60);

        var before = rig.Projects.Reads;
        rig.Calendar.Reload();
        Assert.Equal(1, rig.Projects.Reads - before);

        before = rig.Projects.Reads;
        rig.Calendar.VisibleDate = Monday.AddDays(7); // only unfiled work next week
        Assert.Equal([("No project", 60)], Segments(rig));
        Assert.Equal(0, rig.Projects.Reads - before);
    }

    [Fact]
    public void AFailedProjectRead_LeavesTheBarEmpty_NotLastWeeks()
    {
        var rig = Create();
        var slides = AddTask(rig, "DECA slides", rig.Deca);
        Schedule(rig, slides, Monday, 9, 60);
        Schedule(rig, slides, Monday.AddDays(7), 9, 120);
        rig.Calendar.Reload();
        Assert.Equal([("DECA", 60)], Segments(rig));

        rig.Projects.Fail = true;
        Assert.Throws<InvalidOperationException>(() => rig.Calendar.VisibleDate = Monday.AddDays(7));

        Assert.False(rig.Calendar.HasWeekAllocation);
        Assert.Empty(rig.Calendar.WeekAllocation);
        Assert.Equal(string.Empty, rig.Calendar.WeekAllocationAccessibleName);
    }
}
