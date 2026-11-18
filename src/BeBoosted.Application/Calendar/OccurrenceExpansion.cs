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
    /// by shown date, then start: <see cref="Enumerate"/>, sorted.
    /// </summary>
    public static IReadOnlyList<ExpandedOccurrence> Expand(
        CalendarBlock block, IEnumerable<OccurrenceException> exceptions, DateOnly from, DateOnly to)
        => Enumerate(block, exceptions, from, to)
            .OrderBy(occurrence => occurrence.Date)
            .ThenBy(occurrence => occurrence.StartTime)
            .ThenBy(occurrence => occurrence.OriginalDate)
            .ToList();

    /// <summary>
    /// The occurrences of <paramref name="block"/> in [<paramref name="from"/>, <paramref name="to"/>],
    /// one at a time and in no particular order, so whatever only counts or sums them holds no
    /// list however long the range. <paramref name="exceptions"/> may hold any exceptions; only
    /// this block's that still apply are used.
    /// </summary>
    public static IEnumerable<ExpandedOccurrence> Enumerate(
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

        for (var date = from; date <= to; date = date.AddDays(1))
        {
            if (block.OccursOn(date) && !applying.ContainsKey(date))
            {
                yield return new(date, date, block.StartTime, block.EndTime, IsMoved: false);
            }

            // A range may end on the last date there is; there is no day after it.
            if (date == DateOnly.MaxValue)
            {
                break;
            }
        }

        foreach (var exception in applying.Values)
        {
            if (exception is { Kind: OccurrenceExceptionKind.Moved, MovedDate: { } shown, MovedStart: { } start, MovedEnd: { } end }
                && shown >= from && shown <= to)
            {
                yield return new(exception.OccurrenceDate, shown, start, end, IsMoved: true);
            }
        }
    }

    /// <summary>
    /// One occurrence of <paramref name="block"/>, named by its original date, as it stands
    /// now: a moved one at its shown date and its own times, any other where the series puts
    /// it. For what is already stored about an occurrence (a completion, a ledger row), which
    /// is keyed by the original date: a skip does not move it, so what was recorded about an
    /// occurrence that was skipped afterwards stays on its original date.
    /// </summary>
    public static ExpandedOccurrence At(
        CalendarBlock block, IEnumerable<OccurrenceException> exceptions, DateOnly originalDate)
    {
        foreach (var exception in exceptions)
        {
            if (exception is { Kind: OccurrenceExceptionKind.Moved, MovedDate: { } shown, MovedStart: { } start, MovedEnd: { } end }
                && exception.OccurrenceDate == originalDate
                && exception.AppliesTo(block))
            {
                return new(originalDate, shown, start, end, IsMoved: true);
            }
        }

        return new(originalDate, originalDate, block.StartTime, block.EndTime, IsMoved: false);
    }
}
