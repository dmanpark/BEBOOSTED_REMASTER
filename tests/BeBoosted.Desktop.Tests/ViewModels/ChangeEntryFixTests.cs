using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// H3c fix round 1. A change that changes nothing writes nothing, so it never makes the session's
/// earlier entry stale (I1); Today's Change time of only a repeating row's length is a resize
/// (M1); the toast follows a run's replaced entry across a reload (N3); and a run whose replace is
/// refused records the press's own step (N4). The clock moves between steps, as the app's does.
/// Today is Tuesday 11 August 2026; en-US.
/// </summary>
public sealed class ChangeEntryFixTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Monday = Tuesday.AddDays(-1);
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    /// <summary>A clock the test moves by hand, within today.</summary>
    private sealed class HandClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(Tuesday.ToDateTime(At(14, 10)));

        public DateOnly Today => Tuesday;
    }

    /// <summary>An entry that only has its words: another surface's change.</summary>
    private sealed class Words(string description) : IUndoEntry
    {
        public string Description { get; } = description;

        public void Undo()
        {
        }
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
            Shell = TestShell.Create(
                tasks: Tasks, blocks: Blocks, completions: Completions, clock: Clock, exceptions: Exceptions);
        }

        public HandClock Clock { get; } = new();

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public ShellViewModel Shell { get; }

        public CalendarViewModel Calendar => Shell.Calendar;

        public List<IUndoEntry> Entries => [.. Calendar.Ledger.Entries.Select(recorded => recorded.Entry)];

        /// <summary>A minute passes, as it does between two gestures in the app.</summary>
        public void Later() => Clock.Now = Clock.Now.AddMinutes(1);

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

        public void Show(CalendarViewKind kind)
        {
            Calendar.ViewKind = kind;
            Calendar.VisibleDate = Tuesday;
            Calendar.Reload();
        }

        public CalendarBlockViewModel Block(CalendarBlockId id, DateOnly original)
            => Calendar.Days.SelectMany(day => day.Blocks)
                .Single(block => block.Id == id && block.OriginalDate == original);

        public DailyRowViewModel Row(CalendarBlockId id)
            => Calendar.Daily.ScheduledRows.Concat(Calendar.Daily.CompletedRows).Single(row => row.BlockId == id);

        public CalendarBlock Stored(CalendarBlockId id)
            => Blocks.GetById(id) ?? throw new InvalidOperationException("The session is gone.");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    // ---- I1: a change that changes nothing writes nothing ----

    [Fact]
    public void ADropBackOnItsOwnPlace_WritesNothing_AndTheScheduleBeforeItStillUndoes()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Read chapter");
        rig.Show(CalendarViewKind.Week);
        rig.Calendar.ScheduleTask(task.Id, Thursday, At(16));
        var session = Assert.Single(rig.Blocks.GetForTask(task.Id));
        var stamped = session.ModifiedAt;
        var announced = 0;
        rig.Calendar.DataChanged += () => announced++;
        rig.Later();

        rig.Block(session.Id, Thursday).MoveTo(Thursday, At(16));

        Assert.Equal(stamped, rig.Stored(session.Id).ModifiedAt);
        Assert.Equal(0, announced);
        Assert.IsType<ScheduleUndoEntry>(Assert.Single(rig.Entries));

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Empty(rig.Blocks.GetForTask(task.Id));
        Assert.Empty(rig.Entries);
        Assert.Null(rig.Shell.Failures.Message);
    }

    [Fact]
    public void AResizeBackToItsOwnLength_WritesNothing_AndTheMoveBeforeItStillUndoes()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        rig.Block(essay.Id, Tuesday).MoveTo(Thursday, At(16));
        rig.Later();

        rig.Block(essay.Id, Thursday).ResizeTo(At(17));

        Assert.IsType<MoveUndoEntry>(Assert.Single(rig.Entries));

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal((Tuesday, At(9), At(10)), (rig.Stored(essay.Id).Date, rig.Stored(essay.Id).StartTime, rig.Stored(essay.Id).EndTime));
        Assert.Empty(rig.Entries);
        Assert.Null(rig.Shell.Failures.Message);
    }

    [Fact]
    public void ADoneSessionDroppedBackOnItsOwnPlace_KeepsItsDoneUndoable()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        rig.Block(essay.Id, Tuesday).ToggleSessionDoneCommand.Execute(null);
        rig.Later();

        rig.Block(essay.Id, Tuesday).MoveTo(Tuesday, At(9));
        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal(BlockOutcome.None, rig.Stored(essay.Id).Outcome);
        Assert.Empty(rig.Entries);
        Assert.Null(rig.Shell.Failures.Message);
    }

    [Fact]
    public void TodaysChangeTimeSavedUnchanged_WritesNothing_AndTheScheduleBeforeItStillUndoes()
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

        var changeTime = Assert.IsType<ScheduleFlyoutViewModel>(rig.Row(session.Id).ScheduleEditor);
        Assert.True(changeTime.Confirm());

        Assert.Equal(stamped, rig.Stored(session.Id).ModifiedAt);
        Assert.IsType<ScheduleUndoEntry>(Assert.Single(rig.Entries));

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Empty(rig.Blocks.GetForTask(task.Id));
        Assert.Empty(rig.Entries);
        Assert.Null(rig.Shell.Failures.Message);
    }

    // ---- M1: Today's Change time of only a repeating row's length is a resize ----

    [Fact]
    public void TodaysChangeTime_OfOnlyARepeatingRowsLength_RecordsResized()
    {
        using var rig = new Rig();
        var gym = rig.AddSession(
            rig.AddTask("Gym"), Monday.AddDays(-7), At(16), At(17), RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        rig.Show(CalendarViewKind.Today);
        var editor = Assert.IsType<ScheduleFlyoutViewModel>(rig.Row(gym.Id).ScheduleEditor);
        editor.DurationMinutes = 90;

        Assert.True(editor.Confirm());

        var entry = Assert.IsType<OccurrenceUndoEntry>(Assert.Single(rig.Entries));
        Assert.Equal("Resized “Gym” to 1 h 30", entry.Description);
        Assert.Equal("Resized “Gym” to 1 h 30", rig.Calendar.UndoToastText);
    }

    // ---- N3: the toast follows a run's replaced entry ----

    [Fact]
    public void AfterARunOfPresses_AReloadLeavesTheToastOfferingTheRunsEntry()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);

        for (var press = 0; press < 3; press++)
        {
            rig.Later();
            rig.Calendar.NudgeBlock(rig.Block(essay.Id, Tuesday), 15);
        }

        rig.Calendar.Reload();

        var run = Assert.Single(rig.Entries);
        Assert.True(rig.Calendar.IsUndoToastVisible, "the reload withdrew the run's offer");
        Assert.True(rig.Calendar.IsUndoAvailable);
        Assert.Equal(run.Description, rig.Calendar.UndoToastText);
    }

    // ---- N4: a refused replace records the press's own step ----

    /// <summary>
    /// Another entry recorded while a press is being written (here, by a surface the press's
    /// announcement reaches) ends the run: the press is recorded as its own step, from where the
    /// press before it left the session, so each entry still undoes, newest first.
    /// </summary>
    [Fact]
    public void AnEntryRecordedDuringAPress_EndsTheRun_AndThePressRecordsItsOwnStep()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        rig.Calendar.NudgeBlock(rig.Block(essay.Id, Tuesday), 15);
        var other = new Words("Another change");
        var offered = false;
        rig.Calendar.DataChanged += () =>
        {
            if (!offered)
            {
                offered = true;
                rig.Calendar.Offer(other);
            }
        };

        rig.Calendar.NudgeBlock(rig.Block(essay.Id, Tuesday), 15);

        var step = Assert.IsType<MoveUndoEntry>(rig.Entries[0]);
        Assert.Equal(At(9, 15), step.Moved.Before.StartTime);
        Assert.Same(other, rig.Entries[1]);
        Assert.Equal(3, rig.Entries.Count);

        rig.Shell.UndoNewestEntryCommand.Execute(null);
        Assert.Equal(At(9, 15), rig.Stored(essay.Id).StartTime);
        rig.Shell.UndoNewestEntryCommand.Execute(null);
        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal(At(9), rig.Stored(essay.Id).StartTime);
        Assert.Empty(rig.Entries);
        Assert.Null(rig.Shell.Failures.Message);
    }
}
