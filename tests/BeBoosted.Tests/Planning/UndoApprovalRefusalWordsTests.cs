using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Scheduling;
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
/// H7, the owner's rulings of 2026-11-16 on an approval's undo refused for good: one session's
/// approval says <c>“{title}” has changed since, so this can't be undone.</c>, naming that
/// session's task; a whole plan's says <c>The approved plan has changed since, so this can't be
/// undone.</c>, since it has no one title to name. That covers a session whose kind, provider or
/// task changed, one given an outcome, ledger row or note since, one no longer on the calendar and
/// one no longer approved. A session that now repeats says <c>“{title}” now repeats, so undoing
/// its approval would delete the whole series.</c> in either kind of approval. The kind follows how
/// the approval was recorded: the caller says so, and when it does not, one session is the title
/// form and several the plan form. On SQLite, where the cascades are real.
/// </summary>
public sealed class UndoApprovalRefusalWordsTests : IDisposable
{
    private const string PlanChangedSince = "The approved plan has changed since, so this can't be undone.";

    private static string ChangedSince(string title) => $"“{title}” has changed since, so this can't be undone.";

    private static string NowRepeats(string title)
        => $"“{title}” now repeats, so undoing its approval would delete the whole series.";

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now { get; } = new(2026, 8, 11, 18, 10, 0, TimeSpan.FromHours(-7));

