namespace BeBoosted.Domain.Projects.Sections;

/// <summary>
/// One dated line in a Log section: a title, an optional result number and an optional note.
/// The section's label, unit and direction say what the result means.
/// </summary>
public sealed class LogEntry
{
    private LogEntry(
        LogEntryId id,
        ProjectSectionId sectionId,
        DateOnly loggedOn,
        string title,
        double? result,
        string? note,
        DateTimeOffset createdAt,
        DateTimeOffset modifiedAt)
    {
        Id = id;
        SectionId = sectionId;
        LoggedOn = loggedOn;
        Title = title;
        Result = result;
        Note = note;
        CreatedAt = createdAt;
        ModifiedAt = modifiedAt;
    }

    public LogEntryId Id { get; }

    public ProjectSectionId SectionId { get; }

    public DateOnly LoggedOn { get; private set; }

    public string Title { get; private set; }

    public double? Result { get; private set; }

    public string? Note { get; private set; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset ModifiedAt { get; private set; }

    public static LogEntry Create(
        ProjectSectionId sectionId, DateOnly loggedOn, string title, double? result, string? note, DateTimeOffset now)
        => new(
            LogEntryId.New(), sectionId, loggedOn, ValidateTitle(title), ValidateResult(result),
            NormalizeNote(note), now, now);

    public static LogEntry Rehydrate(
        LogEntryId id,
        ProjectSectionId sectionId,
        DateOnly loggedOn,
        string title,
        double? result,
        string? note,
        DateTimeOffset createdAt,
        DateTimeOffset modifiedAt)
        => new(id, sectionId, loggedOn, title, result, note, createdAt, modifiedAt);

    public void Rename(string title, DateTimeOffset now)
    {
        Title = ValidateTitle(title);
        ModifiedAt = now;
    }

    public void SetLoggedOn(DateOnly loggedOn, DateTimeOffset now)
    {
        LoggedOn = loggedOn;
        ModifiedAt = now;
    }

    public void SetResult(double? result, DateTimeOffset now)
    {
        Result = ValidateResult(result);
        ModifiedAt = now;
    }

    public void SetNote(string? note, DateTimeOffset now)
    {
        Note = NormalizeNote(note);
        ModifiedAt = now;
    }

    private static string ValidateTitle(string title)
    {
        var trimmed = title?.Trim() ?? string.Empty;
        return trimmed.Length == 0 ? throw new DomainException("A log entry needs a title.") : trimmed;
    }

    private static double? ValidateResult(double? result)
        => result is { } value && !double.IsFinite(value)
            ? throw new DomainException("A number must be a finite value.")
            : result;

    private static string? NormalizeNote(string? note)
    {
        var trimmed = note?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
