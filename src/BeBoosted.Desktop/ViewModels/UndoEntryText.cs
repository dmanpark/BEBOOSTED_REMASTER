using System.Globalization;
using BeBoosted.Domain.Planning;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The owner's words for the ledger's rows of H3c (2026-11-14), and the two date-and-time shapes
/// they use, in the current culture: <c>Thu 4:00 PM</c> (the weekday's short name and the app's
/// time, as <see cref="DailyRowViewModel.FormatTime"/> writes it) and <c>Tue, Nov 11</c>. Lengths
/// go through <see cref="DurationText.Format(TimeSpan)"/>. A title is set in curly quotes.
/// </summary>
internal static class UndoEntryText
{
    /// <summary><c>Thu 4:00 PM</c>.</summary>
    public static string DayAndTime(DateOnly date, TimeOnly time)
        => string.Create(
            CultureInfo.CurrentCulture,
            $"{date.ToString("ddd", CultureInfo.CurrentCulture)} {DailyRowViewModel.FormatTime(time)}");

    /// <summary><c>Tue, Nov 11</c>.</summary>
    public static string Day(DateOnly date) => date.ToString("ddd, MMM d", CultureInfo.CurrentCulture);

    public static string MarkedDone(string title) => $"Marked “{title}” done";

    public static string NeedsMoreTime(string title, int minutesLeft)
        => $"Marked “{title}” needs more time · {DurationText.Format(minutesLeft)} left";

    public static string DidntHappen(string title) => $"Marked “{title}” didn't happen";

    public static string Scheduled(string title, DateOnly date, TimeOnly start)
        => $"Scheduled “{title}” · {DayAndTime(date, start)}";

    public static string Moved(string title, DateOnly date, TimeOnly start)
        => $"Moved “{title}” to {DayAndTime(date, start)}";

    public static string Resized(string title, TimeSpan length)
        => $"Resized “{title}” to {DurationText.Format(length)}";

    public static string Unscheduled(string title, DateOnly date, TimeOnly start)
        => $"Unscheduled “{title}” · {DayAndTime(date, start)}";

    /// <summary>A repeating schedule counts as one session.</summary>
    public static string Deleted(string title, int sessions)
        => sessions switch
        {
            0 => $"Deleted “{title}”",
            1 => $"Deleted “{title}” and 1 session",
            _ => string.Create(CultureInfo.CurrentCulture, $"Deleted “{title}” and {sessions} sessions"),
        };

    public static string Skipped(string title, DateOnly original) => $"Skipped “{title}” on {Day(original)}";

    public static string Restored(string title, DateOnly original) => $"Restored “{title}” on {Day(original)}";

    public static string MovedOccurrence(string title, DateOnly original, DateOnly date, TimeOnly start)
        => $"Moved “{title}” on {Day(original)} to {DayAndTime(date, start)}";

    public static string RemovedASession(string title, DateOnly date, TimeOnly start)
        => $"Removed a session of “{title}” · {DayAndTime(date, start)}";

    public static string RemovedTheRepeatingSchedule(string title) => $"Removed the repeating schedule of “{title}”";

    public static string UnscheduledAll(string title, int sessions)
        => string.Create(CultureInfo.CurrentCulture, $"Unscheduled all {sessions} sessions of “{title}”");
}
