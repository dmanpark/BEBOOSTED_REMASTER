namespace BeBoosted.Domain.Calendar;

/// <summary>What happens to one occurrence of a repeating session. Persisted as 1 and 2.</summary>
public enum OccurrenceExceptionKind
{
    /// <summary>The occurrence does not take place.</summary>
    Skip = 1,

    /// <summary>The occurrence takes place on its own date, start and end.</summary>
    Moved = 2,
}

/// <summary>
/// One occurrence of a repeating local session, skipped or moved; the series itself never
/// changes. It is keyed by the session and the occurrence's original date (the date the
/// series puts it on), so there is at most one per occurrence. A moved occurrence has its
/// own date, start and end, and never crosses midnight.
/// </summary>
public sealed record OccurrenceException
{
    private OccurrenceException(
        CalendarBlockId blockId,
        DateOnly occurrenceDate,
        OccurrenceExceptionKind kind,
        DateOnly? movedDate,
        TimeOnly? movedStart,
        TimeOnly? movedEnd)
    {
        BlockId = blockId;
        OccurrenceDate = occurrenceDate;
        Kind = kind;
        MovedDate = movedDate;
        MovedStart = movedStart;
        MovedEnd = movedEnd;
    }

    public CalendarBlockId BlockId { get; }

    /// <summary>The occurrence's original date: where the series puts it.</summary>
    public DateOnly OccurrenceDate { get; }

    public OccurrenceExceptionKind Kind { get; }

    /// <summary>Where a moved occurrence sits now; null for a skip.</summary>
    public DateOnly? MovedDate { get; }

    public TimeOnly? MovedStart { get; }

    public TimeOnly? MovedEnd { get; }

    /// <summary>Skips the session's occurrence on <paramref name="occurrenceDate"/>.</summary>
    public static OccurrenceException Skip(CalendarBlock block, DateOnly occurrenceDate)
    {
        EnsureOccurrence(block, occurrenceDate);
        return new(block.Id, occurrenceDate, OccurrenceExceptionKind.Skip, null, null, null);
    }

    /// <summary>
    /// Moves the session's occurrence on <paramref name="occurrenceDate"/> to
    /// <paramref name="newDate"/>, from <paramref name="start"/> to <paramref name="end"/>.
    /// </summary>
    public static OccurrenceException Move(
        CalendarBlock block, DateOnly occurrenceDate, DateOnly newDate, TimeOnly start, TimeOnly end)
    {
        EnsureOccurrence(block, occurrenceDate);
        if (end <= start)
        {
            throw new DomainException("A session must end after it starts.");
        }

        return new(block.Id, occurrenceDate, OccurrenceExceptionKind.Moved, newDate, start, end);
    }

    /// <summary>
    /// Rebuilds a stored exception, checking its shape only: a skip carries no moved fields
    /// and a move carries all three. A row of another shape was never written by this app,
    /// so it is refused as an invalid argument, not as a sentence for the user.
    /// </summary>
    public static OccurrenceException Rehydrate(
        CalendarBlockId blockId,
        DateOnly occurrenceDate,
        OccurrenceExceptionKind kind,
        DateOnly? movedDate,
        TimeOnly? movedStart,
        TimeOnly? movedEnd)
    {
        var wellFormed = kind switch
        {
            OccurrenceExceptionKind.Skip => movedDate is null && movedStart is null && movedEnd is null,
            OccurrenceExceptionKind.Moved => movedDate is not null && movedStart is not null && movedEnd is not null,
            _ => false,
        };
        if (!wellFormed)
        {
            throw new ArgumentException(
                $"Occurrence exception {blockId} on {occurrenceDate:O} has kind {kind} with the wrong moved fields.",
                nameof(kind));
        }

        return new(blockId, occurrenceDate, kind, movedDate, movedStart, movedEnd);
    }

    /// <summary>
    /// Whether this exception still applies to <paramref name="block"/>: it is that block's,
    /// the block is a local session that still repeats, and the series still occurs on the
    /// original date. One that does not apply is ignored wherever occurrences are read.
    /// </summary>
    public bool AppliesTo(CalendarBlock block)
        => block.Id == BlockId && HasOccurrence(block, OccurrenceDate);

    /// <summary>
    /// The check every exception write makes, in this order: a local session, then repeating
    /// and occurring on <paramref name="occurrenceDate"/>.
    /// </summary>
    public static void EnsureOccurrence(CalendarBlock block, DateOnly occurrenceDate)
    {
        if (block.IsExternal || block.Kind != BlockKind.TaskSession)
        {
            throw new DomainException("External events are never edited by BeBoosted.");
        }

        if (!HasOccurrence(block, occurrenceDate))
        {
            throw new DomainException("That repeating task has no occurrence on that date.");
        }
    }

    private static bool HasOccurrence(CalendarBlock block, DateOnly occurrenceDate)
        => !block.IsExternal
            && block.Kind == BlockKind.TaskSession
            && block.Recurrence is not null
            && block.OccursOn(occurrenceDate);
}
