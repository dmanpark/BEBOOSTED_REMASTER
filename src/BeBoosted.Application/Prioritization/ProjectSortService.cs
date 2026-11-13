using BeBoosted.Application.Abstractions;
using BeBoosted.Domain;
using BeBoosted.Domain.Prioritization;

namespace BeBoosted.Application.Prioritization;

/// <summary>
/// The weekly project sort: "If only one project moves forward this week, which should it
/// be?" Its result is a per-week project tier the scheduler uses only to break ties between
/// tasks the user did not order. Never derived from data; never a score.
/// </summary>
public sealed class ProjectSortService(IProjectPrioritizationRepository repository, IClock clock)
{
    /// <summary>
    /// A sort that asks only about projects new to the period's saved order: the saved order,
    /// pruned to <paramref name="liveProjects"/> (projects with an open task), seeds the
    /// session. Returns null when no live project is missing from the saved order, so there
    /// is nothing to ask. With no saved order this is a full first sort.
    /// </summary>
    public ProjectComparisonSession? StartIncrementalSession(
        PlanningPeriod period, IReadOnlyList<ProjectId> liveProjects)
    {
        var saved = repository.GetRanks(period.Key);
        var ranked = saved.Select(r => r.ProjectId).ToHashSet();
        var fresh = liveProjects.Distinct().Where(id => !ranked.Contains(id)).ToList();
        if (fresh.Count == 0)
        {
            return null;
        }

        var live = liveProjects.ToHashSet();
        var seed = saved
            .Where(r => live.Contains(r.ProjectId))
            .GroupBy(r => r.Rank)
            .OrderBy(g => g.Key)
            .Select(g => (IReadOnlyList<ProjectId>)g.Select(r => r.ProjectId).ToList())
            .ToList();
        return new ProjectComparisonSession(period, seed, fresh);
    }

    /// <summary>
    /// A sort from scratch over every project in <paramref name="liveProjects"/>: it asks
    /// every comparison again and uses none of the period's saved order or earlier answers.
    /// Nothing is written until it completes.
    /// </summary>
    public ProjectComparisonSession StartFullSession(
        PlanningPeriod period, IReadOnlyList<ProjectId> liveProjects)
        => new(period, liveProjects.Distinct()) { IsFromScratch = true };

    /// <summary>
    /// Persists a finished session in one transaction: its ranking replaces the period's
    /// project order, and its answers append to the period's history, or, for a sort from
    /// scratch, replace it. A failure keeps both exactly as they were.
    /// </summary>
    public IReadOnlyList<ProjectRank> Complete(ProjectComparisonSession session)
    {
        var decisions = session.Decisions
            .Select(d => new ProjectComparisonDecision(session.Period, d.Left, d.Right, d.Result, clock.Now))
            .ToList();
        var ranking = session.BuildRanking();
        if (session.IsFromScratch)
        {
            repository.ReplaceSessionResult(session.Period.Key, decisions, ranking);
        }
        else
        {
            repository.SaveSessionResult(session.Period.Key, decisions, ranking);
        }

        return ranking;
    }

    /// <summary>Each ranked project's tier for the period; empty when the period has no sort.</summary>
    public IReadOnlyDictionary<ProjectId, PlanningTier> GetTierLookup(PlanningPeriod period)
        => repository.GetRanks(period.Key).ToDictionary(r => r.ProjectId, r => r.Tier);
}
