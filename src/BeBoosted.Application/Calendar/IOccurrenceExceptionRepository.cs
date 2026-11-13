using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;

namespace BeBoosted.Application.Calendar;

/// <summary>Skipped and moved occurrences of repeating sessions, keyed by block and original date.</summary>
public interface IOccurrenceExceptionRepository
{
    /// <summary>One exception per (block, original date); a second upsert replaces the first.</summary>
    void Upsert(OccurrenceException exception);

    /// <summary>Deletes exactly that one exception; does nothing when absent.</summary>
    void Remove(CalendarBlockId blockId, DateOnly occurrenceDate);

    OccurrenceException? Get(CalendarBlockId blockId, DateOnly occurrenceDate);

    /// <summary>Every exception of one session, in original-date order.</summary>
    IReadOnlyList<OccurrenceException> GetForBlock(CalendarBlockId blockId);

    /// <summary>Exceptions whose original date or moved date lies in the range.</summary>
    IReadOnlyList<OccurrenceException> GetBetween(DateOnly from, DateOnly to);
}
