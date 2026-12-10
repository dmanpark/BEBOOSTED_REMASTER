using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Planning;
using BeBoosted.Infrastructure.Prioritization;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Planning;

public sealed class PlanningServiceTests : IDisposable
{
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(2026, 8, 11, 14, 10, 0, TimeSpan.FromHours(-7));

        public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);
    }

    private static readonly PlanningPeriod Week = PlanningPeriod.ForWeek(new DateOnly(2026, 8, 11));

    /// <summary>The pinned clock's day: Tuesday, 11 August 2026, at 14:10.</summary>
    private static readonly DateOnly Today = new(2026, 8, 11);

    private readonly TempDatabase _database = new();
    private readonly FixedClock _clock = new();
    private readonly SqliteTaskRepository _tasks;
    private readonly SqliteCalendarBlockRepository _blocks;
    private readonly SqliteOccurrenceCompletionRepository _completions;
    private readonly SqliteSessionOutcomeLedger _ledger;
    private readonly SqlitePlanningProposalRepository _proposals;
    private readonly SqliteProjectRepository _projects;
    private readonly RecordingProjectRanks _projectRanks;
    private readonly CalendarService _calendar;
    private readonly PlanningService _service;
    private readonly InboxQueryService _inbox;

    public PlanningServiceTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _tasks = new SqliteTaskRepository(_database.Factory);
        _blocks = new SqliteCalendarBlockRepository(_database.Factory);
        _completions = new SqliteOccurrenceCompletionRepository(_database.Factory);
        _ledger = new SqliteSessionOutcomeLedger(_database.Factory);
        _proposals = new SqlitePlanningProposalRepository(_database.Factory);
        _projects = new SqliteProjectRepository(_database.Factory);
        _projectRanks = new RecordingProjectRanks(new SqliteProjectPrioritizationRepository(_database.Factory));
        _inbox = new InboxQueryService(_tasks, _blocks);
        _calendar = new CalendarService(
            _blocks, _completions,
            new SqliteCalendarMutations(_database.Factory), _tasks, _clock,
            new SqliteSessionNoteRepository(_database.Factory),
            new SqliteOccurrenceExceptionRepository(_database.Factory));
        var calibration = new CalibrationService(
            _ledger, _blocks, _completions, new SqliteOccurrenceExceptionRepository(_database.Factory), _clock);
        _service = new PlanningService(
            _proposals, _inbox,
            new SqlitePrioritizationRepository(_database.Factory), _calendar,
            new SqliteCalendarMutations(_database.Factory), _clock,
            calibration, _projects,
            new CoverageService(
                _blocks, _completions, new SqliteOccurrenceExceptionRepository(_database.Factory), _clock),
            new ProjectSortService(_projectRanks, _clock));
    }

    private TaskItem AddTask(
        string title,
        int minutes,
        DateOnly? deadline = null,
        ProjectId? projectId = null)
    {
        var task = TaskItem.Create(
            title, _clock.Now, estimatedDuration: TimeSpan.FromMinutes(minutes),
            deadline: deadline, projectId: projectId);
        _tasks.Add(task);
        return task;
    }

    [Fact]
    public void CreateDraft_UsesPersistedProjectCalibrationOnRealSqlite()
    {
        var project = Project.Create("Schoolwork", ProjectPalette.ColorFor(0), _clock.Now);
        _projects.Add(project);
        var task = AddTask("Research notes", 90, projectId: project.Id);
        for (var index = 0; index < 3; index++)
        {
            var date = Week.Anchor.AddDays(-7 - index);
            var block = CalendarBlock.CreateTaskSession(
                task.Id, date, new TimeOnly(9, 0), new TimeOnly(10, 0), _clock.Now);
            block.RecordOutcome(BlockOutcome.NeedsMoreTime, _clock.Now);
            _blocks.Add(block);
            _ledger.Upsert(new SessionOutcomeRecord(
                block.Id, date, task.Id, project.Id, BlockOutcome.NeedsMoreTime,
                PlannedMinutes: 60, RemainingMinutes: 18, RecordedAt: _clock.Now));
        }

        var result = _service.CreateDraft(Week);

        var planned = result.Proposal.Blocks.Where(block => block.TaskId == task.Id).ToList();
        Assert.Equal(120, planned.Sum(block => (int)block.Duration.TotalMinutes));
        Assert.All(planned, block => Assert.Equal(
            "Planned 2\u00A0h for a 1\u00A0h\u00A030 estimate · your Schoolwork sessions run about 1.3× estimate",
            block.Why.Duration));
    }

    [Fact]
    public void CreateDraft_ProposesTheLargerShortfallFirstAmongUnrankedTasksSharingADeadline()
    {
        var deadline = new DateOnly(2026, 8, 14);
        var small = AddTask("Small", 30, deadline);
        var large = AddTask("Large", 180, deadline);

        var result = _service.CreateDraft(Week);

        var first = result.Proposal.Blocks
            .OrderBy(block => block.Date).ThenBy(block => block.StartTime)
            .First();
        Assert.Equal(large.Id, first.TaskId);
        Assert.Contains(result.Proposal.Blocks, block => block.TaskId == small.Id);
    }

    [Fact]
    public void CreateDraft_PersistsProposalWithEvidence_AndSurvivesReload()
    {
        AddTask("Finish DECA presentation", 90, new DateOnly(2026, 8, 14));
        AddTask("Draft essay outline", 60, new DateOnly(2026, 8, 16));

        var result = _service.CreateDraft(Week);

        Assert.Equal(2, result.Proposal.Blocks.Count);
        Assert.Empty(result.Unplaced);

        var reloaded = _proposals.GetActiveDraft();
        Assert.NotNull(reloaded);
        Assert.Equal(result.Proposal.Id, reloaded.Id);
        Assert.Equal(Week, reloaded.Period);
        var block = reloaded.Blocks[0];
        Assert.Equal("1\u00A0h\u00A030", block.Why.Duration);
        Assert.NotNull(block.Why.Deadline);
        Assert.Equal("First uninterrupted open stretch", block.Why.Availability);
        Assert.Equal(ProposedBlockStatus.Pending, block.Status);
    }

    [Fact]
    public void CreateDraft_ReplacesThePreviousDraft()
    {
        AddTask("A", 30);
        var first = _service.CreateDraft(Week).Proposal;
        var second = _service.CreateDraft(Week).Proposal;

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(second.Id, _proposals.GetActiveDraft()!.Id);
        Assert.Equal(ProposalState.Discarded, _proposals.GetById(first.Id)!.State);
    }

    [Fact]
    public void MoveResizeAndRemove_PersistAcrossReload()
    {
        AddTask("A", 60);
        AddTask("B", 30);
        var draft = _service.CreateDraft(Week).Proposal;
        var target = draft.Blocks[0];
        var other = draft.Blocks[1];

        _service.MoveBlock(draft.Id, target.Id, new DateOnly(2026, 8, 13), new TimeOnly(9, 0));
        _service.ResizeBlock(draft.Id, target.Id, new TimeOnly(10, 30));
        _service.RemoveBlock(draft.Id, other.Id);

        var reloaded = _proposals.GetById(draft.Id)!;
        var moved = reloaded.GetBlock(target.Id);
        Assert.Equal(new DateOnly(2026, 8, 13), moved.Date);
        Assert.Equal(new TimeOnly(9, 0), moved.StartTime);
        Assert.Equal(new TimeOnly(10, 30), moved.EndTime);
        Assert.Equal(ProposedBlockStatus.Removed, reloaded.GetBlock(other.Id).Status);
    }

    [Fact]
    public void ApproveBlock_MaterializesACalendarBlockWithTheSameId()
    {
        var task = AddTask("A", 60);
        var draft = _service.CreateDraft(Week).Proposal;
        var proposed = draft.Blocks.Single();

        var createdId = _service.ApproveBlock(draft.Id, proposed.Id);

        Assert.Equal(proposed.Id, createdId);
        var calendarBlock = _blocks.GetById(createdId);
        Assert.NotNull(calendarBlock);
        Assert.Equal(task.Id, calendarBlock.TaskId);
        Assert.Equal(proposed.Date, calendarBlock.Date);
        Assert.Equal(proposed.StartTime, calendarBlock.StartTime);
        Assert.Equal(BlockKind.TaskSession, calendarBlock.Kind);

        // Fully-approved drafts flip to Approved and stop being the active draft.
        Assert.Equal(ProposalState.Approved, _proposals.GetById(draft.Id)!.State);
        Assert.Null(_proposals.GetActiveDraft());
    }

    [Fact]
    public void ApproveAll_ApprovesEveryPendingBlock_AndEmptiesTheInboxQueue()
    {
        AddTask("A", 60);
        AddTask("B", 30);
        var draft = _service.CreateDraft(Week).Proposal;

        var created = _service.ApproveAll(draft.Id);

        Assert.Equal(2, created.Count);
        Assert.Empty(_inbox.GetInboxTasks());
        Assert.All(created, id => Assert.NotNull(_blocks.GetById(id)));
    }

    [Fact]
    public void UndoApproval_RemovesBlocksAndRevertsTheDraft()
    {
        AddTask("A", 60);
        var draft = _service.CreateDraft(Week).Proposal;
        var created = _service.ApproveAll(draft.Id);

        _service.UndoApproval(draft.Id, created);

        Assert.All(created, id => Assert.Null(_blocks.GetById(id)));
        var reverted = _proposals.GetById(draft.Id)!;
        Assert.Equal(ProposalState.Draft, reverted.State);
        Assert.All(reverted.Blocks, b => Assert.Equal(ProposedBlockStatus.Pending, b.Status));
        Assert.Single(_inbox.GetInboxTasks());
    }

    [Fact]
    public void DiscardDraft_LeavesNoActiveDraft()
    {
        AddTask("A", 60);
        var draft = _service.CreateDraft(Week).Proposal;

        _service.DiscardDraft(draft.Id);

        Assert.Null(_proposals.GetActiveDraft());
        Assert.Equal(ProposalState.Discarded, _proposals.GetById(draft.Id)!.State);
    }

    [Fact]
    public void CreateDraft_ReportsUnplacedTasks()
    {
        // A scheduled task fills the whole planning window today; deadline today → unplaceable.
        var calendar = new CalendarService(_blocks, new SqliteOccurrenceCompletionRepository(_database.Factory), new SqliteCalendarMutations(_database.Factory), _tasks, _clock, new SqliteSessionNoteRepository(_database.Factory), new SqliteOccurrenceExceptionRepository(_database.Factory));
        calendar.CreateTask(
            new TaskDetailsRequest("All-day", null, null, null, null),
            new TaskScheduleRequest(
                new DateOnly(2026, 8, 11), new TimeOnly(8, 0), new TimeOnly(21, 0), null));
        AddTask("Urgent today", 45, new DateOnly(2026, 8, 11));

        var result = _service.CreateDraft(Week);

        Assert.Empty(result.Proposal.Blocks);
        var unplaced = Assert.Single(result.Unplaced);
        Assert.Equal("Urgent today", unplaced.Title);
    }

    /// <summary>
    /// A plan that places nothing writes nothing: no invisible zero-block draft may
    /// survive (it would block approval-undo and hide the Discard remedy forever).
    /// </summary>
    [Fact]
    public void CreateDraft_WithNothingPlaceable_LeavesNoActiveDraft()
    {
        var calendar = new CalendarService(_blocks, new SqliteOccurrenceCompletionRepository(_database.Factory), new SqliteCalendarMutations(_database.Factory), _tasks, _clock, new SqliteSessionNoteRepository(_database.Factory), new SqliteOccurrenceExceptionRepository(_database.Factory));
        calendar.CreateTask(
            new TaskDetailsRequest("All-day", null, null, null, null),
            new TaskScheduleRequest(
                new DateOnly(2026, 8, 11), new TimeOnly(8, 0), new TimeOnly(21, 0), null));
        AddTask("Urgent today", 45, new DateOnly(2026, 8, 11));

        var result = _service.CreateDraft(Week);

        Assert.Empty(result.Proposal.Blocks);
        Assert.Null(_proposals.GetActiveDraft());
        // The state after reopening the app agrees.
        Assert.Null(new SqlitePlanningProposalRepository(_database.Factory).GetActiveDraft());
    }

    /// <summary>An empty result must not destroy the draft the user can see.</summary>
    [Fact]
    public void CreateDraft_WithNothingPlaceable_PreservesThePreviousActiveDraft()
    {
        AddTask("Urgent today", 45, new DateOnly(2026, 8, 11));
        var good = _service.CreateDraft(Week).Proposal;
        Assert.NotEmpty(good.Blocks);

        // The calendar fills up after that draft was proposed; a re-plan now fits nothing.
        var calendar = new CalendarService(_blocks, new SqliteOccurrenceCompletionRepository(_database.Factory), new SqliteCalendarMutations(_database.Factory), _tasks, _clock, new SqliteSessionNoteRepository(_database.Factory), new SqliteOccurrenceExceptionRepository(_database.Factory));
        calendar.CreateTask(
            new TaskDetailsRequest("All-day", null, null, null, null),
            new TaskScheduleRequest(
                new DateOnly(2026, 8, 11), new TimeOnly(8, 0), new TimeOnly(21, 0), null));

        var result = _service.CreateDraft(Week);

        Assert.Empty(result.Proposal.Blocks);
        Assert.Single(result.Unplaced);
        Assert.Equal(good.Id, _proposals.GetActiveDraft()!.Id);
    }

    // ---- Re-slot on Needs more time ----

    /// <summary>
    /// A one-off session for the task this morning, resolved "Needs more time" with the
    /// given minutes left through the real outcome path, so the task's persisted estimate
    /// is whatever <see cref="CalendarService.RecordOutcome"/> wrote.
    /// </summary>
    private CalendarBlock RecordNeedsMoreTime(TaskItem task, int remainingMinutes)
    {
        var session = CalendarBlock.CreateTaskSession(
            task.Id, Today, new TimeOnly(9, 0), new TimeOnly(10, 30), _clock.Now);
        _blocks.Add(session);
        _calendar.RecordOutcome(
            session.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(remainingMinutes));
        return session;
    }

    /// <summary>
    /// Pins the clock to 14:10 wall time on the pinned day, the way the Desktop
    /// <c>FakeClock</c> does: the instant takes the machine's own offset for that moment,
    /// so <c>Now.LocalDateTime</c> — what the planner reads — is 14:10 in any time zone.
    /// Only the tests that depend on the time of day call this; the rest of the class
    /// keeps its fixed −07:00 instant.
    /// </summary>
    private void PinTheClockToLocalWallTime()
        => _clock.Now = new DateTimeOffset(Today.ToDateTime(new TimeOnly(14, 10)));

    /// <summary>Busy from noon today and all day Wednesday through Sunday.</summary>
    private void FillTheRestOfTheWeek()
    {
        for (var date = Today; date <= Week.Anchor.AddDays(6); date = date.AddDays(1))
        {
            _calendar.CreateTask(
                new TaskDetailsRequest("Busy", null, null, null, null),
                new TaskScheduleRequest(
                    date,
                    date == Today ? new TimeOnly(12, 0) : DeterministicScheduler.WindowStart,
                    DeterministicScheduler.WindowEnd,
                    null));
        }
    }

    [Fact]
    public void CreateRemainderDraft_ProposesTheRemainderWithTheReslotLabelAndSource()
    {
        var task = AddTask("Read 1 paper", 90);
        RecordNeedsMoreTime(task, 40);

        var result = _service.CreateRemainderDraft(task.Id, TimeSpan.FromMinutes(40), Today);

        Assert.Equal(RemainderDraftStatus.Created, result.Status);
        Assert.Equal(TimeSpan.FromMinutes(40), result.Remaining);
        Assert.NotNull(result.Proposal);
        Assert.Equal(Week, result.Proposal.Period);

        // What the user sees comes back from the store, not from the returned object.
        var reloaded = _proposals.GetActiveDraft();
        Assert.NotNull(reloaded);
        Assert.Equal(result.Proposal.Id, reloaded.Id);
        Assert.Equal(Week, reloaded.Period);
        var block = Assert.Single(reloaded.Blocks);
        Assert.Equal(task.Id, block.TaskId);
        Assert.Equal(ProposedBlockStatus.Pending, block.Status);
        Assert.Equal("Re-slot · 40 min left", block.SessionLabel);
        Assert.Equal("Needs more time on Tue · 40 min left", block.Why.Source);
    }

    [Fact]
    public void CreateRemainderDraft_WithADraftAlreadyOpen_LeavesItUntouchedAndWritesNothing()
    {
        var task = AddTask("Read 1 paper", 90);
        var session = CalendarBlock.CreateTaskSession(
            task.Id, Today, new TimeOnly(9, 0), new TimeOnly(10, 30), _clock.Now);
        _blocks.Add(session);
        AddTask("Email Ms. Rivera", 15);
        var open = _service.CreateDraft(Week).Proposal;
        var before = _proposals.GetById(open.Id)!.Blocks
            .Select(block => (block.Id, block.TaskId, block.Date, block.StartTime, block.EndTime, block.Status))
            .ToList();
        _calendar.RecordOutcome(session.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(40));

        var result = _service.CreateRemainderDraft(task.Id, TimeSpan.FromMinutes(40), Today);

        Assert.Equal(RemainderDraftStatus.DraftAlreadyOpen, result.Status);
        Assert.Null(result.Proposal);
        Assert.Equal(TimeSpan.FromMinutes(40), result.Remaining);
        var proposals = _proposals.GetAll();
        Assert.Equal(open.Id, Assert.Single(proposals).Id);
        var active = _proposals.GetActiveDraft();
        Assert.NotNull(active);
        Assert.Equal(open.Id, active.Id);
        Assert.Equal(ProposalState.Draft, active.State);
        Assert.Equal(
            before,
            active.Blocks
                .Select(block => (block.Id, block.TaskId, block.Date, block.StartTime, block.EndTime, block.Status))
                .ToList());
    }

    [Fact]
    public void CreateRemainderDraft_WhenTheRestOfTheWeekIsFull_ReportsNoOpenTimeAndWritesNothing()
    {
        PinTheClockToLocalWallTime();
        var task = AddTask("Read 1 paper", 90);
        RecordNeedsMoreTime(task, 40);
        FillTheRestOfTheWeek();

        var result = _service.CreateRemainderDraft(task.Id, TimeSpan.FromMinutes(40), Today);

        Assert.Equal(RemainderDraftStatus.NoOpenTime, result.Status);
        Assert.Null(result.Proposal);
        Assert.Equal(TimeSpan.FromMinutes(40), result.Remaining);
        Assert.Null(_proposals.GetActiveDraft());
        Assert.Empty(_proposals.GetAll());
    }

    /// <summary>
    /// No calibration evidence is seeded (the one Needs-more-time record below the
    /// three-session minimum is not evidence), so the block is exactly the remainder.
    /// </summary>
    [Fact]
    public void CreateRemainderDraft_SizesTheBlockByTheRemainder_NotTheOriginalEstimate()
    {
        var task = AddTask("Read 1 paper", 90);
        RecordNeedsMoreTime(task, 40);

        // The persisted task already holds the remainder; the re-slot overrides nothing.
        Assert.Equal(TimeSpan.FromMinutes(40), _tasks.GetById(task.Id)!.EstimatedDuration);

        var result = _service.CreateRemainderDraft(task.Id, TimeSpan.FromMinutes(40), Today);

        var block = Assert.Single(result.Proposal!.Blocks);
        Assert.Equal(TimeSpan.FromMinutes(40), block.Duration);
        Assert.Equal(TimeSpan.FromMinutes(40), _tasks.GetById(task.Id)!.EstimatedDuration);
    }

    /// <summary>
    /// The whole morning is open, but the pinned clock reads 14:10: the remainder goes
    /// into the next open slot from now, never into time that has already passed.
    /// </summary>
    [Fact]
    public void CreateRemainderDraft_PlacesNothingBeforeNow()
    {
        PinTheClockToLocalWallTime();
        var task = AddTask("Read 1 paper", 90);
        RecordNeedsMoreTime(task, 40);

        var result = _service.CreateRemainderDraft(task.Id, TimeSpan.FromMinutes(40), Today);

        var block = Assert.Single(result.Proposal!.Blocks);
        Assert.Equal(Today, block.Date);
        Assert.True(
            block.StartTime >= new TimeOnly(14, 10),
            $"The remainder starts at {block.StartTime}, before now (14:10).");
        Assert.Equal(new TimeOnly(14, 15), block.StartTime);
    }

    [Fact]
    public void CreateRemainderDraft_WithCalibrationAboveTheBand_PlansLongerButStatesTheRemainder()
    {
        var project = Project.Create("Schoolwork", ProjectPalette.ColorFor(0), _clock.Now);
        _projects.Add(project);
        var history = AddTask("Earlier reading", 60, projectId: project.Id);
        for (var index = 0; index < 3; index++)
        {
            var date = Week.Anchor.AddDays(-7 - index);
            var earlier = CalendarBlock.CreateTaskSession(
                history.Id, date, new TimeOnly(9, 0), new TimeOnly(10, 0), _clock.Now);
            earlier.RecordOutcome(BlockOutcome.NeedsMoreTime, _clock.Now);
            _blocks.Add(earlier);
            _ledger.Upsert(new SessionOutcomeRecord(
                earlier.Id, date, history.Id, project.Id, BlockOutcome.NeedsMoreTime,
                PlannedMinutes: 60, RemainingMinutes: 18, RecordedAt: _clock.Now));
        }

        var task = AddTask("Read 1 paper", 90, projectId: project.Id);
        RecordNeedsMoreTime(task, 40);

        var result = _service.CreateRemainderDraft(task.Id, TimeSpan.FromMinutes(40), Today);

        Assert.Equal(RemainderDraftStatus.Created, result.Status);
        var block = Assert.Single(result.Proposal!.Blocks);
        Assert.True(
            block.Duration > TimeSpan.FromMinutes(40),
            $"A calibrated remainder plans longer than 40 min, but planned {block.Duration}.");
        Assert.Equal("Re-slot · 40 min left", block.SessionLabel);
        Assert.Equal("Needs more time on Tue · 40 min left", block.Why.Source);
    }

    [Fact]
    public void CreateRemainderDraft_ALongRemainder_SplitsIntoSessionsThatAllCarryTheLabelAndSource()
    {
        var task = AddTask("Read 1 paper", 240);
        RecordNeedsMoreTime(task, 150);

        var result = _service.CreateRemainderDraft(task.Id, TimeSpan.FromMinutes(150), Today);

        Assert.Equal(RemainderDraftStatus.Created, result.Status);
        var blocks = _proposals.GetActiveDraft()!.Blocks;
        Assert.True(blocks.Count > 1, $"150 min exceeds the 90-minute session cap, but got {blocks.Count} block(s).");
        Assert.Equal(TimeSpan.FromMinutes(150), blocks.Aggregate(TimeSpan.Zero, (sum, block) => sum + block.Duration));
        Assert.All(blocks, block =>
        {
            Assert.Equal("Re-slot · 2 h 30 left", block.SessionLabel);
            Assert.Equal("Needs more time on Tue · 2 h 30 left", block.Why.Source);
        });
    }

    /// <summary>
    /// The method is public and takes any task id, so its one refusal is reachable: a task
    /// deleted between the outcome and the re-slot is refused in the domain's own words,
    /// and nothing is written.
    /// </summary>
    [Fact]
    public void CreateRemainderDraft_ForATaskThatNoLongerExists_RefusesAndWritesNothing()
    {
        var task = AddTask("Read 1 paper", 90);
        RecordNeedsMoreTime(task, 40);
        _calendar.DeleteTask(task.Id);

        var refusal = Assert.Throws<DomainException>(
            () => _service.CreateRemainderDraft(task.Id, TimeSpan.FromMinutes(40), Today));

        Assert.Equal("That session's task no longer exists.", refusal.Message);
        Assert.Empty(_proposals.GetAll());
    }

    // ---- The week's project tier ----

    /// <summary>The real store, noting which periods' project order was read.</summary>
    private sealed class RecordingProjectRanks(IProjectPrioritizationRepository inner)
        : IProjectPrioritizationRepository
    {
        public List<string> ReadKeys { get; } = [];

        public void SaveSessionResult(
            string periodKey,
            IReadOnlyList<ProjectComparisonDecision> decisions,
            IReadOnlyList<ProjectRank> ranks)
            => inner.SaveSessionResult(periodKey, decisions, ranks);

        public void ReplaceSessionResult(
            string periodKey,
            IReadOnlyList<ProjectComparisonDecision> decisions,
            IReadOnlyList<ProjectRank> ranks)
            => inner.ReplaceSessionResult(periodKey, decisions, ranks);

        public void AppendDecisions(IReadOnlyList<ProjectComparisonDecision> decisions)
            => inner.AppendDecisions(decisions);

        public IReadOnlyList<ProjectComparisonDecision> GetDecisions(string periodKey)
            => inner.GetDecisions(periodKey);

        public void ReplaceRanks(string periodKey, IReadOnlyList<ProjectRank> ranks)
            => inner.ReplaceRanks(periodKey, ranks);

        public IReadOnlyList<ProjectRank> GetRanks(string periodKey)
        {
            ReadKeys.Add(periodKey);
            return inner.GetRanks(periodKey);
        }
    }

    private Project AddProject(string name)
    {
        var project = Project.Create(name, ProjectPalette.ColorFor(0), _clock.Now);
        _projects.Add(project);
        return project;
    }

    private ProposedBlock FirstProposed(PlanDraftResult result)
        => result.Proposal.Blocks.OrderBy(block => block.Date).ThenBy(block => block.StartTime).First();

    [Fact]
    public void CreateDraft_BreaksAnUnrankedTieByTheWeeksProjectTier_AndSaysSo()
    {
        PinTheClockToLocalWallTime();
        var deca = AddProject("DECA");
        var thesis = AddProject("Thesis");
        var thesisTask = AddTask("Thesis §2.1", 60, new DateOnly(2026, 8, 12), thesis.Id);
        var decaTask = AddTask("DECA slides", 60, new DateOnly(2026, 8, 14), deca.Id);
        _projectRanks.ReplaceRanks(
            Week.Key,
            [new ProjectRank(deca.Id, 1, PlanningTier.ProtectNow), new ProjectRank(thesis.Id, 2, PlanningTier.CanWait)]);

        var result = _service.CreateDraft(Week);

        var first = FirstProposed(result);
        Assert.Equal(decaTask.Id, first.TaskId);
        Assert.Equal("DECA protected this week", first.Why.Priority);
        Assert.Null(result.Proposal.Blocks.Single(block => block.TaskId == thesisTask.Id).Why.Priority);
    }

    [Fact]
    public void CreateDraft_ForToday_UsesTheEnclosingWeeksProjectTier()
    {
        PinTheClockToLocalWallTime();
        var deca = AddProject("DECA");
        AddTask("Due today", 60, Today);
        var decaTask = AddTask("DECA slides", 60, projectId: deca.Id);
        _projectRanks.ReplaceRanks(Week.Key, [new ProjectRank(deca.Id, 1, PlanningTier.AdvanceNext)]);

        var result = _service.CreateDraft(PlanningPeriod.ForToday(Today));

        var first = FirstProposed(result);
        Assert.Equal(decaTask.Id, first.TaskId);
        Assert.Equal("DECA advancing this week", first.Why.Priority);
    }

    /// <summary>
    /// A re-slot plans one task, so no tier can split anything in it; what it must do is
    /// read the same week's tier every other draft reads.
    /// </summary>
    [Fact]
    public void CreateRemainderDraft_ReadsTheWeeksProjectTier()
    {
        var task = AddTask("Read 1 paper", 90);
        RecordNeedsMoreTime(task, 40);
        _projectRanks.ReadKeys.Clear();

        _service.CreateRemainderDraft(task.Id, TimeSpan.FromMinutes(40), Today);

        Assert.Equal([Week.Key], _projectRanks.ReadKeys);
    }

    public void Dispose() => _database.Dispose();
}
