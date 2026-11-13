using BeBoosted.Application.Abstractions;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Application.Calendar;

/// <summary>
/// Answers "is enough time on the calendar before this is due?" for open tasks with a
/// deadline and an estimate. Reads session outcomes, occurrence completions and occurrence
/// exceptions, never the outcome ledger.
/// </summary>
public sealed class CoverageService(
    ICalendarBlockRepository blocks,
    IOccurrenceCompletionRepository completions,
    IOccurrenceExceptionRepository exceptions,
    IClock clock)
{
    /// <summary>An uncovered task due within this many days (or overdue) is underfunded.</summary>
    public const int UnderfundedHorizonDays = 14;

    /// <summary>
    /// Null when the task is completed or has no deadline or estimate. Remaining work is
    /// the estimate less the Done minutes recorded after the most recent Needs-more-time
    /// outcome (all of them when there is none); pending is the unresolved one-off sessions
    /// dated on or before the deadline plus the uncompleted repeating occurrences from today
    /// through the deadline. A repeating occurrence counts as it sits now: a skipped one is
    /// absent, a moved one counts its own length at its shown date, and a completed one is
    /// found by its original date and counts its own length as done. Pending minutes past the
    /// most a <see cref="Coverage"/> holds (a long session every day to a very distant
    /// deadline) read as that most, which covers any estimate.
    /// </summary>
    public Coverage? For(TaskItem task)
    {
        if (task.IsCompleted
            || task.Deadline is not { } deadline
            || task.EstimatedDuration is not { } estimate)
        {
            return null;
        }

        var sessions = blocks.GetForTask(task.Id)
            .Where(block => block is { Kind: BlockKind.TaskSession, IsExternal: false })
            .ToList();
        var oneOffs = sessions.Where(block => block.Recurrence is null).ToList();
        var repeating = sessions.Where(block => block.Recurrence is not null).ToList();

        var lastNeedsMoreTime = oneOffs
            .Where(block => block.Outcome == BlockOutcome.NeedsMoreTime)
            .Select(block => block.OutcomeRecordedAt)
            .Max();

        var doneMinutes = oneOffs
            .Where(block => block.Outcome == BlockOutcome.Done
                && IsAfter(block.OutcomeRecordedAt, lastNeedsMoreTime))
            .Sum(Minutes);
        long pendingMinutes = oneOffs
            .Where(block => block.Outcome == BlockOutcome.None && block.Date <= deadline)
            .Sum(Minutes);

        foreach (var block in repeating)
        {
            var completed = completions.GetForBlock(block.Id)
                .ToDictionary(completion => completion.OccurrenceDate);
            var blockExceptions = exceptions.GetForBlock(block.Id);
            doneMinutes += completed.Values
                .Where(completion => IsAfter(completion.CompletedAt, lastNeedsMoreTime))
                .Sum(completion => Minutes(
                    OccurrenceExpansion.At(block, blockExceptions, completion.OccurrenceDate).Duration));
            // Summed as they come: a sum needs no order, and no list of them is built.
            pendingMinutes += OccurrenceExpansion.Enumerate(block, blockExceptions, clock.Today, deadline)
                .Where(occurrence => !completed.ContainsKey(occurrence.OriginalDate))
                .Sum(occurrence => (long)Minutes(occurrence.Duration));
        }

        return new Coverage(
            (int)Math.Min(pendingMinutes, int.MaxValue),
            checked((int)estimate.TotalMinutes) - doneMinutes,
            deadline);
    }

    /// <summary>
    /// Not covered, and due within <see cref="UnderfundedHorizonDays"/> days of today. An
    /// overdue task that is not covered is underfunded.
    /// </summary>
    public bool IsUnderfunded(TaskItem task)
        => For(task) is { IsCovered: false } coverage
            && coverage.Deadline.DayNumber - clock.Today.DayNumber <= UnderfundedHorizonDays;

    /// <summary>Coverage for every task that has one; tasks without are omitted.</summary>
    public IReadOnlyDictionary<TaskId, Coverage> ForAll(IReadOnlyList<TaskItem> tasks)
    {
        var result = new Dictionary<TaskId, Coverage>();
        foreach (var task in tasks)
        {
            if (For(task) is { } coverage)
            {
                result[task.Id] = coverage;
            }
        }

        return result;
    }

    /// <summary>Everything counts when no Needs-more-time instant bounds it.</summary>
    private static bool IsAfter(DateTimeOffset? recorded, DateTimeOffset? boundary)
        => boundary is not { } instant || recorded > instant;

    private static int Minutes(CalendarBlock block) => Minutes(block.Duration);

    private static int Minutes(TimeSpan duration) => checked((int)duration.TotalMinutes);
}
