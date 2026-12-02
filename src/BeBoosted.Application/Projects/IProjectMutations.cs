using BeBoosted.Application.Tasks;

namespace BeBoosted.Application.Projects;

/// <summary>
/// Runs a project mutation as one atomic unit: everything commits, or an exception
/// rolls the whole mutation back and rethrows. Implementations provide repositories
/// bound to that single unit of work, so deleting a project can remove its Files,
/// resources, groups, and task links together or not at all, and creating a project in a
/// new area can write the area and the project together.
/// </summary>
public interface IProjectMutations
{
    /// <summary>
    /// Every repository the unit binds. Areas come last, after groups, so the repositories
    /// that were here first keep their positions.
    /// </summary>
    void Execute(
        Action<IProjectRepository, IProjectFileRepository, IResourceRepository, ITaskRepository,
            IResourceGroupRepository, IAreaRepository> mutation);

    /// <summary>Convenience overload for mutations that never touch areas.</summary>
    void Execute(
        Action<IProjectRepository, IProjectFileRepository, IResourceRepository, ITaskRepository,
            IResourceGroupRepository> mutation)
        => Execute((projects, files, resources, tasks, groups, _) => mutation(projects, files, resources, tasks, groups));
}
