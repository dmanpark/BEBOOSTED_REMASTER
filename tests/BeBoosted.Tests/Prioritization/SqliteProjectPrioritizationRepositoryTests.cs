using BeBoosted.Domain;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Prioritization;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Prioritization;

public sealed class SqliteProjectPrioritizationRepositoryTests : IDisposable
{
    private static readonly PlanningPeriod Week = PlanningPeriod.ForWeek(new DateOnly(2026, 8, 11));
    private static readonly PlanningPeriod NextWeek = PlanningPeriod.ForWeek(new DateOnly(2026, 8, 18));
    private static readonly DateTimeOffset Now = new(2026, 8, 11, 14, 0, 0, TimeSpan.FromHours(-7));

    private readonly TempDatabase _database = new();
    private readonly SqliteProjectRepository _projects;
    private readonly SqliteProjectPrioritizationRepository _repository;

    public SqliteProjectPrioritizationRepositoryTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _projects = new SqliteProjectRepository(_database.Factory);
        _repository = new SqliteProjectPrioritizationRepository(_database.Factory);
    }

    private ProjectId AddProject(string name)
    {
        var project = Project.Create(name, ProjectPalette.ColorFor(0), Now);
        _projects.Add(project);
        return project.Id;
    }

    /// <summary>The state after a restart: a fresh repository over the same file.</summary>
    private SqliteProjectPrioritizationRepository Restarted() => new(_database.Factory);

    [Fact]
    public void Decisions_RoundTripPerPeriod_InTheOrderTheyWereAnswered()
    {
        var deca = AddProject("DECA");
        var thesis = AddProject("Thesis");
        var spanish = AddProject("Spanish");
        _repository.AppendDecisions(
        [
            new ProjectComparisonDecision(Week, thesis, deca, ComparisonResult.RightWins, Now),
            new ProjectComparisonDecision(Week, spanish, deca, ComparisonResult.Tie, Now),
            new ProjectComparisonDecision(NextWeek, deca, thesis, ComparisonResult.LeftWins, Now.AddDays(7)),
        ]);

        var week = Restarted().GetDecisions(Week.Key);

        Assert.Equal(
            [
                new ProjectComparisonDecision(Week, thesis, deca, ComparisonResult.RightWins, Now),
                new ProjectComparisonDecision(Week, spanish, deca, ComparisonResult.Tie, Now),
            ],
            week);
        var next = Assert.Single(Restarted().GetDecisions(NextWeek.Key));
        Assert.Equal(NextWeek, next.Period);
        Assert.Equal(ComparisonResult.LeftWins, next.Result);
    }

    [Fact]
    public void Ranks_AreReplacedPerPeriod()
    {
        var deca = AddProject("DECA");
        var thesis = AddProject("Thesis");
        _repository.ReplaceRanks(Week.Key, [new ProjectRank(deca, 1, PlanningTier.ProtectNow)]);
        _repository.ReplaceRanks(NextWeek.Key, [new ProjectRank(thesis, 1, PlanningTier.ProtectNow)]);

        _repository.ReplaceRanks(
            Week.Key,
            [
                new ProjectRank(thesis, 1, PlanningTier.ProtectNow),
                new ProjectRank(deca, 2, PlanningTier.AdvanceNext),
            ]);

        Assert.Equal(
            [
                new ProjectRank(thesis, 1, PlanningTier.ProtectNow),
                new ProjectRank(deca, 2, PlanningTier.AdvanceNext),
            ],
            Restarted().GetRanks(Week.Key));
        Assert.Equal(thesis, Assert.Single(Restarted().GetRanks(NextWeek.Key)).ProjectId);
    }

    [Fact]
    public void SaveSessionResult_WritesDecisionsAndRanksTogether()
    {
        var deca = AddProject("DECA");
        var thesis = AddProject("Thesis");

        _repository.SaveSessionResult(
            Week.Key,
            [new ProjectComparisonDecision(Week, thesis, deca, ComparisonResult.LeftWins, Now)],
            [new ProjectRank(thesis, 1, PlanningTier.ProtectNow), new ProjectRank(deca, 2, PlanningTier.AdvanceNext)]);

        Assert.Single(Restarted().GetDecisions(Week.Key));
        Assert.Equal(2, Restarted().GetRanks(Week.Key).Count);
    }

    /// <summary>
    /// One atomic write: when the ranks half fails, the answers are not kept and the
    /// previous project order survives.
    /// </summary>
    [Fact]
    public void SaveSessionResult_IsAllOrNothing()
    {
        var deca = AddProject("DECA");
        var thesis = AddProject("Thesis");
        _repository.ReplaceRanks(Week.Key, [new ProjectRank(deca, 1, PlanningTier.ProtectNow)]);

        // The duplicate project violates the ranks primary key after the decisions inserted.
        Assert.ThrowsAny<Exception>(() => _repository.SaveSessionResult(
            Week.Key,
            [new ProjectComparisonDecision(Week, thesis, deca, ComparisonResult.LeftWins, Now)],
            [
                new ProjectRank(thesis, 1, PlanningTier.ProtectNow),
                new ProjectRank(thesis, 2, PlanningTier.AdvanceNext),
            ]));

        Assert.Empty(Restarted().GetDecisions(Week.Key));
        Assert.Equal([new ProjectRank(deca, 1, PlanningTier.ProtectNow)], Restarted().GetRanks(Week.Key));
    }

    [Fact]
    public void DeletingAProject_RemovesItsAnswersAndRanks_AndKeepsTheOthers()
    {
        var deca = AddProject("DECA");
        var thesis = AddProject("Thesis");
        var spanish = AddProject("Spanish");
        _repository.SaveSessionResult(
            Week.Key,
            [
                new ProjectComparisonDecision(Week, thesis, deca, ComparisonResult.LeftWins, Now),
                new ProjectComparisonDecision(Week, deca, spanish, ComparisonResult.RightWins, Now),
                new ProjectComparisonDecision(Week, spanish, thesis, ComparisonResult.Tie, Now),
            ],
            [
                new ProjectRank(thesis, 1, PlanningTier.ProtectNow),
                new ProjectRank(spanish, 1, PlanningTier.ProtectNow),
                new ProjectRank(deca, 2, PlanningTier.CanWait),
            ]);

        _projects.Delete(deca);

        var kept = Assert.Single(Restarted().GetDecisions(Week.Key));
        Assert.Equal((spanish, thesis), (kept.LeftProjectId, kept.RightProjectId));
        var ranked = Restarted().GetRanks(Week.Key).Select(r => r.ProjectId).ToList();
        Assert.Equal(2, ranked.Count);
        Assert.Contains(thesis, ranked);
        Assert.Contains(spanish, ranked);
    }

    public void Dispose() => _database.Dispose();
}
