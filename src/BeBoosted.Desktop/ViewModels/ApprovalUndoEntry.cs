using BeBoosted.Application.Planning;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// A plan approval: undoing it deletes the sessions the approval created and returns them to the
/// draft as proposals. The Calendar narrows <see cref="BlockIds"/> as those sessions are deleted
/// or become repeating, because an undo must never resurrect a deleted task nor delete a series.
/// </summary>
internal sealed class ApprovalUndoEntry : IUndoEntry
{
    private readonly PlanningService _planning;

    /// <summary>
    /// How the approval was recorded, fixed with its words: one session or a plan. Its undo's
    /// refusals take their form from it (H7), so a plan narrowed by pruning still speaks as a plan.
    /// </summary>
    private readonly ApprovalKind _kind;

    /// <summary>
    /// One session's title as the approval recorded it, the one its toast and its row show; its
    /// refusals name it too, since a row's words are frozen at the change (ruling 4). None for a plan.
    /// </summary>
    private readonly string? _title;

    private ApprovalUndoEntry(
        PlanningService planning,
        string description,
        PlanningProposalId proposalId,
        IReadOnlyList<CalendarBlockId> blockIds,
        ApprovalKind kind,
        string? title)
    {
        _planning = planning;
        Description = description;
        ProposalId = proposalId;
        BlockIds = blockIds;
        _kind = kind;
        _title = title;
    }

    /// <summary><c>Approved “Essay”</c> or <c>Approved plan · 4 sessions</c>: the toast's text, fixed at the approval.</summary>
    public string Description { get; }

    public PlanningProposalId ProposalId { get; }

    /// <summary>The approved sessions still undoable; the Calendar's pruning narrows them.</summary>
    public IReadOnlyList<CalendarBlockId> BlockIds { get; set; }

    /// <summary>
    /// The entry for an approval that created <paramref name="created"/>, whose tasks' titles were
    /// read before it wrote. Whether it is one session's or a plan's is decided here, once, and both
    /// its words (the owner's of 2026-11-14: <c>Approved “Essay”</c>, <c>Approved plan · 4
    /// sessions</c>) and its undo's refusals follow from that, so the two cannot disagree. A session
    /// the service approved always has its title: the service approves a session only while its task
    /// exists, and the title came from that same store just before.
    /// </summary>
    public static ApprovalUndoEntry For(
        PlanningService planning,
        PlanningProposalId proposalId,
        IReadOnlyList<CalendarBlockId> created,
        IReadOnlyDictionary<CalendarBlockId, string> titles)
    {
        if (created.Count == 1)
        {
            var title = titles[created[0]];
            return new(planning, $"Approved “{title}”", proposalId, created, ApprovalKind.OneSession, title);
        }

        return new(
            planning, $"Approved plan · {created.Count} sessions", proposalId, created, ApprovalKind.WholePlan, null);
    }

    public void Undo() => _planning.UndoApproval(ProposalId, BlockIds, _kind, _title);
}
