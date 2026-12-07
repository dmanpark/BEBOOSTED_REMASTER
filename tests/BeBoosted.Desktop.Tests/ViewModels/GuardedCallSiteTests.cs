using BeBoosted.Application.Ai;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Task 7: the completion-toggle cluster (inventory bucket A1) routed through
/// <see cref="GuardedViewModelBase"/>. Each test reproduces the same race — another
/// pane deletes the row's underlying Task or block between the row being built and
/// the checkbox being clicked — and pins the two things the guard promises: nothing
/// escapes the command, and the failure reaches the user through the shared sink.
/// One test per view model in the cluster; the sibling call site in each file (the
/// other of Complete/Reopen, or the occurrence half versus the whole-task half) is
/// wrapped the same way and was confirmed by temporarily reverting it and watching a
/// different, pre-existing test turn red (see the Task 7 report), not by a dedicated
/// regression test here.
/// </summary>
public sealed class GuardedCallSiteTests
{
    /// <summary>
    /// The Today checkbox: <c>DailyListViewModel.CompleteTask</c>
    /// (<c>DailyListViewModel.cs:436</c>, inventory A1).
    /// </summary>
    [Fact]
    public void TickingARowWhoseTaskIsGone_ReportsInsteadOfThrowing()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var task = TaskItem.Create("Vanishes", DateTimeOffset.Now);
        tasks.Add(task);
        shell.Calendar.Reload();

        var row = shell.Calendar.Daily.UnscheduledRows.Single(r => r.Title == "Vanishes");
        tasks.Delete(task.Id); // another pane deleted it — InMemoryTaskRepository has no
                               // Remove; Delete is the removal ITaskRepository offers.

        var exception = Record.Exception(() => row.ToggleDoneCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
    }

