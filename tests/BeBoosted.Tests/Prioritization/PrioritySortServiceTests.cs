using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Prioritization;
using BeBoosted.Domain;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Prioritization;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Prioritization;

/// <summary>
/// A repeat sort asks only about unranked work, and a re-rank re-places one task,
/// both by seeding the session from the saved ordering. Verified against real
/// SQLite and re-read through fresh repositories.
/// </summary>
public sealed class PrioritySortServiceTests : IDisposable
{
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now { get; } = new(2026, 8, 11, 14, 10, 0, TimeSpan.FromHours(-7));

        public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);
    }

    private static readonly PlanningPeriod Period = PlanningPeriod.ForToday(new DateOnly(2026, 8, 11));

    private readonly TempDatabase _database = new();
    private readonly FixedClock _clock = new();
    private readonly SqlitePrioritizationRepository _ranks;

    public PrioritySortServiceTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _ranks = new SqlitePrioritizationRepository(_database.Factory);
    }

    private PrioritySortService CreateService() => new(_ranks, _clock);

    private static void AnswerAll(ComparisonSession session, ComparisonResult result)
    {
        while (!session.IsComplete)
        {
            session.Record(result);
        }
    }

    /// <summary>Ranks re-read through a fresh repository — the state after a restart.</summary>
    private Dictionary<TaskId, int> RestartedRanks()
        => new SqlitePrioritizationRepository(_database.Factory)
            .GetRanks(Period.Key)
            .ToDictionary(r => r.TaskId, r => r.Rank);

    private void SaveRanks(params TaskId[] inOrder)
        => _ranks.ReplaceRanks(
            Period.Key,
            [.. inOrder.Select((id, index) => new PriorityRank(
                id,
                index + 1,
                index == 0 ? PlanningTier.ProtectNow
                    : index == 1 ? PlanningTier.AdvanceNext
                        : PlanningTier.CanWait))]);

    [Fact]
    public void StartIncrementalSession_WithNoSavedRanks_BehavesLikeAFullSort()
    {
        var ids = new[] { TaskId.New(), TaskId.New(), TaskId.New() };

        var session = CreateService().StartIncrementalSession(Period, ids);

        Assert.False(session.IsComplete); // every task still needs placing
        AnswerAll(session, ComparisonResult.RightWins);
        CreateService().Complete(session);
        Assert.Equal(3, RestartedRanks().Count);
    }

    [Fact]
    public void StartIncrementalSession_AsksOnlyAboutUnrankedTasks()
    {
        var ranked = new[] { TaskId.New(), TaskId.New(), TaskId.New() };
        SaveRanks(ranked);
        var captured = TaskId.New();

        var session = CreateService().StartIncrementalSession(Period, [.. ranked, captured]);

        // Every question must involve the new task — the settled three are never re-asked.
        var asked = 0;
        while (session.CurrentComparison is { } comparison)
        {
            Assert.Equal(captured, comparison.Left);
            asked++;
            session.Record(ComparisonResult.RightWins); // the new task keeps losing
        }

        Assert.True(asked <= 2); // log2 of three groups, not a full re-sort
        CreateService().Complete(session);
        var after = RestartedRanks();
        Assert.Equal(1, after[ranked[0]]);
        Assert.Equal(2, after[ranked[1]]);
        Assert.Equal(3, after[ranked[2]]);
        Assert.Equal(4, after[captured]);
    }

    [Fact]
    public void StartIncrementalSession_KeepsRanksOfTasksItDoesNotAskAbout()
    {
        var scheduled = TaskId.New();
        var inbox = TaskId.New();
        SaveRanks(scheduled, inbox);
        var captured = TaskId.New();

        var session = CreateService().StartIncrementalSession(Period, [scheduled, inbox, captured]);
        AnswerAll(session, ComparisonResult.RightWins);
        CreateService().Complete(session);

        // The already-scheduled task keeps its rank instead of being wiped.
        var after = RestartedRanks();
        Assert.Equal(1, after[scheduled]);
        Assert.Equal(2, after[inbox]);
    }

    [Fact]
    public void StartIncrementalSession_DropsRanksOfTasksThatAreNoLongerLive()
    {
        var gone = TaskId.New();
        var alive = TaskId.New();
        SaveRanks(gone, alive);
        var captured = TaskId.New();

        // `gone` was completed or deleted, so it is not in the live set.
        var session = CreateService().StartIncrementalSession(Period, [alive, captured]);
        AnswerAll(session, ComparisonResult.RightWins);
        CreateService().Complete(session);

        var after = RestartedRanks();
        Assert.DoesNotContain(gone, after.Keys);
        Assert.Equal(1, after[alive]);
        Assert.Equal(2, after[captured]);
    }

    [Fact]
    public void StartRerankSession_MovesOneTaskUp_AndLeavesTheRestInOrder()
    {
        var ids = new[] { TaskId.New(), TaskId.New(), TaskId.New() };
        SaveRanks(ids);

        // Re-rank the last task and let it win everything → it becomes #1.
        var session = CreateService().StartRerankSession(Period, ids[2], ids);
        AnswerAll(session, ComparisonResult.LeftWins);
        CreateService().Complete(session);

        var after = RestartedRanks();
        Assert.Equal(1, after[ids[2]]);
        Assert.Equal(2, after[ids[0]]);
        Assert.Equal(3, after[ids[1]]);
    }

    [Fact]
    public void StartRerankSession_MovesOneTaskDown()
    {
        var ids = new[] { TaskId.New(), TaskId.New(), TaskId.New() };
        SaveRanks(ids);

        var session = CreateService().StartRerankSession(Period, ids[0], ids);
        AnswerAll(session, ComparisonResult.RightWins); // the target keeps losing → last
        CreateService().Complete(session);

        var after = RestartedRanks();
        Assert.Equal(1, after[ids[1]]);
        Assert.Equal(2, after[ids[2]]);
        Assert.Equal(3, after[ids[0]]);
    }

    [Fact]
    public void StartRerankSession_NeverComparesTheTargetWithItself()
    {
        var ids = new[] { TaskId.New(), TaskId.New(), TaskId.New() };
        SaveRanks(ids);

        var session = CreateService().StartRerankSession(Period, ids[1], ids);

        while (session.CurrentComparison is { } comparison)
        {
            Assert.Equal(ids[1], comparison.Left);
            Assert.NotEqual(ids[1], comparison.Right);
            session.Record(ComparisonResult.LeftWins);
        }
    }

    private static readonly DateTimeOffset T0 = new(2026, 8, 11, 9, 0, 0, TimeSpan.FromHours(-7));

    private static ComparisonId IdOf(int n) => new(new Guid(n, 0, 0, new byte[8]));

    private void Decide(
        TaskId left,
        TaskId right,
        ComparisonResult result,
        int minutes,
        PlanningPeriod? period = null,
        ComparisonId? id = null)
        => _ranks.SaveDecisions(
            [new ComparisonDecision(
                id ?? ComparisonId.New(), period ?? Period, left, right, result, T0.AddMinutes(minutes))]);

    [Fact]
    public void GetDecisionTrail_ReadsEachRelationFromTheTasksSide()
    {
        var task = TaskId.New();
        var a = TaskId.New();
        var b = TaskId.New();
        var c = TaskId.New();
        Decide(task, a, ComparisonResult.LeftWins, 1);
        Decide(b, task, ComparisonResult.LeftWins, 2);
        Decide(task, c, ComparisonResult.Tie, 3);

        var trail = CreateService().GetDecisionTrail(Period, task);

        Assert.Equal(
            [
                new RankTrailEntry(a, TrailRelation.Above),
                new RankTrailEntry(c, TrailRelation.Tied),
                new RankTrailEntry(b, TrailRelation.Below),
            ],
            trail);
    }

    [Fact]
    public void GetDecisionTrail_MirrorsTheResultWhenTheTaskIsOnTheRight()
    {
        var task = TaskId.New();
        var a = TaskId.New();
        var b = TaskId.New();
        Decide(a, task, ComparisonResult.RightWins, 1);
        Decide(b, task, ComparisonResult.Tie, 2);

        var trail = CreateService().GetDecisionTrail(Period, task);

        Assert.Equal(
            [new RankTrailEntry(a, TrailRelation.Above), new RankTrailEntry(b, TrailRelation.Tied)],
            trail);
    }

    [Fact]
    public void GetDecisionTrail_WithNoDecisions_IsEmpty()
        => Assert.Empty(CreateService().GetDecisionTrail(Period, TaskId.New()));

    [Fact]
    public void GetDecisionTrail_IgnoresDecisionsThatDoNotInvolveTheTask()
    {
        var task = TaskId.New();
        Decide(TaskId.New(), TaskId.New(), ComparisonResult.LeftWins, 1);

        Assert.Empty(CreateService().GetDecisionTrail(Period, task));
    }

    [Fact]
    public void GetDecisionTrail_IgnoresAnotherPeriod()
    {
        var task = TaskId.New();
        var other = TaskId.New();
        var week = PlanningPeriod.ForWeek(new DateOnly(2026, 8, 11));
        Decide(task, other, ComparisonResult.LeftWins, 1, week);

        Assert.Empty(CreateService().GetDecisionTrail(Period, task));
        Assert.Single(CreateService().GetDecisionTrail(week, task));
    }

    [Fact]
    public void GetDecisionTrail_ALaterDecisionOnThePairSupersedesTheEarlierOne()
    {
        var task = TaskId.New();
        var other = TaskId.New();
        Decide(task, other, ComparisonResult.LeftWins, 1);
        Decide(task, other, ComparisonResult.RightWins, 2);

        var trail = CreateService().GetDecisionTrail(Period, task);

        Assert.Equal([new RankTrailEntry(other, TrailRelation.Below)], trail);
    }

    [Fact]
    public void GetDecisionTrail_ALaterDecisionSupersedesEvenWhenTheTaskSwitchedSides()
    {
        var task = TaskId.New();
        var other = TaskId.New();
        Decide(task, other, ComparisonResult.LeftWins, 1); // task above other
        Decide(other, task, ComparisonResult.LeftWins, 2); // later: other above task

        var trail = CreateService().GetDecisionTrail(Period, task);

        Assert.Equal([new RankTrailEntry(other, TrailRelation.Below)], trail);
    }

    /// <summary>Returns decisions in the order they were handed in, as a repository that does not sort.</summary>
    private sealed class UnsortedDecisions(IReadOnlyList<ComparisonDecision> decisions) : IPrioritizationRepository
    {
        public IReadOnlyList<ComparisonDecision> GetDecisions(string periodKey)
            => [.. decisions.Where(d => d.Period.Key == periodKey)];

        public void SaveSessionResult(
            string periodKey, IReadOnlyList<ComparisonDecision> decisions, IReadOnlyList<PriorityRank> ranks)
            => throw new NotSupportedException();

        public void SaveDecisions(IReadOnlyList<ComparisonDecision> decisions) => throw new NotSupportedException();

        public void ReplaceRanks(string periodKey, IReadOnlyList<PriorityRank> ranks)
            => throw new NotSupportedException();

        public IReadOnlyList<PriorityRank> GetRanks(string periodKey) => throw new NotSupportedException();
    }

    private static ComparisonDecision Raw(
        TaskId left, TaskId right, ComparisonResult result, int minutes, ComparisonId id)
        => new(id, Period, left, right, result, T0.AddMinutes(minutes));

    private PrioritySortService ServiceOver(params ComparisonDecision[] inRepositoryOrder)
        => new(new UnsortedDecisions(inRepositoryOrder), _clock);

    [Fact]
    public void GetDecisionTrail_AnEarlierDecisionNeverOverridesALaterOneStoredBeforeIt()
    {
        var task = TaskId.New();
        var other = TaskId.New();
        // The repository hands the later answer back first; the service must still order by time.
        var service = ServiceOver(
            Raw(task, other, ComparisonResult.Tie, 9, IdOf(1)),
            Raw(task, other, ComparisonResult.LeftWins, 1, IdOf(2)));

        var trail = service.GetDecisionTrail(Period, task);

        Assert.Equal([new RankTrailEntry(other, TrailRelation.Tied)], trail);
    }

    [Fact]
    public void GetDecisionTrail_EqualTimesAreBrokenByDecisionId()
    {
        var task = TaskId.New();
        var other = TaskId.New();
        // The higher id comes back first, so row order alone would pick the wrong winner.
        var service = ServiceOver(
            Raw(task, other, ComparisonResult.RightWins, 5, IdOf(2)),
            Raw(task, other, ComparisonResult.LeftWins, 5, IdOf(1)));

        var trail = service.GetDecisionTrail(Period, task);

        Assert.Equal([new RankTrailEntry(other, TrailRelation.Below)], trail);
    }

    [Fact]
    public void GetDecisionTrail_WithinAGroupEqualTimesListTheHigherDecisionIdFirst()
    {
        var task = TaskId.New();
        var first = TaskId.New();
        var second = TaskId.New();
        var service = ServiceOver(
            Raw(task, first, ComparisonResult.LeftWins, 5, IdOf(1)),
            Raw(task, second, ComparisonResult.LeftWins, 5, IdOf(2)));

        var trail = service.GetDecisionTrail(Period, task);

        Assert.Equal(
            [new RankTrailEntry(second, TrailRelation.Above), new RankTrailEntry(first, TrailRelation.Above)],
            trail);
    }
    [Fact]
    public void GetDecisionTrail_OrdersAboveThenTiedThenBelow_RecentFirstWithinAGroup()
    {
        var task = TaskId.New();
        var below1 = TaskId.New();
        var above1 = TaskId.New();
        var tied1 = TaskId.New();
        var above2 = TaskId.New();
        var below2 = TaskId.New();
        var tied2 = TaskId.New();
        Decide(task, below1, ComparisonResult.RightWins, 1);
        Decide(task, above1, ComparisonResult.LeftWins, 2);
        Decide(task, tied1, ComparisonResult.Tie, 3);
        Decide(task, above2, ComparisonResult.LeftWins, 4);
        Decide(task, below2, ComparisonResult.RightWins, 5);
        Decide(task, tied2, ComparisonResult.Tie, 6);

        var trail = CreateService().GetDecisionTrail(Period, task);

        Assert.Equal(
            [
                new RankTrailEntry(above2, TrailRelation.Above),
                new RankTrailEntry(above1, TrailRelation.Above),
                new RankTrailEntry(tied2, TrailRelation.Tied),
                new RankTrailEntry(tied1, TrailRelation.Tied),
                new RankTrailEntry(below2, TrailRelation.Below),
                new RankTrailEntry(below1, TrailRelation.Below),
            ],
            trail);
    }

    [Fact]
    public void GetDecisionTrail_IgnoresADecisionOfATaskAgainstItself()
    {
        var task = TaskId.New();
        Decide(task, task, ComparisonResult.LeftWins, 1);

        Assert.Empty(CreateService().GetDecisionTrail(Period, task));
    }

    [Fact]
    public void GetDecisionTrail_DoesNotWrite()
    {
        var task = TaskId.New();
        Decide(task, TaskId.New(), ComparisonResult.LeftWins, 1);
        SaveRanks(task);

        CreateService().GetDecisionTrail(Period, task);

        Assert.Single(_ranks.GetDecisions(Period.Key));
        Assert.Single(_ranks.GetRanks(Period.Key));
    }

    public void Dispose() => _database.Dispose();
}
