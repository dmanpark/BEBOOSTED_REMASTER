using BeBoosted.Domain;

namespace BeBoosted.Application.Projects;

/// <summary>
/// What the calendar says happened for one item: the Done outcomes in the session ledger of
/// the tasks linked to it. Needs-more-time and Didn't-happen rows are not counted. It reports
/// facts only and never changes the item's status, which only the owner sets.
/// </summary>
/// <param name="Sessions">How many Done sessions the linked tasks have.</param>
/// <param name="Minutes">Those sessions' planned minutes, summed.</param>
/// <param name="LastWorked">The latest of those sessions' dates; null when there are none.</param>
/// <param name="LinkedTasks">Every task linked to the item, in capture order, each with its own count.</param>
public sealed record ItemEvidence(
    int Sessions,
    int Minutes,
    DateOnly? LastWorked,
    IReadOnlyList<LinkedTaskEvidence> LinkedTasks);

/// <summary>
/// One linked task's own sessions. <paramref name="SessionsPlanned"/> counts its one-off
/// sessions, resolved ones included, as the task editor's "SESSION X OF N" does, also when a
/// repeating schedule sits beside them; it is null only when every session the task has
/// repeats, which has no count. <paramref name="SessionsDone"/> counts the Done sessions among
/// those same one-offs, so it never exceeds the plan; when the plan is null it counts every
/// Done occurrence. The item's own <see cref="ItemEvidence.Sessions"/> counts every Done
/// session of every linked task, repeating occurrences included.
/// </summary>
public sealed record LinkedTaskEvidence(
    TaskId TaskId,
    string Title,
    bool IsCompleted,
    int SessionsDone,
    int? SessionsPlanned);
