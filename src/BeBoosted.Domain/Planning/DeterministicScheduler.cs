using System.Globalization;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Domain.Planning;

/// <summary>A task the scheduler could not place, with a user-readable reason.</summary>
public sealed record UnplacedTask(TaskId TaskId, string Title, string Reason);

public sealed record SchedulerResult(IReadOnlyList<ProposedBlock> Blocks, IReadOnlyList<UnplacedTask> Unplaced);

/// <summary>
/// Deterministic first-fit planner. Subjective importance comes from Priority Sort
/// ranks; deadlines, durations, existing schedules, and open time decide feasibility.
/// Long tasks split into sessions of at most 90 minutes. The planner never overlaps
/// existing blocks or other proposals, and produces user-relevant Why evidence per block.
/// </summary>
public static class DeterministicScheduler
{
    public static readonly TimeOnly WindowStart = new(8, 0);
    public static readonly TimeOnly WindowEnd = new(21, 0);
    public static readonly TimeSpan MaxSession = TimeSpan.FromMinutes(90);
    public static readonly TimeSpan MinSession = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromMinutes(30);
    private const int SnapMinutes = 15;

    /// <summary>Orders after Can wait: a task whose project has no tier, or that has no project.</summary>
    private const int NoTierKey = 3;

    /// <summary>
    /// A calibration ratio is an overrun factor: a Done session only says its planned time
    /// sufficed, never that it was too much. The planner only ever lengthens, and only when
    /// a task's ratio is strictly above this.
    /// </summary>
    private const double CalibrationThreshold = 1.15;

    public static SchedulerResult Plan(
        IReadOnlyList<TaskItem> candidates,
        IReadOnlyList<BlockOccurrence> existing,
        IReadOnlyDictionary<TaskId, PriorityRank> ranks,
        DateOnly periodStart,
        DateOnly periodEnd,
        DateOnly today,
        TimeOnly now,
        IReadOnlyDictionary<ProjectId?, double>? calibration = null,
        Func<TaskId, string?>? projectNameFor = null,
        IReadOnlyDictionary<TaskId, Coverage>? coverage = null,
        IReadOnlyDictionary<ProjectId, PlanningTier>? projectTiers = null)
    {
        // Rank first (subjective priority), then deadline, then capture order — deterministic.
        // The week's project tier breaks ties only among tasks that share a rank or have none
        // (Protect now, Advance next, Can wait, then no tier), so it never moves a task across
        // a rank the user set. Coverage only breaks ties among unranked tasks that share a
        // deadline: the one with the larger shortfall goes first. A task with a rank is never
        // reordered by coverage.
        var ordered = candidates
            .OrderBy(t => RankKey(ranks, t))
            .ThenBy(t => TierKey(projectTiers, t))
            .ThenBy(t => t.Deadline ?? DateOnly.MaxValue)
            .ThenBy(t => ranks.ContainsKey(t.Id) ? 0 : -ShortfallMinutes(coverage, t.Id))
            .ThenBy(t => t.CreatedAt)
            .ToList();

        var busy = new Dictionary<DateOnly, List<(TimeOnly Start, TimeOnly End)>>();
        foreach (var occurrence in existing)
        {
            Busy(busy, occurrence.Date).Add((occurrence.StartTime, occurrence.EndTime));
        }

        // Tied tasks share a rank, so group before keying.
        var titleByRank = ordered
            .Where(t => ranks.ContainsKey(t.Id))
            .GroupBy(t => ranks[t.Id].Rank)
            .ToDictionary(g => g.Key, g => g.First().Title);
        var tierDecided = TierDecidedPlacements(ordered, ranks, projectTiers);

        var blocks = new List<ProposedBlock>();
        var unplaced = new List<UnplacedTask>();

        foreach (var task in ordered)
        {
            var sizing = SizeFor(task, calibration);
            var sessions = SplitIntoSessions(sizing.Planned);
            var placed = new List<ProposedBlock>();
            var fits = true;

            foreach (var session in sessions)
            {
                var slot = FindFirstSlot(task, session, busy, periodStart, periodEnd, today, now);
                if (slot is not { } found)
                {
                    fits = false;
                    break;
                }

                Busy(busy, found.Date).Add((found.Start, found.Start.Add(session)));
                placed.Add(new ProposedBlock(
                    CalendarBlockId.New(),
                    task.Id,
                    found.Date,
                    found.Start,
                    found.Start.Add(session),
                    BuildWhy(
                        task,
                        sizing,
                        sessions.Count,
                        ranks,
                        titleByRank,
                        projectNameFor,
                        tierDecided.Contains(task.Id) ? TierOf(projectTiers, task) : null),
                    sessions.Count > 1
                        ? string.Create(CultureInfo.InvariantCulture, $"Session {placed.Count + 1} of {sessions.Count}")
                        : null));
            }

            if (fits)
            {
                blocks.AddRange(placed);
            }
            else
            {
                // Roll back partial sessions so shorter, lower-ranked work can use the space.
                foreach (var partial in placed)
                {
                    Busy(busy, partial.Date).Remove((partial.StartTime, partial.EndTime));
                }

                unplaced.Add(new UnplacedTask(task.Id, task.Title, UnplacedReason(task, sizing.Planned)));
            }
        }

        return new SchedulerResult(blocks, unplaced);
    }

