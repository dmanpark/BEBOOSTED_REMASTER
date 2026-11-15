using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Planning;
using BeBoosted.Infrastructure.Prioritization;
using BeBoosted.Infrastructure.Projects;

namespace BeBoosted.Tests.Support;

/// <summary>
/// A real SQLite profile for undoing a change on the calendar: the calendar's repositories
/// (through <see cref="OccurrenceExceptionFixture"/>, whose clock is Tuesday, November 10, 2026,
/// 14:10), projects, ranks, comparisons and plan drafts, and a <see cref="CalendarService"/>
/// that can tell a project deleted since.
/// </summary>
public sealed class UndoFixture : IDisposable
{
    public static readonly DateOnly Tuesday = OccurrenceExceptionFixture.Tuesday;

    public UndoFixture()
    {
        Projects = new SqliteProjectRepository(World.Database.Factory);
        Ranks = new SqlitePrioritizationRepository(World.Database.Factory);
        Proposals = new SqlitePlanningProposalRepository(World.Database.Factory);
        Service = CreateService();
    }

    public OccurrenceExceptionFixture World { get; } = new();

    public SqliteConnectionFactory Factory => World.Database.Factory;

    public SqliteProjectRepository Projects { get; }

    public SqlitePrioritizationRepository Ranks { get; }

    public SqlitePlanningProposalRepository Proposals { get; }

    public CalendarService Service { get; }

    public static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    /// <summary>The service over this profile, through <paramref name="mutations"/> when given.</summary>
    public CalendarService CreateService(ICalendarMutations? mutations = null)
        => new(
            World.Blocks, World.Completions, mutations ?? new SqliteCalendarMutations(Factory), World.Tasks, World,
            World.Notes, World.Exceptions, Projects);

    /// <summary>Every row of every table, as <see cref="DatabaseDump"/> writes it.</summary>
    public string Dump() => DatabaseDump.Of(Factory);

    public Project AddProject(string name = "Statistics")
    {
        var project = Project.Create(name, "#2F6FDB", World.Now);
        Projects.Add(project);
        return project;
    }

    public TaskItem AddTask(string title, ProjectId? projectId = null)
    {
        var task = TaskItem.Create(
            title, World.Now, estimatedDuration: TimeSpan.FromMinutes(60),
            deadline: Tuesday.AddDays(10), projectId: projectId);
        World.Tasks.Add(task);
        return task;
    }

    /// <summary>
    /// A one-off session yesterday, 9:00–10:00, marked done with a handoff note: the session,
    /// its outcome fields, its ledger row and its note.
    /// </summary>
    public CalendarBlock AddResolvedOneOff(TaskItem task)
    {
        var session = World.AddOneOff(task, Tuesday.AddDays(-1), At(9), At(10));
        Service.RecordOutcome(session.Id, BlockOutcome.Done, handoffNote: "stopped at question 4");
        return session;
    }

    /// <summary>
    /// Tuesdays 16:00–17:00 from three weeks ago: last Tuesday completed with a note (a
    /// completion, a ledger row and a note), the Tuesday before skipped, and today's moved to
    /// Thursday 9:00–10:00.
    /// </summary>
    public CalendarBlock AddWorkedSeries(TaskItem task)
    {
        var series = CalendarBlock.CreateTaskSession(
            task.Id, Tuesday.AddDays(-21), At(16), At(17), World.Now, RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        World.Blocks.Add(series);
        Service.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(-7), completed: true, handoffNote: "read chapter 3");
        Service.SkipOccurrence(series.Id, Tuesday.AddDays(-14));
        Service.MoveOccurrence(series.Id, Tuesday, Tuesday.AddDays(2), At(9), At(10));
        return series;
    }

    /// <summary>Rank rows for both tasks in today's period and this week's, and one comparison of them.</summary>
    public void Rank(TaskItem first, TaskItem second)
    {
        var today = PlanningPeriod.ForToday(Tuesday);
        var week = PlanningPeriod.ForWeek(Tuesday);
        Ranks.ReplaceRanks(today.Key, [new PriorityRank(first.Id, 1, PlanningTier.ProtectNow), new PriorityRank(second.Id, 2, PlanningTier.AdvanceNext)]);
        Ranks.ReplaceRanks(week.Key, [new PriorityRank(second.Id, 1, PlanningTier.ProtectNow), new PriorityRank(first.Id, 2, PlanningTier.CanWait)]);
        Ranks.SaveDecisions([new ComparisonDecision(ComparisonId.New(), today, first.Id, second.Id, ComparisonResult.LeftWins, World.Now)]);
    }

    /// <summary>A plan draft for this week with one pending block for each of <paramref name="tasks"/>.</summary>
    public PlanningProposal AddDraft(params TaskItem[] tasks)
    {
        var why = new WhyEvidence(null, "1 h", null, "Open time", null);
        var draft = PlanningProposal.CreateDraft(
            PlanningPeriod.ForWeek(Tuesday),
            tasks.Select((task, index) => new ProposedBlock(
                CalendarBlockId.New(), task.Id, Tuesday.AddDays(1), At(8 + (2 * index)), At(9 + (2 * index)), why)),
            World.Now);
        Proposals.Save(draft);
        return draft;
    }

    public void Dispose() => World.Dispose();
}
