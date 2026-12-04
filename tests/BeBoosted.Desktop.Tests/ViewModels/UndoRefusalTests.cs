using BeBoosted.Application.Ai;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Settings;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Ai;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// The ledger's undo when something is in the way (H3a fix round 1): a refusal that can clear keeps
/// its entry, an approval's words are read before it writes, and the toast stops offering an entry
/// that is gone even when the reload after the undo fails. Today is Thursday 12 November 2026.
/// </summary>
public sealed class UndoRefusalTests
{
    private const string NewerDraftRefusal = "A newer plan draft is active — discard it before undoing this approval.";
    private const string DeadlineRefusal = "That deadline has changed since, so the move can't be undone.";

    private static readonly DateOnly Today = new(2026, 11, 12);
    private static readonly DateOnly ThisFriday = new(2026, 11, 13);
    private static readonly DateOnly NextMonday = new(2026, 11, 16);
    private static readonly DateOnly NextFriday = new(2026, 11, 20);

    /// <summary>Every message a guard reported, in order.</summary>
    private sealed class RecordingSink : INoticeSink
    {
        public List<string> Messages { get; } = [];

        public void Report(string message) => Messages.Add(message);
    }

    /// <summary>
    /// The task reads the Calendar and its service make. While armed, the next read of one task, or
    /// of every task, fails as a locked database does; writes and the other reads pass through.
    /// </summary>
    private sealed class FailableTaskReads(ITaskRepository inner) : ITaskRepository
    {
        public bool FailNextGetById { get; set; }

        public bool FailNextGetAll { get; set; }

        public void Add(TaskItem task) => inner.Add(task);

        public void Update(TaskItem task) => inner.Update(task);

        public void Delete(TaskId id) => inner.Delete(id);

        public TaskItem? GetById(TaskId id)
        {
            if (FailNextGetById)
            {
                FailNextGetById = false;
                throw new SqliteException("database is locked", 5);
            }

            return inner.GetById(id);
        }

        public IReadOnlyList<TaskItem> GetAll()
        {
            if (FailNextGetAll)
            {
                FailNextGetAll = false;
                throw new SqliteException("database is locked", 5);
            }

            return inner.GetAll();
        }

        public IReadOnlyList<TaskItem> GetOpen() => inner.GetOpen();
    }

    /// <summary>
    /// The Calendar over the in-memory doubles. It and its service read tasks through
    /// <see cref="Reads"/>; the transactions and the planner use the store itself.
    /// </summary>
    private sealed class Rig
    {
        public Rig()
        {
            Reads = new FailableTaskReads(Tasks);
            Blocks = new InMemoryCalendarBlockRepository { Tasks = Tasks };
            var completions = new InMemoryOccurrenceCompletionRepository();
            var proposals = new InMemoryPlanningProposalRepository();
            var mutations = new InMemoryCalendarMutations(Blocks, completions, Tasks, proposals);
            Service = new CalendarService(Blocks, completions, mutations, Reads, Clock, mutations.Notes, mutations.Exceptions);
            Planning = new PlanningService(
                proposals, new InboxQueryService(Tasks, Blocks), new InMemoryPrioritizationRepository(), Service,
                mutations, Clock);
            var store = new InMemorySettingsStore();
            var ai = new AiService(
                new LocalHeuristicAiProvider(new InMemoryResourceRepository(), Projects),
                new InMemoryAiProvenanceRepository(), Tasks, new AiPermissionSettings(store), Clock);
            Calendar = new CalendarViewModel(
                new AppSettings(store), Clock, Service, Reads, Planning, Projects,
                TestShell.EmptySectionService(Projects, Tasks, Blocks, Clock),
                new InboxQueryService(Tasks, Blocks),
                new PrioritySortService(new InMemoryPrioritizationRepository(), Clock),
                ai, new CoverageService(Blocks, completions, mutations.Exceptions, Clock), Notices);
            Calendar.DataChanged += () => Announcements++;
        }

        public FakeClock Clock { get; } = new(Today);

        public InMemoryTaskRepository Tasks { get; } = new();

        public FailableTaskReads Reads { get; }

        public InMemoryCalendarBlockRepository Blocks { get; }

        public InMemoryProjectRepository Projects { get; } = new();

        public CalendarService Service { get; }

        public PlanningService Planning { get; }

        public CalendarViewModel Calendar { get; }

        public RecordingSink Notices { get; } = new();

        public int Announcements { get; private set; }