    /// <summary>A task's rank, with every unranked task sharing one key after all ranks.</summary>
    private static int RankKey(IReadOnlyDictionary<TaskId, PriorityRank> ranks, TaskItem task)
        => ranks.TryGetValue(task.Id, out var rank) ? rank.Rank : int.MaxValue;

    /// <summary>The task's project tier this week, if its project has one.</summary>
    private static PlanningTier? TierOf(
        IReadOnlyDictionary<ProjectId, PlanningTier>? projectTiers, TaskItem task)
        => projectTiers is not null
            && task.ProjectId is { } projectId
            && projectTiers.TryGetValue(projectId, out var tier)
                ? tier
                : null;

    /// <summary>Protect now, Advance next, Can wait, then no tier (a task without a project included).</summary>
    private static int TierKey(IReadOnlyDictionary<ProjectId, PlanningTier>? projectTiers, TaskItem task)
        => TierOf(projectTiers, task) is { } tier ? (int)tier : NoTierKey;

    /// <summary>
    /// The tasks whose placement the project tier decided, and which say so. The tier decided
    /// a task's placement when another candidate shares its rank key (the same user rank, or
    /// both unranked) and has a different tier key (another tier, or none): between those two
    /// the tier was the comparison that ordered them, before deadline, shortfall or capture
    /// order were consulted. Only a Protect-now or Advance-next task states it; a Can-wait
    /// task, an untiered task, and every task whose rank group shares one tier keep the
    /// existing line.
    /// </summary>
    private static HashSet<TaskId> TierDecidedPlacements(
        IReadOnlyList<TaskItem> ordered,
        IReadOnlyDictionary<TaskId, PriorityRank> ranks,
        IReadOnlyDictionary<ProjectId, PlanningTier>? projectTiers)
    {
        var decided = new HashSet<TaskId>();
        foreach (var group in ordered.GroupBy(t => RankKey(ranks, t)))
        {
            // With two or more tier keys in the group, every task differs from at least one other.
            if (group.Select(t => TierKey(projectTiers, t)).Distinct().Count() < 2)
            {
                continue;
            }

            foreach (var task in group)
            {
                if (TierOf(projectTiers, task) is PlanningTier.ProtectNow or PlanningTier.AdvanceNext)
                {
                    decided.Add(task.Id);
                }
            }
        }

        return decided;
    }

    private static int ShortfallMinutes(IReadOnlyDictionary<TaskId, Coverage>? coverage, TaskId taskId)
        => coverage is not null && coverage.TryGetValue(taskId, out var found)
            ? found.ShortfallMinutes
            : 0;

    private static List<(TimeOnly Start, TimeOnly End)> Busy(
        Dictionary<DateOnly, List<(TimeOnly, TimeOnly)>> busy, DateOnly date)
    {
        if (!busy.TryGetValue(date, out var list))
        {
            busy[date] = list = [];
        }

        return list;
    }

    internal static List<TimeSpan> SplitIntoSessions(TimeSpan total)
    {
        var sessions = new List<TimeSpan>();
        var remaining = total;
        while (remaining > MaxSession)
        {
            sessions.Add(MaxSession);
            remaining -= MaxSession;
        }

        if (remaining >= MinSession)
        {
            sessions.Add(remaining);
        }
        else if (sessions.Count > 0)
        {
            sessions[^1] += remaining;
        }
        else
        {
            sessions.Add(MinSession);
        }

        return sessions;
    }

    private static (DateOnly Date, TimeOnly Start)? FindFirstSlot(
        TaskItem task,
        TimeSpan duration,
        Dictionary<DateOnly, List<(TimeOnly Start, TimeOnly End)>> busy,
        DateOnly periodStart,
        DateOnly periodEnd,
        DateOnly today,
        TimeOnly now)
    {
        var firstDay = periodStart < today ? today : periodStart;
        if (task.Constraints?.NotBefore is { } notBefore && notBefore > firstDay)
        {
            firstDay = notBefore;
        }

        var lastDay = task.Deadline is { } deadline && deadline < periodEnd ? deadline : periodEnd;

        for (var date = firstDay; date <= lastDay; date = date.AddDays(1))
        {
            var windowStart = task.Constraints?.EarliestTime is { } earliest && earliest > WindowStart
                ? earliest
                : WindowStart;
            var windowEnd = task.Constraints?.LatestTime is { } latest && latest < WindowEnd
                ? latest
                : WindowEnd;
            if (date == today && now > windowStart)
            {
                windowStart = Snap(now);
            }

            if (windowStart >= windowEnd)
            {
                continue;
            }

            var occupied = busy.TryGetValue(date, out var list)
                ? list.OrderBy(b => b.Start).ToList()
                : [];

            var cursor = windowStart;
            foreach (var (busyStart, busyEnd) in occupied)
            {
                if (busyEnd <= cursor)
                {
                    continue;
                }

                if (busyStart >= windowEnd)
                {
                    break;
                }

                if (busyStart > cursor && busyStart - cursor >= duration)
                {
                    return (date, cursor);
                }

                if (busyEnd > cursor)
                {
                    cursor = Snap(busyEnd);
                }
            }

            if (cursor < windowEnd && windowEnd - cursor >= duration)
            {
                return (date, cursor);
            }
        }

        return null;
    }