    /// <summary>
    /// The Week occurrence circle: <c>CalendarViewModel.SetOccurrenceDone</c>
    /// (<c>CalendarViewModel.cs:249</c>, inventory A1).
    /// </summary>
    [Fact]
    public void TogglingAnOccurrenceWhoseBlockIsGone_ReportsInsteadOfThrowing()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var date = TestShell.DesignDate;
        var task = TaskItem.Create("Weekly review", DateTimeOffset.Now);
        tasks.Add(task);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, date, new TimeOnly(9, 0), new TimeOnly(10, 0), DateTimeOffset.Now,
            RecurrenceRule.Weekly(1, date.DayOfWeek));
        blocks.Add(block);
        shell.Calendar.Reload();

        blocks.Delete(block.Id); // another pane deleted the whole series

        var exception = Record.Exception(
            () => shell.Calendar.SetOccurrenceDone(block.Id, date, true));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
    }

    /// <summary>
    /// The project row circle, whole-task half: <c>ProjectDetailViewModel.SetTaskRowDone</c>
    /// (<c>ProjectDetailViewModel.cs:491</c>, inventory A1).
    /// </summary>
    [Fact]
    public void CompletingAProjectRowWhoseTaskIsGone_ReportsInsteadOfThrowing()
    {
        var tasks = new InMemoryTaskRepository();
        var shell = TestShell.Create(tasks: tasks);
        shell.Projects.NewProjectName = "Schoolwork";
        Assert.True(shell.Projects.TryCreateProject());
        var projectId = shell.Projects.Detail!.Project.Id;
        var task = TaskItem.Create("Essay plan", DateTimeOffset.Now, projectId: projectId);
        tasks.Add(task);
        shell.Projects.Detail!.Refresh(); // pick up the task added directly, bypassing capture

        var row = shell.Projects.Detail!.Tasks.Single(t => t.Title == "Essay plan");
        tasks.Delete(task.Id); // another pane deleted it

        var exception = Record.Exception(() => row.ToggleDoneCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
    }

    /// <summary>
    /// Inbox row completion: <c>TaskRowViewModel.Complete</c>
    /// (<c>TaskRowViewModel.cs:71</c>, inventory A1).
    /// </summary>
    /// <remarks>
    /// Fix round 1, Finding 1 (BLOCKING): the first cut of this site passed no
    /// <c>refresh</c>, so the stale row survived the guarded failure — the exact
    /// motivating case the guard exists for. The row is now asserted gone, not just
    /// "no crash", because <c>InboxViewModel.Reload()</c> is threaded through as the
    /// row's <c>refresh</c>.
    /// </remarks>
    [Fact]
    public void CompletingAnInboxRowWhoseTaskIsGone_ReportsAndClearsTheStaleRow()
    {
        var tasks = new InMemoryTaskRepository();
        var shell = TestShell.Create(tasks: tasks);
        var task = TaskItem.Create("Vanishes", DateTimeOffset.Now);
        tasks.Add(task);
        shell.Inbox.Reload();

        var row = shell.Inbox.Tasks.Single(r => r.Title == "Vanishes");
        tasks.Delete(task.Id); // another pane deleted it

        var exception = Record.Exception(() => row.CompleteCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
        Assert.Empty(shell.Inbox.Tasks);
    }

    /// <summary>
    /// Inbox row deletion: <c>TaskRowViewModel.Delete</c>
    /// (<c>TaskRowViewModel.cs:82</c>, inventory A1). Same fix-round-1 finding as
    /// above, for the delete half of the same row.
    /// </summary>
    [Fact]
    public void DeletingAnInboxRowWhoseTaskIsAlreadyGone_ReportsAndClearsTheStaleRow()
    {
        var tasks = new InMemoryTaskRepository();
        var shell = TestShell.Create(tasks: tasks);
        var task = TaskItem.Create("Vanishes", DateTimeOffset.Now);
        tasks.Add(task);
        shell.Inbox.Reload();

        var row = shell.Inbox.Tasks.Single(r => r.Title == "Vanishes");
        tasks.Delete(task.Id); // another pane already deleted it

        var exception = Record.Exception(() => row.DeleteCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
        Assert.Empty(shell.Inbox.Tasks);
    }

    // ---- Task 8, cluster A2: direct calendar manipulation (drag-drop, unschedule) ----

    /// <summary>
    /// The Inbox-to-timeline drop: <c>CalendarViewModel.ScheduleTask</c>
    /// (inventory A2). <c>RequireTask</c> throws when the task is gone.
    /// </summary>
    /// <remarks>
    /// Fix round 1, should-fix 3: the dragged row comes from the Inbox drawer, so a
    /// rejected schedule has to clear that row too — not just report and leave it stale.
    /// <c>refresh</c> is <c>NotifyTasksMutated</c> (Reload + <c>DataChanged</c>), which
    /// <c>ShellViewModel</c> wires to <c>Inbox.Reload</c>, rather than the bare
    /// <c>Reload</c> the other block operations use.
    /// </remarks>
    [Fact]
    public void SchedulingATaskThatIsGone_ReportsAndClearsTheStaleInboxRow()
    {
        var tasks = new InMemoryTaskRepository();
        var shell = TestShell.Create(tasks: tasks);
        var task = TaskItem.Create("Vanishes", DateTimeOffset.Now);
        tasks.Add(task);
        shell.Inbox.Reload();
        Assert.Single(shell.Inbox.Tasks);

        tasks.Delete(task.Id); // another pane deleted it before the drop landed

        var exception = Record.Exception(
            () => shell.Calendar.ScheduleTask(task.Id, TestShell.DesignDate, new TimeOnly(9, 0)));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
        Assert.Empty(shell.Inbox.Tasks);
    }

    /// <summary>
    /// The Daily list's "Unschedule" affordance: <c>CalendarViewModel.UnscheduleBlock</c>
    /// (inventory A2, <c>_calendar.UnscheduleSession</c>). <c>Require</c> throws when the
    /// block is gone.
    /// </summary>
    [Fact]
    public void UnschedulingABlockThatIsGone_ReportsInsteadOfThrowing()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var task = TaskItem.Create("Weekly review", DateTimeOffset.Now);
        tasks.Add(task);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, TestShell.DesignDate, new TimeOnly(9, 0), new TimeOnly(10, 0), DateTimeOffset.Now);
        blocks.Add(block);
        shell.Calendar.Reload();

        blocks.Delete(block.Id); // another pane deleted it

        var exception = Record.Exception(() => shell.Calendar.UnscheduleBlock(block.Id));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
    }

    /// <summary>
    /// The drag-drop move, keyboard nudge's underlying call: <c>CalendarViewModel.MoveBlock</c>
    /// (inventory A2).
    /// </summary>
    /// <remarks>
    /// Fix round 1, blocking 1: the review measured that <c>MoveBlock</c>'s sibling
    /// <c>ResizeBlockTo</c> swallows a vanished-target <c>DomainException</c> in silence
    /// too — its "Resizing below the minimum" comment describes only one of the two
    /// populations its catch takes, not the stale-target case. There was no compliant
    /// silent precedent to match, so both real-block siblings now route through
    /// <c>TryMutate</c> and report. This test was rewritten from
    /// <c>MovingABlockThatIsGone_DoesNotThrowOrReport</c>, which pinned the defect.
    /// </remarks>
    [Fact]
    public void MovingABlockThatIsGone_ReportsInsteadOfThrowing()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var task = TaskItem.Create("Weekly review", DateTimeOffset.Now);
        tasks.Add(task);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, TestShell.DesignDate, new TimeOnly(9, 0), new TimeOnly(10, 0), DateTimeOffset.Now);
        blocks.Add(block);
        shell.Calendar.Reload();

        blocks.Delete(block.Id); // another pane deleted it before the drop landed
        var announced = 0;
        shell.Calendar.DataChanged += () => announced++;

        var exception = Record.Exception(
            () => shell.Calendar.MoveBlock(block.Id, TestShell.DesignDate.AddDays(1), new TimeOnly(11, 0)));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
        Assert.Equal(0, announced); // nothing changed, so nothing is announced
    }

    /// <summary>
    /// <c>CalendarViewModel.ResizeBlockTo</c> — bucket B before fix round 1, moved into
    /// this task by the coordinator because it is <c>MoveBlock</c>'s same-catch sibling
    /// (see the remark on <see cref="MovingABlockThatIsGone_ReportsInsteadOfThrowing"/>).
    /// </summary>
    [Fact]
    public void ResizingABlockThatIsGone_ReportsInsteadOfThrowing()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var task = TaskItem.Create("Weekly review", DateTimeOffset.Now);
        tasks.Add(task);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, TestShell.DesignDate, new TimeOnly(9, 0), new TimeOnly(10, 0), DateTimeOffset.Now);
        blocks.Add(block);
        shell.Calendar.Reload();

        blocks.Delete(block.Id); // another pane deleted it

        var exception = Record.Exception(
            () => shell.Calendar.ResizeBlockTo(block.Id, new TimeOnly(11, 0)));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
    }

    /// <summary>Delegates to the shared in-memory store; <c>Update</c> throws once while armed.</summary>
    private sealed class FailingUpdateBlockRepository(InMemoryCalendarBlockRepository inner) : ICalendarBlockRepository
    {
        public Exception? FailNextUpdateWith { get; set; }

        public void Add(CalendarBlock block) => inner.Add(block);

        public void Update(CalendarBlock block)
        {
            if (FailNextUpdateWith is { } error)
            {
                FailNextUpdateWith = null;
                throw error;
            }

            inner.Update(block);
        }

        public void Delete(CalendarBlockId id) => inner.Delete(id);

        public CalendarBlock? GetById(CalendarBlockId id) => inner.GetById(id);

        public IReadOnlyList<CalendarBlock> GetAll() => inner.GetAll();

        public IReadOnlyList<CalendarBlock> GetCandidatesBetween(DateOnly from, DateOnly to)
            => inner.GetCandidatesBetween(from, to);

        public IReadOnlyList<CalendarBlock> GetForTask(TaskId taskId) => inner.GetForTask(taskId);

        public IReadOnlyList<CalendarBlock> GetElapsedWithoutOutcome(DateOnly today, TimeOnly now)
            => inner.GetElapsedWithoutOutcome(today, now);

        public IReadOnlySet<TaskId> GetTaskIdsWithPendingBlocks() => inner.GetTaskIdsWithPendingBlocks();
    }

    /// <summary>
    /// Fix round 1, blocking 2: the review measured that <c>MoveBlock</c>'s
    /// <c>catch (DomainException)</c> let a <c>SqliteException</c> from
    /// <c>blocks.Update</c> escape uncaught, and that no later task's bucket-B list
    /// contains this call site. Routing through <c>TryMutate</c> (which catches
    /// <c>Exception</c> generically) closes that hole.
    /// </summary>
    [Fact]
    public void MovingABlockWhoseStoreWriteFails_ReportsInsteadOfThrowing()
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var tasks = new InMemoryTaskRepository();
        var innerBlocks = new InMemoryCalendarBlockRepository { Tasks = tasks };
        var failingBlocks = new FailingUpdateBlockRepository(innerBlocks)
        {
            FailNextUpdateWith = new SqliteException("database is locked", 5),
        };
        var completions = new InMemoryOccurrenceCompletionRepository();
        var proposals = new InMemoryPlanningProposalRepository();
        var mutations = new InMemoryCalendarMutations(failingBlocks, completions, tasks, proposals);
        var calendarService = new CalendarService(
            failingBlocks, completions, mutations, tasks, clock, mutations.Notes, mutations.Exceptions);
        var inboxQuery = new InboxQueryService(tasks, failingBlocks);
        var ranks = new InMemoryPrioritizationRepository();
        var planning = new PlanningService(proposals, inboxQuery, ranks, calendarService, mutations, clock);
        var projects = new InMemoryProjectRepository();
        var notices = new FailureNotice();
        var calendar = TestShell.CreateCalendarViewModel(
            new InMemorySettingsStore(), clock, tasks, innerBlocks, projects, calendarService, planning, ranks,
            notices);
        var task = TaskItem.Create("Weekly review", clock.Now);
        tasks.Add(task);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, TestShell.DesignDate, new TimeOnly(9, 0), new TimeOnly(10, 0), clock.Now);
        innerBlocks.Add(block);
        calendar.Reload();

        var exception = Record.Exception(
            () => calendar.MoveBlock(block.Id, TestShell.DesignDate.AddDays(1), new TimeOnly(11, 0)));

        Assert.Null(exception);
        Assert.True(notices.HasMessage);
    }

    // ---- Task 8, cluster A3: plan-draft mutations ----

    /// <summary>Delegates to the shared in-memory store; <c>Save</c> throws once while armed.</summary>
    private sealed class FailingProposalRepository(InMemoryPlanningProposalRepository inner)
        : IPlanningProposalRepository
    {
        public bool FailNextSave { get; set; }

        /// <summary>Task 10: an exact exception for the next <see cref="Save"/>, checked
        /// before <see cref="FailNextSave"/> so a test can arm a specific type (a
        /// <see cref="SqliteException"/>) rather than the fixed <see cref="InvalidOperationException"/>
        /// the older flag throws.</summary>
        public Exception? FailNextSaveWith { get; set; }

        public void Save(PlanningProposal proposal)
        {
            if (FailNextSaveWith is { } error)
            {
                FailNextSaveWith = null;
                throw error;
            }

            if (FailNextSave)
            {
                FailNextSave = false;
                throw new InvalidOperationException("The plan draft table could not be written.");
            }

            inner.Save(proposal);
        }

        public PlanningProposal? GetById(PlanningProposalId id) => inner.GetById(id);

        public PlanningProposal? GetActiveDraft() => inner.GetActiveDraft();

        public IReadOnlyList<PlanningProposal> GetAll() => inner.GetAll();

        public void Delete(PlanningProposalId id) => inner.Delete(id);
    }

    /// <summary>
    /// A <see cref="CalendarViewModel"/> built directly over its own
    /// <see cref="PlanningService"/> and proposal repository (bypassing
    /// <see cref="TestShell.Create"/>, which does not expose either), so a test can read
    /// the active draft's id and, when <paramref name="failNextSave"/> is set, arm a
    /// transaction failure for <see cref="CalendarViewModel.CreateDraft"/>.
    /// </summary>
    private static (
        CalendarViewModel Calendar,
        InMemoryTaskRepository Tasks,
        InMemoryPlanningProposalRepository Proposals,
        FailureNotice Notices) CreatePlanningHarness(bool failNextSave = false)
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository { Tasks = tasks };
        var completions = new InMemoryOccurrenceCompletionRepository();
        var proposals = new InMemoryPlanningProposalRepository();
        var failingProposals = new FailingProposalRepository(proposals) { FailNextSave = failNextSave };
        var mutations = new InMemoryCalendarMutations(blocks, completions, tasks, failingProposals);
        var calendarService = new CalendarService(
            blocks, completions, mutations, tasks, clock, mutations.Notes, mutations.Exceptions);
        var ranks = new InMemoryPrioritizationRepository();
        var inboxQuery = new InboxQueryService(tasks, blocks);
        var planning = new PlanningService(failingProposals, inboxQuery, ranks, calendarService, mutations, clock);
        var projects = new InMemoryProjectRepository();
        var notices = new FailureNotice();
        var calendar = TestShell.CreateCalendarViewModel(
            new InMemorySettingsStore(), clock, tasks, blocks, projects, calendarService, planning, ranks, notices);
        return (calendar, tasks, proposals, notices);
    }

    /// <summary>
    /// <c>CalendarViewModel.CreateDraft</c> → <c>_planning.CreateDraft</c> (inventory A3).
    /// Evidence is the transaction's own save, so the double fails the proposal repository
    /// write rather than deleting anything.
    /// </summary>
    [Fact]
    public void CreatingADraftWhoseSaveFails_ReportsInsteadOfThrowing()
    {
        var (calendar, tasks, _, notices) = CreatePlanningHarness(failNextSave: true);
        var task = TaskItem.Create(
            "Draft essay outline", DateTimeOffset.Now, estimatedDuration: TimeSpan.FromMinutes(60));
        tasks.Add(task);

        var exception = Record.Exception(
            () => calendar.CreateDraft(PlanningPeriod.ForWeek(TestShell.DesignDate)));

        Assert.Null(exception);
        Assert.True(notices.HasMessage);
    }

    /// <summary>
    /// <c>CalendarViewModel.RemoveProposalBlock</c> → <c>_planning.RemoveBlock</c>
    /// (inventory A3). <c>Require</c> throws when the draft itself is gone.
    /// </summary>
    [Fact]
    public void RemovingADraftBlockWhoseDraftIsGone_ReportsInsteadOfThrowing()
    {
        var (calendar, tasks, proposals, notices) = CreatePlanningHarness();
        var task = TaskItem.Create(
            "Draft essay outline", DateTimeOffset.Now, estimatedDuration: TimeSpan.FromMinutes(60));
        tasks.Add(task);
        calendar.CreateDraft(PlanningPeriod.ForWeek(TestShell.DesignDate));
        var draft = proposals.GetActiveDraft()!;
        var blockId = draft.PendingBlocks.Single().Id;
        proposals.Delete(draft.Id); // another pane discarded/replaced the plan

        var exception = Record.Exception(() => calendar.RemoveProposalBlock(blockId));

        Assert.Null(exception);
        Assert.True(notices.HasMessage);
    }

    /// <summary>
    /// <c>CalendarViewModel.MoveProposalBlock</c> → <c>_planning.MoveBlock</c>
    /// (inventory A3).
    /// </summary>
    /// <remarks>
    /// Fix round 1, blocking 1: <c>ResizeProposalBlockTo</c> swallows a vanished-draft
    /// <c>DomainException</c> in silence too — the same non-compliant precedent as the
    /// real-block pair. Rewritten from <c>MovingADraftBlockWhoseDraftIsGone_DoesNotThrowOrReport</c>,
    /// which pinned the defect.
    /// </remarks>
    [Fact]
    public void MovingADraftBlockWhoseDraftIsGone_ReportsInsteadOfThrowing()
    {
        var (calendar, tasks, proposals, notices) = CreatePlanningHarness();
        var task = TaskItem.Create(
            "Draft essay outline", DateTimeOffset.Now, estimatedDuration: TimeSpan.FromMinutes(60));
        tasks.Add(task);
        calendar.CreateDraft(PlanningPeriod.ForWeek(TestShell.DesignDate));
        var draft = proposals.GetActiveDraft()!;
        var blockId = draft.PendingBlocks.Single().Id;
        proposals.Delete(draft.Id); // another pane discarded/replaced the plan

        var exception = Record.Exception(
            () => calendar.MoveProposalBlock(blockId, TestShell.DesignDate.AddDays(1), new TimeOnly(9, 0)));

        Assert.Null(exception);
        Assert.True(notices.HasMessage);
    }

    /// <summary>
    /// <c>CalendarViewModel.ResizeProposalBlockTo</c> — bucket B before fix round 1,
    /// moved into this task for the same reason as <see cref="ResizingABlockThatIsGone_ReportsInsteadOfThrowing"/>.
    /// </summary>
    [Fact]
    public void ResizingADraftBlockWhoseDraftIsGone_ReportsInsteadOfThrowing()
    {
        var (calendar, tasks, proposals, notices) = CreatePlanningHarness();
        var task = TaskItem.Create(
            "Draft essay outline", DateTimeOffset.Now, estimatedDuration: TimeSpan.FromMinutes(60));
        tasks.Add(task);
        calendar.CreateDraft(PlanningPeriod.ForWeek(TestShell.DesignDate));
        var draft = proposals.GetActiveDraft()!;
        var blockId = draft.PendingBlocks.Single().Id;
        proposals.Delete(draft.Id); // another pane discarded/replaced the plan

        var exception = Record.Exception(
            () => calendar.ResizeProposalBlockTo(blockId, new TimeOnly(11, 0)));

        Assert.Null(exception);
        Assert.True(notices.HasMessage);
    }

    // ---- Task 8, cluster A4: project, File and capture CRUD ----

    /// <summary>Wraps a real storage double; <c>ReserveFolderSegment</c> throws once while armed.</summary>
    private sealed class FailingReserveStorage(IResourceStorage inner)
        : IResourceStorage
    {
        public bool FailNextReserve { get; set; } = true;

        public string Store(
            string relativeFolder, string preferredFileName, string sourcePath,
            IReadOnlySet<string> claimedFolders)
            => inner.Store(relativeFolder, preferredFileName, sourcePath, claimedFolders);

        public string? MoveInto(
            string currentStoredPath, string relativeFolder, string preferredFileName,
            IReadOnlySet<string> claimedFolders)
            => inner.MoveInto(currentStoredPath, relativeFolder, preferredFileName, claimedFolders);

        public string ResolvePath(string storedPath) => inner.ResolvePath(storedPath);

        public bool Exists(string storedPath) => inner.Exists(storedPath);

        public void Delete(string storedPath) => inner.Delete(storedPath);

        public string ReserveFolderSegment(
            string relativeParent, string preferredSegment, IReadOnlySet<string> claimed,
            string? ownedSegment = null)
        {
            if (FailNextReserve)
            {
                FailNextReserve = false;
                throw new IOException("The project folder could not be created.");
            }

            return inner.ReserveFolderSegment(relativeParent, preferredSegment, claimed, ownedSegment);
        }
    }

    /// <summary>
    /// <c>ProjectsViewModel.TryCreateProject</c> → <c>_service.CreateProject</c>
    /// (inventory A4). The name invariant is pre-empted by the view model's own blank
    /// check, so the double fails the folder reservation instead — the write this site's
    /// evidence actually names.
    /// </summary>
    [Fact]
    public void CreatingAProjectWhoseFolderCannotBeClaimed_ReportsInsteadOfThrowing()
    {
        var shell = TestShell.Create(resourceStorage: new FailingReserveStorage(new FakeResourceStorage()));
        shell.Projects.NewProjectName = "Schoolwork";

        var created = false;
        var exception = Record.Exception(() => created = shell.Projects.TryCreateProject());

        Assert.Null(exception);
        Assert.False(created);
        Assert.True(shell.Failures.HasMessage);
        Assert.Null(shell.Projects.Detail);
        Assert.Equal("Schoolwork", shell.Projects.NewProjectName); // kept so the user can retry
    }

    /// <summary>
    /// <c>ProjectDetailViewModel.TryCommitRename</c> → <c>_service.RenameProject</c>
    /// (inventory A4). <c>Require</c> throws when the project is gone.
    /// </summary>
    [Fact]
    public void RenamingAProjectThatIsGone_ReportsInsteadOfThrowing()
    {
        var projects = new InMemoryProjectRepository();
        var shell = TestShell.Create(projects: projects);
        shell.Projects.NewProjectName = "Schoolwork";
        Assert.True(shell.Projects.TryCreateProject());
        var projectId = shell.Projects.Detail!.Project.Id;
        projects.Delete(projectId); // another pane deleted it

        shell.Projects.Detail.RenameName = "Coursework";
        var exception = Record.Exception(() => shell.Projects.Detail.TryCommitRename());

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
    }

    /// <summary>
    /// <c>ProjectDetailViewModel</c>'s delete confirmation → <c>_service.DeleteProject</c>
    /// (inventory A4). Its only exposure is the transaction, so the double fails the
    /// mutations seam rather than deleting anything — nothing to delete would leave the
    /// site untestable, since the repository double's own <c>Delete</c> already no-ops
    /// on an unknown id.
    /// </summary>
    [Fact]
    public void DeletingAProjectWhoseTransactionFails_ReportsInsteadOfThrowing()
    {
        var shell = TestShell.Create(projectMutations: new FailingProjectMutations());
        shell.Projects.NewProjectName = "Schoolwork";
        Assert.True(shell.Projects.TryCreateProject());
        var detail = shell.Projects.Detail!;

        detail.RequestDeleteCommand.Execute(null);
        var exception = Record.Exception(() => detail.ConfirmPromptCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
        Assert.Same(detail, shell.Projects.Detail); // stayed put; nothing was actually deleted
    }

    /// <summary>
    /// <c>ProjectDetailViewModel.TryCreateFile</c> → <c>_service.CreateFile</c>
    /// (inventory A4). <c>Require</c> throws when the project is gone.
    /// </summary>
    [Fact]
    public void CreatingAFileInAProjectThatIsGone_ReportsInsteadOfThrowing()
    {
        var projects = new InMemoryProjectRepository();
        var shell = TestShell.Create(projects: projects);
        shell.Projects.NewProjectName = "Schoolwork";
        Assert.True(shell.Projects.TryCreateProject());
        var projectId = shell.Projects.Detail!.Project.Id;
        projects.Delete(projectId); // another pane deleted it

        shell.Projects.Detail.NewFileTitle = "Notes";
        var exception = Record.Exception(() => shell.Projects.Detail.TryCreateFile());

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
    }

    /// <summary>
    /// <c>FileDetailViewModel.TryCommitRename</c> → <c>_service.RenameFile</c>
    /// (inventory A4). This site and <c>DeleteFile</c> below are the pair the spec calls
    /// out as bypassing <c>TryListMutation</c> despite sitting in the same file that
    /// defines it: the fix routes them through it too, so the failure surfaces as
    /// <see cref="FileDetailViewModel.GroupNotice"/> beside the File, never the shell bar.
    /// </summary>
    [Fact]
    public void RenamingAFileThatIsGone_SetsGroupNoticeNotTheShellBar()
    {
        var projects = new InMemoryProjectRepository();
        var shell = TestShell.Create(projects: projects);
        shell.Projects.NewProjectName = "Chemistry";
        Assert.True(shell.Projects.TryCreateProject());
        var projectId = shell.Projects.Detail!.Project.Id;
        shell.Projects.Detail.NewFileTitle = "Notes";
        Assert.True(shell.Projects.Detail.TryCreateFile());
        var file = shell.Projects.FileDetail!;

        projects.Delete(projectId); // cascades: the project's own File repo drops it too
        file.RenameTitle = "Lecture notes";
        var exception = Record.Exception(() => file.TryCommitRename());

        Assert.Null(exception);
        Assert.NotNull(file.GroupNotice);
        Assert.False(shell.Failures.HasMessage);
    }

    /// <summary>
    /// <c>FileDetailViewModel</c>'s delete confirmation → <c>_service.DeleteFile</c>
    /// (inventory A4). Same pair as above; this half's only exposure is the transaction.
    /// </summary>
    [Fact]
    public void DeletingAFileWhoseTransactionFails_SetsGroupNoticeNotTheShellBar()
    {
        var shell = TestShell.Create(projectMutations: new FailingProjectMutations());
        shell.Projects.NewProjectName = "Chemistry";
        Assert.True(shell.Projects.TryCreateProject());
        shell.Projects.Detail!.NewFileTitle = "Notes";
        Assert.True(shell.Projects.Detail.TryCreateFile());
        var file = shell.Projects.FileDetail!;

        file.RequestDeleteCommand.Execute(null);
        var exception = Record.Exception(() => file.ConfirmPromptCommand.Execute(null));

        Assert.Null(exception);
        // A DomainException's message is already a sentence written for a person, so it
        // passes through here exactly as it does through GuardedViewModelBase. Asserted,
        // not just NotNull: the should-fix 1 change below adds a written-wording arm, and
        // this is what stops that arm from swallowing the domain's own sentence.
        Assert.Equal("The database is busy.", file.GroupNotice);
        Assert.False(shell.Failures.HasMessage);
        Assert.Same(file, shell.Projects.FileDetail); // stayed open; nothing was actually deleted
    }

    /// <summary>
    /// Whole-branch review, should-fix 1. <c>TryListMutation</c> put the raw exception
    /// message straight into <see cref="FileDetailViewModel.GroupNotice"/>, and the
    /// inventory records <c>DeleteFile</c>'s only exposure as <c>SQLite only</c> — so the
    /// one message this site could ever produce was a <c>SqliteException</c>'s, carrying
    /// SQL text and the database file's path. The spec forbids exactly that: "A
    /// SqliteException in particular never reaches the user verbatim: the user is told
    /// the action did not save and where the log is, and the raw detail goes to the log
    /// alone."
    /// </summary>
    [Fact]
    public void DeletingAFileWhoseStorageFails_ShowsWrittenWording_NotTheRawSqliteMessage()
    {
        var shell = TestShell.Create(projectMutations: new StorageFailingProjectMutations());
        shell.Projects.NewProjectName = "Chemistry";
        Assert.True(shell.Projects.TryCreateProject());
        shell.Projects.Detail!.NewFileTitle = "Notes";
        Assert.True(shell.Projects.Detail.TryCreateFile());
        var file = shell.Projects.FileDetail!;

        file.RequestDeleteCommand.Execute(null);
        var exception = Record.Exception(() => file.ConfirmPromptCommand.Execute(null));

        Assert.Null(exception);
        var notice = file.GroupNotice;
        Assert.NotNull(notice);
        Assert.DoesNotContain("DELETE FROM", notice, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("beboosted.db", notice, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SQLite Error", notice, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("didn't save", notice, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("log", notice, StringComparison.OrdinalIgnoreCase);
        Assert.False(shell.Failures.HasMessage); // still beside the File, not the shell bar
        Assert.Same(file, shell.Projects.FileDetail);
    }

    /// <summary>
    /// A storage failure shaped the way a real one is: the message carries the statement
    /// and the database path, which is precisely what must not be shown.
    /// </summary>
    private sealed class StorageFailingProjectMutations : IProjectMutations
    {
        public void Execute(
            Action<IProjectRepository, IProjectFileRepository, IResourceRepository, ITaskRepository,
                IResourceGroupRepository, IAreaRepository, IProjectSectionRepository> mutation)
            => throw new SqliteException(
                "SQLite Error 13: 'database or disk is full'. "
                + @"DELETE FROM project_files WHERE id = $id; C:\Users\someone\AppData\beboosted.db",
                13);
    }

    /// <summary>Delegates to the shared in-memory store; <c>Add</c> throws once while armed.</summary>
    private sealed class FailingTaskRepository(InMemoryTaskRepository inner) : ITaskRepository
    {
        public bool FailNextAdd { get; set; }

        public void Add(TaskItem task)
        {
            if (FailNextAdd)
            {
                FailNextAdd = false;
                throw new InvalidOperationException("The task table could not be written.");
            }

            inner.Add(task);
        }

        public void Update(TaskItem task) => inner.Update(task);

        public void Delete(TaskId id) => inner.Delete(id);

        public TaskItem? GetById(TaskId id) => inner.GetById(id);

        public IReadOnlyList<TaskItem> GetAll() => inner.GetAll();

        public IReadOnlyList<TaskItem> GetOpen() => inner.GetOpen();
    }

    /// <summary>
    /// <c>InboxViewModel.Capture</c> → <c>_service.Capture</c> (inventory A4). The
    /// blank-title invariant is pre-empted by this method's own check, so the double
    /// fails the repository write instead — the store the evidence actually names.
    /// </summary>
    [Fact]
    public void CapturingATaskWhoseStoreWriteFails_ReportsInsteadOfThrowing()
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var innerTasks = new InMemoryTaskRepository();
        var failingTasks = new FailingTaskRepository(innerTasks) { FailNextAdd = true };
        var blocks = new InMemoryCalendarBlockRepository { Tasks = innerTasks };
        var completions = new InMemoryOccurrenceCompletionRepository();
        var proposals = new InMemoryPlanningProposalRepository();
        var mutations = new InMemoryCalendarMutations(blocks, completions, innerTasks, proposals);
        var calendarService = new CalendarService(
            blocks, completions, mutations, innerTasks, clock, mutations.Notes, mutations.Exceptions);
        var inboxQuery = new InboxQueryService(innerTasks, blocks);
        var projects = new InMemoryProjectRepository();
        var aiPermissions = new AiPermissionSettings(new InMemorySettingsStore());
        var aiService = new AiService(
            new BeBoosted.Infrastructure.Ai.LocalHeuristicAiProvider(new InMemoryResourceRepository(), projects),
            new InMemoryAiProvenanceRepository(), innerTasks, aiPermissions, clock);
        var notices = new FailureNotice();
        var taskService = new TaskService(failingTasks, clock);
        var inbox = new InboxViewModel(
            taskService, calendarService, inboxQuery, projects, aiService, new CoverageService(blocks, completions, mutations.Exceptions, clock),
            new PrioritySortService(new InMemoryPrioritizationRepository(), clock), innerTasks, clock, notices);

        inbox.CaptureText = "Buy milk";
        var exception = Record.Exception(() => inbox.CaptureCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(notices.HasMessage);
        Assert.Empty(inbox.Tasks);
        Assert.Equal("Buy milk", inbox.CaptureText); // kept so the user can retry
    }

    // ---- Task 9, cluster A5: async commands and the Priority Sort constructor ----

    /// <summary>
    /// An <c>IAiProvider</c> whose <c>AnswerQuestionAsync</c> throws — standing in for
    /// whatever backend failure reaches <c>AiService.AskProjectAsync</c> (provenance
    /// writes are SQLite-only; a provider throw is the simplest reliable trigger for a
    /// test double).
    /// </summary>
    private sealed class ThrowingAnswerProvider : IAiProvider
    {
        public Task<CaptureExtractionResult> ExtractTasksAsync(
            string message, AiContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(new CaptureExtractionResult([]));

        public Task<TaskMetadataSuggestion> SuggestMetadataAsync(
            string title, AiContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(new TaskMetadataSuggestion(null, null));

        public Task<ProjectAnswerResult> AnswerQuestionAsync(
            ProjectId projectId, string question, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The provider backend is unreachable.");
    }

    /// <summary>
    /// <c>ChatViewModel.SubmitAsync</c> → <c>await _ai.AskProjectAsync</c> (inventory A5,
    /// <c>ChatViewModel.cs:232</c>).
    /// </summary>
    /// <remarks>
    /// <c>[RelayCommand]</c> on an <c>async Task</c> method generates an
    /// <c>AsyncRelayCommand</c> that rethrows a faulted command on the captured
    /// synchronization context — a mistake it cannot reach through a plain
    /// <c>Execute</c> call, so the test <c>await</c>s <c>ExecuteAsync</c> directly, which
    /// returns the command's own task and genuinely observes a fault. Confirmed to
    /// discriminate by temporarily reverting the <c>TryMutateAsync</c> wrap: the awaited
    /// <c>ExecuteAsync</c> then rethrows <see cref="InvalidOperationException"/> and this
    /// test goes red for that reason, not a mismatched assertion.
    /// </remarks>
    [Fact]
    public async Task AskingAProjectQuestionWhoseProviderThrows_ReportsInsteadOfCrashing()
    {
        var shell = TestShell.Create(aiProvider: new ThrowingAnswerProvider());
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.NewProjectName = "Schoolwork";
        Assert.True(shell.Projects.TryCreateProject());

        shell.Chat.InputText = "What is due first?";
        var exception = await Record.ExceptionAsync(() => shell.Chat.SubmitCommand.ExecuteAsync(null));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
    }

    /// <summary>
    /// An <c>IAiProvider</c> whose <c>ExtractTasksAsync</c> throws directly — standing in
    /// for <c>RoutedAiProvider</c>'s own <c>projects.GetAll()</c> read, which sits outside
    /// its degrade-to-notice <c>catch</c> (see the inventory's correction to the spec's
    /// <c>SubmitAsync</c> claim).
    /// </summary>
    private sealed class ThrowingExtractionProvider : IAiProvider
    {
        public Task<CaptureExtractionResult> ExtractTasksAsync(
            string message, AiContext context, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The project list could not be read.");

        public Task<TaskMetadataSuggestion> SuggestMetadataAsync(
            string title, AiContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(new TaskMetadataSuggestion(null, null));

        public Task<ProjectAnswerResult> AnswerQuestionAsync(
            ProjectId projectId, string question, CancellationToken cancellationToken = default)
            => Task.FromResult(new ProjectAnswerResult("no answer", []));
    }

    /// <summary>
    /// <c>ChatViewModel.SubmitAsync</c> → <c>await _ai.ExtractTasksAsync</c> (inventory
    /// A5, <c>ChatViewModel.cs:248</c>). Same discrimination method as the question path
    /// above: reverting its <c>TryMutateAsync</c> wrap makes the awaited
    /// <c>ExecuteAsync</c> rethrow instead of completing quietly.
    /// </summary>
    [Fact]
    public async Task CapturingATaskWhoseProviderThrows_ReportsInsteadOfCrashing()
    {
        var shell = TestShell.Create(aiProvider: new ThrowingExtractionProvider());

        shell.Chat.InputText = "Draft the essay outline before Sunday.";
        var exception = await Record.ExceptionAsync(() => shell.Chat.SubmitCommand.ExecuteAsync(null));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
        Assert.Empty(shell.Chat.Items.OfType<ChatReviewItemViewModel>()); // no drafts were ever shown
    }

    /// <summary>
    /// <c>ChatReviewItemViewModel.AddAll</c> → <c>ChatViewModel.AcceptDrafts</c> →
    /// <c>_ai.AcceptDrafts</c> (inventory A5, <c>ChatViewModel.cs:277</c>). Clearing a
    /// draft's title in the review list and pressing "Add all" is the app's one
    /// user-reachable path to <c>TaskItem.Create</c>'s blank-title invariant.
    /// </summary>
    [Fact]
    public async Task AddingAllDraftsWhenOneHasABlankTitle_ReportsInsteadOfThrowing()
    {
        var shell = TestShell.Create();
        shell.Chat.InputText = "Draft the essay outline. Also email the recommendation request.";
        // Fix round 1: awaiting the command's own task, not calling the fire-and-forget
        // Execute(null), is what actually guarantees the review list exists by the next
        // line — no undocumented assumption that the async chain happens to finish
        // synchronously.
        await shell.Chat.SubmitCommand.ExecuteAsync(null);
        var review = Assert.IsType<ChatReviewItemViewModel>(shell.Chat.Items[^1]);
        review.Drafts[0].EditTitle = "   "; // trims to blank

        // AddAll is a plain sync [RelayCommand] (no AsyncRelayCommand indirection), so
        // Execute(null) here runs on this thread and Record.Exception genuinely observes it.
        var exception = Record.Exception(() => review.AddAllCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
        Assert.True(review.IsPending); // drafts kept so the blank title can be fixed and retried
        Assert.Empty(shell.Inbox.Tasks);
    }

    /// <summary>
    /// Fix round 1, elevated finding: <c>ChatViewModel.AcceptDrafts</c>
    /// (<c>ChatViewModel.cs:277</c>) kept its rebuild (<c>_onTasksChanged</c>) inside the
    /// mutation, so a rebuild throw <em>after a successful write</em> reported "that
    /// didn't save" and left the drafts on screen — inviting the user to add the same
    /// task again. The write here always succeeds (a real title, a real in-memory task
    /// store); only the rebuild callback throws.
    /// </summary>
    [Fact]
    public void AcceptingDraftsWhenTheRebuildThrows_ReportsSavedNotFailed()
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var tasks = new InMemoryTaskRepository();
        var projects = new InMemoryProjectRepository();
        var store = new InMemorySettingsStore();
        var permissions = new AiPermissionSettings(store);
        var aiService = new AiService(
            new BeBoosted.Infrastructure.Ai.LocalHeuristicAiProvider(new InMemoryResourceRepository(), projects),
            new InMemoryAiProvenanceRepository(), tasks, permissions, clock);
        var notices = new FailureNotice();
        var chat = new ChatViewModel(
            aiService, permissions, new CaptureModelSettings(store), projects, store, clock, notices);
        chat.Attach(
            contextProvider: () => new AiContext(null, clock.Today),
            projectNameLookup: _ => null,
            requestPlan: _ => string.Empty,
            onTasksChanged: () => throw new InvalidOperationException("The Inbox rebuild blew up."),
            openResource: _ => { });
        var drafts = new List<ExtractedTaskDraft>
        {
            new("Draft the essay outline", null, null, null, "test"),
        };

        var exception = Record.Exception(() => chat.AcceptDrafts(drafts));

        Assert.Null(exception);
        Assert.Single(tasks.GetAll()); // the write committed — the guard must not disown it
        Assert.True(notices.HasMessage);
        Assert.Contains("saved", notices.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("didn't save", notices.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Delegates to the shared in-memory store; <c>SaveSessionResult</c> throws once while armed.</summary>
    private sealed class FailingPrioritizationRepository(InMemoryPrioritizationRepository inner)
        : IPrioritizationRepository
    {
        public bool FailNextSave { get; set; }

        public void SaveSessionResult(
            string periodKey, IReadOnlyList<ComparisonDecision> decisions, IReadOnlyList<PriorityRank> ranks)
        {
            if (FailNextSave)
            {
                FailNextSave = false;
                throw new InvalidOperationException("The priority sort table could not be written.");
            }

            inner.SaveSessionResult(periodKey, decisions, ranks);
        }

        public void SaveDecisions(IReadOnlyList<ComparisonDecision> decisions) => inner.SaveDecisions(decisions);

        public IReadOnlyList<ComparisonDecision> GetDecisions(string periodKey) => inner.GetDecisions(periodKey);

        public void ReplaceRanks(string periodKey, IReadOnlyList<PriorityRank> ranks)
            => inner.ReplaceRanks(periodKey, ranks);

        public IReadOnlyList<PriorityRank> GetRanks(string periodKey) => inner.GetRanks(periodKey);
    }

    /// <summary>
    /// <c>ShellViewModel.StartPrioritySort</c> → <c>new PrioritySortViewModel(...)</c>
    /// (inventory A5, <c>ShellViewModel.cs:222</c>). Two stale rank entries (for tasks no
    /// longer live) keep the sort gate open for a single newly captured task with an
    /// empty seed, so the freshly seeded session arrives already complete and the
    /// constructor itself reaches <c>Finish()</c> → <c>PrioritySortService.Complete</c>,
    /// which is where the write fails.
    /// </summary>
    [Fact]
    public void StartingASortThatCompletesImmediatelyAndFailsToSave_ReportsInsteadOfThrowing()
    {
        var ranks = new FailingPrioritizationRepository(new InMemoryPrioritizationRepository());
        var shell = TestShell.Create(ranks: ranks);
        shell.Inbox.CaptureText = "Alpha";
        shell.Inbox.CaptureCommand.Execute(null);
        shell.Inbox.CaptureText = "Beta";
        shell.Inbox.CaptureCommand.Execute(null);
        shell.StartPrioritySortCommand.Execute(null);
        while (!shell.ActiveSort!.IsFinished)
        {
            shell.ActiveSort.ChooseLeftCommand.Execute(null);
        }

        shell.ActiveSort.CloseCommand.Execute(null);
        foreach (var row in shell.Inbox.Tasks.ToList())
        {
            row.DeleteCommand.Execute(null);
        }

        shell.Inbox.CaptureText = "Gamma";
        shell.Inbox.CaptureCommand.Execute(null);
        Assert.True(shell.StartPrioritySortCommand.CanExecute(null));

        ranks.FailNextSave = true;
        var exception = Record.Exception(() => shell.StartPrioritySortCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
        Assert.Null(shell.ActiveSort); // construction never completed, so nothing opened
    }

    /// <summary>
    /// <c>ShellViewModel.StartRerank</c> → <c>new PrioritySortViewModel(...)</c>
    /// (inventory A5, <c>ShellViewModel.cs:257</c>). Re-ranking the only live ranked task
    /// needs no comparisons (empty seed after excluding the target), so this is the same
    /// immediate-completion shape as <see cref="StartingASortThatCompletesImmediatelyAndFailsToSave_ReportsInsteadOfThrowing"/>,
    /// through the sibling construction site.
    /// </summary>
    [Fact]
    public void RerankingTheOnlyLiveRankedTaskWhenTheSaveFails_ReportsInsteadOfThrowing()
    {
        var ranks = new FailingPrioritizationRepository(new InMemoryPrioritizationRepository());
        var shell = TestShell.Create(ranks: ranks);
        shell.Inbox.CaptureText = "Alpha";
        shell.Inbox.CaptureCommand.Execute(null);
        shell.Inbox.CaptureText = "Beta";
        shell.Inbox.CaptureCommand.Execute(null);
        shell.StartPrioritySortCommand.Execute(null);
        while (!shell.ActiveSort!.IsFinished)
        {
            shell.ActiveSort.ChooseRightCommand.Execute(null);
        }

        shell.ActiveSort.CloseCommand.Execute(null);
        var alpha = shell.Inbox.Tasks.Single(r => r.Title == "Alpha").Task.Id;
        shell.Inbox.Tasks.Single(r => r.Title == "Beta").DeleteCommand.Execute(null);

        ranks.FailNextSave = true;
        var exception = Record.Exception(() => shell.StartRerank(alpha));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
        Assert.Null(shell.ActiveSort);
    }

    /// <summary>
    /// <c>PrioritySortViewModel.BuildPlanNow</c> → <c>Finish()</c> →
    /// <c>_service.Complete</c> (inventory A5, <c>PrioritySortViewModel.cs:214</c>, the
    /// <c>BuildPlanNow</c> entry point). Unlike the constructor entry point above, this
    /// command runs long after construction — the sort screen is already open and the
    /// outer <c>ShellViewModel</c> guard that covered the moment it opened is not
    /// watching this click, so the view model needs its own guard.
    /// </summary>
    [Fact]
    public void BuildingThePlanEarlyWhenTheSaveFails_ReportsInsteadOfThrowing()
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var ranks = new FailingPrioritizationRepository(new InMemoryPrioritizationRepository());
        var service = new PrioritySortService(ranks, clock);
        var period = PlanningPeriod.ForWeek(TestShell.DesignDate);
        var tasks = new List<TaskItem>
        {
            TaskItem.Create("Task 0", clock.Now),
            TaskItem.Create("Task 1", clock.Now),
            TaskItem.Create("Task 2", clock.Now),
        };
        var notices = new FailureNotice();
        var sort = new PrioritySortViewModel(
            period, tasks, service, clock, notices,
            onClosed: () => { }, onSaved: _ => { });
        Assert.False(sort.IsFinished);

        ranks.FailNextSave = true;
        var exception = Record.Exception(() => sort.BuildPlanNowCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(notices.HasMessage);
        Assert.False(sort.IsFinished); // the write never landed, so the results screen never showed
    }

    /// <summary>
    /// <c>PrioritySortViewModel.Answer</c> (via <c>ChooseLeft</c>) → <c>Finish()</c> →
    /// <c>_service.Complete</c> (inventory A5, <c>PrioritySortViewModel.cs:214</c>, the
    /// <c>Answer</c> entry point). Two tasks resolve in a single comparison, so the one
    /// answer both finishes the session and exercises this guard.
    /// </summary>
    [Fact]
    public void AnsweringTheLastComparisonWhenTheSaveFails_ReportsInsteadOfThrowing()
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var ranks = new FailingPrioritizationRepository(new InMemoryPrioritizationRepository());
        var service = new PrioritySortService(ranks, clock);
        var period = PlanningPeriod.ForWeek(TestShell.DesignDate);
        var tasks = new List<TaskItem>
        {
            TaskItem.Create("Task 0", clock.Now),
            TaskItem.Create("Task 1", clock.Now),
        };
        var notices = new FailureNotice();
        var sort = new PrioritySortViewModel(
            period, tasks, service, clock, notices,
            onClosed: () => { }, onSaved: _ => { });
        Assert.False(sort.IsFinished);

        ranks.FailNextSave = true;
        var exception = Record.Exception(() => sort.ChooseLeftCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(notices.HasMessage);
        Assert.False(sort.IsFinished);
    }

    // ---- Task 10, bucket B: a SqliteException reaching a catch that already handles
    // DomainException, reporting to the same surface that catch already used. None of
    // these tests supplies its own INoticeSink: TestShell.CreateCalendarViewModel then
    // defaults to StrictNoticeSink, so if a fix accidentally routed through the shared
    // guard (_notices.Report) instead of the site's own local catch, the test would fail
    // loudly on that sink rather than pass by coincidence. ----

    /// <summary>
    /// A harness like <see cref="CreatePlanningHarness"/> but exposing the
    /// <see cref="FailingProposalRepository"/> itself, so a test can let an earlier save
    /// (creating the fixture) succeed and arm the failure only for the call under test.
    /// Without <paramref name="notices"/> it reports into the strict default sink.
    /// </summary>
    private static (CalendarViewModel Calendar, InMemoryTaskRepository Tasks, FailingProposalRepository Proposals)
        CreateArmablePlanningHarness(INoticeSink? notices = null)
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository { Tasks = tasks };
        var completions = new InMemoryOccurrenceCompletionRepository();
        var proposals = new InMemoryPlanningProposalRepository();
        var failingProposals = new FailingProposalRepository(proposals);
        var mutations = new InMemoryCalendarMutations(blocks, completions, tasks, failingProposals);
        var calendarService = new CalendarService(
            blocks, completions, mutations, tasks, clock, mutations.Notes, mutations.Exceptions);
        var ranks = new InMemoryPrioritizationRepository();
        var inboxQuery = new InboxQueryService(tasks, blocks);
        var planning = new PlanningService(failingProposals, inboxQuery, ranks, calendarService, mutations, clock);
        var projects = new InMemoryProjectRepository();
        var calendar = TestShell.CreateCalendarViewModel(
            new InMemorySettingsStore(), clock, tasks, blocks, projects, calendarService, planning, ranks, notices);
        return (calendar, tasks, failingProposals);
    }

    /// <summary>
    /// <c>CalendarViewModel.ApproveDraft</c> (<c>CalendarViewModel.cs:864</c>, bucket B).
    /// <c>_planning.ApproveAll</c>'s only realistic exposure is its own proposal save, so
    /// the double fails exactly that — after the draft's own creation save succeeds.
    /// </summary>
    [Fact]
    public void ApprovingADraftWhoseStoreWriteFails_ShowsTheStorageNoticeToast()
    {
        var (calendar, tasks, failingProposals) = CreateArmablePlanningHarness();
        var task = TaskItem.Create(
            "Draft essay outline", DateTimeOffset.Now, estimatedDuration: TimeSpan.FromMinutes(60));
        tasks.Add(task);
        calendar.CreateDraft(PlanningPeriod.ForWeek(TestShell.DesignDate));

        failingProposals.FailNextSaveWith = new SqliteException("database is locked", 5);
        var exception = Record.Exception(() => calendar.ApproveDraftCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(calendar.IsUndoToastVisible);
        Assert.False(calendar.IsUndoAvailable); // ShowNotice, not the undo-offering toast
        Assert.Contains("didn't save", calendar.UndoToastText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// <c>CalendarViewModel.ApproveProposalBlock</c> (<c>CalendarViewModel.cs:897</c>,
    /// bucket B). Same reasoning as <see cref="ApprovingADraftWhoseStoreWriteFails_ShowsTheStorageNoticeToast"/>.
    /// </summary>
    [Fact]
    public void ApprovingOneDraftBlockWhoseStoreWriteFails_ShowsTheStorageNoticeToast()
    {
        var (calendar, tasks, failingProposals) = CreateArmablePlanningHarness();
        var task = TaskItem.Create(
            "Draft essay outline", DateTimeOffset.Now, estimatedDuration: TimeSpan.FromMinutes(60));
        tasks.Add(task);
        calendar.CreateDraft(PlanningPeriod.ForWeek(TestShell.DesignDate));
        var blockId = failingProposals.GetActiveDraft()!.PendingBlocks.Single().Id;

        failingProposals.FailNextSaveWith = new SqliteException("database is locked", 5);
        var exception = Record.Exception(() => calendar.ApproveProposalBlock(blockId));

        Assert.Null(exception);
        Assert.True(calendar.IsUndoToastVisible);
        Assert.False(calendar.IsUndoAvailable);
        Assert.Contains("didn't save", calendar.UndoToastText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// <c>CalendarViewModel.DiscardDraft</c> (<c>CalendarViewModel.cs:971</c>, bucket B).
    /// </summary>
    [Fact]
    public void DiscardingADraftWhoseStoreWriteFails_ShowsTheStorageNoticeToast()
    {
        var (calendar, tasks, failingProposals) = CreateArmablePlanningHarness();
        var task = TaskItem.Create(
            "Draft essay outline", DateTimeOffset.Now, estimatedDuration: TimeSpan.FromMinutes(60));
        tasks.Add(task);
        calendar.CreateDraft(PlanningPeriod.ForWeek(TestShell.DesignDate));

        failingProposals.FailNextSaveWith = new SqliteException("database is locked", 5);
        var exception = Record.Exception(() => calendar.DiscardDraftCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(calendar.IsUndoToastVisible);
        Assert.False(calendar.IsUndoAvailable);
        Assert.Contains("didn't save", calendar.UndoToastText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// <c>CalendarViewModel.UndoNewestEntry</c> (<c>CalendarViewModel.cs:1322</c>,
    /// bucket B). The first approval succeeds (pushing the undo entry); only the undo's
    /// own save is failed. Unlike the rest of this bucket it passes its own sink: since
    /// H3 (ruling 3) an approval's undo takes the guard like every other entry's, so the
    /// storage failure is reported there, and the entry stays for a retry.
    /// </summary>
    [Fact]
    public void UndoingAnApprovalWhoseStoreWriteFails_ReportsThroughTheGuard_AndKeepsTheEntry()
    {
        var notices = new FailureNotice();
        var reports = 0;
        notices.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FailureNotice.Message))
            {
                reports++;
            }
        };
        var (calendar, tasks, failingProposals) = CreateArmablePlanningHarness(notices);
        var task = TaskItem.Create(
            "Draft essay outline", DateTimeOffset.Now, estimatedDuration: TimeSpan.FromMinutes(60));
        tasks.Add(task);
        calendar.CreateDraft(PlanningPeriod.ForWeek(TestShell.DesignDate));
        calendar.ApproveDraftCommand.Execute(null); // succeeds; pushes the undo entry
        var entry = Assert.IsType<ApprovalUndoEntry>(Assert.Single(calendar.UndoEntries));

        failingProposals.FailNextSaveWith = new SqliteException("database is locked", 5);
        var exception = Record.Exception(() => calendar.UndoNewestEntryCommand.Execute(null));

        Assert.Null(exception);
        Assert.Equal(1, reports);
        var message = Assert.IsType<string>(notices.Message);
        Assert.Contains("didn't save", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("database is locked", message, StringComparison.Ordinal);
        Assert.Same(entry, Assert.Single(calendar.UndoEntries));
    }

    /// <summary>
    /// <c>CalendarViewModel.RecordOutcome</c> (<c>CalendarViewModel.cs:1135</c>,
    /// bucket B). Reuses <see cref="FailingUpdateBlockRepository"/>, the same double
    /// <see cref="MovingABlockWhoseStoreWriteFails_ReportsInsteadOfThrowing"/> uses for
    /// <c>blocks.Update</c> — <c>CalendarService.RecordOutcome</c>'s only write.
    /// </summary>
    [Fact]
    public void RecordingAnOutcomeWhoseStoreWriteFails_ShowsTheStorageNoticeToast()
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var tasks = new InMemoryTaskRepository();
        var innerBlocks = new InMemoryCalendarBlockRepository { Tasks = tasks };
        var failingBlocks = new FailingUpdateBlockRepository(innerBlocks)
        {
            FailNextUpdateWith = new SqliteException("database is locked", 5),
        };
        var completions = new InMemoryOccurrenceCompletionRepository();
        var proposals = new InMemoryPlanningProposalRepository();
        var mutations = new InMemoryCalendarMutations(failingBlocks, completions, tasks, proposals);
        var calendarService = new CalendarService(
            failingBlocks, completions, mutations, tasks, clock, mutations.Notes, mutations.Exceptions);
        var inboxQuery = new InboxQueryService(tasks, failingBlocks);
        var ranks = new InMemoryPrioritizationRepository();
        var planning = new PlanningService(proposals, inboxQuery, ranks, calendarService, mutations, clock);
        var projects = new InMemoryProjectRepository();
        var calendar = TestShell.CreateCalendarViewModel(
            new InMemorySettingsStore(), clock, tasks, innerBlocks, projects, calendarService, planning, ranks);
        var task = TaskItem.Create("Weekly review", clock.Now);
        tasks.Add(task);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, TestShell.DesignDate, new TimeOnly(9, 0), new TimeOnly(10, 0), clock.Now);
        innerBlocks.Add(block);
        calendar.Reload();

        var exception = Record.Exception(
            () => calendar.RecordOutcome(block.Id, BlockOutcome.Done, null));

        Assert.Null(exception);
        Assert.True(calendar.IsUndoToastVisible);
        Assert.False(calendar.IsUndoAvailable);
        Assert.Contains("didn't save", calendar.UndoToastText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// <c>CalendarViewModel.ClearSessionOutcome</c> (<c>CalendarViewModel.cs:1197</c>,
    /// bucket B). The block needs a recorded outcome first, or the method's own no-op
    /// guard returns before ever reaching the repository write.
    /// </summary>
    [Fact]
    public void ClearingASessionOutcomeWhoseStoreWriteFails_ShowsTheStorageNoticeToast()
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var tasks = new InMemoryTaskRepository();
        var innerBlocks = new InMemoryCalendarBlockRepository { Tasks = tasks };
        var failingBlocks = new FailingUpdateBlockRepository(innerBlocks)
        {
            FailNextUpdateWith = new SqliteException("database is locked", 5),
        };
        var completions = new InMemoryOccurrenceCompletionRepository();
        var proposals = new InMemoryPlanningProposalRepository();
        var mutations = new InMemoryCalendarMutations(failingBlocks, completions, tasks, proposals);
        var calendarService = new CalendarService(
            failingBlocks, completions, mutations, tasks, clock, mutations.Notes, mutations.Exceptions);
        var inboxQuery = new InboxQueryService(tasks, failingBlocks);
        var ranks = new InMemoryPrioritizationRepository();
        var planning = new PlanningService(proposals, inboxQuery, ranks, calendarService, mutations, clock);
        var projects = new InMemoryProjectRepository();
        var calendar = TestShell.CreateCalendarViewModel(
            new InMemorySettingsStore(), clock, tasks, innerBlocks, projects, calendarService, planning, ranks);
        var task = TaskItem.Create("Weekly review", clock.Now);
        tasks.Add(task);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, TestShell.DesignDate, new TimeOnly(9, 0), new TimeOnly(10, 0), clock.Now);
        block.RecordOutcome(BlockOutcome.Done, clock.Now);
        innerBlocks.Add(block);
        calendar.Reload();

        var exception = Record.Exception(() => calendar.ClearSessionOutcome(block.Id));

        Assert.Null(exception);
        Assert.True(calendar.IsUndoToastVisible);
        Assert.False(calendar.IsUndoAvailable);
        Assert.Contains("didn't save", calendar.UndoToastText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// <c>DailyListViewModel.ConfirmSchedule</c> (<c>DailyListViewModel.cs:588</c>,
    /// bucket B) — the session-row half (<c>_calendar.RescheduleSession</c>); the
    /// task-row half (<c>_calendar.ScheduleTask</c>) shares the same <c>try</c>/<c>catch</c>.
    /// Reuses <see cref="FailingUpdateBlockRepository"/> for <c>blocks.Update</c>, the
    /// write <c>RescheduleSession</c> makes.
    /// </summary>
    [Fact]
    public void ReschedulingASessionWhoseStoreWriteFails_SetsFlyoutErrorNotTheShellBar()
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var tasks = new InMemoryTaskRepository();
        var innerBlocks = new InMemoryCalendarBlockRepository { Tasks = tasks };
        var failingBlocks = new FailingUpdateBlockRepository(innerBlocks)
        {
            FailNextUpdateWith = new SqliteException("database is locked", 5),
        };
        var completions = new InMemoryOccurrenceCompletionRepository();
        var proposals = new InMemoryPlanningProposalRepository();
        var mutations = new InMemoryCalendarMutations(failingBlocks, completions, tasks, proposals);
        var calendarService = new CalendarService(
            failingBlocks, completions, mutations, tasks, clock, mutations.Notes, mutations.Exceptions);
        var ranks = new InMemoryPrioritizationRepository();
        var inboxQuery = new InboxQueryService(tasks, failingBlocks);
        var planning = new PlanningService(proposals, inboxQuery, ranks, calendarService, mutations, clock);
        var projects = new InMemoryProjectRepository();
        var calendar = TestShell.CreateCalendarViewModel(
            new InMemorySettingsStore(), clock, tasks, innerBlocks, projects, calendarService, planning, ranks);
        var task = TaskItem.Create("Rescheduled work", clock.Now);
        tasks.Add(task);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, TestShell.DesignDate, new TimeOnly(9, 0), new TimeOnly(10, 0), clock.Now);
        innerBlocks.Add(block);
        calendar.Reload();

        var editor = calendar.Daily.ScheduledRows.Single().ScheduleEditor!;
        editor.Start = new TimeSpan(11, 0, 0);

        var confirmed = editor.Confirm();

        Assert.False(confirmed);
        Assert.NotNull(editor.Error);
        Assert.Contains("didn't save", editor.Error, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Wraps a real storage double; <c>Store</c> throws once while armed.</summary>
    private sealed class FailingStoreStorage(IResourceStorage inner) : IResourceStorage
    {
        public Exception? FailNextStoreWith { get; set; }

        public string Store(
            string relativeFolder, string preferredFileName, string sourcePath,
            IReadOnlySet<string> claimedFolders)
        {
            if (FailNextStoreWith is { } error)
            {
                FailNextStoreWith = null;
                throw error;
            }

            return inner.Store(relativeFolder, preferredFileName, sourcePath, claimedFolders);
        }

        public string? MoveInto(
            string currentStoredPath, string relativeFolder, string preferredFileName,
            IReadOnlySet<string> claimedFolders)
            => inner.MoveInto(currentStoredPath, relativeFolder, preferredFileName, claimedFolders);

        public string ResolvePath(string storedPath) => inner.ResolvePath(storedPath);

        public bool Exists(string storedPath) => inner.Exists(storedPath);

        public void Delete(string storedPath) => inner.Delete(storedPath);

        public string ReserveFolderSegment(
            string relativeParent, string preferredSegment, IReadOnlySet<string> claimed, string? ownedSegment = null)
            => inner.ReserveFolderSegment(relativeParent, preferredSegment, claimed, ownedSegment);
    }

    /// <summary>
    /// <c>FileDetailViewModel.Import</c> → <c>_service.ImportFile</c>
    /// (<c>FileDetailViewModel.cs:586</c>, bucket B). <c>ImportFile</c>'s one write is
    /// <c>resources.Add</c>, reached through <c>storage.Store</c> first — failing the
    /// storage double is the simplest reliable trigger without a new repository double,
    /// and the catch's own filter can't tell a <c>SqliteException</c> from <c>Store</c>
    /// apart from one deeper in the write.
    /// </summary>
    [Fact]
    public void ImportingAFileWhoseStoreWriteFails_SetsImportNoticePerFile()
    {
        var storage = new FailingStoreStorage(new FakeResourceStorage());
        var shell = TestShell.Create(resourceStorage: storage);
        shell.Projects.NewProjectName = "Chemistry";
        Assert.True(shell.Projects.TryCreateProject());
        shell.Projects.Detail!.NewFileTitle = "Notes";
        Assert.True(shell.Projects.Detail.TryCreateFile());
        var file = shell.Projects.FileDetail!;

        storage.FailNextStoreWith = new SqliteException("database is locked", 5);
        var exception = Record.Exception(() => file.Import(ResourceKind.Image, ["photo.png"]));

        Assert.Null(exception);
        Assert.NotNull(file.ImportNotice);
        Assert.Contains("photo.png", file.ImportNotice);
        Assert.False(shell.Failures.HasMessage); // reported on ImportNotice, not the shell bar
    }
}
