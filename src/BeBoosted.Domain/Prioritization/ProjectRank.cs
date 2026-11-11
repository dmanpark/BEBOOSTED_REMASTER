namespace BeBoosted.Domain.Prioritization;

/// <summary>
/// A project's week-scoped ordinal from the project sort, with its tier. Like a task rank it
/// is the user's own answer, dense (1, 2, 2, 3), and never a score. It only ever breaks ties
/// between tasks the user did not order.
/// </summary>
public sealed record ProjectRank(ProjectId ProjectId, int Rank, PlanningTier Tier);

/// <summary>One recorded pairwise choice between two projects within a planning period.</summary>
public sealed record ProjectComparisonDecision(
    PlanningPeriod Period,
    ProjectId LeftProjectId,
    ProjectId RightProjectId,
    ComparisonResult Result,
    DateTimeOffset DecidedAt);