        public void ResetCounts() => Announcements = 0;

        public TaskItem AddTask(string title, DateOnly? deadline)
        {
            var task = TaskItem.Create(title, Clock.Now, estimatedDuration: TimeSpan.FromMinutes(30), deadline: deadline);
            Tasks.Add(task);
            return task;
        }

        public TaskItem Stored(TaskItem task) => Assert.IsType<TaskItem>(Tasks.GetById(task.Id));

        public void MoveToNextWeek(TaskItem task)
            => Assert.True(Calendar.MoveDeadline(task.Id, ThisFriday, NextMonday), $"{task.Title}'s deadline moved");

        public DeadlineMoveUndoEntry EntryFor(TaskItem task)
            => Assert.Single(
                Calendar.Ledger.Entries.Select(recorded => recorded.Entry).OfType<DeadlineMoveUndoEntry>(),
                entry => entry.TaskId == task.Id);
    }

    // ---- I1: a refusal that can clear keeps its entry ----

    /// <summary>
    /// The review's scenario. A draft opened behind the Calendar's back, as Needs more time's re-slot
    /// does, is in the way of an approval's undo. Nothing about the approval changed, and the sentence
    /// says to discard that draft and undo again, so the entry stays: once the draft is discarded, the
    /// same press undoes the approval. The entry under it is never touched.
    /// </summary>
    [Fact]
    public void AnApprovalRefusedWhileANewerDraftIsActive_KeepsItsEntry_AndUndoesOnceThatDraftIsDiscarded()
    {
        var rig = new Rig();
        var essay = rig.AddTask("Essay", ThisFriday);
        rig.MoveToNextWeek(essay);
        rig.AddTask("Outline", null);
        rig.Calendar.CreateDraft(PlanningPeriod.ForWeek(Today));
        rig.Calendar.ApproveDraftCommand.Execute(null);
        var approval = Assert.IsType<ApprovalUndoEntry>(rig.Calendar.Ledger.Newest);
        var approved = rig.Blocks.GetAll().Select(block => block.Id).ToList();
        Assert.NotEmpty(approved);
        rig.AddTask("Vocab review", null);
        rig.Planning.CreateDraft(PlanningPeriod.ForWeek(Today)); // behind the Calendar's back
        rig.ResetCounts();

        rig.Calendar.UndoNewestEntryCommand.Execute(null); // Ctrl+Z

        Assert.Equal([NewerDraftRefusal], rig.Notices.Messages);
        Assert.Same(approval, rig.Calendar.Ledger.Newest);
        Assert.Equal(2, rig.Calendar.Ledger.Entries.Count);
        Assert.All(approved, id => Assert.NotNull(rig.Blocks.GetById(id)));
        Assert.Equal(NextFriday, rig.Stored(essay).Deadline);
        Assert.Same(rig.EntryFor(essay), rig.Calendar.Ledger.Entries[1].Entry);
        Assert.Equal(0, rig.Announcements);

        Assert.True(rig.Calendar.HasDraft, "the newer draft shows after the refusal");
        rig.Calendar.DiscardDraftCommand.Execute(null);
        Assert.False(rig.Calendar.HasDraft);
        rig.ResetCounts();

        rig.Calendar.UndoNewestEntryCommand.Execute(null); // Ctrl+Z again, as the sentence says

        Assert.All(approved, id => Assert.Null(rig.Blocks.GetById(id)));
        Assert.True(rig.Calendar.HasDraft, "the approved plan is a draft again");
        Assert.False(rig.Calendar.Ledger.Contains(approval));
        Assert.Same(rig.EntryFor(essay), Assert.Single(rig.Calendar.Ledger.Entries).Entry);
        Assert.Equal(NextFriday, rig.Stored(essay).Deadline);
        Assert.Single(rig.Notices.Messages);
        Assert.Equal(1, rig.Announcements);
    }

    // ---- M1: an approval's words are read before it writes ----

