namespace BeBoosted.Domain.Calendar;

/// <summary>The durable evidence recorded when one scheduled session is resolved.</summary>
public sealed record SessionOutcomeRecord(
    CalendarBlockId BlockId,
    DateOnly OccurrenceDate,
    TaskId TaskId,
    ProjectId? ProjectId,
    BlockOutcome Outcome,
    int PlannedMinutes,
    int? RemainingMinutes,
    DateTimeOffset RecordedAt);
