namespace BeBoosted.Domain.Projects;

/// <summary>
/// A named group of projects (School, Home). Flat: an area holds projects and nothing else,
/// and a project belongs to at most one.
/// </summary>
public sealed class Area
{
    private Area(AreaId id, string name, int sortOrder, DateTimeOffset createdAt, DateTimeOffset modifiedAt)
    {
        Id = id;
        Name = name;
        SortOrder = sortOrder;
        CreatedAt = createdAt;
        ModifiedAt = modifiedAt;
    }

    public AreaId Id { get; }

    public string Name { get; private set; }

    public int SortOrder { get; private set; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset ModifiedAt { get; private set; }

    public static Area Create(string name, int sortOrder, DateTimeOffset now)
        => new(AreaId.New(), ValidateName(name), sortOrder, now, now);

    public static Area Rehydrate(
        AreaId id, string name, int sortOrder, DateTimeOffset createdAt, DateTimeOffset modifiedAt)
        => new(id, name, sortOrder, createdAt, modifiedAt);

    public void Rename(string name, DateTimeOffset now)
    {
        Name = ValidateName(name);
        ModifiedAt = now;
    }

    /// <summary>Places the area in the index's order. The order is never negative.</summary>
    public void Reorder(int sortOrder, DateTimeOffset now)
    {
        SortOrder = sortOrder < 0 ? throw new DomainException("Area order cannot be negative.") : sortOrder;
        ModifiedAt = now;
    }

    private static string ValidateName(string name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        return trimmed.Length == 0 ? throw new DomainException("An area needs a name.") : trimmed;
    }
}
