using BeBoosted.Application.Planning;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Planning;
using BeBoosted.Infrastructure.Prioritization;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Planning;

/// <summary>
/// Planning reads the calendar through <c>GetOccurrences</c>, so it follows skipped and moved
/// occurrences with no change of its own: a skipped occurrence's time is free to plan into,
/// and a moved occurrence's new time is taken.
/// </summary>
public sealed class OccurrenceExceptionPlanningTests : IDisposable
{
    /// <summary>The Thursday after today: a day whose whole planning window is ahead.</summary>
    private static readonly DateOnly Thursday = OccurrenceExceptionFixture.Tuesday.AddDays(2);

    private static readonly TimeOnly WindowStart = new(8, 0);
    private static readonly TimeOnly WindowEnd = new(21, 0);

    private readonly OccurrenceExceptionFixture _world = new();

    private PlanningService Planner()
        => new(
            new SqlitePlanningProposalRepository(_world.Database.Factory),
            new InboxQueryService(_world.Tasks, _world.Blocks),
            new SqlitePrioritizationRepository(_world.Database.Factory),
            _world.Service,
            new SqliteCalendarMutations(_world.Database.Factory),
            _world);

    private PlanDraftResult DraftThursday() => Planner().CreateDraft(PlanningPeriod.ForToday(Thursday));

    [Fact]
    public void ADraft_CanUseTheTimeASkippedOccurrenceFrees()
    {
        // Thursdays fill the whole planning window, so an hour of work has nowhere to go.
        var series = _world.AddSeries(Thursday.AddDays(-14), WindowStart, WindowEnd, DayOfWeek.Thursday);
        var essay = _world.AddTask("Essay draft", estimateMinutes: 60);
        Assert.Equal(essay.Id, Assert.Single(DraftThursday().Unplaced).TaskId);

        _world.Service.SkipOccurrence(series.Id, Thursday);

        var block = Assert.Single(DraftThursday().Proposal.Blocks);
        Assert.Equal(essay.Id, block.TaskId);
        Assert.Equal(Thursday, block.Date);
        Assert.Equal(WindowStart, block.StartTime);
    }

    [Fact]
    public void ADraft_CannotUseTheTimeAMovedOccurrenceNowTakes()
    {
        // A Monday series; next Monday's occurrence is moved onto the whole of Thursday.
        var series = _world.AddSeries(Thursday.AddDays(-10), WindowStart, WindowEnd, DayOfWeek.Monday);
        var essay = _world.AddTask("Essay draft", estimateMinutes: 60);
        Assert.Single(DraftThursday().Proposal.Blocks);

        _world.Service.MoveOccurrence(series.Id, Thursday.AddDays(4), Thursday, WindowStart, WindowEnd);

        var draft = DraftThursday();
        Assert.Empty(draft.Proposal.Blocks);
        Assert.Equal(essay.Id, Assert.Single(draft.Unplaced).TaskId);
    }

    public void Dispose() => _world.Dispose();
}
