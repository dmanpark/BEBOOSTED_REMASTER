using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// H3e. An editor's Save with nothing changed writes nothing: the editor closes as after any Save,
/// nothing is announced or recorded, and the change recorded just before still undoes (a move,
/// a deadline move, Needs more time). A re-slot proposal put back on its own place writes nothing,
/// so Needs more time still undoes and its draft goes (R-M1). Today's Change time saved as it was
/// still puts focus back on the row (R-N1). The clock moves between steps, as the app's does.
/// Today is Tuesday 11 August 2026; en-US.
/// </summary>
public sealed class SaveThatChangesNothingTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);
    private static readonly DateOnly Friday = Tuesday.AddDays(3);

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    /// <summary>A clock the test moves by hand, within today.</summary>
    private sealed class HandClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(Tuesday.ToDateTime(At(14, 10)));

        public DateOnly Today => Tuesday;
    }

    /// <summary>The shell over in-memory stores, in en-US; disposing restores the culture.</summary>
    private sealed class Rig : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public Rig()
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Blocks.Tasks = Tasks;
            Exceptions = new InMemoryOccurrenceExceptionRepository(Blocks);
            Notes = new InMemorySessionNoteRepository(Blocks);
            Shell = TestShell.Create(
                tasks: Tasks, blocks: Blocks, projects: Projects, completions: Completions,
                outcomeLedger: Outcomes, notes: Notes, clock: Clock, exceptions: Exceptions);
            Calendar.ViewKind = CalendarViewKind.Week;
            Calendar.VisibleDate = Tuesday;
            Calendar.DataChanged += () => Announced++;
        }

        public HandClock Clock { get; } = new();

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryProjectRepository Projects { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public InMemorySessionOutcomeLedger Outcomes { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public InMemorySessionNoteRepository Notes { get; }

        public ShellViewModel Shell { get; }

        public CalendarViewModel Calendar => Shell.Calendar;

        /// <summary>How many times the Calendar has told the other surfaces that data changed.</summary>
        public int Announced { get; set; }

        /// <summary>The ledger's entries, newest first.</summary>
        public List<IUndoEntry> Entries => [.. Calendar.Ledger.Entries.Select(recorded => recorded.Entry)];

        /// <summary>A minute passes, as it does between two gestures in the app.</summary>
        public void Later() => Clock.Now = Clock.Now.AddMinutes(1);

        public TaskItem AddTask(string title, DateOnly? deadline = null)
        {
            var task = TaskItem.Create(
                title, Clock.Now, estimatedDuration: TimeSpan.FromMinutes(60), deadline: deadline);
            Tasks.Add(task);
            return task;
        }

        public CalendarBlock AddSession(TaskItem task, DateOnly date, TimeOnly start, TimeOnly end)
        {
            var session = CalendarBlock.CreateTaskSession(task.Id, date, start, end, Clock.Now);
            Blocks.Add(session);
            return session;
        }

        public void Show(CalendarViewKind kind)
        {
            Calendar.ViewKind = kind;
            Calendar.Reload();
        }

        /// <summary>The Week's block for this session.</summary>
        public CalendarBlockViewModel Block(CalendarBlock session)
            => Calendar.Days.SelectMany(day => day.Blocks).Single(block => block.Id == session.Id && !block.IsProposal);

        /// <summary>The Week's one plan-draft block.</summary>
        public CalendarBlockViewModel Proposal()
            => Calendar.Days.SelectMany(day => day.Blocks).Single(block => block.IsProposal);

        /// <summary>Today's row for this session.</summary>
        public DailyRowViewModel Row(CalendarBlock session)
            => Calendar.Daily.ScheduledRows.Concat(Calendar.Daily.CompletedRows)
                .Single(row => row.BlockId == session.Id);

        public CalendarBlock Stored(CalendarBlock session)
            => Blocks.GetById(session.Id) ?? throw new InvalidOperationException("The session is gone.");

        public TaskItem Stored(TaskItem task)
            => Tasks.GetById(task.Id) ?? throw new InvalidOperationException("The task is gone.");

        public WholeTaskEditorViewModel OpenTask(TaskItem task)
        {
            Calendar.OpenTaskEditorForTask(task.Id);
            return Assert.IsType<WholeTaskEditorViewModel>(Calendar.ActiveTaskEditor);
        }

        public SessionEditorViewModel OpenSession(CalendarBlock session, DateOnly occurrence)
        {
            Calendar.OpenTaskEditorForBlock(session.Id, occurrence);
            return Assert.IsType<SessionEditorViewModel>(Calendar.ActiveTaskEditor);
        }

        /// <summary>Needs more time with 40 minutes left, on Today's row, which makes a re-slot draft.</summary>
        public void NeedsMoreTime(CalendarBlock session)
        {
            Show(CalendarViewKind.Today);
            var row = Row(session);
            row.RemainingMinutes = 40;
            row.RecordNeedsMoreTimeCommand.Execute(null);
            Assert.True(Calendar.HasDraft, "no re-slot draft was made");
        }

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    // ---- The session editor ----

    [Fact]
    public void TheSessionEditorSavedUnchanged_WritesNothing_AndTheMoveBeforeItStillUndoes()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        rig.Block(essay).MoveTo(Thursday, At(16));
        var stamped = rig.Stored(essay).ModifiedAt;
        rig.Later();
        var editor = rig.OpenSession(essay, Thursday);
        rig.Announced = 0;

        editor.SaveCommand.Execute(null);

        Assert.Null(rig.Calendar.ActiveTaskEditor);
        Assert.Equal(stamped, rig.Stored(essay).ModifiedAt);
        Assert.Equal(0, rig.Announced);
        Assert.IsType<MoveUndoEntry>(Assert.Single(rig.Entries));

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal((Tuesday, At(9), At(10)), (rig.Stored(essay).Date, rig.Stored(essay).StartTime, rig.Stored(essay).EndTime));
        Assert.Empty(rig.Entries);
        Assert.Null(rig.Shell.Failures.Message);
    }

    // ---- The whole-task editor ----

    [Fact]
    public void TheWholeTaskEditorSavedUnchanged_AfterADeadlineMove_WritesNothing_AndTheMoveStillUndoes()
    {
        using var rig = new Rig();
        var essay = rig.AddTask("Essay", deadline: Friday);
        Assert.True(rig.Calendar.MoveDeadline(essay.Id, Friday, Friday.AddDays(7)));
        var stamped = rig.Stored(essay).ModifiedAt;
        rig.Later();
        var editor = rig.OpenTask(essay);
        rig.Announced = 0;

        editor.SaveCommand.Execute(null);

        Assert.Null(rig.Calendar.ActiveTaskEditor);
        Assert.Equal(stamped, rig.Stored(essay).ModifiedAt);
        Assert.Equal(0, rig.Announced);
        Assert.IsType<DeadlineMoveUndoEntry>(Assert.Single(rig.Entries));

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal(Friday, rig.Stored(essay).Deadline);
        Assert.Empty(rig.Entries);
        Assert.Null(rig.Shell.Failures.Message);
    }

    [Fact]
    public void TheWholeTaskEditorSavedUnchanged_AfterNeedsMoreTime_WritesNothing_AndNeedsMoreTimeStillUndoes()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Essay");
        var essay = rig.AddSession(task, Tuesday, At(9), At(10));
        rig.NeedsMoreTime(essay);
        var stamped = rig.Stored(task).ModifiedAt;
        rig.Later();
        var editor = rig.OpenTask(task);
        rig.Announced = 0;

        editor.SaveCommand.Execute(null);

        Assert.Null(rig.Calendar.ActiveTaskEditor);
        Assert.Equal(stamped, rig.Stored(task).ModifiedAt);
        Assert.Equal(0, rig.Announced);
        Assert.IsType<OutcomeUndoEntry>(Assert.Single(rig.Entries));

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal(BlockOutcome.None, rig.Stored(essay).Outcome);
        Assert.Equal(TimeSpan.FromMinutes(60), rig.Stored(task).EstimatedDuration);
        Assert.False(rig.Calendar.HasDraft, "the re-slot draft is still on the card");
        Assert.Empty(rig.Entries);
        Assert.Null(rig.Shell.Failures.Message);
    }

    // ---- R-M1: a re-slot proposal put back on its own place ----

    [Theory]
    [InlineData("dropped on its own place")]
    [InlineData("resized to its own end")]
    public void AReslotProposalPutBackOnItsOwnPlace_WritesNothing_AndNeedsMoreTimeStillUndoes(string how)
    {
        using var rig = new Rig();
        var task = rig.AddTask("Essay");
        var essay = rig.AddSession(task, Tuesday, At(9), At(10));
        rig.NeedsMoreTime(essay);
        rig.Show(CalendarViewKind.Week);
        var proposal = rig.Proposal();
        rig.Later();

        if (how == "dropped on its own place")
        {
            proposal.MoveTo(proposal.Date, proposal.StartTime);
        }
        else
        {
            proposal.ResizeTo(proposal.EndTime);
        }

        Assert.True(rig.Calendar.HasDraft, "the re-slot draft is gone");

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Null(rig.Shell.Failures.Message);
        Assert.Equal(BlockOutcome.None, rig.Stored(essay).Outcome);
        Assert.Equal(TimeSpan.FromMinutes(60), rig.Stored(task).EstimatedDuration);
        Assert.False(rig.Calendar.HasDraft, "the re-slot draft is still on the card");
        Assert.Empty(rig.Entries);
    }

    // ---- R-N1: Today's Change time saved as it was ----

    [Fact]
    public void TodaysChangeTimeSavedUnchanged_WritesNothing_AndStillAsksForFocusOnTheRow()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Read chapter");
        rig.Show(CalendarViewKind.Today);
        var schedule = Assert.IsType<ScheduleFlyoutViewModel>(
            rig.Calendar.Daily.UnscheduledRows.Single(row => row.TaskId == task.Id).ScheduleEditor);
        schedule.Start = new TimeSpan(16, 0, 0);
        Assert.True(schedule.Confirm());
        var session = Assert.Single(rig.Blocks.GetForTask(task.Id));
        var stamped = session.ModifiedAt;
        rig.Later();
        TaskId? focused = null;
        rig.Calendar.Daily.RowFocusRequested += id => focused = id;

        Assert.True(Assert.IsType<ScheduleFlyoutViewModel>(rig.Row(session).ScheduleEditor).Confirm());

        Assert.Equal(stamped, rig.Stored(session).ModifiedAt);
        Assert.Equal(task.Id, focused);
    }
}
