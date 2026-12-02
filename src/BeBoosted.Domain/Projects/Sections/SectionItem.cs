namespace BeBoosted.Domain.Projects.Sections;

/// <summary>
/// One entry in a Tracker (or one Sequence step): a title, a status, one optional number
/// and optional spec text. Tasks may link to it.
/// </summary>
public sealed class SectionItem
{
    private SectionItem(
        SectionItemId id,
        ProjectSectionId sectionId,
        string title,
        ItemStatus status,
        double? number,
        string? spec,
        int sortOrder,
        DateTimeOffset? doneAt,
        DateTimeOffset createdAt,
        DateTimeOffset modifiedAt)
    {
        Id = id;
        SectionId = sectionId;
        Title = title;
        Status = status;
        Number = number;
        Spec = spec;
        SortOrder = sortOrder;
        DoneAt = doneAt;
        CreatedAt = createdAt;
        ModifiedAt = modifiedAt;
    }

    public SectionItemId Id { get; }

    public ProjectSectionId SectionId { get; }

    public string Title { get; private set; }

    public ItemStatus Status { get; private set; }

    public double? Number { get; private set; }

    public string? Spec { get; private set; }

    public int SortOrder { get; private set; }

    /// <summary>When the item became Done; null whenever it is not Done.</summary>
    public DateTimeOffset? DoneAt { get; private set; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset ModifiedAt { get; private set; }

    public static SectionItem Create(ProjectSectionId sectionId, string title, int sortOrder, DateTimeOffset now)
        => new(
            SectionItemId.New(), sectionId, ValidateTitle(title), ItemStatus.Planned, null, null,
            ValidateOrder(sortOrder), null, now, now);

    public static SectionItem Rehydrate(
        SectionItemId id,
        ProjectSectionId sectionId,
        string title,
        ItemStatus status,
        double? number,
        string? spec,
        int sortOrder,
        DateTimeOffset? doneAt,
        DateTimeOffset createdAt,
        DateTimeOffset modifiedAt)
        => new(id, sectionId, title, status, number, spec, sortOrder, doneAt, createdAt, modifiedAt);

    public void Rename(string title, DateTimeOffset now)
    {
        Title = ValidateTitle(title);
        ModifiedAt = now;
    }

    /// <summary>
    /// Sets the status. Becoming Done stamps <see cref="DoneAt"/> (kept if already Done);
    /// leaving Done clears it.
    /// </summary>
    public void SetStatus(ItemStatus status, DateTimeOffset now)
    {
        if (!Enum.IsDefined(status))
        {
            throw new DomainException("That is not an item status.");
        }

        DoneAt = status == ItemStatus.Done ? DoneAt ?? now : null;
        Status = status;
        ModifiedAt = now;
    }

    public void SetNumber(double? number, DateTimeOffset now)
    {
        if (number is { } value && !double.IsFinite(value))
        {
            throw new DomainException("A number must be a finite value.");
        }

        Number = number;
        ModifiedAt = now;
    }

    public void SetSpec(string? spec, DateTimeOffset now)
    {
        var trimmed = spec?.Trim();
        Spec = string.IsNullOrEmpty(trimmed) ? null : trimmed;
        ModifiedAt = now;
    }

    public void Reorder(int sortOrder, DateTimeOffset now)
    {
        SortOrder = ValidateOrder(sortOrder);
        ModifiedAt = now;
    }

    private static string ValidateTitle(string title)
    {
        var trimmed = title?.Trim() ?? string.Empty;
        return trimmed.Length == 0 ? throw new DomainException("An item needs a title.") : trimmed;
    }

    private static int ValidateOrder(int sortOrder)
        => sortOrder < 0 ? throw new DomainException("Item order cannot be negative.") : sortOrder;
}
