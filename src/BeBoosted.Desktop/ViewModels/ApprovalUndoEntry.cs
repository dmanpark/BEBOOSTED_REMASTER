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

    /// <summary>The approved sessions still undoable; the Calendar's pruning narrows them.</summary>
    public IReadOnlyList<CalendarBlockId> BlockIds { get; set; } = blockIds;

    public void Undo() => planning.UndoApproval(ProposalId, BlockIds);
}
