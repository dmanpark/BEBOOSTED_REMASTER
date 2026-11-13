namespace BeBoosted.Domain.Prioritization;

/// <summary>
/// The weekly project sort: "If only one project moves forward this week, which should it
/// be?" The same adaptive insertion as the task sort, over projects, ending in dense ranks
/// and tiers in thirds.
/// </summary>
public sealed class ProjectComparisonSession
{
    private readonly ComparisonEngine<ProjectId> _engine;

    public ProjectComparisonSession(PlanningPeriod period, IEnumerable<ProjectId> candidates)
        : this(period, [], candidates)
    {
    }

    /// <summary>
    /// Starts from the saved project order (tied projects grouped together) and places only
    /// <paramref name="candidates"/> into it. Candidates already in the seed are ignored.
    /// </summary>
    public ProjectComparisonSession(
        PlanningPeriod period,
        IEnumerable<IReadOnlyList<ProjectId>> seedOrder,
        IEnumerable<ProjectId> candidates)
    {
        Period = period;
        _engine = new ComparisonEngine<ProjectId>(
            seedOrder, candidates, "Project Sort needs at least one project.");
    }

    public PlanningPeriod Period { get; }

    /// <summary>
    /// A sort that asks every comparison again and uses none of the period's earlier answers:
    /// completing it replaces those answers instead of adding to them.
    /// </summary>
    public bool IsFromScratch { get; init; }

    /// <summary>The question currently on screen; null when the ordering is fully resolved.</summary>
    public (ProjectId Left, ProjectId Right)? CurrentComparison => _engine.CurrentComparison;

    public bool IsComplete => _engine.IsComplete;

    /// <summary>1-based number of the comparison being asked (or of the last one when complete).</summary>
    public int ComparisonNumber => _engine.ComparisonNumber;

    public int AnsweredCount => _engine.AnsweredCount;

    public bool CanUndo => _engine.CanUndo;

    /// <summary>Pairs answered so far, in order — persisted when the session completes.</summary>
    public IReadOnlyList<(ProjectId Left, ProjectId Right, ComparisonResult Result)> Decisions
        => _engine.Decisions;

    /// <summary>Estimated completeness in [0,1] for the progress strip; exactly 1 when resolved.</summary>
    public double Progress => _engine.Progress;

    public void Record(ComparisonResult result) => _engine.Record(result);

    /// <summary>Reverts the latest comparison. Returns false when there is nothing to undo.</summary>
    public bool Undo() => _engine.Undo();

    /// <summary>Dense ordinal ranks and tiers in thirds, exactly as the task sort builds them.</summary>
    public IReadOnlyList<ProjectRank> BuildRanking()
        => _engine.BuildRanking().Select(r => new ProjectRank(r.Id, r.Rank, r.Tier)).ToList();
}
