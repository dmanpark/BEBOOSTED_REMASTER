using System.Globalization;
using BeBoosted.Application.Calendar;
using BeBoosted.Domain.Calendar;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The handoff note waiting for one session, as its Today row and its Week block show it:
/// the note's text, and the line saying where it came from. The FROM date is the date of
/// the session the note was written on, never when it was written: where that session or
/// occurrence sits now, so a run moved off its series names the day it happened on. The
/// note itself stays keyed by the occurrence's original date.
/// </summary>
internal sealed record WaitingHandoff(string Text, string FromText)
{
    public static WaitingHandoff For(SessionNote note, CalendarService calendar)
        => new(note.Note, "FROM " + ShownDateOf(note, calendar).ToString("ddd, MMM d", CultureInfo.CurrentCulture));

    /// <summary>The NOTE tab's accessible name: the label, the FROM line, then the note.</summary>
    public string AccessibleName => $"NOTE {FromText} {Text}";

    private static DateOnly ShownDateOf(SessionNote note, CalendarService calendar)
        => calendar.GetOccurrenceException(note.BlockId, note.OccurrenceDate)
            is { Kind: OccurrenceExceptionKind.Moved, MovedDate: { } shown }
                ? shown
                : note.OccurrenceDate;
}
