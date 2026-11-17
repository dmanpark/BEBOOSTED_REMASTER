using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Planning;
using BeBoosted.Infrastructure.Prioritization;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Planning;

/// <summary>
/// An approval's undo deletes the sessions it created. A session given an outcome since (Done,
/// Needs more time, Didn't happen) has changed since its approval, and deleting it would take its
/// ledger row and note with it, so the whole undo is refused as stale, before anything is written
/// (H3a-O1, the controller's ruling of 2026-11-14). On SQLite, where the cascades are real.
/// </summary>
public sealed class UndoApprovalOutcomeTests : IDisposable
{
    private const string PlanChangedSince = "The approved plan has changed since, so this can't be undone.";

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now { get; } = new(2026, 8, 11, 18, 10, 0, TimeSpan.FromHours(-7));

        public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);
    }

    /// <summary>Tuesday, 2026-08-11; both sessions are over by the clock's 18:10.</summary>
    private static readonly DateOnly Tuesday = new(2026, 8, 11);

    private readonly TempDatabase _database = new();
    private readonly FixedClock _clock = new();
    private readonly SqliteTaskRepository _tasks;
    private readonly SqliteCalendarBlockRepository _blocks;
    private readonly SqlitePlanningProposalRepository _proposals;

    public UndoApprovalOutcomeTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _tasks = new SqliteTaskRepository(_database.Factory);
        _blocks = new SqliteCalendarBlockRepository(_database.Factory);
        _proposals = new SqlitePlanningProposalRepository(_database.Factory);
    }

    public void Dispose() => _database.Dispose();

    private CalendarService CreateCalendar() => new(
        _blocks, new SqliteOccurrenceCompletionRepository(_database.Factory),
        new SqliteCalendarMutations(_database.Factory), _tasks, _clock,
        new SqliteSessionNoteRepository(_database.Factory),
        new SqliteOccurrenceExceptionRepository(_database.Factory));

    private PlanningService CreatePlanning() => new(
        _proposals, new InboxQueryService(_tasks, _blocks),
        new SqlitePrioritizationRepository(_database.Factory), CreateCalendar(),
        new SqliteCalendarMutations(_database.Factory), _clock);

    private TaskItem AddTask(string title)
    {
        var task = TaskItem.Create(title, _clock.Now, estimatedDuration: TimeSpan.FromMinutes(60));
        _tasks.Add(task);
        return task;
    }

    /// <summary>A plan of one session per task, at 15:00 and 16:00, approved whole.</summary>
    private (PlanningProposal Draft, IReadOnlyList<CalendarBlockId> Approved) ApproveAPlanOf(params TaskItem[] tasks)
    {
        var draft = PlanningProposal.CreateDraft(
            PlanningPeriod.ForToday(Tuesday),
            tasks.Select((task, index) => new ProposedBlock(
                CalendarBlockId.New(), task.Id, Tuesday,
                new TimeOnly(15 + index, 0), new TimeOnly(16 + index, 0),
                new WhyEvidence(null, "1 h", null, "free", null))),
            _clock.Now);
        _proposals.Save(draft);
        return (draft, CreatePlanning().ApproveAll(draft.Id));
    }

    [Theory]
    [InlineData(BlockOutcome.Done)]
    [InlineData(BlockOutcome.NeedsMoreTime)]
    [InlineData(BlockOutcome.DidntHappen)]
    public void UndoingAnApproval_OneOfWhoseSessionsHasAnOutcomeSince_IsRefusedAsStale_AndDeletesNothing(BlockOutcome outcome)
    {
        var essay = AddTask("Essay outline");
        var vocab = AddTask("Vocab review");
        var (draft, approved) = ApproveAPlanOf(essay, vocab);
        Assert.Equal(2, approved.Count);
        var marked = approved[0];
        CreateCalendar().RecordOutcome(
            marked, outcome, outcome == BlockOutcome.NeedsMoreTime ? TimeSpan.FromMinutes(30) : null,
            "Stopped after the second paragraph");

        var refusal = Assert.Throws<DomainException>(() => CreatePlanning().UndoApproval(draft.Id, approved));

        Assert.Equal(PlanChangedSince, refusal.Message);
        // Nothing was deleted: both sessions, the outcome, its ledger row and its note are there…
        var blocks = new SqliteCalendarBlockRepository(_database.Factory);
        Assert.Equal(outcome, Assert.IsType<CalendarBlock>(blocks.GetById(marked)).Outcome);
        Assert.NotNull(blocks.GetById(approved[1]));
        Assert.Single(
            new SqliteSessionOutcomeLedger(_database.Factory).GetForTask(essay.Id),
            row => row.BlockId == marked && row.Outcome == outcome);
        Assert.Equal(
            "Stopped after the second paragraph",
            Assert.IsType<SessionNote>(new SqliteSessionNoteRepository(_database.Factory).Get(marked, Tuesday)).Note);
        // …and the approval still stands, both of its sessions approved.
        var proposal = Assert.IsType<PlanningProposal>(new SqlitePlanningProposalRepository(_database.Factory).GetById(draft.Id));
        Assert.Equal(ProposalState.Approved, proposal.State);
        Assert.All(approved, id => Assert.Equal(ProposedBlockStatus.Approved, proposal.GetBlock(id).Status));
    }

    // ---- H3a-O1 fix round: a refusal for good comes before one that can clear ----

    /// <summary>
    /// Another draft in the way would clear once discarded, but a session given an outcome since
    /// never will. So the undo says the approved plan has changed since, so it can't be undone, for
    /// good, rather than ask the user to discard the draft and then refuse anyway (the review's
    /// Needs-more-time scenario).
    /// </summary>
    [Fact]
    public void AnApprovalWithAnOutcomeSince_IsRefusedForGood_EvenWhileANewerDraftIsActive()
    {
        var essay = AddTask("Essay outline");
        var vocab = AddTask("Vocab review");
        var (draft, approved) = ApproveAPlanOf(essay, vocab);
        CreateCalendar().RecordOutcome(approved[0], BlockOutcome.Done, null, "Stopped after the second paragraph");
        var newer = SaveADraftFor(AddTask("Lab report"));
        Assert.Equal(newer.Id, Assert.IsType<PlanningProposal>(new SqlitePlanningProposalRepository(_database.Factory).GetActiveDraft()).Id);

        var refusal = Assert.Throws<DomainException>(() => CreatePlanning().UndoApproval(draft.Id, approved));

        Assert.Equal(PlanChangedSince, refusal.Message);
        AssertNothingWasUndone(draft, approved);
        Assert.NotNull(new SqliteSessionNoteRepository(_database.Factory).Get(approved[0], Tuesday));
        Assert.Equal(newer.Id, Assert.IsType<PlanningProposal>(new SqlitePlanningProposalRepository(_database.Factory).GetActiveDraft()).Id);
    }

    // ---- Each clause of the check on its own ----

    /// <summary>
    /// No path in the app leaves a ledger row on a one-off session whose outcome is None (rows are
    /// written with an outcome and removed with it), so the row is put there through the store.
    /// </summary>
    [Fact]
    public void UndoingAnApproval_OneOfWhoseSessionsHasALedgerRowButNoOutcome_IsRefusedAsStale_AndDeletesNothing()
    {
        var essay = AddTask("Essay outline");
        var vocab = AddTask("Vocab review");
        var (draft, approved) = ApproveAPlanOf(essay, vocab);
        var ledger = new SqliteSessionOutcomeLedger(_database.Factory);
        ledger.Upsert(new SessionOutcomeRecord(approved[0], Tuesday, essay.Id, null, BlockOutcome.Done, 60, null, _clock.Now));

        var refusal = Assert.Throws<DomainException>(() => CreatePlanning().UndoApproval(draft.Id, approved));

        Assert.Equal(PlanChangedSince, refusal.Message);
        AssertNothingWasUndone(draft, approved);
        Assert.Single(new SqliteSessionOutcomeLedger(_database.Factory).GetForTask(essay.Id), row => row.BlockId == approved[0]);
    }

    /// <summary>
    /// No path in the app leaves a note on a one-off session whose outcome is None (a handoff note
    /// is written with an outcome and removed with it), so the note is put there through the store.
    /// </summary>
    [Fact]
    public void UndoingAnApproval_OneOfWhoseSessionsHasANoteButNoOutcome_IsRefusedAsStale_AndDeletesNothing()
    {
        var essay = AddTask("Essay outline");
        var vocab = AddTask("Vocab review");
        var (draft, approved) = ApproveAPlanOf(essay, vocab);
        new SqliteSessionNoteRepository(_database.Factory).Upsert(
            new SessionNote(approved[0], Tuesday, "Bring the annotated reading", _clock.Now));

        var refusal = Assert.Throws<DomainException>(() => CreatePlanning().UndoApproval(draft.Id, approved));

        Assert.Equal(PlanChangedSince, refusal.Message);
        AssertNothingWasUndone(draft, approved);
        Assert.Equal(
            "Bring the annotated reading",
            Assert.IsType<SessionNote>(new SqliteSessionNoteRepository(_database.Factory).Get(approved[0], Tuesday)).Note);
    }

    /// <summary>A draft of one session for the task, saved as the active draft.</summary>
    private PlanningProposal SaveADraftFor(TaskItem task)
    {
        var draft = PlanningProposal.CreateDraft(
            PlanningPeriod.ForToday(Tuesday),
            [new ProposedBlock(
                CalendarBlockId.New(), task.Id, Tuesday, new TimeOnly(19, 0), new TimeOnly(20, 0),
                new WhyEvidence(null, "1 h", null, "free", null))],
            _clock.Now);
        _proposals.Save(draft);
        return draft;
    }

    /// <summary>Read back through fresh repositories: every session is there and the approval still stands.</summary>
    private void AssertNothingWasUndone(PlanningProposal draft, IReadOnlyList<CalendarBlockId> approved)
    {
        var blocks = new SqliteCalendarBlockRepository(_database.Factory);
        Assert.All(approved, id => Assert.NotNull(blocks.GetById(id)));
        var proposal = Assert.IsType<PlanningProposal>(new SqlitePlanningProposalRepository(_database.Factory).GetById(draft.Id));
        Assert.Equal(ProposalState.Approved, proposal.State);
        Assert.All(approved, id => Assert.Equal(ProposedBlockStatus.Approved, proposal.GetBlock(id).Status));
    }
}
