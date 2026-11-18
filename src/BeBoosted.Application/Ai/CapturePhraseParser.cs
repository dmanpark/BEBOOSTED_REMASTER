using System.Globalization;
using System.Text.RegularExpressions;
using BeBoosted.Domain;
using BeBoosted.Domain.Planning;

namespace BeBoosted.Application.Ai;

public enum CaptureHintKind
{
    Deadline,
    Duration,
    Project,
}

/// <summary>One attribute the built-in parser sees in the text, with the span that produced it.</summary>
public sealed record CaptureHint(
    CaptureHintKind Kind, string Label, string AccessibleLabel, int Start, int Length);

/// <summary>
/// The built-in capture parsers: durations, deadlines, and project-name matching over plain
/// English text. The heuristic provider extracts drafts with them and the composer previews
/// them as live hints, so both always agree on what a phrase means.
/// </summary>
public static class CapturePhraseParser
{
    public static TimeSpan? ParseDuration(string text) => FindDuration(text)?.Value;

    public static DateOnly? ParseDeadline(string text, DateOnly today) => FindDeadline(text, today)?.Value;

    public static (ProjectId Id, string Name)? MatchProject(
        string text, IReadOnlyList<(ProjectId Id, string Name)> projects)
    {
        foreach (var project in projects)
        {
            if (text.Contains(project.Name, StringComparison.OrdinalIgnoreCase))
            {
                return project;
            }
        }

        return null;
    }

    public static IReadOnlyList<CaptureHint> Hints(
        string text, DateOnly today, IReadOnlyList<(ProjectId Id, string Name)> projects)
    {
        var hints = new List<CaptureHint>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return hints;
        }

        if (FindDeadline(text, today) is { } deadline)
        {
            var (label, spoken) = deadline.Phrase switch
            {
                DeadlinePhrase.Today => ("Today", "today"),
                DeadlinePhrase.Tomorrow => ("Tomorrow", "tomorrow"),
                _ => (
                    deadline.Value.ToString("ddd", CultureInfo.InvariantCulture),
                    deadline.Value.ToString("dddd", CultureInfo.InvariantCulture)),
            };
            hints.Add(new CaptureHint(
                CaptureHintKind.Deadline, label, spoken, deadline.Start, deadline.Length));
        }

        if (FindDuration(text) is { } duration)
        {
            hints.Add(new CaptureHint(
                CaptureHintKind.Duration,
                DurationText.Format(duration.Value),
                Spoken(duration.Value),
                duration.Start,
                duration.Length));
        }

        if (MatchProject(text, projects) is { } project)
        {
            var start = text.IndexOf(project.Name, StringComparison.OrdinalIgnoreCase);
            hints.Add(new CaptureHint(
                CaptureHintKind.Project, project.Name, project.Name, start, project.Name.Length));
        }

        return hints;
    }

    private enum DeadlinePhrase
    {
        Today,
        Tomorrow,
        Weekday,
    }

    private readonly record struct Found<T>(T Value, int Start, int Length, DeadlinePhrase Phrase = default);

    private static Found<TimeSpan>? FindDuration(string text)
    {
        var minutes = Regex.Match(text, @"(\d+)\s*(?:min|minute)", RegexOptions.IgnoreCase);
        if (minutes.Success)
        {
            return new(
                TimeSpan.FromMinutes(int.Parse(minutes.Groups[1].Value, CultureInfo.InvariantCulture)),
                minutes.Index,
                minutes.Length);
        }

        var hours = Regex.Match(text, @"(\d+)\s*(?:h\b|hour)", RegexOptions.IgnoreCase);
        if (hours.Success)
        {
            return new(
                TimeSpan.FromHours(int.Parse(hours.Groups[1].Value, CultureInfo.InvariantCulture)),
                hours.Index,
                hours.Length);
        }

        var sessions = Regex.Match(
            text, @"\b(two|three|2|3)\s+(?:focused\s+)?sessions?\b", RegexOptions.IgnoreCase);
        if (sessions.Success)
        {
            var count = sessions.Groups[1].Value.ToLowerInvariant() switch
            {
                "two" or "2" => 2,
                _ => 3,
            };
            return new(TimeSpan.FromMinutes(90 * count), sessions.Index, sessions.Length);
        }

        return null;
    }

    private static Found<DateOnly>? FindDeadline(string text, DateOnly today)
    {
        var todayMatch = Regex.Match(text, @"\btoday\b", RegexOptions.IgnoreCase);
        if (todayMatch.Success)
        {
            return new(today, todayMatch.Index, todayMatch.Length, DeadlinePhrase.Today);
        }

        var tomorrowMatch = Regex.Match(text, @"\btomorrow\b", RegexOptions.IgnoreCase);
        if (tomorrowMatch.Success)
        {
            return new(today.AddDays(1), tomorrowMatch.Index, tomorrowMatch.Length, DeadlinePhrase.Tomorrow);
        }

        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            var dayMatch = Regex.Match(text, $@"\b{day}\b", RegexOptions.IgnoreCase);
            if (dayMatch.Success)
            {
                var offset = ((int)day - (int)today.DayOfWeek + 7) % 7;
                return new(
                    today.AddDays(offset == 0 ? 7 : offset),
                    dayMatch.Index,
                    dayMatch.Length,
                    DeadlinePhrase.Weekday);
            }
        }

        return null;
    }

    private static string Spoken(TimeSpan duration)
    {
        var total = (int)duration.TotalMinutes;
        var hours = total / 60;
        var minutes = total % 60;
        var parts = new List<string>();
        if (hours > 0)
        {
            parts.Add(Unit(hours, "hour"));
        }

        if (minutes > 0 || hours == 0)
        {
            parts.Add(Unit(minutes, "minute"));
        }

        return string.Join(' ', parts);
    }

    private static string Unit(int count, string noun)
        => string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? string.Empty : "s")}");
}