        public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);
    }

    /// <summary>Tuesday, 2026-08-11; the sessions are over by the clock's 18:10.</summary>
    private static readonly DateOnly Tuesday = new(2026, 8, 11);

    private readonly TempDatabase _database = new();
    private readonly FixedClock _clock = new();
    private readonly SqliteTaskRepository _tasks;
    private readonly SqliteCalendarBlockRepository _blocks;
    private readonly SqlitePlanningProposalRepository _proposals;

    public UndoApprovalRefusalWordsTests()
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

    /// <summary>A draft of one session per task, at 15:00, 16:00 and on, saved as the active draft.</summary>
    private PlanningProposal SaveADraftOf(params TaskItem[] tasks)
    {
        var draft = PlanningProposal.CreateDraft(
            PlanningPeriod.ForToday(Tuesday),
            tasks.Select((task, index) => new ProposedBlock(
                CalendarBlockId.New(), task.Id, Tuesday,
                new TimeOnly(15 + index, 0), new TimeOnly(16 + index, 0),
                new WhyEvidence(null, "1 h", null, "free", null))),
            _clock.Now);
        _proposals.Save(draft);
        return draft;
    }

    /// <summary>One session approved on its own, as Approve on one block does.</summary>
    private (PlanningProposal Draft, CalendarBlockId Approved) ApproveOneSession(TaskItem task)
    {
        var draft = SaveADraftOf(task);
        return (draft, CreatePlanning().ApproveBlock(draft.Id, draft.Blocks[0].Id));
    }

    /// <summary>A plan of one session per task, approved whole.</summary>
    private (PlanningProposal Draft, IReadOnlyList<CalendarBlockId> Approved) ApproveAPlanOf(params TaskItem[] tasks)
    {
        var draft = SaveADraftOf(tasks);
        return (draft, CreatePlanning().ApproveAll(draft.Id));
    }

    /// <summary>The session, the same in all but its task: now another task's.</summary>
    private void GiveTheSessionTo(CalendarBlockId id, TaskItem other)
    {
        var block = Assert.IsType<CalendarBlock>(_blocks.GetById(id));
        _blocks.Update(CalendarBlock.Rehydrate(
            block.Id, other.Id, title: null, block.Date, block.StartTime, block.EndTime,
            BlockKind.TaskSession, recurrence: null, CalendarBlock.LocalProvider, externalId: null, syncState: 0,
            BlockOutcome.None, outcomeRecordedAt: null, _clock.Now, _clock.Now));
    }

    /// <summary>The session made weekly in the session editor: the same id, now a whole series.</summary>
    private void MakeItRepeat(TaskItem task, CalendarBlockId id)
    {
        var session = Assert.IsType<CalendarBlock>(_blocks.GetById(id));
        CreateCalendar().UpdateSessionSchedule(
            task.Id, id,
            new TaskScheduleRequest(session.Date, session.StartTime, session.EndTime, RecurrenceRule.Weekly(1, DayOfWeek.Tuesday)));
    }

    private string RefusalOf(PlanningProposal draft, IReadOnlyList<CalendarBlockId> ids)
        => Assert.Throws<DomainException>(() => CreatePlanning().UndoApproval(draft.Id, ids)).Message;

    // ---- One session's approval: its title -----------------------------------------------------

    [Fact]
    public void OneSession_WhoseSessionIsNowAnotherTasks_SaysItsTitleHasChangedSince()
    {
        var essay = AddTask("Essay outline");
        var (draft, approved) = ApproveOneSession(essay);
        GiveTheSessionTo(approved, AddTask("Someone else's work"));

        Assert.Equal(ChangedSince("Essay outline"), RefusalOf(draft, [approved]));
    }

    [Fact]
    public void OneSession_GivenAnOutcomeSince_SaysItsTitleHasChangedSince()
    {
        var essay = AddTask("Essay outline");
        var (draft, approved) = ApproveOneSession(essay);
        CreateCalendar().RecordOutcome(approved, BlockOutcome.Done);

        Assert.Equal(ChangedSince("Essay outline"), RefusalOf(draft, [approved]));
    }

    /// <summary>The session is deleted through the store: the Calendar prunes such an id before it asks.</summary>
    [Fact]
    public void OneSession_NoLongerOnTheCalendar_SaysItsTitleHasChangedSince()
    {
        var essay = AddTask("Essay outline");
        var (draft, approved) = ApproveOneSession(essay);
        _blocks.Delete(approved);

        Assert.Equal(ChangedSince("Essay outline"), RefusalOf(draft, [approved]));
    }

    /// <summary>Undone once already: the session is a proposal again, no longer an approved one.</summary>
    [Fact]
    public void OneSession_NoLongerApproved_SaysItsTitleHasChangedSince()
    {
        var essay = AddTask("Essay outline");
        var (draft, approved) = ApproveOneSession(essay);
        CreatePlanning().UndoApproval(draft.Id, [approved]);

        Assert.Equal(ChangedSince("Essay outline"), RefusalOf(draft, [approved]));
    }

    [Fact]
    public void OneSession_ThatNowRepeats_SaysItsTitleNowRepeats()
    {
        var essay = AddTask("Essay outline");
        var (draft, approved) = ApproveOneSession(essay);
        MakeItRepeat(essay, approved);

        Assert.Equal(NowRepeats("Essay outline"), RefusalOf(draft, [approved]));
    }

    [Fact]
    public void APlanOfOneSession_GivenAnOutcomeSince_SaysItsTitleHasChangedSince()
    {
        var essay = AddTask("Essay outline");
        var (draft, approved) = ApproveAPlanOf(essay);
        CreateCalendar().RecordOutcome(Assert.Single(approved), BlockOutcome.Done);

        Assert.Equal(ChangedSince("Essay outline"), RefusalOf(draft, approved));
    }

    // ---- A whole plan's approval: no one title to name -----------------------------------------

    [Fact]
    public void APlan_OneOfWhoseSessionsIsNowAnotherTasks_SaysThePlanHasChangedSince()
    {
        var (draft, approved) = ApproveAPlanOf(AddTask("Essay outline"), AddTask("Vocab review"));
        GiveTheSessionTo(approved[1], AddTask("Someone else's work"));

        Assert.Equal(PlanChangedSince, RefusalOf(draft, approved));
    }

    [Fact]
    public void APlan_OneOfWhoseSessionsWasGivenAnOutcomeSince_SaysThePlanHasChangedSince()
    {
        var (draft, approved) = ApproveAPlanOf(AddTask("Essay outline"), AddTask("Vocab review"));
        CreateCalendar().RecordOutcome(approved[1], BlockOutcome.DidntHappen);

        Assert.Equal(PlanChangedSince, RefusalOf(draft, approved));
    }

    [Fact]
    public void APlan_OneOfWhoseSessionsIsNoLongerOnTheCalendar_SaysThePlanHasChangedSince()
    {
        var (draft, approved) = ApproveAPlanOf(AddTask("Essay outline"), AddTask("Vocab review"));
        _blocks.Delete(approved[1]);

        Assert.Equal(PlanChangedSince, RefusalOf(draft, approved));
    }

    [Fact]
    public void APlan_OneOfWhoseSessionsIsNoLongerApproved_SaysThePlanHasChangedSince()
    {
        var (draft, approved) = ApproveAPlanOf(AddTask("Essay outline"), AddTask("Vocab review"));
        CreatePlanning().UndoApproval(draft.Id, [approved[0]]);

        Assert.Equal(PlanChangedSince, RefusalOf(draft, approved));
    }

    /// <summary>A series is about one session, so the plan's refusal names it too.</summary>
    [Fact]
    public void APlan_OneOfWhoseSessionsNowRepeats_SaysThatSessionsTitleNowRepeats()
    {
        var vocab = AddTask("Vocab review");
        var (draft, approved) = ApproveAPlanOf(AddTask("Essay outline"), vocab);
        MakeItRepeat(vocab, approved[1]);

        Assert.Equal(NowRepeats("Vocab review"), RefusalOf(draft, approved));
    }

    // ---- The kind is how the approval was recorded, which its caller knows ----------------------

    /// <summary>
    /// A plan's approval whose entry pruning has narrowed to one session: the ids alone would read
    /// as one session's, but the caller says it was a plan, and the refusal says the plan's words.
    /// </summary>
    [Fact]
    public void APlanNarrowedToOneSession_WhoseCallerSaysItWasAPlan_SaysThePlanHasChangedSince()
    {
        var (draft, approved) = ApproveAPlanOf(AddTask("Essay outline"), AddTask("Vocab review"));
        CreateCalendar().RecordOutcome(approved[1], BlockOutcome.Done);

        var refusal = Assert.Throws<DomainException>(
            () => CreatePlanning().UndoApproval(draft.Id, [approved[1]], ApprovalKind.WholePlan));

        Assert.Equal(PlanChangedSince, refusal.Message);
    }

    [Fact]
    public void OneSessionsApproval_WhoseCallerSaysSo_SaysItsTitleHasChangedSince()
    {
        var (draft, approved) = ApproveOneSession(AddTask("Essay outline"));
        CreateCalendar().RecordOutcome(approved, BlockOutcome.Done);

        var refusal = Assert.Throws<DomainException>(
            () => CreatePlanning().UndoApproval(draft.Id, [approved], ApprovalKind.OneSession));

        Assert.Equal(ChangedSince("Essay outline"), refusal.Message);
    }

    // ---- H7 commit 3, the review's M1: the title recorded at the approval, when the caller gives it ----

    private void Rename(TaskItem task, string title)
    {
        task.Rename(title, _clock.Now);
        _tasks.Update(task);
    }

    /// <summary>
    /// A row's words are frozen at the change (ruling 4): the entry passes the title it recorded,
    /// and the title form names it, as the toast and the drawer row do, after a rename.
    /// </summary>
    [Fact]
    public void OneSession_RenamedSince_IsRefusedInTheTitleItsCallerRecorded()
    {
        var essay = AddTask("Essay outline");
        var (draft, approved) = ApproveOneSession(essay);
        Rename(essay, "Essay draft");
        CreateCalendar().RecordOutcome(approved, BlockOutcome.Done);

        var refusal = Assert.Throws<DomainException>(
            () => CreatePlanning().UndoApproval(draft.Id, [approved], ApprovalKind.OneSession, "Essay outline"));

        Assert.Equal(ChangedSince("Essay outline"), refusal.Message);
    }

    /// <summary>The one session that now repeats is the one the toast named, in the words it named it.</summary>
    [Fact]
    public void OneSession_RenamedSince_ThatNowRepeats_IsNamedByTheTitleItsCallerRecorded()
    {
        var essay = AddTask("Essay outline");
        var (draft, approved) = ApproveOneSession(essay);
        Rename(essay, "Essay draft");
        MakeItRepeat(essay, approved);

        var refusal = Assert.Throws<DomainException>(
            () => CreatePlanning().UndoApproval(draft.Id, [approved], ApprovalKind.OneSession, "Essay outline"));

        Assert.Equal(NowRepeats("Essay outline"), refusal.Message);
    }

    /// <summary>Without a recorded title (a direct call), the title is read in the transaction, as before.</summary>
    [Fact]
    public void OneSession_RenamedSince_WithNoTitleGiven_IsRefusedInTheTasksTitleNow()
    {
        var essay = AddTask("Essay outline");
        var (draft, approved) = ApproveOneSession(essay);
        Rename(essay, "Essay draft");
        CreateCalendar().RecordOutcome(approved, BlockOutcome.Done);

        Assert.Equal(ChangedSince("Essay draft"), RefusalOf(draft, [approved]));
    }

    // ---- H7 commit 3: the last refusals here that said "block" say "session" (the owner's D5) ----

    [Fact]
    public void AnUndoNamingOneSessionTwice_IsRefusedInSessionsWords()
    {
        var (draft, approved) = ApproveOneSession(AddTask("Essay outline"));

        Assert.Equal("An undo request can't name the same session twice.", RefusalOf(draft, [approved, approved]));
    }

    [Fact]
    public void AnUndoNamingASessionNoLongerInThePlan_IsRefusedInSessionsWords()
    {
        var (draft, _) = ApproveOneSession(AddTask("Essay outline"));

        Assert.Equal(
            "That proposed session is no longer part of the draft.", RefusalOf(draft, [CalendarBlockId.New()]));
    }

    [Fact]
    public void ApprovingASessionAlreadyApproved_IsRefusedInSessionsWords()
    {
        var draft = SaveADraftOf(AddTask("Essay outline"), AddTask("Vocab review"));
        CreatePlanning().ApproveBlock(draft.Id, draft.Blocks[0].Id);

        var refusal = Assert.Throws<DomainException>(
            () => CreatePlanning().ApproveBlock(draft.Id, draft.Blocks[0].Id));

        Assert.Equal("Only pending draft sessions can be approved.", refusal.Message);
    }
}