    /// <summary>
    /// A plan of one session is approved in the words <c>Approved “{title}”</c>, so the title is read
    /// first. A read that fails there is a failed approval: nothing is written, nothing is recorded,
    /// and the approval's own failure handling says so on the toast, as for a failed save.
    /// </summary>
    [Fact]
    public void ARead_ThatFailsBeforeAPlanIsApproved_WritesNothing_AndIsReportedAsAFailedApproval()
    {
        var rig = new Rig();
        rig.AddTask("Essay outline", null);
        rig.Calendar.CreateDraft(PlanningPeriod.ForWeek(Today));
        Assert.Single(rig.Calendar.Days.SelectMany(day => day.Blocks), block => block.IsProposal);
        rig.ResetCounts();
        rig.Reads.FailNextGetById = true;

        var exception = Record.Exception(() => rig.Calendar.ApproveDraftCommand.Execute(null));

        Assert.Null(exception);
        Assert.Empty(rig.Blocks.GetAll());
        Assert.True(rig.Calendar.HasDraft);
        Assert.Empty(rig.Calendar.Ledger.Entries);
        Assert.True(rig.Calendar.IsUndoToastVisible);
        Assert.False(rig.Calendar.IsUndoAvailable);
        Assert.Contains("didn't save", rig.Calendar.UndoToastText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("database is locked", rig.Calendar.UndoToastText, StringComparison.Ordinal);
        Assert.Equal(0, rig.Announcements);

        rig.Calendar.ApproveDraftCommand.Execute(null); // a retry reads, writes and says it in the owner's words

        Assert.Single(rig.Blocks.GetAll());
        Assert.Equal("Approved “Essay outline”", rig.Calendar.UndoToastText);
        Assert.Equal("Approved “Essay outline”", Assert.IsType<ApprovalUndoEntry>(rig.Calendar.Ledger.Newest).Description);
    }

    [Fact]
    public void ARead_ThatFailsBeforeOneSessionOfADraftIsApproved_WritesNothing_AndIsReportedAsAFailedApproval()
    {
        var rig = new Rig();
        rig.AddTask("Essay outline", null);
        rig.AddTask("Vocab review", null);
        rig.Calendar.CreateDraft(PlanningPeriod.ForWeek(Today));
        var vocab = Assert.Single(
            rig.Calendar.Days.SelectMany(day => day.Blocks), block => block.IsProposal && block.Title == "Vocab review");
        rig.ResetCounts();
        rig.Reads.FailNextGetById = true;

        var exception = Record.Exception(() => rig.Calendar.ApproveProposalBlock(vocab.Id));

        Assert.Null(exception);
        Assert.Empty(rig.Blocks.GetAll());
        Assert.Empty(rig.Calendar.Ledger.Entries);
        Assert.True(rig.Calendar.IsUndoToastVisible);
        Assert.False(rig.Calendar.IsUndoAvailable);
        Assert.Contains("didn't save", rig.Calendar.UndoToastText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, rig.Announcements);

        rig.Calendar.ApproveProposalBlock(vocab.Id);

        Assert.Single(rig.Blocks.GetAll());
        Assert.Equal("Approved “Vocab review”", rig.Calendar.UndoToastText);
    }

    // ---- M2: the toast is withdrawn even when the reload after an undo fails ----

    /// <summary>
    /// A refused undo takes its entry off the ledger. The reload that follows would withdraw the toast
    /// offering it, but here that reload fails, so only the undo's own withdrawal stands between a
    /// click and the next entry, undone under the old entry's words.
    /// </summary>
    [Fact]
    public void WhenTheReloadAfterARefusedUndoFails_TheToastStillStopsOfferingTheGoneEntry()
    {
        var rig = new Rig();
        var essay = rig.AddTask("Essay", ThisFriday);
        var lab = rig.AddTask("Lab report", ThisFriday);
        rig.MoveToNextWeek(essay);
        rig.MoveToNextWeek(lab);
        var later = new DateOnly(2026, 12, 1);
        rig.Service.UpdateTaskDetails(lab.Id, new TaskDetailsRequest("Lab report", null, later, TimeSpan.FromMinutes(30), null));
        Assert.True(rig.Calendar.IsUndoToastVisible && rig.Calendar.IsUndoAvailable);
        rig.Reads.FailNextGetAll = true;

        rig.Calendar.UndoNewestEntryCommand.Execute(null); // the toast's Undo

        Assert.Equal([DeadlineRefusal], rig.Notices.Messages);
        Assert.False(
            rig.Calendar.IsUndoToastVisible && rig.Calendar.IsUndoAvailable,
            "the toast still offers an entry that is gone, so a click would undo the next one");
        Assert.Same(rig.EntryFor(essay), Assert.Single(rig.Calendar.Ledger.Entries).Entry);
        Assert.Equal(NextFriday, rig.Stored(essay).Deadline);
        Assert.Equal(later, rig.Stored(lab).Deadline);
    }
}
