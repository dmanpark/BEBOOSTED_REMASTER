using BeBoosted.Application.Abstractions;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Application.Calendar;

/// <summary>
/// Answers "is enough time on the calendar before this is due?" for open tasks with a
/// deadline and an estimate. Reads session outcomes and occurrence completions only,
/// never the outcome ledger.
/// </summary>
public sealed class CoverageService(
    ICalendarBlockRepository blocks,
    IOccurrenceCompletionRepository completions,
    IClock clock)
{
    /// <summary>An uncovered task due within this many days (or overdue) is underfunded.</summary>
    public const int UnderfundedHorizonDays = 14;

    /// <summary>
    /// Null when the task is completed or has no deadline or estimate. Remaining work is
    /// the estimate less the Done minutes recorded after the most recent Needs-more-time
    /// outcome (all of them when there is none); pending is the unresolved one-off sessions
    /// dated on or before the deadline plus the uncompleted repeating occurrences from today
    /// through the deadline.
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
        var pendingMinutes = oneOffs
            .Where(block => block.Outcome == BlockOutcome.None && block.Date <= deadline)
            .Sum(Minutes);

        foreach (var block in repeating)
        {
            var completed = completions.GetForBlock(block.Id)
                .ToDictionary(completion => completion.OccurrenceDate);
            doneMinutes += completed.Values
                .Where(completion => IsAfter(completion.CompletedAt, lastNeedsMoreTime))
                .Sum(_ => Minutes(block));
            pendingMinutes += Minutes(block) * UncompletedOccurrences(block, deadline, completed);
        }

        return new Coverage(
            pendingMinutes,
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

    private int UncompletedOccurrences(
        CalendarBlock block,
        DateOnly deadline,
        Dictionary<DateOnly, OccurrenceCompletion> completed)
    {
        var count = 0;
        for (var date = clock.Today; date <= deadline; date = date.AddDays(1))
        {
            if (block.OccursOn(date) && !completed.ContainsKey(date))
            {
                count++;
            }

            if (date == DateOnly.MaxValue)
            {
                break;
            }
        }

        return count;
    }

    /// <summary>Everything counts when no Needs-more-time instant bounds it.</summary>
    private static bool IsAfter(DateTimeOffset? recorded, DateTimeOffset? boundary)
        => boundary is not { } instant || recorded > instant;

    private static int Minutes(CalendarBlock block) => checked((int)block.Duration.TotalMinutes);
}
