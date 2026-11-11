namespace BeBoosted.Domain.Prioritization;

/// <summary>
/// The adaptive pairwise comparison flow (Beli-inspired). Tasks are placed one at a time
/// by binary insertion among the already-ordered groups, so every question is maximally
/// informative and the total stays near n·log n. "Too tough to decide" records a real
/// tie: the task joins the pivot's group and both share the ordinal rank.
///
/// The session is a pure, deterministic function of (candidates, answers): undo pops the
/// last answer and replays, which keeps undo trivially correct. The insertion core lives
/// in <see cref="ComparisonEngine{TId}"/>, shared with the project sort.
/// </summary>
public sealed class ComparisonSession
{
    private readonly ComparisonEngine<TaskId> _engine;

    public ComparisonSession(PlanningPeriod period, IEnumerable<TaskId> candidates)
        : this(period, [], candidates)
    {
    }

    /// <summary>
    /// Starts from an existing ordering (tied tasks grouped together) and places only
    /// <paramref name="candidates"/> into it. An empty seed is the from-scratch sort.
    /// Candidates already present in the seed are ignored — the seed places them.
    /// </summary>
    public ComparisonSession(
        PlanningPeriod period,
        IEnumerable<IReadOnlyList<TaskId>> seedOrder,
        IEnumerable<TaskId> candidates)
    {
        Period = period;
        _engine = new ComparisonEngine<TaskId>(
            seedOrder, candidates, "Priority Sort needs at least one task.");
    }

    public PlanningPeriod Period { get; }

    /// <summary>The question currently on screen; null when the ordering is fully resolved.</summary>
    public (TaskId Left, TaskId Right)? CurrentComparison => _engine.CurrentComparison;

    public bool IsComplete => _engine.IsComplete;

    /// <summary>1-based number of the comparison being asked (or of the last one when complete).</summary>
    public int ComparisonNumber => _engine.ComparisonNumber;

    public int AnsweredCount => _engine.AnsweredCount;

    public bool CanUndo => _engine.CanUndo;

    /// <summary>Pairs answered so far, in order — persisted when the session finishes.</summary>
    public IReadOnlyList<(TaskId Left, TaskId Right, ComparisonResult Result)> Decisions => _engine.Decisions;

    /// <summary>
    /// Estimated completeness in [0,1] for the progress strip. An estimate of remaining
    /// informative questions — never a fabricated precise score. It generally rises with
    /// each answer and reaches exactly 1 when the ordering is resolved.
    /// </summary>
    public double Progress => _engine.Progress;

    public void Record(ComparisonResult result) => _engine.Record(result);

    /// <summary>Reverts the latest comparison. Returns false when there is nothing to undo.</summary>
    public bool Undo() => _engine.Undo();

    /// <summary>
    /// Ranks from the resolved ordering. Available at any time ("Build my plan now"):
    /// tasks not yet placed share the trailing ordinal. Dense ranking (1, 2, 2, 3);
    /// tiers split the list into rough thirds without ever splitting a tied group.
    /// </summary>
    public IReadOnlyList<PriorityRank> BuildRanking()
        => _engine.BuildRanking().Select(r => new PriorityRank(r.Id, r.Rank, r.Tier)).ToList();
}
