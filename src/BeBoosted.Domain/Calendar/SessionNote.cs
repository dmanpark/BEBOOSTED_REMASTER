namespace BeBoosted.Domain.Calendar;

/// <summary>
/// The one-line handoff note written when a session is resolved. One per block and
/// occurrence date, so each repeating occurrence carries its own. The text is trimmed
/// and must be non-empty and at most <see cref="MaxLength"/> characters.
/// </summary>
public sealed record SessionNote
{
    public const int MaxLength = 280;

    private const string OneLineMessage = "A handoff note is one line — keep it under 280 characters.";

    public SessionNote(CalendarBlockId blockId, DateOnly occurrenceDate, string note, DateTimeOffset writtenAt)
    {
        var trimmed = note?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > MaxLength)
        {
            throw new DomainException(OneLineMessage);
        }

        BlockId = blockId;
        OccurrenceDate = occurrenceDate;
        Note = trimmed;
        WrittenAt = writtenAt;
    }

    public CalendarBlockId BlockId { get; }

    public DateOnly OccurrenceDate { get; }

    public string Note { get; }

    public DateTimeOffset WrittenAt { get; }
}
