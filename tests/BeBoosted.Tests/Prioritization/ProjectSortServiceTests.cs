using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Prioritization;
using BeBoosted.Domain;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Prioritization;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Prioritization;

/// <summary>
/// The weekly project sort over real SQLite, re-read through fresh repositories: an
/// incremental re-sort asks only about projects new to the saved order, and completing
/// writes the answers and the order in one transaction.
/// </summary>
public sealed class ProjectSortServiceTests : IDisposable
{
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now { get; } = new(2026, 8, 11, 14, 10, 0, TimeSpan.FromHours(-7));

        public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);
    }

    private static readonly PlanningPeriod Week = PlanningPeriod.ForWeek(new DateOnly(2026, 8, 11));
    private static readonly PlanningPeriod NextWeek = PlanningPeriod.ForWeek(new DateOnly(2026, 8, 18));

    private readonly TempDatabase _database = new();
    private readonly FixedClock _clock = new();
    private readonly SqliteProjectRepository _projects;
    private readonly SqliteProjectPrioritizationRepository _ranks;

    public ProjectSortServiceTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _projects = new SqliteProjectRepository(_database.Factory);
        _ranks = new SqliteProjectPrioritizationRepository(_database.Factory);
    }

    private ProjectSortService CreateService() => new(_ranks, _clock);

    private ProjectId AddProject(string name)
    {
        var project = Project.Create(name, ProjectPalette.ColorFor(0), _clock.Now);
        _projects.Add(project);
        return project.Id;
    }

    private Dictionary<ProjectId, int> RestartedRanks(PlanningPeriod period)
        => new SqliteProjectPrioritizationRepository(_database.Factory)
            .GetRanks(period.Key)
            .ToDictionary(r => r.ProjectId, r => r.Rank);

    private void SaveOrder(params ProjectId[] inOrder)
        => _ranks.ReplaceRanks(
            Week.Key,
            [.. inOrder.Select((id, index) => new ProjectRank(
                id,
                index + 1,
                index == 0 ? PlanningTier.ProtectNow
                    : index == 1 ? PlanningTier.AdvanceNext
                        : PlanningTier.CanWait))]);

    private static void AnswerAll(ProjectComparisonSession session, ComparisonResult result)
    {
        while (!session.IsComplete)
        {
            session.Record(result);
        }
    }

    [Fact]
    public void StartIncrementalSession_WithNoSavedOrder_AsksAboutEveryLiveProject()
    {
        var deca = AddProject("DECA");
        var thesis = AddProject("Thesis");
        var spanish = AddProject("Spanish");

        var session = CreateService().StartIncrementalSession(Week, [deca, thesis, spanish]);

        Assert.NotNull(session);
        Assert.Equal(Week, session.Period);
        Assert.False(session.IsComplete);
        AnswerAll(session, ComparisonResult.RightWins);
        CreateService().Complete(session);
        Assert.Equal(
            new Dictionary<ProjectId, int> { [deca] = 1, [thesis] = 2, [spanish] = 3 },
            RestartedRanks(Week));
    }

    [Fact]
    public void StartIncrementalSession_AsksOnlyAboutProjectsNewToTheSavedOrder()
    {
        var deca = AddProject("DECA");
        var thesis = AddProject("Thesis");
        var spanish = AddProject("Spanish");
        SaveOrder(deca, thesis);

        var session = CreateService().StartIncrementalSession(Week, [deca, thesis, spanish]);

        Assert.NotNull(session);
        var asked = 0;
        while (session.CurrentComparison is { } comparison)
        {
            Assert.Equal(spanish, comparison.Left);
            asked++;
            session.Record(ComparisonResult.LeftWins); // the new project keeps winning
        }

        Assert.InRange(asked, 1, 2);
        CreateService().Complete(session);
        Assert.Equal(
            new Dictionary<ProjectId, int> { [spanish] = 1, [deca] = 2, [thesis] = 3 },
            RestartedRanks(Week));
    }

    [Fact]
    public void StartIncrementalSession_DropsSavedProjectsThatNoLongerHaveAnOpenTask()
    {
        var deca = AddProject("DECA");
        var thesis = AddProject("Thesis");
        var spanish = AddProject("Spanish");
        SaveOrder(deca, thesis);

        // Thesis has no open task any more; Spanish gained its first.
        var session = CreateService().StartIncrementalSession(Week, [deca, spanish]);

        Assert.NotNull(session);
        Assert.Equal((spanish, deca), session.CurrentComparison);
        AnswerAll(session, ComparisonResult.RightWins);
        CreateService().Complete(session);
        Assert.Equal(
            new Dictionary<ProjectId, int> { [deca] = 1, [spanish] = 2 },
            RestartedRanks(Week));
    }

    [Fact]
    public void StartIncrementalSession_WithNothingNew_ReportsThatAndWritesNothing()
    {
        var deca = AddProject("DECA");
        var thesis = AddProject("Thesis");
        SaveOrder(deca, thesis);

        Assert.Null(CreateService().StartIncrementalSession(Week, [deca, thesis]));
        Assert.Null(CreateService().StartIncrementalSession(Week, [thesis]));
        Assert.Null(CreateService().StartIncrementalSession(Week, []));
        Assert.Equal(
            new Dictionary<ProjectId, int> { [deca] = 1, [thesis] = 2 },
            RestartedRanks(Week));
    }

    [Fact]
    public void Complete_PersistsTheAnswersStampedNow_AndReturnsTheRanking()
    {
        var deca = AddProject("DECA");
        var thesis = AddProject("Thesis");
        var session = CreateService().StartIncrementalSession(Week, [deca, thesis]);
        Assert.NotNull(session);
        session.Record(ComparisonResult.Tie);

        var ranking = CreateService().Complete(session);

        Assert.Equal(
            [(deca, 1, PlanningTier.ProtectNow), (thesis, 1, PlanningTier.ProtectNow)],
            ranking.Select(r => (r.ProjectId, r.Rank, r.Tier)).OrderBy(r => r.Item1 == deca ? 0 : 1));
        Assert.Equal(
            [new ProjectComparisonDecision(Week, thesis, deca, ComparisonResult.Tie, _clock.Now)],
            new SqliteProjectPrioritizationRepository(_database.Factory).GetDecisions(Week.Key));
        Assert.Empty(RestartedRanks(NextWeek));
    }

    /// <summary>
    /// A seeded project deleted while the sort was open, never asked about: the answers
    /// themselves are writable, but the order is not. The write fails as a whole, so no
    /// answer is kept and the remaining previous order stays exactly as it was.
    /// </summary>
    [Fact]
    public void Complete_WhenTheWriteFails_LeavesThePreviousOrderInPlace()
    {
        var deca = AddProject("DECA");
        var thesis = AddProject("Thesis");
        var latin = AddProject("Latin");
        var spanish = AddProject("Spanish");
        SaveOrder(deca, thesis, latin);
        var session = CreateService().StartIncrementalSession(Week, [deca, thesis, latin, spanish]);
        Assert.NotNull(session);
        AnswerAll(session, ComparisonResult.RightWins); // Spanish below Thesis, then below Latin
        Assert.DoesNotContain(
            session.Decisions, d => d.Left == deca || d.Right == deca);
        _projects.Delete(deca);

        Assert.Throws<SqliteException>(() => CreateService().Complete(session));

        Assert.Empty(new SqliteProjectPrioritizationRepository(_database.Factory).GetDecisions(Week.Key));
        Assert.Equal(
            new Dictionary<ProjectId, int> { [thesis] = 2, [latin] = 3 },
            RestartedRanks(Week));
    }

    [Fact]
    public void GetTierLookup_ReturnsEachRankedProjectsTierForThatPeriodOnly()
    {
        var deca = AddProject("DECA");
        var thesis = AddProject("Thesis");
        var spanish = AddProject("Spanish");
        SaveOrder(deca, thesis, spanish);

        var tiers = CreateService().GetTierLookup(Week);

        Assert.Equal(
            new Dictionary<ProjectId, PlanningTier>
            {
                [deca] = PlanningTier.ProtectNow,
                [thesis] = PlanningTier.AdvanceNext,
                [spanish] = PlanningTier.CanWait,
            },
            tiers);
        Assert.Empty(CreateService().GetTierLookup(NextWeek));
    }

    public void Dispose() => _database.Dispose();
}
