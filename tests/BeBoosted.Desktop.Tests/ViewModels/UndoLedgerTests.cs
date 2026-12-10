using System.Globalization;
using BeBoosted.Application.Abstractions;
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
/// The Calendar on its one ledger of undoable changes (H3a): what the toast, Ctrl+Z and a direct
/// undo each act on, the stale rule for every kind of entry, a storage failure, the clock's time on
/// each entry, and the owner's wording for approvals and deadline moves (2026-11-14). Today is
/// Thursday 12 November 2026, in ISO week 46 (Monday 9 to Sunday 15 November); en-US.
/// </summary>
public sealed class UndoLedgerTests
{
    private const string DeadlineRefusal = "That deadline has changed since, so the move can't be undone.";
    private const string ReplacedPlanRefusal = "That plan was replaced — its approvals can no longer be undone.";

    private static readonly DateOnly Today = new(2026, 11, 12);
    private static readonly DateOnly ThisFriday = new(2026, 11, 13);
    private static readonly DateOnly NextMonday = new(2026, 11, 16);
    private static readonly DateOnly NextFriday = new(2026, 11, 20);

    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    /// <summary>A clock the test moves by hand, within today.</summary>
    private sealed class HandClock : IClock
    {
        public DateTimeOffset Now { get; set; } = At(14, 10);

        public DateOnly Today => UndoLedgerTests.Today;
    }

    /// <summary>Every message a guard reported, in order.</summary>
    private sealed class RecordingSink : INoticeSink
    {
        public List<string> Messages { get; } = [];

        public void Report(string message) => Messages.Add(message);
    }

    /// <summary>The planning service's writes; the next one fails as a locked database does while armed.</summary>
    private sealed class LockableWrites(ICalendarMutations inner) : ICalendarMutations
    {
        public bool LockNext { get; set; }

        public void Execute(
            Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository,
                IPlanningProposalRepository, ISessionOutcomeLedger, ISessionNoteRepository,
                IOccurrenceExceptionRepository> mutation)
        {
            if (LockNext)
            {
                LockNext = false;
                throw new SqliteException("database is locked", 5);
            }

            inner.Execute(mutation);
        }
    }

    /// <summary>
    /// The Calendar over the in-memory doubles, with a sink that records every report, a hand-moved
    /// clock, and the services, for changes made behind the Calendar's back.
    /// </summary>
    private sealed class Rig
    {
        public Rig()
        {
            Blocks = new InMemoryCalendarBlockRepository { Tasks = Tasks };
            var completions = new InMemoryOccurrenceCompletionRepository();
            var proposals = new InMemoryPlanningProposalRepository();
            var mutations = new InMemoryCalendarMutations(Blocks, completions, Tasks, proposals);
            Service = new CalendarService(Blocks, completions, mutations, Tasks, Clock, mutations.Notes, mutations.Exceptions);
            PlanningWrites = new LockableWrites(mutations);
            Planning = new PlanningService(
                proposals, new InboxQueryService(Tasks, Blocks), new InMemoryPrioritizationRepository(), Service,
                PlanningWrites, Clock);
            var store = new InMemorySettingsStore();
            var ai = new AiService(
                new LocalHeuristicAiProvider(new InMemoryResourceRepository(), Projects),
                new InMemoryAiProvenanceRepository(), Tasks, new AiPermissionSettings(store), Clock);
            Calendar = new CalendarViewModel(
                new AppSettings(store), Clock, Service, Tasks, Planning, Projects,
                TestShell.EmptySectionService(Projects, Tasks, Blocks, Clock),
                new InboxQueryService(Tasks, Blocks),
                new PrioritySortService(new InMemoryPrioritizationRepository(), Clock),
                ai, new CoverageService(Blocks, completions, mutations.Exceptions, Clock), Notices);
            Calendar.DataChanged += () => Announcements++;
        }

        public HandClock Clock { get; } = new();

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; }

        public InMemoryProjectRepository Projects { get; } = new();

        public CalendarService Service { get; }

        public LockableWrites PlanningWrites { get; }

        public PlanningService Planning { get; }

