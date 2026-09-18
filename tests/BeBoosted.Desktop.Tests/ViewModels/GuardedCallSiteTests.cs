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
        var calendarService = new CalendarService(failingBlocks, completions, mutations, tasks, clock);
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

        public void Save(PlanningProposal proposal)
        {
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
        var calendarService = new CalendarService(blocks, completions, mutations, tasks, clock);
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
        Assert.NotNull(file.GroupNotice);
        Assert.False(shell.Failures.HasMessage);
        Assert.Same(file, shell.Projects.FileDetail); // stayed open; nothing was actually deleted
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
        var calendarService = new CalendarService(blocks, completions, mutations, innerTasks, clock);
        var inboxQuery = new InboxQueryService(innerTasks, blocks);
        var projects = new InMemoryProjectRepository();
        var aiPermissions = new AiPermissionSettings(new InMemorySettingsStore());
        var aiService = new AiService(
            new BeBoosted.Infrastructure.Ai.LocalHeuristicAiProvider(new InMemoryResourceRepository(), projects),
            new InMemoryAiProvenanceRepository(), innerTasks, aiPermissions, clock);
        var notices = new FailureNotice();
        var taskService = new TaskService(failingTasks, clock);
        var inbox = new InboxViewModel(taskService, calendarService, inboxQuery, projects, aiService, clock, notices);

        inbox.CaptureText = "Buy milk";
        var exception = Record.Exception(() => inbox.CaptureCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(notices.HasMessage);
        Assert.Empty(inbox.Tasks);
        Assert.Equal("Buy milk", inbox.CaptureText); // kept so the user can retry
    }
}
