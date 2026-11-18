using BeBoosted.Application.Planning;
using BeBoosted.Application.Tasks;

namespace BeBoosted.Application.Calendar;

/// <summary>
/// Runs a task-and-schedule mutation as one atomic unit: everything commits, or an
/// exception rolls the whole mutation back and rethrows. Implementations provide
/// repositories bound to that single unit of work — including planning proposals,
/// so deleting a Task can withdraw its proposal blocks in the same transaction,
/// handoff notes, so a note is written, removed, or moved with its session's outcome,
/// and occurrence exceptions, so a skipped or moved occurrence changes with its series.
/// </summary>
public interface ICalendarMutations
{
    void Execute(
        Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository,
            IPlanningProposalRepository, ISessionOutcomeLedger, ISessionNoteRepository,
            IOccurrenceExceptionRepository> mutation);

    /// <summary>Convenience overload for mutations that never touch occurrence exceptions.</summary>
    void Execute(
        Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository,
            IPlanningProposalRepository, ISessionOutcomeLedger, ISessionNoteRepository> mutation)
        => Execute((blocks, completions, tasks, proposals, ledger, notes, _) =>
            mutation(blocks, completions, tasks, proposals, ledger, notes));

    /// <summary>Convenience overload for mutations that never touch handoff notes.</summary>
    void Execute(
        Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository,
            IPlanningProposalRepository, ISessionOutcomeLedger> mutation)
        => Execute((blocks, completions, tasks, proposals, ledger, _, _) =>
            mutation(blocks, completions, tasks, proposals, ledger));

    /// <summary>Convenience overload for mutations that never touch the outcome ledger.</summary>
    void Execute(
        Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository,
            IPlanningProposalRepository> mutation)
        => Execute((blocks, completions, tasks, proposals, _, _, _) =>
            mutation(blocks, completions, tasks, proposals));

    /// <summary>Convenience overload for mutations that never touch planning proposals.</summary>
    void Execute(
        Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository> mutation)
        => Execute((blocks, completions, tasks, _, _, _, _) => mutation(blocks, completions, tasks));
}
