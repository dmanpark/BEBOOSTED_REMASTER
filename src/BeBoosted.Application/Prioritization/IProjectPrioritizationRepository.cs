using BeBoosted.Domain.Prioritization;

namespace BeBoosted.Application.Prioritization;

/// <summary>The project sort's answers and resulting order, per planning period.</summary>
public interface IProjectPrioritizationRepository
{
    /// <summary>
    /// Persists a finished project sort as one atomic write: the decisions append to the
    /// period's history and the ranks replace the period's project order together, so a
    /// failure keeps the previous order and no answers for an order that was not saved.
    /// </summary>
    void SaveSessionResult(
        string periodKey,
        IReadOnlyList<ProjectComparisonDecision> decisions,
        IReadOnlyList<ProjectRank> ranks);

    /// <summary>
    /// Persists a project sort from scratch as one atomic write: the period's earlier
    /// decisions are removed, these are written, and the ranks replace the period's project
    /// order. A failure keeps the earlier decisions and order exactly as they were.
    /// </summary>
    void ReplaceSessionResult(
        string periodKey,
        IReadOnlyList<ProjectComparisonDecision> decisions,
        IReadOnlyList<ProjectRank> ranks);

    void AppendDecisions(IReadOnlyList<ProjectComparisonDecision> decisions);

    /// <summary>The period's decisions in the order they were answered.</summary>
    IReadOnlyList<ProjectComparisonDecision> GetDecisions(string periodKey);

    /// <summary>Replaces the project order for the period atomically.</summary>
    void ReplaceRanks(string periodKey, IReadOnlyList<ProjectRank> ranks);

    IReadOnlyList<ProjectRank> GetRanks(string periodKey);
}