        public CalendarViewModel Calendar { get; }

        public RecordingSink Notices { get; } = new();

        public int Announcements { get; private set; }

        public void ResetCounts() => Announcements = 0;

        public TaskItem AddTask(string title, DateOnly? deadline, int minutes = 30)
        {
            var task = TaskItem.Create(
                title, Clock.Now, estimatedDuration: TimeSpan.FromMinutes(minutes), deadline: deadline);
            Tasks.Add(task);
            return task;
        }

        public TaskItem Stored(TaskItem task) => Assert.IsType<TaskItem>(Tasks.GetById(task.Id));

        /// <summary>Moves the task's deadline from this Friday to next Friday, as a Horizon drop does.</summary>
        public void MoveToNextWeek(TaskItem task)
            => Assert.True(Calendar.MoveDeadline(task.Id, ThisFriday, NextMonday), $"{task.Title}'s deadline moved");

        /// <summary>The deadline entry the ledger holds for the task.</summary>
        public DeadlineMoveUndoEntry EntryFor(TaskItem task)
            => Assert.Single(
                Calendar.Ledger.Entries.Select(recorded => recorded.Entry).OfType<DeadlineMoveUndoEntry>(),
                entry => entry.TaskId == task.Id);

        /// <summary>The tasks whose deadline entries are on the ledger, newest first.</summary>
        public List<TaskId> DeadlineEntries()
            => [.. Calendar.Ledger.Entries.Select(recorded => recorded.Entry).OfType<DeadlineMoveUndoEntry>().Select(entry => entry.TaskId)];

