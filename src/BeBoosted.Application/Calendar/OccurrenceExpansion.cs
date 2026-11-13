using BeBoosted.Domain.Calendar;

namespace BeBoosted.Application.Calendar;

/// <summary>
/// One occurrence of a session in a date range, with its exceptions applied.
/// <paramref name="OriginalDate"/> is where the series puts it and keys everything stored
/// about it; <paramref name="Date"/> is where it sits now, the same date unless it was moved.
/// </summary>
public readonly record struct ExpandedOccurrence(
    DateOnly OriginalDate, DateOnly Date, TimeOnly StartTime, TimeOnly EndTime, bool IsMoved)
{
    /// <summary>The occurrence's own length.</summary>
    public TimeSpan Duration => EndTime - StartTime;
}

/// <summary>
/// The one rule for a session's occurrences in a date range: a skipped occurrence is absent,
/// a moved one sits at its new date and times if that date is in the range (wherever its
/// original date is), and every other occurrence is where the series puts it. An exception
/// that no longer applies to the session is ignored. Shared by everything that expands a
/// session, so it depends on nothing but the session and its exceptions.
/// </summary>
public static class OccurrenceExpansion
{
    /// <summary>
    /// The occurrences of <paramref name="block"/> in [<paramref name="from"/>, <paramref name="to"/>],
    /// by shown date, then start. <paramref name="exceptions"/> may hold any exceptions; only
    /// this block's that still apply are used.
    /// </summary>
    public static IReadOnlyList<ExpandedOccurrence> Expand(
        CalendarBlock block, IEnumerable<OccurrenceException> exceptions, DateOnly from, DateOnly to)
    {
        var applying = new Dictionary<DateOnly, OccurrenceException>();
        foreach (var exception in exceptions)
        {
            if (exception.AppliesTo(block))
            {
                applying[exception.OccurrenceDate] = exception;
            }
        }

        var occurrences = new List<ExpandedOccurrence>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            if (block.OccursOn(date) && !applying.ContainsKey(date))
            {
                occurrences.Add(new(date, date, block.StartTime, block.EndTime, IsMoved: false));
            }
        }

        foreach (var exception in applying.Values)
        {
            if (exception is { Kind: OccurrenceExceptionKind.Moved, MovedDate: { } shown, MovedStart: { } start, MovedEnd: { } end }
                && shown >= from && shown <= to)
            {
                occurrences.Add(new(exception.OccurrenceDate, shown, start, end, IsMoved: true));
            }
        }

        return occurrences
            .OrderBy(occurrence => occurrence.Date)
            .ThenBy(occurrence => occurrence.StartTime)
            .ThenBy(occurrence => occurrence.OriginalDate)
            .ToList();
    }
}
