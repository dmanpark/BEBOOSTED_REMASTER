using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>Plan-draft behavior through the calendar ViewModel (shell-level wiring included).</summary>
public sealed class PlanDraftViewModelTests
{
    private static void SeedWeekdayHistory(
        InMemoryTaskRepository tasks,
        InMemoryCalendarBlockRepository blocks,
        InMemorySessionOutcomeLedger ledger,
        DayOfWeek day,
        int minutes,
        int weeks)
    {
        var offset = ((int)day - (int)TestShell.DesignDate.DayOfWeek + 7) % 7;
        for (var index = 1; index <= weeks; index++)
        {
            var date = TestShell.DesignDate.AddDays(offset - (index * 7));
            var task = TaskItem.Create($"History {day} {index}", new DateTimeOffset(date.ToDateTime(new TimeOnly(8, 0))));
            task.Complete(new DateTimeOffset(date.ToDateTime(new TimeOnly(10, 0))));
            tasks.Add(task);
            var start = new TimeOnly(9, 0);
            var block = CalendarBlock.CreateTaskSession(
                task.Id, date, start, start.AddMinutes(minutes), task.CreatedAt);
            block.RecordOutcome(BlockOutcome.Done, task.ModifiedAt);
            blocks.Add(block);
            ledger.Upsert(new SessionOutcomeRecord(
                block.Id, date, task.Id, null, BlockOutcome.Done,
                minutes, null, task.ModifiedAt));
        }
    }

