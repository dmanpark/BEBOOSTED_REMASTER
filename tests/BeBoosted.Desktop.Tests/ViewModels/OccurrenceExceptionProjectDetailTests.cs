using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// H1e, on a project's page: a repeating task's row names an occurrence where it sits now, at its
/// own time, and its circle and its affix act on that occurrence by its original date; a skipped
/// occurrence is never named and never has a circle. Today is Tuesday, August 11, 2026; the
/// series runs on Tuesdays, 16:00 to 17:00.
/// </summary>
public sealed class OccurrenceExceptionProjectDetailTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;        // Tue Aug 11
    private static readonly DateOnly LastTuesday = Tuesday.AddDays(-7);     // Tue Aug 4
    private static readonly DateOnly NextTuesday = Tuesday.AddDays(7);      // Tue Aug 18
    private static readonly DateOnly TuesdayAfter = Tuesday.AddDays(14);    // Tue Aug 25
    private static readonly DateOnly Wednesday = Tuesday.AddDays(1);        // Wed Aug 12
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);         // Thu Aug 13
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly NineFortyFive = new(9, 45);

    /// <summary>A clock pinned from local wall time, so Now.LocalDateTime reads the time set.</summary>
    private sealed class WallClock(DateOnly date, TimeOnly time) : IClock
    {
        public DateTimeOffset Now => new(date.ToDateTime(time));

        public DateOnly Today => date;
    }

    /// <summary>The circle's name is culture-formatted; read it in en-US.</summary>
    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    /// <summary>A shell over one exception store, a project "Schoolwork", and its task "Stats HW" on Tuesdays.</summary>
    private sealed class Rig
    {
        public Rig(DateOnly anchor, TimeOnly? time = null)
        {
            Blocks.Tasks = Tasks;
            Exceptions = new InMemoryOccurrenceExceptionRepository(Blocks);
            var clock = new WallClock(Tuesday, time ?? new TimeOnly(14, 10));
            Shell = TestShell.Create(
                tasks: Tasks, blocks: Blocks, completions: Completions, exceptions: Exceptions, clock: clock);
            Shell.Projects.NewProjectName = "Schoolwork";
            Assert.True(Shell.Projects.TryCreateProject());
            Task = TaskItem.Create("Stats HW", clock.Now, projectId: Detail.Project.Id);
            Tasks.Add(Task);
            Series = CalendarBlock.CreateTaskSession(
                Task.Id, anchor, new TimeOnly(16, 0), new TimeOnly(17, 0), clock.Now,
                RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
            Blocks.Add(Series);
            Detail.Refresh();
        }

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public ShellViewModel Shell { get; }

        public ProjectDetailViewModel Detail
            => Shell.Projects.Detail ?? throw new InvalidOperationException("No project is open.");

        public TaskItem Task { get; }

        public CalendarBlock Series { get; }

        public ProjectTaskRowViewModel Row => Assert.Single(Detail.Tasks, row => row.TaskId == Task.Id);

        public void MoveStored(DateOnly original, DateOnly date, TimeOnly start, TimeOnly end)
        {
            Exceptions.Upsert(OccurrenceException.Move(Series, original, date, start, end));
            Detail.Refresh();
        }

        public void SkipStored(DateOnly original)
        {
            Exceptions.Upsert(OccurrenceException.Skip(Series, original));
            Detail.Refresh();
        }
    }

    // ---- Items 8 and 11: where a moved occurrence sits, and today's moved away ----

    [Fact]
    public void TodaysOccurrenceMovedToTomorrow_IsNamedWhereItSits_AndItsCircleActsOnToday()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig(anchor: Tuesday);
        rig.MoveStored(Tuesday, Wednesday, Nine, NineFortyFive);

        var row = rig.Row;
        Assert.Equal(ProjectTaskStatus.Scheduled, row.Status);
        Assert.Equal((Wednesday, Nine), (row.SessionDate, row.SessionStart));
        Assert.Equal(Tuesday, row.SessionOriginalDate);
        Assert.True(row.ShowCheck);
        Assert.Equal("Complete Stats HW on Wed 12 Aug", row.CheckControlName);

        row.ToggleDoneCommand.Execute(null);

        Assert.NotNull(rig.Completions.Get(rig.Series.Id, Tuesday));
        Assert.Null(rig.Shell.Failures.Message);
    }

    [Fact]
    public void AMovedOccurrence_SortsByItsOwnStart()
    {
        var rig = new Rig(anchor: NextTuesday);
        var other = TaskItem.Create("Lab report", DateTimeOffset.Now, projectId: rig.Detail.Project.Id);
        rig.Tasks.Add(other);
        rig.Blocks.Add(CalendarBlock.CreateTaskSession(
            other.Id, NextTuesday, new TimeOnly(12, 0), new TimeOnly(13, 0), DateTimeOffset.Now));

        rig.MoveStored(NextTuesday, NextTuesday, Nine, NineFortyFive);

        Assert.Equal(["Stats HW", "Lab report"], rig.Detail.Tasks.Select(row => row.Title));
        Assert.Equal(Nine, rig.Row.SessionStart);
    }

    // ---- Items 9 and 10: an occurrence moved onto a day its series occurs on ----

    [Fact]
    public void AnOccurrenceMovedOntoASeriesDay_TicksItself_NotThatDaysOwn()
    {
        var rig = new Rig(anchor: Tuesday);
        rig.SkipStored(Tuesday);
        rig.MoveStored(TuesdayAfter, NextTuesday, Nine, NineFortyFive);

        var row = rig.Row;
        Assert.Equal((NextTuesday, Nine, TuesdayAfter), (row.SessionDate, row.SessionStart, row.SessionOriginalDate));

        row.ToggleDoneCommand.Execute(null);

        Assert.NotNull(rig.Completions.Get(rig.Series.Id, TuesdayAfter));
        Assert.Null(rig.Completions.Get(rig.Series.Id, NextTuesday));
    }

    /// <summary>
    /// The held branch: next Tuesday's occurrence, moved onto today at 15:00, is today's earliest,
    /// so the row holds it; its circle completes next Tuesday's occurrence, not today's own.
    /// </summary>
    [Fact]
    public void AnOccurrenceMovedOntoToday_IsHeld_AndItsCircleTicksItself_NotTodaysOwn()
    {
        var rig = new Rig(anchor: Tuesday);
        rig.MoveStored(NextTuesday, Tuesday, new TimeOnly(15, 0), new TimeOnly(15, 45));

        var row = rig.Row;
        Assert.Equal(ProjectTaskStatus.Scheduled, row.Status);
        Assert.Equal((Tuesday, new TimeOnly(15, 0), NextTuesday), (row.SessionDate, row.SessionStart, row.SessionOriginalDate));

        row.ToggleDoneCommand.Execute(null);

        Assert.NotNull(rig.Completions.Get(rig.Series.Id, NextTuesday));
        Assert.Null(rig.Completions.Get(rig.Series.Id, Tuesday));
    }

    /// <summary>
    /// The Overdue branch: next Tuesday's occurrence, moved onto today at 9:00, has elapsed at
    /// 14:10 with no outcome, so it is the Overdue row; its circle completes next Tuesday's
    /// occurrence, not today's own.
    /// </summary>
    [Fact]
    public void AnOccurrenceMovedOntoTodayThatHasElapsed_IsOverdue_AndItsCircleTicksItself_NotTodaysOwn()
    {
        var rig = new Rig(anchor: Tuesday);
        rig.MoveStored(NextTuesday, Tuesday, Nine, NineFortyFive);

        var row = rig.Row;
        Assert.Equal(ProjectTaskStatus.NeedsOutcome, row.Status);
        Assert.Equal((Tuesday, Nine, NextTuesday), (row.SessionDate, row.SessionStart, row.SessionOriginalDate));
        Assert.True(row.ShowCheck);

        row.ToggleDoneCommand.Execute(null);

        Assert.NotNull(rig.Completions.Get(rig.Series.Id, NextTuesday));
        Assert.Null(rig.Completions.Get(rig.Series.Id, Tuesday));
    }

    [Fact]
    public void AnOccurrenceMovedOntoASeriesDay_OpensTheEditorOnItsOriginalDate()
    {
        var rig = new Rig(anchor: Tuesday);
        rig.SkipStored(Tuesday);
        rig.MoveStored(TuesdayAfter, NextTuesday, Nine, NineFortyFive);

        rig.Row.OpenSessionCommand.Execute(null);

        var editor = Assert.IsType<SessionEditorViewModel>(rig.Shell.Calendar.ActiveTaskEditor);
        Assert.Equal(TuesdayAfter, editor.OccurrenceDate);
        Assert.Equal("moved", editor.OccurrenceChip);
    }

    [Fact]
    public void AnOccurrenceMovedOntoADayItsSeriesDoesNotOccurOn_HasACircle_ThatTicksItself()
    {
        var rig = new Rig(anchor: Tuesday);
        rig.SkipStored(Tuesday);
        rig.MoveStored(NextTuesday, Thursday, Nine, NineFortyFive);

        var row = rig.Row;
        Assert.Equal((Thursday, Nine), (row.SessionDate, row.SessionStart));
        Assert.True(row.ShowCheck);

        row.ToggleDoneCommand.Execute(null);

        Assert.NotNull(rig.Completions.Get(rig.Series.Id, NextTuesday));
        Assert.Null(rig.Shell.Failures.Message);
    }

    // ---- Items 12 and 13: a skipped occurrence ----

    [Fact]
    public void TodaysSkippedOccurrence_IsNotHeld_AndTheCircleActsOnTheNextOne()
    {
        var rig = new Rig(anchor: Tuesday);
        rig.SkipStored(Tuesday);

        var row = rig.Row;
        Assert.Equal((NextTuesday, new TimeOnly(16, 0)), (row.SessionDate, row.SessionStart));

        row.ToggleDoneCommand.Execute(null);

        Assert.Null(rig.Completions.Get(rig.Series.Id, Tuesday));
        Assert.NotNull(rig.Completions.Get(rig.Series.Id, NextTuesday));
    }

    [Fact]
    public void ACompletedOccurrenceSkippedAfterwards_IsNotNamed()
    {
        var rig = new Rig(anchor: Tuesday);
        rig.Shell.Calendar.SetOccurrenceDone(rig.Series.Id, Tuesday, done: true);
        rig.SkipStored(Tuesday);

        var row = rig.Row;
        Assert.Equal(NextTuesday, row.SessionDate);
        Assert.False(row.IsDone);
    }

    [Fact]
    public void SkippingTheLatestElapsedOccurrence_DoesNotBringBackTheOneBefore_AsNeedsOutcome()
    {
        var rig = new Rig(anchor: LastTuesday, time: new TimeOnly(18, 0));
        Assert.Equal((ProjectTaskStatus.NeedsOutcome, Tuesday), (rig.Row.Status, rig.Row.SessionDate));

        rig.SkipStored(Tuesday);

        Assert.Equal(ProjectTaskStatus.Scheduled, rig.Row.Status);
        Assert.Equal(NextTuesday, rig.Row.SessionDate);
    }
}
