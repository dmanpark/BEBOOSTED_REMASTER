namespace BeBoosted.Domain.Projects;

/// <summary>
/// Where a project stands. Stored as the integer value (projects.status), so the
/// numbers are part of the schema and never change.
/// </summary>
public enum ProjectStatus
{
    Active = 0,
    Paused = 1,
    Done = 2,
}
