using BeBoosted.Application.Planning;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// A plan approval: undoing it deletes the sessions the approval created and returns them to the
/// draft as proposals. The Calendar narrows <see cref="BlockIds"/> as those sessions are deleted
/// or become repeating, because an undo must never resurrect a deleted task nor delete a series.
/// </summary>
internal sealed class ApprovalUndoEntry(
    PlanningService planning,
    string description,
    PlanningProposalId proposalId,
    IReadOnlyList<CalendarBlockId> blockIds) : IUndoEntry
{
    /// <summary><c>Approved “Essay”</c> or <c>Approved plan · 4 sessions</c>: the toast's text, fixed at the approval.</summary>
    public string Description { get; } = description;

    public PlanningProposalId ProposalId { get; } = proposalId;

    /// <summary>
    /// How the approval was recorded, fixed with its words: one session or a plan. Its undo's
    /// refusals take their form from it (H7), so a plan narrowed by pruning still speaks as a plan.
    /// </summary>
    private readonly ApprovalKind _kind = blockIds.Count == 1 ? ApprovalKind.OneSession : ApprovalKind.WholePlan;

    /// <summary>The approved sessions still undoable; the Calendar's pruning narrows them.</summary>
    public IReadOnlyList<CalendarBlockId> BlockIds { get; set; } = blockIds;

    public void Undo() => planning.UndoApproval(ProposalId, BlockIds, _kind);
}
