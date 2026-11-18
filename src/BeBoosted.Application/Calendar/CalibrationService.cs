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
    IOccurrenceExceptionRepository exceptions,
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
    /// weekday scheduled; null under <see cref="MinimumWeeks"/>. A moved occurrence is planned,
    /// and its run realized, on the weekday it was moved to.
    /// </summary>
    public WeekdayRealization? ForWeekday(DayOfWeek day)
    {
        var window = WeekdayWindow();
        var evidence = ReadWindow(window.From, window.To);
        var occurrences = ScheduledOccurrences(evidence)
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

        var realized = RealizedMinutes(evidence)
            .Where(item => item.Date.DayOfWeek == day
                && sampledWeeks.Contains(WeekStart(item.Date)))
            .Sum(item => item.Minutes);
        return new WeekdayRealization(
            day,
            Average(occurrences.Sum(occurrence => occurrence.Minutes), sampledWeeks.Count),
            Average(realized, sampledWeeks.Count),
            sampledWeeks.Count);
    }

    /// <summary>
    /// Average planned and realized minutes per week across the last
    /// <see cref="TrailingWeeks"/> complete weeks (<see cref="CompleteWeeksWindowDays"/>),
    /// over the weeks that had anything scheduled; null under <see cref="MinimumWeeks"/>. A
    /// moved occurrence is planned, and its run realized, in the week it was moved to.
    /// </summary>
    public (int PlannedMinutes, int RealizedMinutes, int Weeks)? ForWeeks()
    {
        var window = CompleteWeeksWindow();
        var evidence = ReadWindow(window.From, window.To);
        var occurrences = ScheduledOccurrences(evidence).ToList();
        var sampledWeeks = occurrences
            .Select(occurrence => WeekStart(occurrence.Date))
            .Distinct()
            .ToHashSet();
        if (sampledWeeks.Count < MinimumWeeks)
        {
            return null;
        }

        var realized = RealizedMinutes(evidence)
            .Where(item => sampledWeeks.Contains(WeekStart(item.Date)))
            .Sum(item => item.Minutes);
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
    /// What one window's figures read. The sessions include a series that lies outside the
    /// window but has an occurrence moved into it. The ledger and the completions are keyed by
    /// an occurrence's original date, so they are read from the earliest to the latest original
    /// date of any exception in the window: a run moved in from outside it is found, and one
    /// moved out of it is placed where it went.
    /// </summary>
    private WindowEvidence ReadWindow(DateOnly from, DateOnly to)
    {
        var windowExceptions = exceptions.GetBetween(from, to);
        var sessions = blocks.GetCandidatesBetween(from, to).ToDictionary(block => block.Id);
        foreach (var exception in windowExceptions)
        {
            if (!sessions.ContainsKey(exception.BlockId) && blocks.GetById(exception.BlockId) is { } block)
            {
                sessions[block.Id] = block;
            }
        }

        var readFrom = windowExceptions.Select(exception => exception.OccurrenceDate).Append(from).Min();
        var readTo = windowExceptions.Select(exception => exception.OccurrenceDate).Append(to).Max();
        return new WindowEvidence(
            from, to, sessions, windowExceptions.ToLookup(exception => exception.BlockId),
            ledger.GetBetween(readFrom, readTo), completions.GetBetween(readFrom, readTo));
    }

    /// <summary>
    /// Every occurrence of a local session in the window that counts as planned work, where it
    /// sits now: a skipped occurrence is not planned work, and a moved one is planned at its
    /// shown date with its own length. A one-off session resolved Done with no ledger row is
    /// left out: whole-task completion resolved it before it ran, so it is neither planned nor
    /// realized. Pending, Didn't-happen, and Needs-more-time sessions, and Done sessions with a
    /// row, all count.
    /// </summary>
    private static IEnumerable<ScheduledOccurrence> ScheduledOccurrences(WindowEvidence evidence)
    {
        var withEvidence = evidence.Recorded
            .Select(record => (record.BlockId, record.OccurrenceDate))
            .ToHashSet();
        foreach (var block in evidence.Sessions.Values
                     .Where(block => block is { Kind: BlockKind.TaskSession, IsExternal: false }))
        {
            foreach (var occurrence in OccurrenceExpansion.Expand(
                         block, evidence.Exceptions[block.Id], evidence.From, evidence.To))
            {
                if (!CompletedAheadOfTime(block, occurrence.OriginalDate, withEvidence))
                {
                    yield return new ScheduledOccurrence(block.Id, occurrence.Date, Minutes(occurrence.Duration));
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

    /// <summary>
    /// Every run realized in the window, on the date it actually happened on (the owner's
    /// ruling of 2026-11-13). A Done ledger row counts its planned minutes as stored; a
    /// completion with no row counts the occurrence's own length. Both are keyed by the
    /// original date, so a moved run is placed at its shown date. A run skipped after it was
    /// done still counts, on its original date: it happened.
    /// </summary>
    private static IEnumerable<(DateOnly Date, int Minutes)> RealizedMinutes(WindowEvidence evidence)
    {
        var realized = evidence.Recorded
            .Where(record => record.Outcome == BlockOutcome.Done)
            .ToDictionary(
                record => (record.BlockId, record.OccurrenceDate),
                record => record.PlannedMinutes);
        foreach (var completion in evidence.Completed)
        {
            if (evidence.Sessions.TryGetValue(completion.BlockId, out var block))
            {
                realized.TryAdd(
                    (completion.BlockId, completion.OccurrenceDate),
                    Minutes(OccurrenceExpansion.At(
                        block, evidence.Exceptions[block.Id], completion.OccurrenceDate).Duration));
            }
        }

        foreach (var ((blockId, originalDate), minutes) in realized)
        {
            var date = evidence.Sessions.TryGetValue(blockId, out var block)
                ? OccurrenceExpansion.At(block, evidence.Exceptions[blockId], originalDate).Date
                : originalDate;
            if (date >= evidence.From && date <= evidence.To)
            {
                yield return (date, minutes);
            }
        }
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

    private static int Minutes(TimeSpan duration) => checked((int)duration.TotalMinutes);

    private sealed record ScheduledOccurrence(CalendarBlockId BlockId, DateOnly Date, int Minutes);

    /// <summary>What one window's figures read; see <see cref="ReadWindow"/>.</summary>
    private sealed record WindowEvidence(
        DateOnly From,
        DateOnly To,
        IReadOnlyDictionary<CalendarBlockId, CalendarBlock> Sessions,
        ILookup<CalendarBlockId, OccurrenceException> Exceptions,
        IReadOnlyList<SessionOutcomeRecord> Recorded,
        IReadOnlyList<OccurrenceCompletion> Completed);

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
