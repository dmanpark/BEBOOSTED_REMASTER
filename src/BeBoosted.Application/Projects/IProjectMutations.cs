using BeBoosted.Application.Tasks;

namespace BeBoosted.Application.Projects;

/// <summary>
/// Runs a project mutation as one atomic unit: everything commits, or an exception
/// rolls the whole mutation back and rethrows. Implementations provide repositories
/// bound to that single unit of work, so deleting a project can remove its Files,
/// resources, groups, and task links together or not at all, creating a project in a
/// new area can write the area and the project together, and creating a Writing section
/// can write the section, its Note and a new File for it together.
/// </summary>
public interface IProjectMutations
{
    /// <summary>
    /// Every repository the unit binds. Areas come after groups, and sections after areas, so
    /// the repositories that were here first keep their positions.
    /// </summary>
    void Execute(
        Action<IProjectRepository, IProjectFileRepository, IResourceRepository, ITaskRepository,
            IResourceGroupRepository, IAreaRepository, IProjectSectionRepository> mutation);

    /// <summary>Convenience overload for mutations that never touch sections.</summary>
    void Execute(
        Action<IProjectRepository, IProjectFileRepository, IResourceRepository, ITaskRepository,
            IResourceGroupRepository, IAreaRepository> mutation)
        => Execute((projects, files, resources, tasks, groups, areas, _)
            => mutation(projects, files, resources, tasks, groups, areas));

    /// <summary>Convenience overload for mutations that never touch areas or sections.</summary>
    void Execute(
        Action<IProjectRepository, IProjectFileRepository, IResourceRepository, ITaskRepository,
            IResourceGroupRepository> mutation)
        => Execute((projects, files, resources, tasks, groups, _, _) => mutation(projects, files, resources, tasks, groups));
}
