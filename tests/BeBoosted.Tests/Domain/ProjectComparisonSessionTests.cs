using BeBoosted.Domain;
using BeBoosted.Domain.Prioritization;

namespace BeBoosted.Tests.Domain;

/// <summary>
/// The project sort runs on the same engine as the task sort; these mirror the task
/// session's seeded, tie, undo, and incremental facts over project ids.
/// </summary>
public sealed class ProjectComparisonSessionTests
{
    private static readonly PlanningPeriod Week = PlanningPeriod.ForWeek(new DateOnly(2026, 8, 11));

    private static List<ProjectId> Ids(int count)
        => Enumerable.Range(0, count).Select(_ => ProjectId.New()).ToList();

    private static IReadOnlyList<IReadOnlyList<ProjectId>> Seed(params ProjectId[] ids)
        => ids.Select(id => (IReadOnlyList<ProjectId>)new[] { id }).ToList();

    [Fact]
    public void TwoProjects_ResolveWithOneComparison_AndCarryThePeriod()
    {
        var ids = Ids(2);
        var session = new ProjectComparisonSession(Week, ids);

        Assert.Equal(Week, session.Period);
        Assert.Equal((ids[1], ids[0]), session.CurrentComparison);

        session.Record(ComparisonResult.LeftWins);

        Assert.True(session.IsComplete);
        Assert.Equal(
            [(ids[1], 1, PlanningTier.ProtectNow), (ids[0], 2, PlanningTier.AdvanceNext)],
            session.BuildRanking().Select(r => (r.ProjectId, r.Rank, r.Tier)));
        Assert.Equal([(ids[1], ids[0], ComparisonResult.LeftWins)], session.Decisions);
    }

    [Fact]
    public void Tie_SharesAnOrdinalRank_AndRanksStayDense()
    {
        var ids = Ids(4);
        var session = new ProjectComparisonSession(Week, ids);
        session.Record(ComparisonResult.RightWins); // B vs A → A stays first
        session.Record(ComparisonResult.LeftWins);  // C vs B → C above B
        session.Record(ComparisonResult.Tie);       // C vs A → C joins A's group
        session.Record(ComparisonResult.RightWins); // D vs B → D last

        Assert.True(session.IsComplete);
        var byProject = session.BuildRanking().ToDictionary(r => r.ProjectId, r => r.Rank);
        Assert.Equal(1, byProject[ids[0]]);
        Assert.Equal(1, byProject[ids[2]]);
        Assert.Equal(2, byProject[ids[1]]);
        Assert.Equal(3, byProject[ids[3]]);
    }

    [Fact]
    public void Undo_RestoresThePreviousQuestionExactly()
    {
        var ids = Ids(4);
        var session = new ProjectComparisonSession(Week, ids);
        session.Record(ComparisonResult.LeftWins);
        var questionBefore = session.CurrentComparison;
        session.Record(ComparisonResult.RightWins);

        Assert.True(session.CanUndo);
        Assert.True(session.Undo());

        Assert.Equal(questionBefore, session.CurrentComparison);
        Assert.Equal(1, session.AnsweredCount);
        Assert.Equal(2, session.ComparisonNumber);
        Assert.Single(session.Decisions);
    }

    [Fact]
    public void Undo_WithNoAnswers_ReturnsFalse()
        => Assert.False(new ProjectComparisonSession(Week, Ids(2)).Undo());

    [Fact]
    public void SeededSession_InsertingOneProject_PreservesTheExistingOrder()
    {
        var ids = Ids(4); // A, B, C already ordered; D gained its first open task
        var session = new ProjectComparisonSession(Week, Seed(ids[0], ids[1], ids[2]), [ids[3]]);

        Assert.Equal((ids[3], ids[1]), session.CurrentComparison);
        while (!session.IsComplete)
        {
            session.Record(ComparisonResult.RightWins);
        }

        var byProject = session.BuildRanking().ToDictionary(r => r.ProjectId, r => r.Rank);
        Assert.Equal(1, byProject[ids[0]]);
        Assert.Equal(2, byProject[ids[1]]);
        Assert.Equal(3, byProject[ids[2]]);
        Assert.Equal(4, byProject[ids[3]]);
    }

    [Fact]
    public void SeededSession_WithNothingToInsert_AsksNothing_AndIgnoresSeededCandidates()
    {
        var ids = Ids(2);
        var session = new ProjectComparisonSession(Week, Seed(ids[0], ids[1]), [ids[0]]);

        Assert.True(session.IsComplete);
        Assert.Equal(1, session.Progress);
        Assert.Equal(
            [(ids[0], 1), (ids[1], 2)],
            session.BuildRanking().Select(r => (r.ProjectId, r.Rank)));
    }

    [Fact]
    public void Tiers_SplitIntoThirds()
    {
        var ids = Ids(3);
        var session = new ProjectComparisonSession(Week, ids);
        session.Record(ComparisonResult.RightWins);
        session.Record(ComparisonResult.RightWins);

        Assert.Equal(
            [PlanningTier.ProtectNow, PlanningTier.AdvanceNext, PlanningTier.CanWait],
            session.BuildRanking().OrderBy(r => r.Rank).Select(r => r.Tier));
    }

    [Fact]
    public void EmptySeedAndCandidates_AreRejected()
        => Assert.Throws<DomainException>(() => new ProjectComparisonSession(Week, [], []));
}
