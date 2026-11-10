using System.Collections;
using BeBoosted.Application.Abstractions;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;

namespace BeBoosted.Application.Calendar;

/// <summary>
/// An overrun factor over resolved sessions: demanded ÷ planned minutes, never below 1.0.
/// A Done session only says its planned time sufficed, never that it was too much.
/// </summary>
public sealed record Calibration(double Ratio, int SampleSize);

public sealed record TaskHistory(int PlannedMinutes, int DemandedMinutes, int Sessions);

public sealed record WeekdayRealization(
    DayOfWeek Day,
    int AveragePlannedMinutes,
    int AverageRealizedMinutes,
    int WeeksSampled);

/// <summary>Descriptive planning facts derived from resolved session evidence.</summary>
public sealed class CalibrationService(
    ISessionOutcomeLedger ledger,
    ICalendarBlockRepository blocks,
    IOccurrenceCompletionRepository completions,
    IClock clock)
{
    public const int MinimumSample = 3;
    public const int TrailingWeeks = 8;
    public const int MinimumWeeks = 3;

    private const int DaysPerWeek = 7;

    /// <summary>
    /// The span of <see cref="ForWeeks"/>: the last <see cref="TrailingWeeks"/> (8) complete
    /// Monday–Sunday weeks. The window ends on the Sunday before the current week and starts
    /// this many days earlier, on a Monday. The current week is never included, on any
    /// weekday, so today's sessions are never in it.
    /// </summary>
    public const int CompleteWeeksWindowDays = TrailingWeeks * DaysPerWeek;

    /// <summary>
    /// The span of <see cref="ForWeekday"/>: the <see cref="TrailingWeeks"/> × 7 (56) days
    /// ending yesterday, which holds exactly <see cref="TrailingWeeks"/> of each weekday.
    /// Today is never included, so today's sessions are never in it.
    /// </summary>
    public const int WeekdayWindowDays = TrailingWeeks * DaysPerWeek;

    /// <summary>
    /// The project's overrun factor (null selects tasks with no project): demanded ÷ planned
    /// minutes over its Done and Needs-more-time sessions, floored at 1.0. Null below
    /// <see cref="MinimumSample"/> sessions.
    /// </summary>
    public Calibration? ForProject(ProjectId? projectId)
        => CreateCalibration(ledger.GetForProject(projectId));

    public Calibration? Overall()
        => CreateCalibration(ledger.GetBetween(DateOnly.MinValue, DateOnly.MaxValue));

    public TaskHistory? ForTask(TaskId taskId)
    {
        var records = Resolved(ledger.GetForTask(taskId)).ToList();
        if (records.Count == 0)
        {
            return null;
        }

        return new TaskHistory(
            records.Sum(record => record.PlannedMinutes),
            records.Sum(DemandedMinutes),
            records.Count);
    }

    public IReadOnlyDictionary<ProjectId?, double> RatioLookup()
    {
        var calibrated = Resolved(ledger.GetBetween(DateOnly.MinValue, DateOnly.MaxValue))
            .GroupBy(record => record.ProjectId)
            .Select(group => (group.Key, Calibration: CreateCalibration(group)))
            .Where(item => item.Calibration is not null)
            .Select(item => new KeyValuePair<ProjectId?, double>(
                item.Key, item.Calibration?.Ratio ?? 1d));
        return new ProjectRatioLookup(calibrated);
    }

    /// <summary>
    /// Average planned and realized minutes on one weekday across the
    /// <see cref="WeekdayWindowDays"/> days ending yesterday, over the weeks that had that
    /// weekday scheduled; null under <see cref="MinimumWeeks"/>.
    /// </summary>
    public WeekdayRealization? ForWeekday(DayOfWeek day)
    {
        var window = WeekdayWindow();
        var recorded = ledger.GetBetween(window.From, window.To);
        var occurrences = ScheduledOccurrences(window.From, window.To, recorded)
            .Where(occurrence => occurrence.Date.DayOfWeek == day)
            .ToList();
        var sampledWeeks = occurrences
            .Select(occurrence => WeekStart(occurrence.Date))
            .Distinct()
            .ToHashSet();
        if (sampledWeeks.Count < MinimumWeeks)
        {
            return null;
        }

        var realized = RealizedMinutes(window.From, window.To, recorded)
            .Where(item => item.Key.Date.DayOfWeek == day
                && sampledWeeks.Contains(WeekStart(item.Key.Date)))
            .Sum(item => item.Value);
        return new WeekdayRealization(
            day,
            Average(occurrences.Sum(occurrence => occurrence.Minutes), sampledWeeks.Count),
            Average(realized, sampledWeeks.Count),
            sampledWeeks.Count);
    }

    /// <summary>
    /// Average planned and realized minutes per week across the last
    /// <see cref="TrailingWeeks"/> complete weeks (<see cref="CompleteWeeksWindowDays"/>),
    /// over the weeks that had anything scheduled; null under <see cref="MinimumWeeks"/>.
    /// </summary>
    public (int PlannedMinutes, int RealizedMinutes, int Weeks)? ForWeeks()
    {
        var window = CompleteWeeksWindow();
        var recorded = ledger.GetBetween(window.From, window.To);
        var occurrences = ScheduledOccurrences(window.From, window.To, recorded).ToList();
        var sampledWeeks = occurrences
            .Select(occurrence => WeekStart(occurrence.Date))
            .Distinct()
            .ToHashSet();
        if (sampledWeeks.Count < MinimumWeeks)
        {
            return null;
        }

        var realized = RealizedMinutes(window.From, window.To, recorded)
            .Where(item => sampledWeeks.Contains(WeekStart(item.Key.Date)))
            .Sum(item => item.Value);
        return (
            Average(occurrences.Sum(occurrence => occurrence.Minutes), sampledWeeks.Count),
            Average(realized, sampledWeeks.Count),
            sampledWeeks.Count);
    }

    private Calibration? CreateCalibration(IEnumerable<SessionOutcomeRecord> source)
    {
        var records = Resolved(source).ToList();
        if (records.Count < MinimumSample)
        {
            return null;
        }

        var planned = records.Sum(record => record.PlannedMinutes);
        return planned <= 0
            ? null
            : new Calibration(
                Math.Max(1d, records.Sum(DemandedMinutes) / (double)planned),
                records.Count);
    }

    private static IEnumerable<SessionOutcomeRecord> Resolved(
        IEnumerable<SessionOutcomeRecord> source)
        => source.Where(record => record.Outcome is BlockOutcome.Done or BlockOutcome.NeedsMoreTime);

    private static int DemandedMinutes(SessionOutcomeRecord record)
        => record.Outcome == BlockOutcome.NeedsMoreTime
            ? checked(record.PlannedMinutes + (record.RemainingMinutes ?? 0))
            : record.PlannedMinutes;

    /// <summary>
    /// Every occurrence of a local session in the window that counts as planned work. A
    /// one-off session resolved Done with no ledger row is left out: whole-task completion
    /// resolved it before it ran, so it is neither planned nor realized. Pending,
    /// Didn't-happen, and Needs-more-time sessions, and Done sessions with a row, all count.
    /// </summary>
    private IEnumerable<ScheduledOccurrence> ScheduledOccurrences(
        DateOnly from,
        DateOnly to,
        IReadOnlyList<SessionOutcomeRecord> recorded)
    {
        var withEvidence = recorded
            .Select(record => (record.BlockId, record.OccurrenceDate))
            .ToHashSet();
        foreach (var block in blocks.GetCandidatesBetween(from, to)
                     .Where(block => block is { Kind: BlockKind.TaskSession, IsExternal: false }))
        {
            for (var date = from; date <= to; date = date.AddDays(1))
            {
                if (block.OccursOn(date) && !CompletedAheadOfTime(block, date, withEvidence))
                {
                    yield return new ScheduledOccurrence(
                        block.Id, date, checked((int)block.Duration.TotalMinutes));
                }
            }
        }
    }

    /// <summary>A one-off session resolved Done that has no ledger row for its date.</summary>
    private static bool CompletedAheadOfTime(
        CalendarBlock block,
        DateOnly date,
        HashSet<(CalendarBlockId BlockId, DateOnly OccurrenceDate)> withEvidence)
        => block is { Recurrence: null, Outcome: BlockOutcome.Done }
            && !withEvidence.Contains((block.Id, date));

    private IReadOnlyDictionary<(CalendarBlockId BlockId, DateOnly Date), int> RealizedMinutes(
        DateOnly from,
        DateOnly to,
        IReadOnlyList<SessionOutcomeRecord> recorded)
    {
        var realized = recorded
            .Where(record => record.Outcome == BlockOutcome.Done)
            .ToDictionary(
                record => (record.BlockId, record.OccurrenceDate),
                record => record.PlannedMinutes);
        var blockById = blocks.GetCandidatesBetween(from, to).ToDictionary(block => block.Id);
        foreach (var completion in completions.GetBetween(from, to))
        {
            if (blockById.TryGetValue(completion.BlockId, out var block))
            {
                realized.TryAdd(
                    (completion.BlockId, completion.OccurrenceDate),
                    checked((int)block.Duration.TotalMinutes));
            }
        }

        return realized;
    }

    /// <summary>The <see cref="CompleteWeeksWindowDays"/> ending the Sunday before this week.</summary>
    private (DateOnly From, DateOnly To) CompleteWeeksWindow()
    {
        var currentWeek = WeekStart(clock.Today);
        return (currentWeek.AddDays(-CompleteWeeksWindowDays), currentWeek.AddDays(-1));
    }

    /// <summary>The <see cref="WeekdayWindowDays"/> ending yesterday.</summary>
    private (DateOnly From, DateOnly To) WeekdayWindow()
        => (clock.Today.AddDays(-WeekdayWindowDays), clock.Today.AddDays(-1));

    /// <summary>The Monday that starts the date's week.</summary>
    private static DateOnly WeekStart(DateOnly date)
    {
        var daysSinceMonday =
            ((int)date.DayOfWeek - (int)DayOfWeek.Monday + DaysPerWeek) % DaysPerWeek;
        return date.AddDays(-daysSinceMonday);
    }

    private static int Average(int total, int count)
        => checked((int)Math.Round(total / (double)count, MidpointRounding.AwayFromZero));

    private sealed record ScheduledOccurrence(CalendarBlockId BlockId, DateOnly Date, int Minutes);

    private sealed class ProjectRatioLookup : IReadOnlyDictionary<ProjectId?, double>
    {
        private readonly Dictionary<ProjectId, double> _projects = [];
        private bool _hasNullProject;
        private double _nullProjectRatio;

        public ProjectRatioLookup(IEnumerable<KeyValuePair<ProjectId?, double>> items)
        {
            foreach (var item in items)
            {
                if (item.Key is { } projectId)
                {
                    _projects[projectId] = item.Value;
                }
                else
                {
                    _hasNullProject = true;
                    _nullProjectRatio = item.Value;
                }
            }
        }

        public double this[ProjectId? key]
            => TryGetValue(key, out var value)
                ? value
                : throw new KeyNotFoundException("That project has no calibration.");

        public IEnumerable<ProjectId?> Keys
        {
            get
            {
                foreach (var projectId in _projects.Keys)
                {
                    yield return projectId;
                }

                if (_hasNullProject)
                {
                    yield return null;
                }
            }
        }

        public IEnumerable<double> Values
            => _projects.Values.Concat(_hasNullProject ? [_nullProjectRatio] : []);

        public int Count => _projects.Count + (_hasNullProject ? 1 : 0);

        public bool ContainsKey(ProjectId? key)
            => key is { } projectId ? _projects.ContainsKey(projectId) : _hasNullProject;

        public bool TryGetValue(ProjectId? key, out double value)
        {
            if (key is { } projectId)
            {
                return _projects.TryGetValue(projectId, out value);
            }

            value = _nullProjectRatio;
            return _hasNullProject;
        }

        public IEnumerator<KeyValuePair<ProjectId?, double>> GetEnumerator()
        {
            foreach (var item in _projects)
            {
                yield return new KeyValuePair<ProjectId?, double>(item.Key, item.Value);
            }

            if (_hasNullProject)
            {
                yield return new KeyValuePair<ProjectId?, double>(null, _nullProjectRatio);
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
