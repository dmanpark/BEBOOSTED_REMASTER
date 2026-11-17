using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Application.Planning;

public sealed record PlanDraftResult(PlanningProposal Proposal, IReadOnlyList<UnplacedTask> Unplaced);

public enum RemainderDraftStatus
{
    Created,
    DraftAlreadyOpen,
    NoOpenTime,
}

public sealed record RemainderDraftResult(RemainderDraftStatus Status, PlanningProposal? Proposal, TimeSpan Remaining);

/// <summary>
/// Plan-draft use cases. Drafts never touch the approved calendar; approving a block
/// materializes it as a calendar block with the same id, which keeps approval undoable.
/// Existing schedules and synced events are never mutated by planning.
/// </summary>
public sealed class PlanningService(
    IPlanningProposalRepository proposals,
    InboxQueryService inbox,
    IPrioritizationRepository prioritization,
    CalendarService calendar,
    ICalendarMutations mutations,
    IClock clock,
    CalibrationService? calibration = null,
    IProjectRepository? projects = null,
    CoverageService? coverage = null,
    ProjectSortService? projectSort = null)
{
    /// <summary>
    /// A whole plan's approval refused for good: it covers several sessions and has no one title to
    /// name (the owner's ruling of 2026-11-16). One session's approval names its task instead.
    /// </summary>
    private const string PlanChangedSince = "The approved plan has changed since, so this can't be undone.";

    /// <summary>
    /// Creates a fresh draft for the period, replacing any existing draft. The
    /// replacement is planned first without touching persistence; then one
    /// transaction discards the current active draft (re-read through the
    /// transaction-bound repository) and saves the new draft together, so a
    /// failure anywhere leaves the previous draft as the unchanged active draft.
    /// </summary>
    public PlanDraftResult CreateDraft(PlanningPeriod period)
    {
        var (from, to) = period.Kind == PlanningPeriodKind.Today
            ? (period.Anchor, period.Anchor)
            : (period.Anchor, period.Anchor.AddDays(6));

        var candidates = inbox.GetInboxTasks();
        var ranks = prioritization.GetRanks(period.Key).ToDictionary(r => r.TaskId);
        var occurrences = calendar.GetOccurrences(from, to);
        var now = clock.Now;
        var projectNameByTask = candidates
            .Where(task => task.ProjectId is not null)
            .ToDictionary(
                task => task.Id,
                task => task.ProjectId is { } projectId
                    ? projects?.GetById(projectId)?.Name
                    : null);

        var result = DeterministicScheduler.Plan(
            candidates,
            occurrences,
            ranks,
            from,
            to,
            DateOnly.FromDateTime(now.LocalDateTime),
            TimeOnly.FromDateTime(now.LocalDateTime),
            calibration?.RatioLookup(),
            taskId => projectNameByTask.GetValueOrDefault(taskId),
            coverage?.ForAll(candidates),
            WeeksProjectTiers(from));

        var proposal = PlanningProposal.CreateDraft(period, result.Blocks, now);
        if (result.Blocks.Count > 0)
        {
            mutations.Execute((_, _, _, proposalRepo) =>
            {
                if (proposalRepo.GetActiveDraft() is { } existing)
                {
                    existing.Discard(now);
                    proposalRepo.Save(existing);
                }

                proposalRepo.Save(proposal);
            });
        }

        // An empty plan writes nothing: it must not discard the draft the user can
        // see, and a zero-block draft must never survive as the invisible active one.
        return new PlanDraftResult(proposal, result.Unplaced);
    }

    /// <summary>
    /// Re-slot on drift: proposes the remainder of a task that was just recorded "Needs
    /// more time" as a one-task draft for this week, from now through Sunday. Unlike
    /// <see cref="CreateDraft"/> it never replaces anything — while a plan draft is open
    /// (read live through the transaction) it writes nothing and says so. The task's
    /// persisted estimate already equals <paramref name="remaining"/>, so the plan sizes
    /// the block from it like any other draft, calibration included; the label and the
    /// Why source state <paramref name="remaining"/> itself, whatever length is planned.
    /// Nothing placed writes nothing.
    /// </summary>
    public RemainderDraftResult CreateRemainderDraft(TaskId taskId, TimeSpan remaining, DateOnly recordedOn)
    {
        var task = calendar.GetTask(taskId)
            ?? throw new DomainException("That session's task no longer exists.");
        var now = clock.Now;
        var today = DateOnly.FromDateTime(now.LocalDateTime);

        // The same period a "This week" draft uses, so the draft panel and its actions
        // treat this draft like any other; the plan itself starts today, not Monday.
        var period = PlanningPeriod.ForWeek(today);
        var sunday = period.Anchor.AddDays(6);
        IReadOnlyList<TaskItem> candidates = [task];
        var projectName = task.ProjectId is { } projectId ? projects?.GetById(projectId)?.Name : null;

        var result = DeterministicScheduler.Plan(
            candidates,
            calendar.GetOccurrences(today, sunday),
            prioritization.GetRanks(period.Key).ToDictionary(r => r.TaskId),
            today,
            sunday,
            today,
            TimeOnly.FromDateTime(now.LocalDateTime),
            calibration?.RatioLookup(),
            id => id == task.Id ? projectName : null,
            coverage?.ForAll(candidates),
            WeeksProjectTiers(today));

        var left = DurationText.Format(remaining);
        var label = string.Create(CultureInfo.InvariantCulture, $"Re-slot · {left} left");
        var source = string.Create(
            CultureInfo.InvariantCulture,
            $"Needs more time on {recordedOn.ToString("ddd", CultureInfo.CurrentCulture)} · {left} left");
        var proposal = PlanningProposal.CreateDraft(
            period,
            result.Blocks.Select(block => new ProposedBlock(
                block.Id,
                block.TaskId,
                block.Date,
                block.StartTime,
                block.EndTime,
                block.Why with { Source = source },
                label)),
            now);

        var status = RemainderDraftStatus.Created;
        mutations.Execute((_, _, _, proposalRepo) =>
        {
            if (proposalRepo.GetActiveDraft() is not null)
            {
                status = RemainderDraftStatus.DraftAlreadyOpen;
                return;
            }

            if (proposal.Blocks.Count == 0)
            {
                status = RemainderDraftStatus.NoOpenTime;
                return;
            }

            proposalRepo.Save(proposal);
        });

        return new RemainderDraftResult(
            status, status == RemainderDraftStatus.Created ? proposal : null, remaining);
    }

    /// <summary>
    /// The project tier of the week a draft starts in. The project sort is weekly, so Week,
    /// Today, and re-slot drafts all read the enclosing week's tier.
    /// </summary>
    private IReadOnlyDictionary<ProjectId, PlanningTier>? WeeksProjectTiers(DateOnly draftStart)
        => projectSort?.GetTierLookup(PlanningPeriod.ForWeek(draftStart));

    public PlanningProposal? GetActiveDraft() => proposals.GetActiveDraft();

    public void MoveBlock(PlanningProposalId proposalId, CalendarBlockId blockId, DateOnly date, TimeOnly start)
    {
        var proposal = Require(proposalId);
        proposal.MoveBlock(blockId, date, start, clock.Now);
        proposals.Save(proposal);
    }

    public void ResizeBlock(PlanningProposalId proposalId, CalendarBlockId blockId, TimeOnly end)
    {
        var proposal = Require(proposalId);
        proposal.ResizeBlock(blockId, end, clock.Now);
        proposals.Save(proposal);
    }

    public void RemoveBlock(PlanningProposalId proposalId, CalendarBlockId blockId)
    {
        var proposal = Require(proposalId);
        proposal.RemoveBlock(blockId, clock.Now);
        proposals.Save(proposal);
    }

    /// <summary>Approves one draft block into a real calendar block. Returns its id.</summary>
    public CalendarBlockId ApproveBlock(PlanningProposalId proposalId, CalendarBlockId blockId)
        => ApproveAtomically(proposalId, [blockId]).Single();

    /// <summary>Approves every pending block. Returns the created calendar block ids.</summary>
    public IReadOnlyList<CalendarBlockId> ApproveAll(PlanningProposalId proposalId)
        => ApproveAtomically(proposalId, blockIds: null);

    /// <summary>
    /// One transaction for the whole approval: load the proposal through the
    /// transaction-bound repository, validate everything (the proposal still an
    /// active draft, every target still pending, every Task existing and not
    /// completed) before the first write, materialize every calendar block and
    /// approve every draft block, save the proposal once, and commit once. The
    /// created ids are returned only after the commit succeeds — a failure anywhere
    /// leaves every block and status untouched, so a retry never collides.
    /// </summary>
    private IReadOnlyList<CalendarBlockId> ApproveAtomically(
        PlanningProposalId proposalId, IReadOnlyList<CalendarBlockId>? blockIds)
    {
        var created = new List<CalendarBlockId>();
        mutations.Execute((blockRepo, _, taskRepo, proposalRepo) =>
        {
            var proposal = proposalRepo.GetById(proposalId)
                ?? throw new DomainException("That plan draft no longer exists.");
            if (proposal.State != ProposalState.Draft)
            {
                throw new DomainException(
                    "That plan draft is no longer active — only an active draft can be approved.");
            }

            var targets = blockIds is null
                ? proposal.PendingBlocks.ToList()
                : blockIds.Select(proposal.GetBlock).ToList();

            foreach (var block in targets)
            {
                if (block.Status != ProposedBlockStatus.Pending)
                {
                    throw new DomainException("Only pending draft sessions can be approved.");
                }

                var task = taskRepo.GetById(block.TaskId)
                    ?? throw new DomainException(
                        "A proposed session's task no longer exists — re-plan to refresh the draft.");
                if (task.IsCompleted)
                {
                    throw new DomainException(
                        $"\"{task.Title}\" is already complete — reopen it or re-plan before scheduling it.");
                }
            }

            if (targets.Count == 0)
            {
                return;
            }

            var now = clock.Now;
            foreach (var block in targets)
            {
                proposal.ApproveBlock(block.Id, now);
                blockRepo.Add(CalendarBlock.Rehydrate(
                    block.Id,
                    block.TaskId,
                    title: null,
                    block.Date,
                    block.StartTime,
                    block.EndTime,
                    BlockKind.TaskSession,
                    recurrence: null,
                    CalendarBlock.LocalProvider,
                    externalId: null,
                    syncState: 0,
                    BlockOutcome.None,
                    outcomeRecordedAt: null,
                    now,
                    now));
                created.Add(block.Id);
            }

            proposalRepo.Save(proposal);
        });
        return created;
    }

    /// <summary>
    /// Undoes an approval as one transaction: the complete request is validated
    /// before any write — non-empty, no duplicates, the proposal still undoable
    /// against the live active draft, every id an approved block of the proposal,
    /// and every physical calendar block still the one-off local session that its
    /// approval created, with no outcome, ledger row or note since; and last, because
    /// it alone can clear, no newer draft in the way. Only then are the calendar blocks
    /// removed and the draft blocks reverted, with one proposal save. A failure
    /// restores the approved proposal and every calendar block together.
    /// <para>
    /// A session that has changed since is refused, for good, with the stale sentence in the form
    /// for how the approval was recorded (the owner's rulings of 2026-11-16): one session's names
    /// that session's task, a whole plan's says the plan has changed since. Four refusals for good
    /// keep their own words: a draft that no longer exists, a plan replaced, a plan no longer the
    /// active one, and a session no longer part of the draft (as do the guards on an empty or a
    /// repeated request, before the transaction).
    /// <paramref name="recordedAs"/> is the kind, which only the caller knows once pruning has
    /// narrowed the ids; when it is not given, one id is one session's approval and several a plan's.
    /// <paramref name="recordedTitle"/> is the title one session's approval recorded, the one its
    /// toast and its row show (a row's words are frozen at the change, ruling 4); when it is not
    /// given, the task's title is read in this transaction. A session that now repeats is named in
    /// either kind, since a series is about that one session: by the recorded title in one
    /// session's approval, by its task's title in a plan's, whose toast named no session.
    /// </para>
    /// </summary>
    public void UndoApproval(
        PlanningProposalId proposalId,
        IReadOnlyList<CalendarBlockId> blockIds,
        ApprovalKind? recordedAs = null,
        string? recordedTitle = null)
    {
        if (blockIds.Count == 0)
        {
            throw new DomainException("There is nothing to undo.");
        }

        if (blockIds.Distinct().Count() != blockIds.Count)
        {
            throw new DomainException("An undo request can't name the same session twice.");
        }

        var kind = recordedAs ?? (blockIds.Count == 1 ? ApprovalKind.OneSession : ApprovalKind.WholePlan);
        mutations.Execute((blockRepo, _, taskRepo, proposalRepo, ledger, noteRepo) =>
        {
            var proposal = proposalRepo.GetById(proposalId)
                ?? throw new DomainException("That plan draft no longer exists.");
            var activeDraft = proposalRepo.GetActiveDraft();
            RequireUndoable(proposal, activeDraft);

            // One session's approval speaks of it by the title it recorded, when its caller gives it.
            string NameOf(ProposedBlock block)
                => kind == ApprovalKind.OneSession && recordedTitle is { } recorded
                    ? recorded
                    : TitleOf(block, taskRepo);

            // The stale sentence, in the form for how the approval was recorded.
            DomainException ChangedSince(ProposedBlock block)
                => kind == ApprovalKind.OneSession
                    ? CalendarService.Stale(NameOf(block))
                    : new DomainException(PlanChangedSince);

            var targets = blockIds.Select(proposal.GetBlock).ToList();
            foreach (var block in targets)
            {
                // Undone already, or no longer part of the approval: it has changed since.
                if (block.Status != ProposedBlockStatus.Approved)
                {
                    throw ChangedSince(block);
                }

                var physical = blockRepo.GetById(block.Id) ?? throw ChangedSince(block);
                if (physical.Kind != BlockKind.TaskSession
                    || physical.Provider != CalendarBlock.LocalProvider
                    || physical.TaskId != block.TaskId)
                {
                    throw ChangedSince(block);
                }

                // The approval created a one-off session. Once that session stands
                // for a repeating series, deleting it would take the whole series
                // with it — far more than the approval ever added.
                if (physical.Recurrence is not null)
                {
                    throw new DomainException(
                        $"“{NameOf(block)}” now repeats, so undoing its approval would delete the whole series.");
                }

                // A session given an outcome since (Done, Needs more time, Didn't happen) has
                // changed since its approval: deleting it would take its outcome, its ledger row
                // and its note with it. The whole undo is refused as stale, before anything is
                // written, as a swap's or a push's is when a session gained an outcome.
                if (physical.Outcome != BlockOutcome.None
                    || ledger.GetForTask(block.TaskId).Any(row => row.BlockId == block.Id)
                    || noteRepo.GetForBlock(block.Id).Count > 0)
                {
                    throw ChangedSince(block);
                }
            }

            // Every refusal above is for good. Only once all of them have passed is a newer draft
            // in the way worth saying: its sentence asks the user to discard it, and that will help.
            RequireNoNewerDraft(proposal, activeDraft);

            var now = clock.Now;
            foreach (var block in targets)
            {
                blockRepo.Delete(block.Id);
                proposal.RevertBlock(block.Id, now);
            }

            proposalRepo.Save(proposal);
        });
    }

    /// <summary>
    /// The title of the task an approved session belongs to, read in the undo's transaction. A
    /// proposal's session never outlives its task (deleting a task withdraws its proposal rows in
    /// the same transaction, and the store's foreign key cascades them), so one is always there.
    /// </summary>
    private static string TitleOf(ProposedBlock block, ITaskRepository tasks)
        => tasks.GetById(block.TaskId)?.Title
            ?? throw new InvalidOperationException(
                "An approved session's task is gone, though deleting a task withdraws its sessions from every plan.");

    /// <summary>
    /// Undo never resurrects a plan the user has already replaced. Checked against the live
    /// active draft read through the same transaction, before the first delete or revert: a
    /// replaced plan is gone for good, and a plan still in Draft must be the current one. Both
    /// refusals are for good; the one that can clear is <see cref="RequireNoNewerDraft"/>.
    /// </summary>
    private static void RequireUndoable(PlanningProposal proposal, PlanningProposal? activeDraft)
    {
        var rejection = proposal.State switch
        {
            ProposalState.Discarded =>
                "That plan was replaced — its approvals can no longer be undone.",
            ProposalState.Draft when activeDraft?.Id != proposal.Id =>
                "That plan is no longer the active one — its approvals can no longer be undone.",
            _ => null,
        };

        if (rejection is not null)
        {
            throw new DomainException(rejection);
        }
    }

    /// <summary>
    /// Undo may never leave two active plans behind: a fully approved plan reopens only while no
    /// newer draft is waiting, and the newer plan is never discarded or altered to make room. This
    /// is the one refusal that can clear: nothing about the approval has changed, and once that
    /// draft is discarded the undo runs, so it is an <see cref="UndoBlockedException"/>. It is
    /// checked after every refusal that is for good, so its sentence is shown only when doing what
    /// it asks will let the undo go ahead.
    /// </summary>
    private static void RequireNoNewerDraft(PlanningProposal proposal, PlanningProposal? activeDraft)
    {
        if (proposal.State == ProposalState.Approved && activeDraft is not null)
        {
            throw new UndoBlockedException(
                "A newer plan draft is active — discard it before undoing this approval.");
        }
    }

    /// <summary>Discards the draft — loaded and validated live inside the transaction,
    /// so only a still-active draft can be discarded.</summary>
    public void DiscardDraft(PlanningProposalId proposalId)
    {
        mutations.Execute((_, _, _, proposalRepo) =>
        {
            var proposal = proposalRepo.GetById(proposalId)
                ?? throw new DomainException("That plan draft no longer exists.");
            if (proposal.State != ProposalState.Draft)
            {
                throw new DomainException("Only an active plan draft can be discarded.");
            }

            proposal.Discard(clock.Now);
            proposalRepo.Save(proposal);
        });
    }

    private PlanningProposal Require(PlanningProposalId id)
        => proposals.GetById(id) ?? throw new DomainException("That plan draft no longer exists.");
}
