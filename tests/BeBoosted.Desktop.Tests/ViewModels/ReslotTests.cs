using System.Collections.Specialized;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Settings;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Tasks;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Re-slot on drift: recording "Needs more time" proposes the remainder as a one-task
/// draft in the nearest open slot this week, from a Today row and a Week block alike, or
/// says plainly why it did not. Design date: Tuesday 11 August 2026, the clock at 14:10.
/// </summary>
public sealed class ReslotTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;

    private const string Label = "Re-slot · 40 min left";
    private const string Source = "Needs more time on Tue · 40 min left";

    private sealed record Rig(
        CalendarViewModel Calendar,
        InMemoryTaskRepository Tasks,
        InMemoryCalendarBlockRepository Blocks,
        InMemoryPlanningProposalRepository Proposals,
        ArmableMutations PlanningMutations,
        FailureNotice Notices,
        FakeClock Clock);

    /// <summary>
    /// The planning service's own unit of work, armed to fail once. The outcome is
    /// recorded through the calendar service's separate one, so arming this fails only
    /// the re-slot.
    /// </summary>
    private sealed class ArmableMutations(ICalendarMutations inner) : ICalendarMutations
    {
        public Exception? FailNextWith { get; set; }

        public void Execute(
            Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository,
                IPlanningProposalRepository, ISessionOutcomeLedger, ISessionNoteRepository,
                IOccurrenceExceptionRepository> mutation)
        {
            if (FailNextWith is { } error)
            {
                FailNextWith = null;
                throw error;
            }

            inner.Execute(mutation);
        }
    }

    private static Rig Create()
    {
        var clock = new FakeClock(Today);
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var proposals = new InMemoryPlanningProposalRepository();
        var service = TestShell.CreateCalendarService(blocks, tasks, clock, proposals);
        var ranks = new InMemoryPrioritizationRepository();
        var planningMutations = new ArmableMutations(new InMemoryCalendarMutations(
            blocks, new InMemoryOccurrenceCompletionRepository(), tasks, proposals));
        var planning = new PlanningService(
            proposals, new InboxQueryService(tasks, blocks), ranks, service, planningMutations, clock);
        var notices = new FailureNotice();
        var calendar = TestShell.CreateCalendarViewModel(
            new InMemorySettingsStore(), clock, tasks, blocks, new InMemoryProjectRepository(),
            service, planning, ranks, notices);
        return new Rig(calendar, tasks, blocks, proposals, planningMutations, notices, clock);
    }

    /// <summary>A task with one 90-minute session today, already elapsed at 14:10.</summary>
    private static CalendarBlock AddSession(
        Rig rig, string title = "Read 1 paper", int startHour = 9)
    {
        var task = TaskItem.Create(
            title, rig.Clock.Now, estimatedDuration: TimeSpan.FromMinutes(90));
        rig.Tasks.Add(task);
        var session = CalendarBlock.CreateTaskSession(
            task.Id, Today, new TimeOnly(startHour, 0), new TimeOnly(startHour + 1, 30), rig.Clock.Now);
        rig.Blocks.Add(session);
        rig.Calendar.Reload();
        return session;
    }

    /// <summary>Busy from noon today and all day Wednesday through Sunday.</summary>
    private static void FillTheRestOfTheWeek(Rig rig)
    {
        var busy = TaskItem.Create("Busy", rig.Clock.Now);
        rig.Tasks.Add(busy);
        var sunday = PlanningPeriod.ForWeek(Today).Anchor.AddDays(6);
        for (var date = Today; date <= sunday; date = date.AddDays(1))
        {
            rig.Blocks.Add(CalendarBlock.CreateTaskSession(
                busy.Id,
                date,
                date == Today ? new TimeOnly(12, 0) : DeterministicScheduler.WindowStart,
                DeterministicScheduler.WindowEnd,
                rig.Clock.Now));
        }

        rig.Calendar.Reload();
    }

    private static DailyRowViewModel SessionRow(Rig rig, CalendarBlock session)
        => rig.Calendar.Daily.ScheduledRows.Single(row => row.BlockId == session.Id);

    private static void RecordNeedsMoreTime(Rig rig, CalendarBlock session, int minutesLeft = 40)
    {
        var row = SessionRow(rig, session);
        row.RemainingMinutes = minutesLeft;
        row.RecordNeedsMoreTimeCommand.Execute(null);
    }

    /// <summary>
    /// The sentence is information, not a failure: it shows in the calendar's neutral toast,
    /// with no Undo to offer, and never in the failure notice.
    /// </summary>
    private static void AssertNeutralToast(Rig rig, string sentence)
    {
        Assert.Equal(sentence, rig.Calendar.UndoToastText);
        Assert.True(rig.Calendar.IsUndoToastVisible);
        Assert.False(rig.Calendar.IsUndoAvailable);
        Assert.False(rig.Notices.HasMessage);
    }

    [Fact]
    public void NeedsMoreTimeOnATodayRow_ProposesTheRemainderOnTheSameDay()
    {
        var rig = Create();
        var session = AddSession(rig);

        RecordNeedsMoreTime(rig, session);

        var proposal = Assert.Single(
            rig.Calendar.Daily.ScheduledRows, row => row.Kind == DailyRowKind.Proposal);
        Assert.Equal(session.TaskId, proposal.TaskId);
        Assert.Equal(Today, proposal.Date);
        Assert.Equal(Label, proposal.SessionLabel);
        Assert.Equal(Source, proposal.Why?.Source);
        Assert.False(rig.Notices.HasMessage);
    }

    [Fact]
    public void NeedsMoreTimeOnAWeekBlock_ProposesTheRemainderOnTheSameDay()
    {
        var rig = Create();
        var session = AddSession(rig);
        rig.Calendar.ViewKind = CalendarViewKind.Week;
        var block = rig.Calendar.Days.SelectMany(day => day.Blocks)
            .Single(candidate => !candidate.IsProposal && candidate.Id == session.Id);
        block.RemainingMinutes = 40;

        block.RecordNeedsMoreTimeCommand.Execute(null);

        var proposed = Assert.Single(
            rig.Calendar.Days.Single(day => day.Date == Today).Blocks, candidate => candidate.IsProposal);
        Assert.Equal(Label, proposed.SessionLabel);
        Assert.Equal(Source, proposed.Why?.Source);
        Assert.False(rig.Notices.HasMessage);

        // The Today list shows the same proposal as a Proposal row on the same day.
        rig.Calendar.ViewKind = CalendarViewKind.Today;
        var row = Assert.Single(
            rig.Calendar.Daily.ScheduledRows, candidate => candidate.Kind == DailyRowKind.Proposal);
        Assert.Equal(session.TaskId, row.TaskId);
        Assert.Equal(Today, row.Date);
        Assert.Equal(Label, row.SessionLabel);
    }

    [Fact]
    public void WithADraftAlreadyOpen_TheNoticeSaysTheRemainderStaysInTheInbox_AndNoSecondDraftExists()
    {
        var rig = Create();
        var session = AddSession(rig);
        rig.Tasks.Add(TaskItem.Create(
            "Email Ms. Rivera", rig.Clock.Now, estimatedDuration: TimeSpan.FromMinutes(15)));
        rig.Calendar.CreateDraft(PlanningPeriod.ForToday(Today));
        var open = rig.Proposals.GetActiveDraft();
        Assert.NotNull(open);

        RecordNeedsMoreTime(rig, session);

        AssertNeutralToast(rig, "A plan draft is open, so the remaining 40 min stays in your Inbox.");
        Assert.Equal(open.Id, Assert.Single(rig.Proposals.GetAll()).Id);
        Assert.Equal(open.Id, rig.Proposals.GetActiveDraft()?.Id);
        Assert.DoesNotContain(rig.Calendar.Daily.ScheduledRows, row => row.SessionLabel == Label);
        Assert.Single(rig.Calendar.Daily.UnscheduledRows, row => row.TaskId == session.TaskId);
    }

    [Fact]
    public void WithNoOpenTimeLeftThisWeek_TheNoticeSaysSo_AndNoDraftExists()
    {
        var rig = Create();
        var session = AddSession(rig);
        FillTheRestOfTheWeek(rig);

        RecordNeedsMoreTime(rig, session);

        AssertNeutralToast(rig, "No open time this week for the remaining 40 min; it stays in your Inbox.");
        Assert.Empty(rig.Proposals.GetAll());
        Assert.False(rig.Calendar.HasDraft);
        Assert.Single(rig.Calendar.Daily.UnscheduledRows, row => row.TaskId == session.TaskId);
    }

    /// <summary>
    /// The re-slot stands in for the task's return to the Inbox. A task with a session
    /// still ahead never goes back to the Inbox — that session is the answer — so Needs
    /// more time on the elapsed one proposes nothing and says nothing.
    /// </summary>
    [Fact]
    public void NeedsMoreTimeOnOneOfTwoSessions_ProposesNothing_AndSaysNothing()
    {
        var rig = Create();
        var elapsed = AddSession(rig);
        rig.Blocks.Add(CalendarBlock.CreateTaskSession(
            elapsed.TaskId!.Value, Today.AddDays(2), new TimeOnly(9, 0), new TimeOnly(10, 0), rig.Clock.Now));
        rig.Calendar.Reload();
        var reloads = 0;
        var announced = 0;
        rig.Calendar.Days.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset)
            {
                reloads++;
            }
        };
        rig.Calendar.DataChanged += () => announced++;

        RecordNeedsMoreTime(rig, elapsed);

        Assert.Equal(BlockOutcome.NeedsMoreTime, rig.Blocks.GetById(elapsed.Id)?.Outcome);
        Assert.Empty(rig.Proposals.GetAll());
        Assert.False(rig.Calendar.HasDraft);
        Assert.False(rig.Notices.HasMessage);
        Assert.Equal(1, reloads);
        Assert.Equal(1, announced);
    }

    /// <summary>
    /// The mirror case: a sibling session that is already resolved is not a session
    /// ahead, so once the last open one needs more time the task does go back to the
    /// Inbox, and its remainder is proposed.
    /// </summary>
    [Fact]
    public void NeedsMoreTimeOnTheLastOpenSession_StillProposesTheRemainder_WhenTheOtherIsDone()
    {
        var rig = Create();
        var done = AddSession(rig, startHour: 9);
        var second = CalendarBlock.CreateTaskSession(
            done.TaskId!.Value, Today, new TimeOnly(11, 0), new TimeOnly(12, 30), rig.Clock.Now);
        rig.Blocks.Add(second);
        rig.Calendar.Reload();
        SessionRow(rig, done).RecordDoneCommand.Execute(null);

        RecordNeedsMoreTime(rig, second);

        var proposal = Assert.Single(
            rig.Calendar.Daily.ScheduledRows, row => row.Kind == DailyRowKind.Proposal);
        Assert.Equal(done.TaskId, proposal.TaskId);
        Assert.Equal(Label, proposal.SessionLabel);
        Assert.False(rig.Notices.HasMessage);
    }

    [Fact]
    public void DoneAndDidntHappen_ProposeNothing_AndSayNothing()
    {
        var rig = Create();
        var done = AddSession(rig, "Lab app", startHour: 9);
        var missed = AddSession(rig, "Read 1 paper", startHour: 11);

        SessionRow(rig, done).RecordDoneCommand.Execute(null);
        SessionRow(rig, missed).RecordDidntHappenCommand.Execute(null);

        Assert.Equal(BlockOutcome.Done, rig.Blocks.GetById(done.Id)?.Outcome);
        Assert.Equal(BlockOutcome.DidntHappen, rig.Blocks.GetById(missed.Id)?.Outcome);
        Assert.Empty(rig.Proposals.GetAll());
        Assert.False(rig.Calendar.HasDraft);
        Assert.DoesNotContain(rig.Calendar.Daily.ScheduledRows, row => row.Kind == DailyRowKind.Proposal);
        Assert.False(rig.Notices.HasMessage);
    }

    /// <summary>
    /// The draft panel describes the draft that is open. An earlier plan approved block by
    /// block leaves its "remains unscheduled" count behind; a re-slot draft never wears it.
    /// </summary>
    [Fact]
    public void AReslotDraft_DoesNotInheritAnEarlierPlansLeftovers()
    {
        var rig = Create();
        var session = AddSession(rig);
        rig.Tasks.Add(TaskItem.Create(
            "Email Ms. Rivera", rig.Clock.Now, estimatedDuration: TimeSpan.FromMinutes(15)));
        rig.Tasks.Add(TaskItem.Create(
            "Thesis chapter", rig.Clock.Now, estimatedDuration: TimeSpan.FromHours(10), deadline: Today));
        rig.Calendar.CreateDraft(PlanningPeriod.ForToday(Today));
        Assert.True(rig.Calendar.HasDraftLeftoverNote); // the thesis chapter does not fit today
        rig.Calendar.ApproveProposalBlock(Assert.Single(rig.Proposals.GetActiveDraft()!.Blocks).Id);
        Assert.False(rig.Calendar.HasDraft);

        RecordNeedsMoreTime(rig, session);

        Assert.True(rig.Calendar.HasDraft);
        Assert.Equal("1 session proposed · 1 task scheduled", rig.Calendar.DraftSummaryText);
        Assert.False(rig.Calendar.HasDraftLeftoverNote);
    }

    /// <summary>
    /// The outcome and the proposal are two writes, but one gesture: one rebuild and one
    /// announcement, whether the re-slot proposes (first) or is skipped (second).
    /// </summary>
    [Fact]
    public void EachNeedsMoreTime_ReloadsOnce_AndAnnouncesOnce()
    {
        var rig = Create();
        var first = AddSession(rig, "Read 1 paper", startHour: 9);
        var second = AddSession(rig, "Lab app", startHour: 11);
        var reloads = 0;
        var announced = 0;
        rig.Calendar.Days.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset)
            {
                reloads++;
            }
        };
        rig.Calendar.DataChanged += () => announced++;

        RecordNeedsMoreTime(rig, first);

        Assert.Equal(1, reloads);
        Assert.Equal(1, announced);
        Assert.Single(rig.Calendar.Daily.ScheduledRows, row => row.SessionLabel == Label);

        RecordNeedsMoreTime(rig, second);

        Assert.Equal(2, reloads);
        Assert.Equal(2, announced);
        // The second was skipped because the first is open, not for any other reason.
        AssertNeutralToast(rig, "A plan draft is open, so the remaining 40 min stays in your Inbox.");
    }

    /// <summary>
    /// The outcome commits in its own transaction before the re-slot runs, so a re-slot
    /// that fails to save takes nothing back: the view still rebuilds to show the outcome,
    /// the task stays in the Inbox, and the storage error's own text never reaches the user.
    /// </summary>
    [Fact]
    public void AReslotThatFailsToSave_StillShowsTheRecordedOutcome_AndNeverShowsTheStorageError()
    {
        var rig = Create();
        var session = AddSession(rig);
        var announced = 0;
        rig.Calendar.DataChanged += () => announced++;
        rig.PlanningMutations.FailNextWith = new SqliteException("database is locked", 5);

        var exception = Record.Exception(() => RecordNeedsMoreTime(rig, session));

        Assert.Null(exception);
        Assert.Equal(BlockOutcome.NeedsMoreTime, rig.Blocks.GetById(session.Id)?.Outcome);
        Assert.Equal("Needs more time", Assert.Single(rig.Calendar.Daily.CompletedRows).StatusText);
        Assert.Single(rig.Calendar.Daily.UnscheduledRows, row => row.TaskId == session.TaskId);
        Assert.Empty(rig.Proposals.GetAll());
        Assert.Equal(1, announced);
        // The guard's own sentence for a storage failure, never the exception's text.
        Assert.Equal(
            "That didn't save, and what's on screen may be out of date. "
                + "Settings → About shows your data folder; the log is in its logs subfolder.",
            rig.Notices.Message);
        Assert.DoesNotContain("database is locked", rig.Notices.Message, StringComparison.OrdinalIgnoreCase);
    }
}