    private static TimeOnly Snap(TimeOnly time)
    {
        var minutes = (int)Math.Ceiling(time.ToTimeSpan().TotalMinutes / SnapMinutes) * SnapMinutes;
        return TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(Math.Min(minutes, (24 * 60) - 1)));
    }

    private static WhyEvidence BuildWhy(
        TaskItem task,
        DurationSizing sizing,
        int sessionCount,
        IReadOnlyDictionary<TaskId, PriorityRank> ranks,
        IReadOnlyDictionary<int, string> titleByRank,
        Func<TaskId, string?>? projectNameFor,
        PlanningTier? decidingTier)
    {
        var durationText = sizing.Ratio is { } ratio
            ? CalibratedWhy(task, sizing, ratio, projectNameFor)
            : sessionCount > 1
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"{sessionCount} sessions · {DurationText.Format(sizing.Planned)} total")
                : DurationText.Format(sizing.Planned);

        string? priorityText = null;
        var projectName = decidingTier is null || task.ProjectId is null
            ? null
            : projectNameFor?.Invoke(task.Id);
        if (decidingTier is { } tier && projectName is { Length: > 0 })
        {
            priorityText = tier == PlanningTier.ProtectNow
                ? string.Create(CultureInfo.InvariantCulture, $"{projectName} protected this week")
                : string.Create(CultureInfo.InvariantCulture, $"{projectName} advancing this week");
        }
        else if (ranks.TryGetValue(task.Id, out var rank))
        {
            var below = titleByRank.TryGetValue(rank.Rank + 1, out var nextTitle)
                ? $" · above {nextTitle}"
                : string.Empty;
            priorityText = string.Create(CultureInfo.InvariantCulture, $"Rank #{rank.Rank}{below}");
        }

        return new WhyEvidence(
            task.Deadline?.ToString("dddd, MMM d", CultureInfo.CurrentCulture),
            durationText,
            priorityText,
            "First uninterrupted open stretch",
            Source: null);
    }

    private static DurationSizing SizeFor(
        TaskItem task,
        IReadOnlyDictionary<ProjectId?, double>? calibration)
    {
        var estimate = task.EstimatedDuration ?? DefaultDuration;
        if (calibration is null
            || !calibration.TryGetValue(task.ProjectId, out var ratio)
            || ratio <= CalibrationThreshold)
        {
            return new DurationSizing(estimate, estimate, null);
        }

        var roundedMinutes = Math.Round(
            estimate.TotalMinutes * ratio / SnapMinutes,
            MidpointRounding.AwayFromZero) * SnapMinutes;
        var cappedMinutes = Math.Min(roundedMinutes, estimate.TotalMinutes * 3);
        var plannedMinutes = Math.Max(cappedMinutes, MinSession.TotalMinutes);
        var planned = TimeSpan.FromMinutes(plannedMinutes);

        // Calibration only ever lengthens. Rounding to the 15-minute grid can absorb the
        // adjustment, or even land below an estimate that is not a multiple of 15; then
        // the task is planned exactly as if uncalibrated, with the plain Why line.
        return planned <= estimate
            ? new DurationSizing(estimate, estimate, null)
            : new DurationSizing(estimate, planned, ratio);
    }

    private static string CalibratedWhy(
        TaskItem task,
        DurationSizing sizing,
        double ratio,
        Func<TaskId, string?>? projectNameFor)
    {
        var projectName = task.ProjectId is null ? null : projectNameFor?.Invoke(task.Id);
        var owner = projectName is { Length: > 0 }
            ? string.Create(CultureInfo.InvariantCulture, $"your {projectName} sessions")
            : "your sessions";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Planned {DurationText.Format(sizing.Planned)} for a {DurationText.Format(sizing.Estimate)} estimate · "
            + $"{owner} run about {ratio:0.0}× estimate");
    }

    /// <summary>Why a task stays unplaced; its duration is written as the Why line writes one.</summary>
    private static string UnplacedReason(TaskItem task, TimeSpan plannedDuration)
    {
        var duration = DurationText.Format(plannedDuration);
        return task.Deadline is { } deadline
            ? string.Create(
                CultureInfo.CurrentCulture,
                $"no open slot before {deadline:ddd} fits {duration}")
            : string.Create(CultureInfo.CurrentCulture, $"no open slot fits {duration}");
    }

    private sealed record DurationSizing(TimeSpan Estimate, TimeSpan Planned, double? Ratio);
}
