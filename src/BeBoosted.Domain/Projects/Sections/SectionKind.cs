namespace BeBoosted.Domain.Projects.Sections;

/// <summary>
/// The fixed shape of a section. Stored as the integer value (project_sections.kind), so
/// the numbers are part of the schema and never change. Only Tracker has a view in Slice C;
/// the others arrive in Slice D.
/// </summary>
public enum SectionKind
{
    Tracker = 0,
    Sequence = 1,
    Log = 2,
    Writing = 3,
}
