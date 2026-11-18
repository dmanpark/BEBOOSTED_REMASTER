namespace BeBoosted.Application.Planning;

/// <summary>
/// How an approval was recorded, and so how its undo's refusals name it (the owner's rulings of
/// 2026-11-16): one session's approval names that session's task, a whole plan's speaks of the plan.
/// It is fixed when the approval is made, so an approval of a plan narrowed since stays a plan's.
/// </summary>
public enum ApprovalKind
{
    /// <summary>One session approved (<c>Approved “Essay”</c>), on its own or as a plan of one.</summary>
    OneSession,

    /// <summary>A plan of several sessions approved at once (<c>Approved plan · 4 sessions</c>).</summary>
    WholePlan,
}
