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
/// <param name="Text">The note.</param>
/// <param name="DateText">The day it came from, as "Tue, Nov 4".</param>
internal sealed record WaitingHandoff(string Text, string DateText)
{
    /// <param name="noteSession">
    /// The session the note was written on, when the caller already holds it. A one-off session
    /// has no occurrence to skip or move, so its note's day is its own and the exception store is
    /// not read. Without it the store is asked, as for a repeating session.
    /// </param>
    public static WaitingHandoff For(SessionNote note, CalendarService calendar, CalendarBlock? noteSession = null)
        => new(
            note.Note,
            ShownDateOf(note, calendar, noteSession).ToString("ddd, MMM d", CultureInfo.CurrentCulture));

    /// <summary>The tab's visible line, "FROM Tue, Nov 4".</summary>
    public string FromText => "FROM " + DateText;

    /// <summary>
    /// The NOTE tab's spoken name, in sentence case (S6, the owner's words: some screen readers
    /// spell capitals out letter by letter): "Note from Tue, Nov 4: {note}".
    /// </summary>
    public string AccessibleName => $"Note from {DateText}: {Text}";

    private static DateOnly ShownDateOf(SessionNote note, CalendarService calendar, CalendarBlock? noteSession)
        => noteSession is { Recurrence: null } oneOff && oneOff.Id == note.BlockId
            ? note.OccurrenceDate
            : calendar.GetOccurrenceException(note.BlockId, note.OccurrenceDate)
                is { Kind: OccurrenceExceptionKind.Moved, MovedDate: { } shown }
                    ? shown
                    : note.OccurrenceDate;
}
