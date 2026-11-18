using System.Globalization;
using BeBoosted.Application.Calendar;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>What a task row binds to draw its coverage rule; both row view models expose it.</summary>
public interface ICoverageRow
{
    Coverage? Coverage { get; }

    /// <summary>A rule is drawn: the task has coverage, is not overdue, and the row is one that shows it.</summary>
    bool ShowCoverageRule { get; }

    /// <summary>Not covered, so the rule has a hatched shortfall segment.</summary>
    bool ShowCoverageShortfall { get; }

    /// <summary>Underfunded only: not covered and due within the underfunded horizon.</summary>
    bool ShowCoverageLabel { get; }

    double CoverageFraction { get; }

    string CoverageText { get; }

    string CoverageAccessibleText { get; }
}

/// <summary>
/// One row's coverage as the rule and label show it. The list view models build it from
/// the value <see cref="CoverageService.ForAll"/> returned for the task, so a row never
/// asks the service itself.
/// </summary>
public sealed class CoverageDisplay : ICoverageRow
{
    /// <summary>No rule, no label — the row has no coverage or is not one that shows it.</summary>
    public static CoverageDisplay None { get; } = new(null, DateOnly.MinValue);

    public CoverageDisplay(Coverage? coverage, DateOnly today)
    {
        Coverage = coverage;

        // Overdue work (due before today; due today is not overdue) shows no rule at all: the
        // row already says it is overdue, and "before" a day that has passed means nothing.
        // Display only — the coverage itself is unchanged, and the scheduler still reads it.
        if (coverage is null || coverage.Deadline < today)
        {
            return;
        }

        ShowCoverageRule = true;
        ShowCoverageShortfall = !coverage.IsCovered;
        CoverageFraction = coverage.IsCovered ? 1 : coverage.Fraction;
        ShowCoverageLabel = ShowCoverageShortfall
            && coverage.Deadline.DayNumber - today.DayNumber <= CoverageService.UnderfundedHorizonDays;
        var day = LabelDay(coverage.Deadline, today);
        CoverageText = string.Create(
            CultureInfo.CurrentCulture,
            $"{DurationText.Format(coverage.PendingMinutes)} of {DurationText.Format(coverage.RemainingMinutes)} before {day}");
        CoverageAccessibleText = string.Create(
            CultureInfo.CurrentCulture,
            $"{SpokenDuration(coverage.PendingMinutes)} of {SpokenDuration(coverage.RemainingMinutes)} scheduled before {SpokenDay(coverage.Deadline, today)}");
    }

    public Coverage? Coverage { get; }

    public bool ShowCoverageRule { get; }

    public bool ShowCoverageShortfall { get; }

    public bool ShowCoverageLabel { get; }

    public double CoverageFraction { get; }

    public string CoverageText { get; } = string.Empty;

    public string CoverageAccessibleText { get; } = string.Empty;

    /// <summary>"2 hours", "1 hour 30 minutes", "45 minutes" — for a screen reader.</summary>
    internal static string SpokenDuration(int minutes)
    {
        var hours = minutes / 60;
        var rest = minutes % 60;
        var parts = new List<string>(2);
        if (hours > 0)
        {
            parts.Add(hours == 1 ? "1 hour" : $"{hours} hours");
        }

        if (rest > 0 || hours == 0)
        {
            parts.Add(rest == 1 ? "1 minute" : $"{rest} minutes");
        }

        return string.Join(' ', parts);
    }

    /// <summary>
    /// The day as the label writes it: the row's own wording ("Fri", "Aug 21"), except that
    /// inside this sentence today and tomorrow are lower case ("before today").
    /// </summary>
    private static string LabelDay(DateOnly deadline, DateOnly today)
        => deadline == today || deadline == today.AddDays(1)
            ? TaskRowViewModel.DescribeDeadline(deadline, today).ToLowerInvariant()
            : TaskRowViewModel.DescribeDeadline(deadline, today);

    /// <summary>The same day choice as the visible label, in full words: "Friday", "November 20".</summary>
    internal static string SpokenDay(DateOnly deadline, DateOnly today)
        => deadline > today.AddDays(1) && deadline <= today.AddDays(6)
            ? deadline.ToString("dddd", CultureInfo.CurrentCulture)
            : deadline == today || deadline == today.AddDays(1)
                ? TaskRowViewModel.DescribeDeadline(deadline, today).ToLowerInvariant()
                : deadline.ToString("MMMM d", CultureInfo.CurrentCulture);
}