    private static (Desktop.ViewModels.ShellViewModel Shell, InMemoryTaskRepository Tasks,
        InMemoryCalendarBlockRepository Blocks) CreateShell()
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var tasks = TestShell.SeededTasks(clock);
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        return (shell, tasks, blocks);
    }

    [Fact]
    public void Plan_CreatesDraftProposalsOnTheCalendar()
    {
        var (shell, _, _) = CreateShell();
        shell.ToggleInboxCommand.Execute(null);

        shell.PlanCommand.Execute(null);

        Assert.False(shell.IsInboxOpen);
        Assert.True(shell.Calendar.HasDraft);
        var proposals = shell.Calendar.Days
            .SelectMany(d => d.Blocks)
            .Where(b => b.IsProposal)
            .ToList();
        Assert.Equal(4, proposals.Count); // four seeded inbox tasks, all placeable
        Assert.All(proposals, p => Assert.True(p.CanMove && p.CanResize && p.CanDelete));
        Assert.Contains("4 sessions proposed", shell.Calendar.DraftSummaryText);
        Assert.Contains("4 tasks scheduled", shell.Calendar.DraftSummaryText);
        Assert.NotNull(proposals[0].Why);
    }

    [Fact]
    public void TodayDraft_ShowsTheWeekdaysRealizedWorkAfterThreeSampledWeeks()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var ledger = new InMemorySessionOutcomeLedger();
        SeedWeekdayHistory(tasks, blocks, ledger, DayOfWeek.Tuesday, minutes: 60, weeks: 3);
        tasks.Add(TaskItem.Create(
            "Plan me", new DateTimeOffset(TestShell.DesignDate.ToDateTime(new TimeOnly(8, 0))),
            estimatedDuration: TimeSpan.FromMinutes(30)));
        var shell = TestShell.Create(tasks: tasks, blocks: blocks, outcomeLedger: ledger);

        shell.Calendar.CreateDraft(PlanningPeriod.ForToday(TestShell.DesignDate));

        Assert.True(shell.Calendar.HasDraftRealityNote);
        Assert.Equal(
            "Your Tuesdays have realized about 1\u00A0h of planned work (last 8 weeks).",
            shell.Calendar.DraftRealityNote);
    }

    [Fact]
    public void TodayDraft_HidesTheRealityNoteBelowThreeSampledWeeks()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var ledger = new InMemorySessionOutcomeLedger();
        SeedWeekdayHistory(tasks, blocks, ledger, DayOfWeek.Tuesday, minutes: 60, weeks: 2);
        tasks.Add(TaskItem.Create(
            "Plan me", new DateTimeOffset(TestShell.DesignDate.ToDateTime(new TimeOnly(8, 0))),
            estimatedDuration: TimeSpan.FromMinutes(30)));
        var shell = TestShell.Create(tasks: tasks, blocks: blocks, outcomeLedger: ledger);

        shell.Calendar.CreateDraft(PlanningPeriod.ForToday(TestShell.DesignDate));

        Assert.False(shell.Calendar.HasDraftRealityNote);
        Assert.Null(shell.Calendar.DraftRealityNote);
    }

    [Fact]
    public void ChangingTheVisibleDate_RecomputesTheActiveTodayDraftsWeekdayNote()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var ledger = new InMemorySessionOutcomeLedger();
        SeedWeekdayHistory(tasks, blocks, ledger, DayOfWeek.Tuesday, minutes: 60, weeks: 3);
        SeedWeekdayHistory(tasks, blocks, ledger, DayOfWeek.Wednesday, minutes: 30, weeks: 3);
        tasks.Add(TaskItem.Create(
            "Plan me", new DateTimeOffset(TestShell.DesignDate.ToDateTime(new TimeOnly(8, 0))),
            estimatedDuration: TimeSpan.FromMinutes(30)));
        var shell = TestShell.Create(tasks: tasks, blocks: blocks, outcomeLedger: ledger);
        shell.Calendar.CreateDraft(PlanningPeriod.ForToday(TestShell.DesignDate));

        shell.Calendar.VisibleDate = TestShell.DesignDate.AddDays(1);

        Assert.Equal(
            "Your Wednesdays have realized about 30\u00A0min of planned work (last 8 weeks).",
            shell.Calendar.DraftRealityNote);
    }

    [Fact]
    public void WeekDraft_ShowsAverageRealizedAndPlannedWork()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var ledger = new InMemorySessionOutcomeLedger();
        SeedWeekdayHistory(tasks, blocks, ledger, DayOfWeek.Tuesday, minutes: 60, weeks: 3);
        tasks.Add(TaskItem.Create(
            "Plan me", new DateTimeOffset(TestShell.DesignDate.ToDateTime(new TimeOnly(8, 0))),
            estimatedDuration: TimeSpan.FromMinutes(30)));
        var shell = TestShell.Create(tasks: tasks, blocks: blocks, outcomeLedger: ledger);

        shell.Calendar.CreateDraft(PlanningPeriod.ForWeek(TestShell.DesignDate));

        Assert.Equal(
            "Your weeks have realized about 1\u00A0h of 1\u00A0h planned (last 8 weeks).",
            shell.Calendar.DraftRealityNote);
    }

    /// <summary>Leftover tasks are described in Task language — never as "flexible".</summary>
    [Fact]
    public void DraftSummary_DescribesLeftovers_AsUnscheduled()
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        // The whole planning day is occupied, so the deadline-today task cannot fit.
        var busy = TaskItem.Create("All-day", clock.Now);
        tasks.Add(busy);
        blocks.Add(Domain.Calendar.CalendarBlock.CreateTaskSession(
            busy.Id, TestShell.DesignDate, new TimeOnly(8, 0), new TimeOnly(21, 0), clock.Now));
        tasks.Add(TaskItem.Create(
            "Urgent today", clock.Now,
            estimatedDuration: TimeSpan.FromMinutes(45), deadline: TestShell.DesignDate));
        tasks.Add(TaskItem.Create(
            "Placeable", clock.Now, estimatedDuration: TimeSpan.FromMinutes(30)));
        // Plan the week: the flexible-deadline task lands on another day while the
        // deadline-today task stays unplaceable.
        shell.Calendar.ViewKind = Application.Settings.CalendarViewKind.Week;
        shell.Calendar.Reload();

        shell.PlanCommand.Execute(null);

        Assert.True(shell.Calendar.HasDraft);
        Assert.Contains("1 remains unscheduled", shell.Calendar.DraftSummaryText);
        Assert.DoesNotContain(
            "flexible", shell.Calendar.DraftSummaryText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ApproveDraft_ConvertsProposalsIntoApprovedBlocks_WithUndoToast()
    {
        var (shell, _, blocks) = CreateShell();
        shell.PlanCommand.Execute(null);

        shell.Calendar.ApproveDraftCommand.Execute(null);

        Assert.False(shell.Calendar.HasDraft);
        Assert.True(shell.Calendar.IsUndoToastVisible);
        Assert.Contains("Approved plan · 4 sessions", shell.Calendar.UndoToastText);
        Assert.Equal(4, blocks.GetAll().Count);
        Assert.Empty(shell.Inbox.Tasks); // scheduled work leaves the Inbox queue
        Assert.DoesNotContain(
            shell.Calendar.Days.SelectMany(d => d.Blocks),
            b => b.IsProposal);
    }

    [Fact]
    public void UndoNewestEntry_RestoresTheDraftAndTheInbox()
    {
        var (shell, _, blocks) = CreateShell();
        shell.PlanCommand.Execute(null);
        shell.Calendar.ApproveDraftCommand.Execute(null);

        shell.UndoNewestEntryCommand.Execute(null);

        Assert.Empty(blocks.GetAll());
        Assert.True(shell.Calendar.HasDraft);
        Assert.False(shell.Calendar.IsUndoToastVisible);
        Assert.Equal(4, shell.Inbox.OpenCount);
    }

    [Fact]
    public void IndividualApproveAndRemove_ResolveSingleProposals()
    {
        var (shell, _, blocks) = CreateShell();
        shell.PlanCommand.Execute(null);
        var proposals = shell.Calendar.Days.SelectMany(d => d.Blocks).Where(b => b.IsProposal).ToList();

        proposals[0].ApproveThisCommand.Execute(null);
        Assert.Single(blocks.GetAll());
        Assert.True(shell.Calendar.IsUndoToastVisible);

        var remaining = shell.Calendar.Days.SelectMany(d => d.Blocks).Where(b => b.IsProposal).ToList();
        Assert.Equal(3, remaining.Count);

        remaining[0].RemoveFromDraftCommand.Execute(null);
        Assert.Equal(2, shell.Calendar.Days.SelectMany(d => d.Blocks).Count(b => b.IsProposal));
        Assert.Single(blocks.GetAll()); // removal never touches the calendar
    }

    [Fact]
    public void KeyboardNudge_MovesProposalsThroughThePlanningService()
    {
        var (shell, _, _) = CreateShell();
        shell.PlanCommand.Execute(null);
        var proposal = shell.Calendar.Days.SelectMany(d => d.Blocks).First(b => b.IsProposal);
        var originalStart = proposal.StartTime;

        shell.Calendar.NudgeBlock(proposal, 15);

        var moved = shell.Calendar.Days.SelectMany(d => d.Blocks)
            .First(b => b.IsProposal && b.Id == proposal.Id);
        Assert.Equal(originalStart.AddMinutes(15), moved.StartTime);
    }

    [Fact]
    public void ProposalOverlappingFixedEvent_IsConflicted_AndFixedEventUnchanged()
    {
        var (shell, _, _) = CreateShell();
        shell.Calendar.OpenNewTaskEditorCommand.Execute(null);
        var editor = (WholeTaskEditorViewModel)shell.Calendar.ActiveTaskEditor!;
        editor.Title = "Lunch";
        editor.AddSessionCommand.Execute(null); // create mode: reveal the first session
        editor.InlineSchedule.Date = new DateTimeOffset(
            TestShell.DesignDate.ToDateTime(TimeOnly.MinValue));
        editor.InlineSchedule.Start = new TimeSpan(12, 0, 0);
        editor.InlineSchedule.End = new TimeSpan(12, 45, 0);
        editor.SaveCommand.Execute(null);
        Assert.Null(shell.Calendar.ActiveTaskEditor);

        shell.PlanCommand.Execute(null);
        var proposal = shell.Calendar.Days.SelectMany(d => d.Blocks).First(b => b.IsProposal);

        // Drop the proposal onto the fixed Lunch block (12:00–12:45 on the design date).
        proposal.MoveTo(TestShell.DesignDate, new TimeOnly(12, 0));

        var refreshed = shell.Calendar.Days.SelectMany(d => d.Blocks).ToList();
        var movedProposal = refreshed.First(b => b.IsProposal && b.Id == proposal.Id);
        var lunch = refreshed.First(b => b.Title == "Lunch");
        Assert.True(movedProposal.IsConflicted);
        Assert.True(lunch.IsConflicted);
        Assert.Equal(new TimeOnly(12, 0), lunch.StartTime); // fixed events are never moved
    }

    [Fact]
    public void DiscardDraft_ClearsProposalsWithoutTouchingTheCalendar()
    {
        var (shell, _, blocks) = CreateShell();
        var before = blocks.GetAll().Count;
        shell.PlanCommand.Execute(null);

        shell.Calendar.DiscardDraftCommand.Execute(null);

        Assert.False(shell.Calendar.HasDraft);
        Assert.Equal(before, blocks.GetAll().Count);
        Assert.Equal(4, shell.Inbox.OpenCount);
    }

    [Fact]
    public void RanksInfluenceDraftOrdering()
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var tasks = TestShell.SeededTasks(clock);
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);

        // Rank via a full sort choosing the right card every time (keeps input order).
        shell.StartPrioritySortCommand.Execute(null);
        while (!shell.ActiveSort!.IsFinished)
        {
            shell.ActiveSort.ChooseRightCommand.Execute(null);
        }

        shell.ActiveSort.CloseCommand.Execute(null);
        shell.PlanCommand.Execute(null);

        var proposals = shell.Calendar.Days.SelectMany(d => d.Blocks)
            .Where(b => b.IsProposal)
            .OrderBy(b => b.Date).ThenBy(b => b.StartTime)
            .ToList();
        Assert.Equal("Finish DECA presentation", proposals[0].Title); // rank #1 gets the earliest slot
        Assert.Contains("Rank #1", proposals[0].Why!.Priority);
    }

    /// <summary>Every message a guard reported, in order.</summary>
    private sealed class RecordingSink : INoticeSink
    {
        public List<string> Messages { get; } = [];

        public void Report(string message) => Messages.Add(message);
    }

    /// <summary>
    /// A calendar VM over shared in-memory doubles (no shell), for guard tests. Without
    /// <paramref name="notices"/> it reports into the strict default sink.
    /// </summary>
    private static (Desktop.ViewModels.CalendarViewModel Calendar, InMemoryTaskRepository Tasks,
        InMemoryCalendarBlockRepository Blocks, InMemoryPlanningProposalRepository Proposals,
        Application.Calendar.CalendarService Service, Application.Planning.PlanningService Planning,
        FakeClock Clock)
        CreateBareCalendar(INoticeSink? notices = null)
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var completions = new InMemoryOccurrenceCompletionRepository();
        var proposals = new InMemoryPlanningProposalRepository();
        var mutations = new InMemoryCalendarMutations(blocks, completions, tasks, proposals);
        var service = new Application.Calendar.CalendarService(
            blocks, completions, mutations, tasks, clock, mutations.Notes, mutations.Exceptions);
        var planning = new Application.Planning.PlanningService(
            proposals, new Application.Tasks.InboxQueryService(tasks, blocks),
            new InMemoryPrioritizationRepository(), service, mutations, clock);
        var calendar = TestShell.CreateCalendarViewModel(
            new InMemorySettingsStore(), clock, tasks, blocks,
            new InMemoryProjectRepository(), service, planning, notices: notices);
        return (calendar, tasks, blocks, proposals, service, planning, clock);
    }

    /// <summary>
    /// Completing a Task after planning but before approval rejects the approval:
    /// the VM surfaces the rejection as a plain notice and creates no block, no
    /// Undo entry, and no refresh.
    /// </summary>
    [Fact]
    public void ApprovingADraftForACompletedTask_ShowsANoticeAndChangesNothing()
    {
        var (calendar, tasks, blocks, _, service, _, clock) = CreateBareCalendar();
        var task = TaskItem.Create("Essay outline", clock.Now);
        tasks.Add(task);
        calendar.CreateDraft(PlanningPeriod.ForToday(TestShell.DesignDate));
        Assert.True(calendar.HasDraft);
        service.CompleteTask(task.Id); // completed after planning, before approval
        var changes = 0;
        calendar.DataChanged += () => changes++;

        calendar.ApproveDraftCommand.Execute(null);

        // The rejection surfaces as a plain notice — no Undo offer…
        Assert.True(calendar.IsUndoToastVisible);
        Assert.False(calendar.IsUndoAvailable);
        Assert.Contains("reopen", calendar.UndoToastText, StringComparison.OrdinalIgnoreCase);
        // …and nothing was created, refreshed, or made undoable.
        Assert.Empty(blocks.GetAll());
        Assert.Equal(0, changes);
        Assert.True(calendar.HasDraft);
        calendar.UndoNewestEntryCommand.Execute(null); // no recovery entry exists
        Assert.Empty(blocks.GetAll());
        Assert.Equal(0, changes);
    }

    /// <summary>
    /// Undo validates every physical block before deleting anything — safe even on
    /// the pass-through in-memory double, which has no rollback. A rejected undo is
    /// stale for good (the owner's rule of 2026-11-14, which H3 applies to approvals
    /// too): its entry leaves the ledger, its sentence reaches the notice sink
    /// unchanged, and it announces no success.
    /// </summary>
    [Fact]
    public void AnUndoAgainstACorruptedBlock_RemovesTheEntry_AndShowsItsSentence()
    {
        var notices = new RecordingSink();
        var (calendar, tasks, blocks, _, _, _, clock) = CreateBareCalendar(notices);
        var task = TaskItem.Create("Essay outline", clock.Now);
        tasks.Add(task);
        calendar.CreateDraft(PlanningPeriod.ForToday(TestShell.DesignDate));
        calendar.ApproveDraftCommand.Execute(null);
        var block = Assert.Single(blocks.GetAll());
        var stranger = TaskItem.Create("Someone else's work", clock.Now);
        tasks.Add(stranger);
        // Corruption: the physical block now belongs to a different Task.
        blocks.Update(Domain.Calendar.CalendarBlock.Rehydrate(
            block.Id, stranger.Id, title: null, block.Date, block.StartTime, block.EndTime,
            Domain.Calendar.BlockKind.TaskSession, recurrence: null,
            Domain.Calendar.CalendarBlock.LocalProvider, externalId: null, syncState: 0,
            Domain.Calendar.BlockOutcome.None, outcomeRecordedAt: null, clock.Now, clock.Now));
        var changes = 0;
        calendar.DataChanged += () => changes++;

        calendar.UndoNewestEntryCommand.Execute(null);

        // Rejected before any write: the block survives, nothing announced as undone.
        Assert.Equal(["“Essay outline” has changed since, so this can't be undone."], notices.Messages);
        Assert.False(calendar.IsUndoToastVisible && calendar.IsUndoAvailable, "the toast still offers Undo");
        Assert.Equal(0, changes);
        Assert.NotNull(blocks.GetById(block.Id));

        // The entry is gone: restoring the block's owner and pressing again does nothing.
        blocks.Update(Domain.Calendar.CalendarBlock.Rehydrate(
            block.Id, task.Id, title: null, block.Date, block.StartTime, block.EndTime,
            Domain.Calendar.BlockKind.TaskSession, recurrence: null,
            Domain.Calendar.CalendarBlock.LocalProvider, externalId: null, syncState: 0,
            Domain.Calendar.BlockOutcome.None, outcomeRecordedAt: null, clock.Now, clock.Now));
        calendar.UndoNewestEntryCommand.Execute(null);
        Assert.Empty(calendar.UndoEntries);
        Assert.NotNull(blocks.GetById(block.Id));
        Assert.Equal(0, changes);
    }

    /// <summary>
    /// H7: an approval's undo refused for good says the sentence for how the approval was
    /// recorded, the words its toast showed. A plan's approval (<c>Approved plan · 2 sessions</c>)
    /// keeps the plan's sentence even once pruning has narrowed it to one session.
    /// </summary>
    [Fact]
    public void APlanApprovalNarrowedToOneSessionByPruning_IsStillRefusedInThePlansWords()
    {
        var notices = new RecordingSink();
        var (calendar, tasks, blocks, _, service, _, clock) = CreateBareCalendar(notices);
        tasks.Add(TaskItem.Create("Essay outline", clock.Now, estimatedDuration: TimeSpan.FromMinutes(60)));
        tasks.Add(TaskItem.Create("Vocab review", clock.Now, estimatedDuration: TimeSpan.FromMinutes(60)));
        calendar.CreateDraft(PlanningPeriod.ForToday(TestShell.DesignDate));
        calendar.ApproveDraftCommand.Execute(null);
        var approval = Assert.IsType<Desktop.ViewModels.ApprovalUndoEntry>(Assert.Single(calendar.UndoEntries));
        Assert.Equal("Approved plan · 2 sessions", approval.Description);
        var sessions = blocks.GetAll().ToList();
        Assert.Equal(2, sessions.Count);
        // One session is deleted elsewhere; the reload prunes it from the approval.
        blocks.Delete(sessions[0].Id);
        calendar.Reload();
        Assert.Equal([sessions[1].Id], approval.BlockIds);
        // The other is given an outcome since.
        service.RecordOutcome(sessions[1].Id, Domain.Calendar.BlockOutcome.Done);

        calendar.UndoEntry(approval);

        Assert.Equal(["The approved plan has changed since, so this can't be undone."], notices.Messages);
        Assert.NotNull(blocks.GetById(sessions[1].Id));
    }

    /// <summary>
    /// A duplicate-id undo request is rejected before the first write — on the
    /// in-memory double a mid-write rejection would tear state permanently.
    /// </summary>
    [Fact]
    public void UndoApproval_WithDuplicateIds_LeavesTheInMemoryStateIntact()
    {
        var (_, tasks, blocks, proposals, _, planning, clock) = CreateBareCalendar();
        tasks.Add(TaskItem.Create("Essay outline", clock.Now));
        var draft = planning.CreateDraft(PlanningPeriod.ForToday(TestShell.DesignDate)).Proposal;
        var blockId = planning.ApproveAll(draft.Id).Single();

        Assert.Throws<Domain.DomainException>(
            () => planning.UndoApproval(draft.Id, [blockId, blockId]));

        Assert.NotNull(blocks.GetById(blockId));
        Assert.Equal(
            Domain.Planning.ProposedBlockStatus.Approved,
            proposals.GetById(draft.Id)!.GetBlock(blockId).Status);

        planning.UndoApproval(draft.Id, [blockId]); // a valid retry still works
        Assert.Null(blocks.GetById(blockId));
    }

    /// <summary>
    /// H7 commit 2's review, M1: a row's words are frozen at the change (ruling 4), so one session's
    /// approval refused for good names the title its toast and its drawer row show, the one read
    /// when it was approved, even after its task is renamed.
    /// </summary>
    [Fact]
    public void ARenamedTasksApproval_IsRefusedInTheTitleItsToastAndRowShow()
    {
        var notices = new RecordingSink();
        var (calendar, tasks, _, _, service, planning, clock) = CreateBareCalendar(notices);
        var task = TaskItem.Create("Essay outline", clock.Now, estimatedDuration: TimeSpan.FromMinutes(60));
        tasks.Add(task);
        tasks.Add(TaskItem.Create("Vocab review", clock.Now, estimatedDuration: TimeSpan.FromMinutes(60)));
        calendar.CreateDraft(PlanningPeriod.ForToday(TestShell.DesignDate));
        var draft = Assert.IsType<PlanningProposal>(planning.GetActiveDraft());
        var essay = Assert.Single(draft.PendingBlocks, block => block.TaskId == task.Id);
        calendar.ApproveProposalBlock(essay.Id);
        var approval = Assert.IsType<Desktop.ViewModels.ApprovalUndoEntry>(Assert.Single(calendar.UndoEntries));
        Assert.Equal("Approved “Essay outline”", approval.Description);
        Assert.Equal("Approved “Essay outline”", calendar.UndoToastText);
        // Renamed, then given an outcome: the approval has changed since.
        task.Rename("Essay draft", clock.Now);
        tasks.Update(task);
        service.RecordOutcome(essay.Id, BlockOutcome.Done);

        calendar.UndoEntry(approval);

        Assert.Equal(["“Essay outline” has changed since, so this can't be undone."], notices.Messages);
    }

    /// <summary>
    /// H7 commit 2's review, N3: whether an approval is one session's or a plan's is decided once,
    /// so the toast's words and its undo's refusal always speak of the same thing.
    /// </summary>
    [Theory]
    [InlineData(1, "Approved “Essay outline”", "“Essay outline” has changed since, so this can't be undone.")]
    [InlineData(2, "Approved plan · 2 sessions", "The approved plan has changed since, so this can't be undone.")]
    [InlineData(3, "Approved plan · 3 sessions", "The approved plan has changed since, so this can't be undone.")]
    public void TheToastsWords_AndItsRefusalsForm_AgreeForOneSessionAndForAPlan(
        int sessions, string toast, string refusal)
    {
        var notices = new RecordingSink();
        var (calendar, tasks, blocks, _, service, _, clock) = CreateBareCalendar(notices);
        foreach (var title in new[] { "Essay outline", "Vocab review", "Lab report" }.Take(sessions))
        {
            tasks.Add(TaskItem.Create(title, clock.Now, estimatedDuration: TimeSpan.FromMinutes(60)));
        }

        calendar.CreateDraft(PlanningPeriod.ForWeek(TestShell.DesignDate));
        calendar.ApproveDraftCommand.Execute(null);
        Assert.Equal(toast, calendar.UndoToastText);
        Assert.Equal(sessions, blocks.GetAll().Count);
        service.RecordOutcome(blocks.GetAll()[0].Id, BlockOutcome.Done);

        calendar.UndoNewestEntryCommand.Execute(null);

        Assert.Equal([refusal], notices.Messages);
    }

    /// <summary>
    /// H7: a draft whose session's task is gone (the doubles do not cascade as the store does) is
    /// refused in the plain copy's word, "session".
    /// </summary>
    [Fact]
    public void ApprovingADraftWhoseTaskIsGone_SaysSoInSessionsWords()
    {
        var (calendar, tasks, blocks, _, _, _, clock) = CreateBareCalendar(new RecordingSink());
        var task = TaskItem.Create("Essay outline", clock.Now, estimatedDuration: TimeSpan.FromMinutes(60));
        tasks.Add(task);
        calendar.CreateDraft(PlanningPeriod.ForToday(TestShell.DesignDate));
        Assert.True(calendar.HasDraft);
        tasks.Delete(task.Id);

        calendar.ApproveDraftCommand.Execute(null);

        Assert.Equal("A proposed session's task no longer exists — re-plan to refresh the draft.", calendar.UndoToastText);
        Assert.Empty(blocks.GetAll());
    }
}
