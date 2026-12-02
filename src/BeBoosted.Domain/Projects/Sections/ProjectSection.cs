namespace BeBoosted.Domain.Projects.Sections;

/// <summary>
/// A named, fixed-shape part of a project (a Tracker of items, say). Its items live in
/// section_items and go with it when it is deleted.
/// </summary>
public sealed class ProjectSection
{
    private ProjectSection(
        ProjectSectionId id,
        ProjectId projectId,
        SectionKind kind,
        string title,
        string? numberLabel,
        int sortOrder,
        DateTimeOffset createdAt,
        DateTimeOffset modifiedAt)
    {
        Id = id;
        ProjectId = projectId;
        Kind = kind;
        Title = title;
        NumberLabel = numberLabel;
        SortOrder = sortOrder;
        CreatedAt = createdAt;
        ModifiedAt = modifiedAt;
    }

    public ProjectSectionId Id { get; }

    public ProjectId ProjectId { get; }

    public SectionKind Kind { get; }

    public string Title { get; private set; }

    /// <summary>The heading of the items' one number ("Qty", "HP"), or null for none.</summary>
    public string? NumberLabel { get; private set; }

    public int SortOrder { get; private set; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset ModifiedAt { get; private set; }

    public static ProjectSection Create(
        ProjectId projectId, SectionKind kind, string title, string? numberLabel, int sortOrder, DateTimeOffset now)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new DomainException("That is not a section kind.");
        }

        return new(
            ProjectSectionId.New(), projectId, kind, ValidateTitle(title), NormalizeLabel(numberLabel),
            ValidateOrder(sortOrder), now, now);
    }

    public static ProjectSection Rehydrate(
        ProjectSectionId id,
        ProjectId projectId,
        SectionKind kind,
        string title,
        string? numberLabel,
        int sortOrder,
        DateTimeOffset createdAt,
        DateTimeOffset modifiedAt)
        => new(id, projectId, kind, title, numberLabel, sortOrder, createdAt, modifiedAt);

    public void Rename(string title, DateTimeOffset now)
    {
        Title = ValidateTitle(title);
        ModifiedAt = now;
    }

    public void SetNumberLabel(string? numberLabel, DateTimeOffset now)
    {
        NumberLabel = NormalizeLabel(numberLabel);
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
        return trimmed.Length == 0 ? throw new DomainException("A section needs a name.") : trimmed;
    }

    private static string? NormalizeLabel(string? label)
    {
        var trimmed = label?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static int ValidateOrder(int sortOrder)
        => sortOrder < 0 ? throw new DomainException("Section order cannot be negative.") : sortOrder;
}
