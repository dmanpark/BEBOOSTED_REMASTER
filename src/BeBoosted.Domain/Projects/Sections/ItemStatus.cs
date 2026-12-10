namespace BeBoosted.Domain.Projects.Sections;

/// <summary>
/// Where an item stands. Stored as the integer value (section_items.status), so the numbers
/// are part of the schema and never change. A Sequence step keeps its check in the same
/// column: Done (2) is checked, Planned (0) is not.
/// </summary>
public enum ItemStatus
{
    Planned = 0,
    InProgress = 1,
    Done = 2,
    Dropped = 3,
}
