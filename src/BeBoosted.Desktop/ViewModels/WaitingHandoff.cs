using System.Globalization;
using BeBoosted.Domain.Calendar;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The handoff note waiting for one session, as its Today row and its Week block show it:
/// the note's text, and the line saying where it came from. The FROM date is the date of
/// the session the note was written on (its occurrence date), never when it was written.
/// </summary>
internal sealed record WaitingHandoff(string Text, string FromText)
{
    public static WaitingHandoff For(SessionNote note)
        => new(note.Note, "FROM " + note.OccurrenceDate.ToString("ddd, MMM d", CultureInfo.CurrentCulture));

    /// <summary>The NOTE tab's accessible name: the label, the FROM line, then the note.</summary>
    public string AccessibleName => $"NOTE {FromText} {Text}";
}