        /// <summary>Plans the week through the Calendar and approves the whole draft.</summary>
        public ApprovalUndoEntry PlanAndApproveTheWeek()
        {
            Calendar.CreateDraft(PlanningPeriod.ForWeek(Today));
            Assert.True(Calendar.HasDraft, "a draft was planned");
            Calendar.ApproveDraftCommand.Execute(null);
            return Assert.IsType<ApprovalUndoEntry>(Calendar.Ledger.Newest);
        }
    }

    private static DateTimeOffset At(int hour, int minute)
        => new(Today.ToDateTime(new TimeOnly(hour, minute)));

    // ---- The ledger the Calendar keeps ----

    [Fact]
    public void EveryEntryTheCalendarRecords_CarriesTheClocksTime_NewestFirst()
    {
        var rig = new Rig();
        var essay = rig.AddTask("Essay", ThisFriday);
        var lab = rig.AddTask("Lab report", ThisFriday);

        rig.Clock.Now = At(9, 0);
        rig.MoveToNextWeek(essay);
        rig.Clock.Now = At(10, 42);
        rig.MoveToNextWeek(lab);

        Assert.Equal(
            [(lab.Id, At(10, 42)), (essay.Id, At(9, 0))],
            rig.Calendar.Ledger.Entries.Select(
                recorded => (Assert.IsType<DeadlineMoveUndoEntry>(recorded.Entry).TaskId, recorded.RecordedAt)));
    }

    // ---- The toast, Ctrl+Z and a direct undo ----

    [Fact]
    public void TheToastsUndo_TakesBackTheNewestEntry_AndOnlyThatOne()
    {
        var rig = new Rig();
        var essay = rig.AddTask("Essay", ThisFriday);
        var lab = rig.AddTask("Lab report", ThisFriday);
        rig.MoveToNextWeek(essay);
        rig.MoveToNextWeek(lab);
        Assert.Equal(rig.EntryFor(lab).Description, rig.Calendar.UndoToastText);
        rig.ResetCounts();

        rig.Calendar.UndoNewestEntryCommand.Execute(null);

        Assert.Equal(ThisFriday, rig.Stored(lab).Deadline);
        Assert.Equal(NextFriday, rig.Stored(essay).Deadline);
        Assert.Equal([essay.Id], rig.DeadlineEntries());
        Assert.Equal(1, rig.Announcements);
        Assert.Empty(rig.Notices.Messages);
    }

    /// <summary>
    /// A row's Undo (H3d) undoes its own entry wherever it stands. The toast offers the newest
    /// entry, which is still there, so it goes on offering it.
    /// </summary>
    [Fact]
    public void ADirectUndoOfAnOlderEntry_UndoesOnlyThatEntry_AndTheToastStillOffersTheNewest()
    {
        var rig = new Rig();
        var essay = rig.AddTask("Essay", ThisFriday);
        var lab = rig.AddTask("Lab report", ThisFriday);
        var quiz = rig.AddTask("Quiz", ThisFriday);
        rig.MoveToNextWeek(essay);
        rig.MoveToNextWeek(lab);
        rig.MoveToNextWeek(quiz);
        var quizText = rig.EntryFor(quiz).Description;
        rig.ResetCounts();

        rig.Calendar.UndoEntry(rig.EntryFor(essay));

        Assert.Equal(ThisFriday, rig.Stored(essay).Deadline);
        Assert.Equal(NextFriday, rig.Stored(lab).Deadline);
        Assert.Equal(NextFriday, rig.Stored(quiz).Deadline);
        Assert.Equal([quiz.Id, lab.Id], rig.DeadlineEntries());
        Assert.Equal(1, rig.Announcements);
        Assert.Empty(rig.Notices.Messages);
        Assert.True(rig.Calendar.IsUndoToastVisible, "the toast was withdrawn");
        Assert.True(rig.Calendar.IsUndoAvailable);
        Assert.Equal(quizText, rig.Calendar.UndoToastText);

        rig.Calendar.UndoNewestEntryCommand.Execute(null); // the toast's Undo still reaches its own entry

        Assert.Equal(ThisFriday, rig.Stored(quiz).Deadline);
        Assert.Equal(NextFriday, rig.Stored(lab).Deadline);
        Assert.Equal([lab.Id], rig.DeadlineEntries());
    }

    [Fact]
    public void ADirectUndoOfTheEntryTheToastOffers_WithdrawsTheToast()
    {
        var rig = new Rig();
        var essay = rig.AddTask("Essay", ThisFriday);
        var lab = rig.AddTask("Lab report", ThisFriday);
        rig.MoveToNextWeek(essay);
        rig.MoveToNextWeek(lab);

        rig.Calendar.UndoEntry(rig.EntryFor(lab));

        Assert.Equal(ThisFriday, rig.Stored(lab).Deadline);
        Assert.Equal(NextFriday, rig.Stored(essay).Deadline);
        Assert.Equal([essay.Id], rig.DeadlineEntries());
        Assert.False(rig.Calendar.IsUndoToastVisible, "the toast still offers an entry that is gone");
    }

    [Fact]
    public void ADirectUndoOfAnEntryNoLongerOnTheLedger_DoesNothing()
    {
        var rig = new Rig();
        var essay = rig.AddTask("Essay", ThisFriday);
        rig.MoveToNextWeek(essay);
        var entry = rig.EntryFor(essay);
        rig.Calendar.UndoEntry(entry);
        rig.MoveToNextWeek(essay);
        rig.ResetCounts();

        rig.Calendar.UndoEntry(entry); // already undone: its row is stale

        Assert.Equal(NextFriday, rig.Stored(essay).Deadline);
        Assert.Equal([essay.Id], rig.DeadlineEntries());
        Assert.Equal(0, rig.Announcements);
        Assert.Empty(rig.Notices.Messages);
        Assert.True(rig.Calendar.IsUndoToastVisible);
    }

    // ---- The stale rule, for every kind ----

    [Fact]
    public void AStaleDeadlineEntry_LeavesTheLedgerWithItsSentence_AndThatPressLeavesTheNextEntryAlone()
    {
        var rig = new Rig();
        var essay = rig.AddTask("Essay", ThisFriday);
        var lab = rig.AddTask("Lab report", ThisFriday);
        rig.MoveToNextWeek(essay);
        rig.MoveToNextWeek(lab);
        var later = new DateOnly(2026, 12, 1);
        rig.Service.UpdateTaskDetails(lab.Id, new TaskDetailsRequest("Lab report", null, later, TimeSpan.FromMinutes(30), null));
        rig.ResetCounts();

        rig.Calendar.UndoNewestEntryCommand.Execute(null);

        Assert.Equal(later, rig.Stored(lab).Deadline);
        Assert.Equal([DeadlineRefusal], rig.Notices.Messages);
        Assert.Equal([essay.Id], rig.DeadlineEntries());
        Assert.Equal(NextFriday, rig.Stored(essay).Deadline);
        Assert.Equal(0, rig.Announcements);
        Assert.False(rig.Calendar.IsUndoToastVisible, "the toast still offers an entry that is gone");

        rig.Calendar.UndoNewestEntryCommand.Execute(null); // a second press reaches the next entry

        Assert.Equal(ThisFriday, rig.Stored(essay).Deadline);
        Assert.Empty(rig.Calendar.Ledger.Entries);
        Assert.Single(rig.Notices.Messages);
        Assert.Equal(1, rig.Announcements);
    }

    /// <summary>
    /// The owner's ruling of 2026-11-14 changes G3's ruling 2: an approval whose undo is refused for
    /// good (a stale entry) leaves the ledger like any other, its sentence goes to the notice sink as
    /// written, and the press that found it stale does not go on to the entry under it. A refusal
    /// that can clear keeps its entry instead (<see cref="UndoRefusalTests"/>). Here the plan is
    /// partly approved and then discarded, as Discard draft does, so its approval can never be undone.
    /// </summary>
    [Fact]
    public void AStaleApproval_LeavesTheLedgerWithItsSentence_AndThatPressLeavesTheNextEntryAlone()
    {
        var rig = new Rig();
        var essay = rig.AddTask("Essay", ThisFriday);
        rig.MoveToNextWeek(essay);
        rig.AddTask("Outline", null);
        rig.Calendar.CreateDraft(PlanningPeriod.ForWeek(Today));
        rig.Calendar.ApproveProposalBlock(Assert.Single(
            rig.Calendar.Days.SelectMany(day => day.Blocks), block => block.IsProposal && block.Title == "Outline").Id);
        var approval = Assert.IsType<ApprovalUndoEntry>(rig.Calendar.Ledger.Newest);
        var approved = rig.Blocks.GetAll().Select(block => block.Id).ToList();
        Assert.NotEmpty(approved);
        rig.Calendar.DiscardDraftCommand.Execute(null); // the partly approved plan is discarded
        rig.ResetCounts();

        rig.Calendar.UndoNewestEntryCommand.Execute(null);

        Assert.Equal([ReplacedPlanRefusal], rig.Notices.Messages);
        Assert.False(rig.Calendar.Ledger.Contains(approval), "the refused approval is still on the ledger");
        Assert.All(approved, id => Assert.NotNull(rig.Blocks.GetById(id)));
        Assert.Equal([essay.Id], rig.DeadlineEntries());
        Assert.Single(rig.Calendar.Ledger.Entries);
        Assert.Equal(NextFriday, rig.Stored(essay).Deadline);
        Assert.Equal(0, rig.Announcements);
        Assert.False(rig.Calendar.IsUndoToastVisible && rig.Calendar.IsUndoAvailable, "the toast still offers Undo");

        rig.Calendar.UndoNewestEntryCommand.Execute(null); // a second press reaches the next entry

        Assert.Equal(ThisFriday, rig.Stored(essay).Deadline);
        Assert.Empty(rig.Calendar.Ledger.Entries);
        Assert.All(approved, id => Assert.NotNull(rig.Blocks.GetById(id)));
        Assert.Single(rig.Notices.Messages);
    }

    // ---- A storage failure ----

    /// <summary>
    /// A storage failure says nothing about whether the change can be undone, so the entry stays
    /// and a retry decides afresh. An approval's undo reports it through the guard like any other.
    /// </summary>
    [Fact]
    public void AStorageFailureOnAnApprovalsUndo_KeepsTheEntry_ReportsItThroughTheGuard_AndARetryUndoesIt()
    {
        var rig = new Rig();
        rig.AddTask("Outline", null);
        var approval = rig.PlanAndApproveTheWeek();
        Assert.NotEmpty(rig.Blocks.GetAll());
        rig.PlanningWrites.LockNext = true;
        rig.ResetCounts();

        rig.Calendar.UndoNewestEntryCommand.Execute(null);

        var message = Assert.Single(rig.Notices.Messages);
        Assert.Contains("didn't save", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("database is locked", message, StringComparison.Ordinal);
        Assert.Same(approval, rig.Calendar.Ledger.Newest);
        Assert.NotEmpty(rig.Blocks.GetAll());
        Assert.Equal(0, rig.Announcements);

        rig.Calendar.UndoNewestEntryCommand.Execute(null);

        Assert.Empty(rig.Blocks.GetAll());
        Assert.True(rig.Calendar.HasDraft);
        Assert.Empty(rig.Calendar.Ledger.Entries);
        Assert.Single(rig.Notices.Messages);
        Assert.Equal(1, rig.Announcements);
    }

    // ---- The owner's wording (2026-11-14) ----

    [Fact]
    public void ApprovingAPlanOfOneSession_SaysApprovedAndTheTasksTitle_OnTheToastAndTheEntry()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();
        rig.AddTask("Essay outline", null);

        var approval = rig.PlanAndApproveTheWeek();

        Assert.Single(rig.Blocks.GetAll());
        Assert.Equal("Approved “Essay outline”", rig.Calendar.UndoToastText);
        Assert.Equal("Approved “Essay outline”", approval.Description);
    }

    [Fact]
    public void ApprovingAPlanOfSeveralSessions_SaysApprovedPlanAndHowManySessions_OnTheToastAndTheEntry()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();
        rig.AddTask("Essay outline", null);
        rig.AddTask("Vocab review", null);
        rig.AddTask("Lab report", null);

        var approval = rig.PlanAndApproveTheWeek();

        Assert.Equal(3, rig.Blocks.GetAll().Count);
        Assert.Equal("Approved plan · 3 sessions", rig.Calendar.UndoToastText);
        Assert.Equal("Approved plan · 3 sessions", approval.Description);
    }

    [Fact]
    public void ApprovingOneSessionOfADraft_SaysApprovedAndThatSessionsTitle()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();
        rig.AddTask("Essay outline", null);
        rig.AddTask("Vocab review", null);
        rig.Calendar.CreateDraft(PlanningPeriod.ForWeek(Today));
        var vocab = Assert.Single(
            rig.Calendar.Days.SelectMany(day => day.Blocks), block => block.IsProposal && block.Title == "Vocab review");

        rig.Calendar.ApproveProposalBlock(vocab.Id);

        Assert.Equal("Approved “Vocab review”", rig.Calendar.UndoToastText);
        Assert.Equal("Approved “Vocab review”", Assert.IsType<ApprovalUndoEntry>(rig.Calendar.Ledger.Newest).Description);
    }

    /// <summary>
    /// A row's text is fixed when the change is made (ruling 4): renaming the task afterwards leaves
    /// the entry in the words it was recorded with, and its undo still re-reads the task.
    /// </summary>
    [Fact]
    public void TheDeadlineEntrysText_IsFixedAtTheMove_AndItsUndoStillWorksAfterTheTaskIsRenamed()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();
        var essay = rig.AddTask("Essay", ThisFriday, minutes: 90);
        const string Moved = "Moved the deadline of “Essay” to Fri, Nov 20";

        rig.MoveToNextWeek(essay);

        Assert.Equal(Moved, rig.Calendar.UndoToastText);
        rig.Service.UpdateTaskDetails(
            essay.Id, new TaskDetailsRequest("Essay, final draft", null, NextFriday, TimeSpan.FromMinutes(90), null));
        Assert.Equal(Moved, rig.EntryFor(essay).Description);

        rig.Calendar.UndoNewestEntryCommand.Execute(null);

        var stored = rig.Stored(essay);
        Assert.Equal(ThisFriday, stored.Deadline);
        Assert.Equal("Essay, final draft", stored.Title);
        Assert.Empty(rig.Notices.Messages);
        Assert.Empty(rig.Calendar.Ledger.Entries);
    }
}
