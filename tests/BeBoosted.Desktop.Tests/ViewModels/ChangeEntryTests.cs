using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// H3c: every change the owner's ruling 6 makes undoable is recorded on the Calendar's ledger,
/// at its real mutation site, on every surface that makes it, in the owner's words (2026-11-14),
/// with the title frozen at the change. Also what is not an entry, a stale entry of a new kind,
/// and the key steps that make one entry. Today is Tuesday 11 August 2026 (the week runs Monday
/// 10 to Sunday 16 August); en-US.
/// </summary>
public sealed class ChangeEntryTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Monday = Tuesday.AddDays(-1);     // Mon Aug 10
    private static readonly DateOnly Wednesday = Tuesday.AddDays(1);   // Wed Aug 12
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);    // Thu Aug 13
    private static readonly DateOnly Friday = Tuesday.AddDays(3);      // Fri Aug 14

    private const string Stale = "has changed since, so this can't be undone.";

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

        /// <summary>The ledger's entries, newest first.</summary>
        public List<IUndoEntry> Entries => [.. Calendar.Ledger.Entries.Select(recorded => recorded.Entry)];

        public IUndoEntry Newest => Calendar.Ledger.Newest ?? throw new InvalidOperationException("The ledger is empty.");

        public TaskItem AddTask(string title, int minutes = 60)
        {
            var task = TaskItem.Create(title, Clock.Now, estimatedDuration: TimeSpan.FromMinutes(minutes));
            Tasks.Add(task);
            return task;
        }

        public CalendarBlock AddSession(
            TaskItem task, DateOnly date, TimeOnly start, TimeOnly end, RecurrenceRule? recurrence = null)
        {
            var session = CalendarBlock.CreateTaskSession(task.Id, date, start, end, Clock.Now, recurrence);
            Blocks.Add(session);
            return session;
        }

        /// <summary>A weekly series on Tuesdays and Thursdays, from the Monday before.</summary>
        public CalendarBlock AddSeries(TaskItem task, TimeOnly start, TimeOnly end)
            => AddSession(task, Monday.AddDays(-7), start, end, RecurrenceRule.Weekly(1, DayOfWeek.Tuesday, DayOfWeek.Thursday));

        public void Show(CalendarViewKind kind)
        {
            Calendar.ViewKind = kind;
            Calendar.Reload();
        }

        /// <summary>The Week's block for this session's occurrence (its original date).</summary>
        public CalendarBlockViewModel Block(CalendarBlock session, DateOnly original)
            => Calendar.Days.SelectMany(day => day.Blocks)
                .Single(block => block.Id == session.Id && block.OriginalDate == original);

        /// <summary>Today's row for this session.</summary>
        public DailyRowViewModel Row(CalendarBlock session)
            => Calendar.Daily.ScheduledRows.Concat(Calendar.Daily.CompletedRows)
                .Single(row => row.BlockId == session.Id);

        public DailyRowViewModel TaskRow(TaskItem task)
            => Calendar.Daily.UnscheduledRows.Single(row => row.TaskId == task.Id && row.BlockId is null);

        public CalendarBlock Stored(CalendarBlock session)
            => Blocks.GetById(session.Id) ?? throw new InvalidOperationException("The session is gone.");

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

        /// <summary>Asserts the newest entry and the toast both read <paramref name="text"/>, and returns the entry.</summary>
        public T AssertNewest<T>(string text) where T : IUndoEntry
        {
            var entry = Assert.IsType<T>(Newest);
            Assert.Equal(text, entry.Description);
            Assert.True(Calendar.IsUndoToastVisible, "the toast is not showing");
            Assert.True(Calendar.IsUndoAvailable, "the toast offers no Undo");
            Assert.Equal(text, Calendar.UndoToastText);
            Assert.Null(Shell.Failures.Message);
            return entry;
        }

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    // ---- Outcomes: Week, Today, the Desk, Projects ----

    [Fact]
    public void TickingAOneOffDone_OnTheWeek_RecordsMarkedDone_AndItsUndoClearsTheOutcomeAndTheNote()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        var block = rig.Block(essay, Tuesday);
        block.HandoffDraft = "stopped at the conclusion";

        block.ToggleSessionDoneCommand.Execute(null);

        var entry = rig.AssertNewest<OutcomeUndoEntry>("Marked “Essay” done");
        Assert.Equal(essay.Id, entry.Recorded.BlockId);
        Assert.Equal(BlockOutcome.Done, rig.Stored(essay).Outcome);

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal(BlockOutcome.None, rig.Stored(essay).Outcome);
        Assert.Null(rig.Notes.Get(essay.Id, Tuesday));
        Assert.Empty(rig.Entries);
        Assert.Null(rig.Shell.Failures.Message);
    }

    [Fact]
    public void TickingAnOccurrenceDone_OnTheWeek_RecordsMarkedDone_AndItsUndoReopensIt()
    {
        using var rig = new Rig();
        var gym = rig.AddSeries(rig.AddTask("Gym"), At(16), At(17));
        rig.Show(CalendarViewKind.Week);

        rig.Block(gym, Thursday).ToggleOccurrenceDoneCommand.Execute(null);

        var entry = rig.AssertNewest<OutcomeUndoEntry>("Marked “Gym” done");
        Assert.Equal((gym.Id, Thursday), (entry.Recorded.BlockId, entry.Recorded.OccurrenceDate));
        Assert.NotNull(rig.Completions.Get(gym.Id, Thursday));

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Null(rig.Completions.Get(gym.Id, Thursday));
        Assert.Empty(rig.Entries);
    }

    [Fact]
    public void NeedsMoreTime_OnTodaysRow_RecordsTheTimeLeft_AndKeepsTheReslotDraft()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Essay");
        var essay = rig.AddSession(task, Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Today);
        var row = rig.Row(essay);
        row.RemainingMinutes = 40;

        row.RecordNeedsMoreTimeCommand.Execute(null);

        var entry = rig.AssertNewest<OutcomeUndoEntry>("Marked “Essay” needs more time · 40 min left");
        Assert.True(rig.Calendar.HasDraft, "no re-slot draft was made");
        Assert.NotNull(entry.RemainderDraft);

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal(BlockOutcome.None, rig.Stored(essay).Outcome);
        Assert.Equal(TimeSpan.FromMinutes(60), rig.Tasks.GetById(task.Id)?.EstimatedDuration);
        Assert.False(rig.Calendar.HasDraft, "the re-slot draft is still on the card");
        Assert.Empty(rig.Entries);
        Assert.Null(rig.Shell.Failures.Message);
    }

    [Fact]
    public void DidntHappen_OnTheWeek_RecordsDidntHappen()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);

        rig.Block(essay, Tuesday).RecordDidntHappenCommand.Execute(null);

        rig.AssertNewest<OutcomeUndoEntry>("Marked “Essay” didn't happen");
    }

    [Fact]
    public void TickingDone_OnTodaysRow_RecordsMarkedDone()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Today);

        rig.Row(essay).ToggleDoneCommand.Execute(null);

        rig.AssertNewest<OutcomeUndoEntry>("Marked “Essay” done");
    }

    [Fact]
    public void TheDesksOutcomes_AreRecorded()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        var lab = rig.AddSession(rig.AddTask("Lab report"), Tuesday, At(11), At(12));
        var quiz = rig.AddSession(rig.AddTask("Quiz"), Tuesday, At(12), At(13));

        rig.Shell.OpenDesk(essay.Id, Tuesday);
        Assert.IsType<DeskViewModel>(rig.Shell.ActiveDesk).ToggleDoneCommand.Execute(null);
        Assert.Equal("Marked “Essay” done", rig.Newest.Description);
        rig.Shell.CloseDesk();

        rig.Shell.OpenDesk(lab.Id, Tuesday);
        Assert.IsType<DeskViewModel>(rig.Shell.ActiveDesk).RecordNeedsMoreTimeCommand.Execute(25);
        Assert.Equal("Marked “Lab report” needs more time · 25 min left", rig.Newest.Description);
        rig.Shell.CloseDesk();

        rig.Shell.OpenDesk(quiz.Id, Tuesday);
        Assert.IsType<DeskViewModel>(rig.Shell.ActiveDesk).RecordDidntHappenCommand.Execute(null);
        Assert.Equal("Marked “Quiz” didn't happen", rig.Newest.Description);
        Assert.Equal(3, rig.Entries.Count);
        Assert.Null(rig.Shell.Failures.Message);
    }

    [Fact]
    public void TickingAnOccurrenceDone_InAProject_IsRecordedOnTheCalendarsLedger()
    {
        using var rig = new Rig();
        rig.Shell.Projects.NewProjectName = "Schoolwork";
        Assert.True(rig.Shell.Projects.TryCreateProject());
        var detail = Assert.IsType<ProjectDetailViewModel>(rig.Shell.Projects.Detail);
        var task = TaskItem.Create("Stats HW", rig.Clock.Now, projectId: detail.Project.Id);
        rig.Tasks.Add(task);
        var series = rig.AddSession(task, Tuesday, At(16), At(17), RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        detail.Refresh();

        Assert.Single(detail.Tasks, row => row.TaskId == task.Id).ToggleDoneCommand.Execute(null);

        var entry = rig.AssertNewest<OutcomeUndoEntry>("Marked “Stats HW” done");
        Assert.Equal((series.Id, Tuesday), (entry.Recorded.BlockId, entry.Recorded.OccurrenceDate));

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Null(rig.Completions.Get(series.Id, Tuesday));
        Assert.Empty(rig.Entries);
    }

    // ---- Scheduled: the Inbox drop, Keep the overlap, Today's Schedule flyout ----

    [Fact]
    public void AnInboxDrop_RecordsScheduled_AndKeepsTheCreatedSessionsId()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Read chapter");
        rig.Show(CalendarViewKind.Week);

        rig.Calendar.ScheduleTask(task.Id, Monday, At(9));

        var created = Assert.Single(rig.Blocks.GetForTask(task.Id));
        var entry = rig.AssertNewest<ScheduleUndoEntry>("Scheduled “Read chapter” · Mon 9:00 AM");
        Assert.Equal(created.Id, entry.Scheduled.Session.Id);

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Empty(rig.Blocks.GetForTask(task.Id));
        Assert.Empty(rig.Entries);
    }

    [Fact]
    public void KeepTheOverlap_OnAnInboxDrop_RecordsScheduled()
    {
        using var rig = new Rig();
        rig.AddSession(rig.AddTask("Lab app"), Wednesday, At(16), At(17));
        var task = rig.AddTask("Read chapter");
        rig.Show(CalendarViewKind.Week);
        var drop = Assert.IsType<DropResolutionViewModel>(rig.Calendar.ResolveDrop(task.Id, Wednesday, At(15, 30)));

        rig.Calendar.KeepOverlapOnDrop(drop);

        var entry = rig.AssertNewest<ScheduleUndoEntry>("Scheduled “Read chapter” · Wed 3:30 PM");
        Assert.Equal(Assert.Single(rig.Blocks.GetForTask(task.Id)).Id, entry.Scheduled.Session.Id);
    }

    [Fact]
    public void TodaysScheduleFlyout_RecordsScheduled_AndKeepsTheCreatedSessionsId()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Read chapter");
        rig.Show(CalendarViewKind.Today);
        var editor = Assert.IsType<ScheduleFlyoutViewModel>(rig.TaskRow(task).ScheduleEditor);
        editor.Date = new DateTimeOffset(Thursday.ToDateTime(TimeOnly.MinValue));
        editor.Start = new TimeSpan(16, 0, 0);

        Assert.True(editor.Confirm());

        var created = Assert.Single(rig.Blocks.GetForTask(task.Id));
        var entry = rig.AssertNewest<ScheduleUndoEntry>("Scheduled “Read chapter” · Thu 4:00 PM");
        Assert.Equal(created.Id, entry.Scheduled.Session.Id);
    }

    // ---- Move and resize: the Week, Today's Change time ----

    [Fact]
    public void AWeekMove_RecordsMovedWithTheWeekday_AndItsUndoPutsTheSessionBack()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);

        rig.Block(essay, Tuesday).MoveTo(Thursday, At(16));

        rig.AssertNewest<MoveUndoEntry>("Moved “Essay” to Thu 4:00 PM");

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal((Tuesday, At(9), At(10)), (rig.Stored(essay).Date, rig.Stored(essay).StartTime, rig.Stored(essay).EndTime));
        Assert.Equal(At(9), rig.Block(essay, Tuesday).StartTime);
        Assert.Empty(rig.Entries);
    }

    [Fact]
    public void ASeriesMovedOnTheWeek_NamesTheWeekdayOfTheOccurrenceMoved()
    {
        using var rig = new Rig();
        var gym = rig.AddSeries(rig.AddTask("Gym"), At(16), At(17));
        rig.Show(CalendarViewKind.Week);

        rig.Block(gym, Thursday).MoveTo(Thursday, At(18));

        rig.AssertNewest<MoveUndoEntry>("Moved “Gym” to Thu 6:00 PM");
    }

    [Fact]
    public void AWeekResize_RecordsTheNewLength()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);

        rig.Block(essay, Tuesday).ResizeTo(At(10, 30));

        rig.AssertNewest<MoveUndoEntry>("Resized “Essay” to 1 h 30");

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal(At(10), rig.Stored(essay).EndTime);
    }

    [Fact]
    public void ADropBackOnItsOwnPlace_RecordsNothing()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);

        rig.Block(essay, Tuesday).MoveTo(Tuesday, At(9));

        Assert.Empty(rig.Entries);
    }

    [Fact]
    public void TodaysChangeTime_OnASession_RecordsMoved()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(15), At(16));
        rig.Show(CalendarViewKind.Today);
        var editor = Assert.IsType<ScheduleFlyoutViewModel>(rig.Row(essay).ScheduleEditor);
        editor.Date = new DateTimeOffset(Wednesday.ToDateTime(TimeOnly.MinValue));
        editor.Start = new TimeSpan(7, 0, 0);

        Assert.True(editor.Confirm());

        rig.AssertNewest<MoveUndoEntry>("Moved “Essay” to Wed 7:00 AM");

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal((Tuesday, At(15)), (rig.Stored(essay).Date, rig.Stored(essay).StartTime));
    }

    [Fact]
    public void TodaysChangeTime_OfOnlyTheLength_RecordsResized()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(15), At(16));
        rig.Show(CalendarViewKind.Today);
        var editor = Assert.IsType<ScheduleFlyoutViewModel>(rig.Row(essay).ScheduleEditor);
        editor.DurationMinutes = 40;

        Assert.True(editor.Confirm());

        rig.AssertNewest<MoveUndoEntry>("Resized “Essay” to 40 min");
    }

    // ---- Unschedule, the editors' removals, Delete task ----

    [Fact]
    public void UnschedulingOnTheWeek_RecordsTheTimeItHad_AndItsUndoPutsItBack()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Thursday, At(16), At(17));
        rig.Show(CalendarViewKind.Week);

        rig.Block(essay, Thursday).UnscheduleCommand.Execute(null);

        var entry = rig.AssertNewest<RemovalUndoEntry>("Unscheduled “Essay” · Thu 4:00 PM");
        Assert.Equal(essay.Id, Assert.Single(entry.Removed.Sessions).Session.Id);
        Assert.Null(rig.Blocks.GetById(essay.Id));

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal((Thursday, At(16)), (rig.Stored(essay).Date, rig.Stored(essay).StartTime));
        Assert.Equal(At(16), rig.Block(essay, Thursday).StartTime);
        Assert.Empty(rig.Entries);
    }

    [Fact]
    public void UnschedulingOnToday_RecordsUnscheduled()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(16), At(17));
        rig.Show(CalendarViewKind.Today);

        rig.Row(essay).UnscheduleCommand.Execute(null);

        rig.AssertNewest<RemovalUndoEntry>("Unscheduled “Essay” · Tue 4:00 PM");
    }

    [Fact]
    public void RemovingASessionRow_InTheWholeTaskEditor_RecordsRemovedASession()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Essay");
        var essay = rig.AddSession(task, Thursday, At(16), At(17));
        rig.AddSession(task, Friday, At(9), At(10));
        var editor = rig.OpenTask(task);

        editor.RequestRemoveRow(Assert.Single(editor.Sessions, row => row.Data.Id == essay.Id));
        editor.ConfirmPromptCommand.Execute(null);

        rig.AssertNewest<RemovalUndoEntry>("Removed a session of “Essay” · Thu 4:00 PM");
        Assert.Same(editor, rig.Calendar.ActiveTaskEditor);
    }

    [Fact]
    public void RemovingTheRepeatingRow_InTheWholeTaskEditor_RecordsRemovedTheRepeatingSchedule()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Gym");
        var gym = rig.AddSeries(task, At(16), At(17));
        rig.AddSession(task, Friday, At(9), At(10));
        var editor = rig.OpenTask(task);

        editor.RequestRemoveRow(Assert.Single(editor.Sessions, row => row.Data.Id == gym.Id));
        editor.ConfirmPromptCommand.Execute(null);

        rig.AssertNewest<RemovalUndoEntry>("Removed the repeating schedule of “Gym”");
    }

    [Fact]
    public void RemovingTheSchedule_InTheSessionEditor_RecordsRemovedTheRepeatingSchedule_AndItsUndoRestoresIt()
    {
        using var rig = new Rig();
        var gym = rig.AddSeries(rig.AddTask("Gym"), At(16), At(17));
        rig.Exceptions.Upsert(OccurrenceException.Skip(gym, Thursday));
        var editor = rig.OpenSession(gym, Tuesday);

        editor.RequestRemoveCommand.Execute(null);
        editor.ConfirmPromptCommand.Execute(null);

        rig.AssertNewest<RemovalUndoEntry>("Removed the repeating schedule of “Gym”");
        Assert.Null(rig.Blocks.GetById(gym.Id));

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.NotNull(rig.Blocks.GetById(gym.Id));
        Assert.Equal(OccurrenceExceptionKind.Skip, rig.Exceptions.Get(gym.Id, Thursday)?.Kind);
        Assert.Empty(rig.Entries);
    }

    [Fact]
    public void RemovingThisSession_InTheSessionEditor_RecordsRemovedASession()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Thursday, At(16), At(17));
        var editor = rig.OpenSession(essay, Thursday);

        editor.RequestRemoveCommand.Execute(null);
        editor.ConfirmPromptCommand.Execute(null);

        rig.AssertNewest<RemovalUndoEntry>("Removed a session of “Essay” · Thu 4:00 PM");
    }

    [Fact]
    public void UnschedulingAll_InTheWholeTaskEditor_CountsASeriesAsOneSession()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Essay");
        rig.AddSession(task, Thursday, At(16), At(17));
        rig.AddSeries(task, At(7), At(8));
        var editor = rig.OpenTask(task);

        editor.RequestUnscheduleAllCommand.Execute(null);
        editor.ConfirmPromptCommand.Execute(null);

        rig.AssertNewest<RemovalUndoEntry>("Unscheduled all 2 sessions of “Essay”");
        Assert.Empty(rig.Blocks.GetForTask(task.Id));

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal(2, rig.Blocks.GetForTask(task.Id).Count);
    }

    [Theory]
    [InlineData(2, "Deleted “Essay” and 2 sessions")]
    [InlineData(1, "Deleted “Essay” and 1 session")]
    [InlineData(0, "Deleted “Essay”")]
    public void DeletingATask_InTheWholeTaskEditor_RecordsDeletedWithItsSessions(int sessions, string text)
    {
        using var rig = new Rig();
        var task = rig.AddTask("Essay");
        if (sessions >= 1)
        {
            rig.AddSeries(task, At(7), At(8)); // a repeating schedule counts as one session
        }

        if (sessions == 2)
        {
            rig.AddSession(task, Thursday, At(16), At(17));
        }

        var editor = rig.OpenTask(task);

        editor.RequestDeleteCommand.Execute(null);
        editor.ConfirmPromptCommand.Execute(null);

        rig.AssertNewest<DeleteTaskUndoEntry>(text);
        Assert.Null(rig.Tasks.GetById(task.Id));
        Assert.Null(rig.Calendar.ActiveTaskEditor);

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal("Essay", rig.Tasks.GetById(task.Id)?.Title);
        Assert.Equal(sessions, rig.Blocks.GetForTask(task.Id).Count);
        Assert.Empty(rig.Entries);
    }

    // ---- One occurrence: skip, restore and move ----

    [Fact]
    public void SkippingInTheSessionEditor_RecordsSkippedOnItsDay_AndItsUndoPutsItBack()
    {
        using var rig = new Rig();
        var gym = rig.AddSeries(rig.AddTask("Gym"), At(16), At(17));
        var editor = rig.OpenSession(gym, Thursday);

        editor.SkipOccurrenceCommand.Execute(null);

        var entry = rig.AssertNewest<OccurrenceUndoEntry>("Skipped “Gym” on Thu, Aug 13");
        Assert.Equal((gym.Id, Thursday), (entry.Change.BlockId, entry.Change.OccurrenceDate));
        Assert.Equal(OccurrenceExceptionKind.Skip, rig.Exceptions.Get(gym.Id, Thursday)?.Kind);

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Null(rig.Exceptions.Get(gym.Id, Thursday));
        Assert.Empty(rig.Entries);
    }

    [Fact]
    public void RestoringInTheSessionEditor_RecordsRestored()
    {
        using var rig = new Rig();
        var gym = rig.AddSeries(rig.AddTask("Gym"), At(16), At(17));
        rig.Exceptions.Upsert(OccurrenceException.Skip(gym, Thursday));
        var editor = rig.OpenSession(gym, Thursday);

        editor.RestoreOccurrenceCommand.Execute(null);

        rig.AssertNewest<OccurrenceUndoEntry>("Restored “Gym” on Thu, Aug 13");

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal(OccurrenceExceptionKind.Skip, rig.Exceptions.Get(gym.Id, Thursday)?.Kind);
    }

    [Fact]
    public void RestoringOnToday_RecordsRestored()
    {
        using var rig = new Rig();
        var gym = rig.AddSeries(rig.AddTask("Gym"), At(16), At(17));
        rig.Exceptions.Upsert(OccurrenceException.Move(gym, Tuesday, Tuesday, At(18), At(19)));
        rig.Show(CalendarViewKind.Today);

        rig.Row(gym).RestoreOccurrenceCommand.Execute(null);

        rig.AssertNewest<OccurrenceUndoEntry>("Restored “Gym” on Tue, Aug 11");
        Assert.Null(rig.Exceptions.Get(gym.Id, Tuesday));
    }

    [Fact]
    public void TodaysChangeTime_OnARepeatingRow_RecordsMovedOnTo()
    {
        using var rig = new Rig();
        var gym = rig.AddSeries(rig.AddTask("Gym"), At(16), At(17));
        rig.Show(CalendarViewKind.Today);
        var editor = Assert.IsType<ScheduleFlyoutViewModel>(rig.Row(gym).ScheduleEditor);
        editor.Date = new DateTimeOffset(Wednesday.ToDateTime(TimeOnly.MinValue));
        editor.Start = new TimeSpan(7, 0, 0);

        Assert.True(editor.Confirm());

        rig.AssertNewest<OccurrenceUndoEntry>("Moved “Gym” on Tue, Aug 11 to Wed 7:00 AM");

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Null(rig.Exceptions.Get(gym.Id, Tuesday));
    }

    [Fact]
    public void DraggingAMovedOccurrence_OnTheWeek_RecordsMovedOnTo()
    {
        using var rig = new Rig();
        var gym = rig.AddSeries(rig.AddTask("Gym"), At(16), At(17));
        rig.Exceptions.Upsert(OccurrenceException.Move(gym, Thursday, Thursday, At(18), At(19)));
        rig.Show(CalendarViewKind.Week);

        rig.Block(gym, Thursday).MoveTo(Friday, At(9));

        rig.AssertNewest<OccurrenceUndoEntry>("Moved “Gym” on Thu, Aug 13 to Fri 9:00 AM");

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        var restored = rig.Exceptions.Get(gym.Id, Thursday);
        Assert.Equal((Thursday, At(18)), (restored?.MovedDate, restored?.MovedStart));
    }

    [Fact]
    public void ResizingAMovedOccurrence_OnTheWeek_RecordsResized()
    {
        using var rig = new Rig();
        var gym = rig.AddSeries(rig.AddTask("Gym"), At(16), At(17));
        rig.Exceptions.Upsert(OccurrenceException.Move(gym, Thursday, Thursday, At(18), At(19)));
        rig.Show(CalendarViewKind.Week);

        rig.Block(gym, Thursday).ResizeTo(At(19, 45));

        rig.AssertNewest<OccurrenceUndoEntry>("Resized “Gym” to 1 h 45");
    }

    // ---- Ruling 4: a row's words are frozen at the change ----

    [Fact]
    public void AnEntrysWords_KeepTheTitleAsItWasAtTheChange()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Essay");
        var essay = rig.AddSession(task, Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        rig.Block(essay, Tuesday).MoveTo(Thursday, At(16));

        var renamed = rig.OpenTask(task);
        renamed.Title = "Final essay";
        renamed.SaveCommand.Execute(null);

        Assert.Equal("Moved “Essay” to Thu 4:00 PM", Assert.Single(rig.Entries).Description);
    }

    // ---- A stale entry of a new kind ----

    [Fact]
    public void ADoneTakenBackSince_IsRemovedWithItsSentence_AndThatPressLeavesTheEntryBeforeIt()
    {
        using var rig = new Rig();
        var reading = rig.AddTask("Read chapter");
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        rig.Calendar.ScheduleTask(reading.Id, Thursday, At(9));
        var scheduled = rig.Newest;
        rig.Block(essay, Tuesday).ToggleSessionDoneCommand.Execute(null);
        rig.Block(essay, Tuesday).ToggleSessionDoneCommand.Execute(null); // the Reopen: no entry

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal("“Essay” " + Stale, rig.Shell.Failures.Message);
        Assert.Same(scheduled, Assert.Single(rig.Entries));
        Assert.Single(rig.Blocks.GetForTask(reading.Id));
        Assert.Equal(BlockOutcome.None, rig.Stored(essay).Outcome);

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Empty(rig.Blocks.GetForTask(reading.Id));
        Assert.Empty(rig.Entries);
    }

    [Fact]
    public void AMoveChangedSinceInTheSessionEditor_IsRemovedWithItsSentence()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        rig.Block(essay, Tuesday).MoveTo(Thursday, At(16));
        var editor = rig.OpenSession(essay, Thursday);
        editor.Schedule.Start = new TimeSpan(17, 0, 0);
        editor.Schedule.End = new TimeSpan(18, 0, 0);
        editor.SaveCommand.Execute(null);

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal("“Essay” " + Stale, rig.Shell.Failures.Message);
        Assert.Empty(rig.Entries);
        Assert.Equal((Thursday, At(17)), (rig.Stored(essay).Date, rig.Stored(essay).StartTime));
    }

    // ---- Ruling 5: key steps in a row make one entry ----

    [Fact]
    public void ThreeNudges_MakeOneEntry_ThatShowsWhereItIsNow_AtTheLatestPress_AndUndoesToTheStart()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);

        for (var press = 0; press < 3; press++)
        {
            rig.Clock.Now = rig.Clock.Now.AddMinutes(1);
            rig.Calendar.NudgeBlock(rig.Block(essay, Tuesday), 15);
        }

        var recorded = Assert.Single(rig.Calendar.Ledger.Entries);
        Assert.Equal("Moved “Essay” to Tue 9:45 AM", recorded.Entry.Description);
        Assert.Equal(rig.Clock.Now, recorded.RecordedAt);
        Assert.Equal("Moved “Essay” to Tue 9:45 AM", rig.Calendar.UndoToastText);
        Assert.True(rig.Calendar.IsUndoAvailable);

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal((At(9), At(10)), (rig.Stored(essay).StartTime, rig.Stored(essay).EndTime));
        Assert.Empty(rig.Entries);
        Assert.Null(rig.Shell.Failures.Message);
    }

    [Fact]
    public void ResizeSteps_MakeOneEntry_AndANudgeAfterThemMakesAnother()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);

        rig.Calendar.ResizeBlockBy(rig.Block(essay, Tuesday), 15);
        rig.Calendar.ResizeBlockBy(rig.Block(essay, Tuesday), 15);
        rig.Calendar.NudgeBlock(rig.Block(essay, Tuesday), 15);

        Assert.Equal(
            ["Moved “Essay” to Tue 9:15 AM", "Resized “Essay” to 1 h 30"],
            rig.Entries.Select(entry => entry.Description));

        rig.Shell.UndoNewestEntryCommand.Execute(null);
        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal((At(9), At(10)), (rig.Stored(essay).StartTime, rig.Stored(essay).EndTime));
        Assert.Null(rig.Shell.Failures.Message);
    }

    [Fact]
    public void NudgesOfTwoSessions_MakeTwoEntries()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        var lab = rig.AddSession(rig.AddTask("Lab report"), Wednesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);

        rig.Calendar.NudgeBlock(rig.Block(essay, Tuesday), 15);
        rig.Calendar.NudgeBlock(rig.Block(lab, Wednesday), 15);
        rig.Calendar.NudgeBlock(rig.Block(essay, Tuesday), 15);

        Assert.Equal(
            ["Moved “Essay” to Tue 9:30 AM", "Moved “Lab report” to Wed 9:15 AM", "Moved “Essay” to Tue 9:15 AM"],
            rig.Entries.Select(entry => entry.Description));
    }

    [Fact]
    public void ADayStepAndATimeStep_AreOneRunOfNudges()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);

        rig.Calendar.NudgeBlockDays(rig.Block(essay, Tuesday), 1);
        rig.Calendar.NudgeBlock(rig.Block(essay, Wednesday), 15);

        Assert.Equal("Moved “Essay” to Wed 9:15 AM", Assert.Single(rig.Entries).Description);
    }

    /// <summary>
    /// Something that is not an entry (here, taking back a Done) changed the session between two
    /// presses: the second press starts a new entry, so undoing it never reverts that change.
    /// </summary>
    [Fact]
    public void ANudge_ThenTheSessionsReopening_ThenANudge_MakeTwoEntries_AndTheNewestUndoesOnlyItsOwnStep()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        rig.Block(essay, Tuesday).ToggleSessionDoneCommand.Execute(null);

        rig.Calendar.NudgeBlock(rig.Block(essay, Tuesday), 15);
        rig.Block(essay, Tuesday).ToggleSessionDoneCommand.Execute(null); // the Reopen: no entry
        rig.Calendar.NudgeBlock(rig.Block(essay, Tuesday), 15);

        Assert.Equal(
            ["Moved “Essay” to Tue 9:30 AM", "Moved “Essay” to Tue 9:15 AM", "Marked “Essay” done"],
            rig.Entries.Select(entry => entry.Description));

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal((At(9, 15), BlockOutcome.None), (rig.Stored(essay).StartTime, rig.Stored(essay).Outcome));
        Assert.Null(rig.Shell.Failures.Message);
    }

    [Fact]
    public void NudgesOfAMovedOccurrence_MakeOneEntry_AndItsUndoReturnsToWhereTheFirstPressFoundIt()
    {
        using var rig = new Rig();
        var gym = rig.AddSeries(rig.AddTask("Gym"), At(16), At(17));
        rig.Exceptions.Upsert(OccurrenceException.Move(gym, Thursday, Thursday, At(18), At(19)));
        rig.Show(CalendarViewKind.Week);

        for (var press = 0; press < 3; press++)
        {
            rig.Calendar.NudgeBlock(rig.Block(gym, Thursday), 15);
        }

        var entry = Assert.IsType<OccurrenceUndoEntry>(Assert.Single(rig.Entries));
        Assert.Equal("Moved “Gym” on Thu, Aug 13 to Thu 6:45 PM", entry.Description);

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        var restored = rig.Exceptions.Get(gym.Id, Thursday);
        Assert.Equal((Thursday, At(18), At(19)), (restored?.MovedDate, restored?.MovedStart, restored?.MovedEnd));
        Assert.Empty(rig.Entries);
    }

    // ---- What is not an entry (ruling 6 and the owner) ----

    [Fact]
    public void SavingTaskFields_WithTheCompletedBox_MakesNoEntry()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Essay");
        var editor = rig.OpenTask(task);
        editor.Title = "Final essay";
        editor.IsCompleted = true;

        editor.SaveCommand.Execute(null);

        Assert.Equal(("Final essay", true), (rig.Tasks.GetById(task.Id)?.Title, rig.Tasks.GetById(task.Id)?.IsCompleted));
        Assert.Empty(rig.Entries);
    }

    [Fact]
    public void TheSessionEditorsSave_WithAStagedMoveOfOneOccurrence_MakesNoEntry()
    {
        using var rig = new Rig();
        var gym = rig.AddSeries(rig.AddTask("Gym"), At(16), At(17));
        var editor = rig.OpenSession(gym, Thursday);
        editor.IsMovingOccurrence = true;
        editor.MoveDate = new DateTimeOffset(Friday.ToDateTime(TimeOnly.MinValue));

        editor.SaveCommand.Execute(null);

        Assert.Equal(OccurrenceExceptionKind.Moved, rig.Exceptions.Get(gym.Id, Thursday)?.Kind);
        Assert.Empty(rig.Entries);
    }

    [Fact]
    public void AddingASessionInTheEditor_MakesNoEntry()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Essay");
        var parent = rig.OpenTask(task);
        var editor = Assert.IsType<SessionEditorViewModel>(rig.Calendar.OpenAddSessionEditor(parent));

        editor.SaveCommand.Execute(null);

        Assert.Single(rig.Blocks.GetForTask(task.Id));
        Assert.Empty(rig.Entries);
    }

    [Fact]
    public void CreatingATaskInTheEditor_MakesNoEntry()
    {
        using var rig = new Rig();
        var editor = rig.Calendar.OpenNewWholeTaskEditor(Thursday, At(9), At(10), scheduled: true);
        editor.Title = "New essay";

        editor.SaveCommand.Execute(null);

        Assert.Single(rig.Tasks.GetAll(), task => task.Title == "New essay");
        Assert.Empty(rig.Entries);
    }

    [Fact]
    public void CompletingAndReopeningAWholeTask_MakeNoEntry()
    {
        using var rig = new Rig();
        var essay = rig.AddTask("Essay");
        var lab = rig.AddTask("Lab report");
        rig.Show(CalendarViewKind.Today);

        rig.TaskRow(essay).ToggleDoneCommand.Execute(null);
        Assert.True(rig.Tasks.GetById(essay.Id)?.IsCompleted);
        Assert.Single(rig.Calendar.Daily.CompletedRows, row => row.TaskId == essay.Id).ReopenCommand.Execute(null);
        Assert.False(rig.Tasks.GetById(essay.Id)?.IsCompleted);
        Assert.Single(rig.Shell.Inbox.Tasks, row => row.Task.Id == lab.Id).CompleteCommand.Execute(null);
        Assert.True(rig.Tasks.GetById(lab.Id)?.IsCompleted);

        Assert.Empty(rig.Entries);
    }

    [Fact]
    public void ReopeningASessionOrAnOccurrence_MakesNoEntry()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        var gym = rig.AddSeries(rig.AddTask("Gym"), At(7), At(8));
        rig.Show(CalendarViewKind.Today);
        rig.Row(essay).ToggleDoneCommand.Execute(null);
        rig.Row(gym).ToggleDoneCommand.Execute(null);
        var recorded = rig.Entries;

        rig.Row(essay).ReopenCommand.Execute(null);
        rig.Row(gym).ReopenCommand.Execute(null);

        Assert.Equal(BlockOutcome.None, rig.Stored(essay).Outcome);
        Assert.Null(rig.Completions.Get(gym.Id, Tuesday));
        Assert.Equal(recorded, rig.Entries);
    }

    [Fact]
    public void APlanDraft_MakesNoEntry()
    {
        using var rig = new Rig();
        rig.AddTask("Essay");
        rig.AddTask("Lab report");
        rig.Show(CalendarViewKind.Week);

        rig.Calendar.CreateDraft(PlanningPeriod.ForWeek(Tuesday));
        Assert.True(rig.Calendar.HasDraft);
        var proposals = rig.Calendar.Days.SelectMany(day => day.Blocks).Where(block => block.IsProposal).ToList();
        rig.Calendar.MoveProposalBlock(proposals[0].Id, Friday, At(9));
        rig.Calendar.ResizeProposalBlockTo(proposals[0].Id, At(9, 45));
        rig.Calendar.RemoveProposalBlock(proposals[1].Id);
        rig.Calendar.DiscardDraftCommand.Execute(null);

        Assert.Empty(rig.Entries);
        Assert.Null(rig.Shell.Failures.Message);
    }
}
