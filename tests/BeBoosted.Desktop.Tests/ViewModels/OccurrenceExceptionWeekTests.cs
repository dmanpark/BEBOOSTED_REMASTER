using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// H1d: the Week grid and the Desk follow one occurrence's exception. A moved occurrence is
/// drawn where it sits now, at its own times; everything per-occurrence (the editor, the
/// circle, the Desk, Delete, the NOTE tab) is keyed by its original date; and dragging,
/// resizing or nudging it changes only that occurrence. The visible week is Monday, August 10
/// to Sunday, August 16, 2026; the series runs on Tuesdays from August 4, 16:00 to 17:00.
/// </summary>
public sealed class OccurrenceExceptionWeekTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;        // Tue Aug 11
    private static readonly DateOnly LastTuesday = Tuesday.AddDays(-7);     // Tue Aug 4
    private static readonly DateOnly NextTuesday = Tuesday.AddDays(7);      // Tue Aug 18
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);         // Thu Aug 13
    private static readonly TimeOnly SeriesStart = new(16, 0);
    private static readonly TimeOnly SeriesEnd = new(17, 0);
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly NineFortyFive = new(9, 45);

    /// <summary>A clock pinned from local wall time, so Now.LocalDateTime reads the time set.</summary>
    private sealed class WallClock(DateOnly date, TimeOnly time) : IClock
    {
        public DateTimeOffset Now => new(date.ToDateTime(time));

        public DateOnly Today => date;
    }

    /// <summary>The FROM line and the Desk's scope line are culture-formatted; read them in en-US.</summary>
    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    /// <summary>The shell shares one exception store across the calendar, coverage, calibration and projects.</summary>
    private sealed class Rig
    {
        public Rig(DateOnly? today = null, TimeOnly? time = null)
        {
            Blocks.Tasks = Tasks;
            Notes = new InMemorySessionNoteRepository(Blocks);
            Exceptions = new InMemoryOccurrenceExceptionRepository(Blocks);
            Clock = new WallClock(today ?? Tuesday, time ?? new TimeOnly(14, 10));
            Task = TaskItem.Create("Morning run — 5 km", Clock.Now);
            Tasks.Add(Task);
            Series = CalendarBlock.CreateTaskSession(
                Task.Id, LastTuesday, SeriesStart, SeriesEnd, Clock.Now,
                RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
            Blocks.Add(Series);
            Shell = TestShell.Create(
                tasks: Tasks, blocks: Blocks, completions: Completions, notes: Notes,
                exceptions: Exceptions, clock: Clock);
            Calendar.ViewKind = CalendarViewKind.Week;
            Calendar.DataChanged += () => Announcements++;
        }

        public IClock Clock { get; }

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public InMemorySessionNoteRepository Notes { get; }

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public ShellViewModel Shell { get; }

        public CalendarViewModel Calendar => Shell.Calendar;

        public TaskItem Task { get; }

        public CalendarBlock Series { get; }

        public int Announcements { get; set; }

        public CalendarBlock Stored => Blocks.GetById(Series.Id) ?? throw new InvalidOperationException("gone");

        public void MoveStored(DateOnly original, DateOnly date, TimeOnly start, TimeOnly end)
        {
            Exceptions.Upsert(OccurrenceException.Move(Series, original, date, start, end));
            Calendar.Reload();
        }

        public void SkipStored(DateOnly original)
        {
            Exceptions.Upsert(OccurrenceException.Skip(Series, original));
            Calendar.Reload();
        }

        public IReadOnlyList<CalendarBlockViewModel> BlocksOn(DateOnly date)
            => Calendar.Days.Single(day => day.Date == date).Blocks.Where(b => b.Id == Series.Id).ToList();

        public CalendarBlockViewModel BlockOn(DateOnly date) => Assert.Single(BlocksOn(date));
    }

    [Fact]
    public void AMovedOccurrence_IsDrawnInItsNewColumn_AtItsOwnTimes_AndOpensTheEditorOnItsOriginalDate()
    {
        var rig = new Rig();
        rig.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);

        Assert.Empty(rig.BlocksOn(Tuesday));
        var block = rig.BlockOn(Thursday);
        Assert.Equal(Thursday, block.Date);
        Assert.Equal(Tuesday, block.OriginalDate);
        Assert.True(block.IsMoved);
        Assert.Equal(Nine, block.StartTime);
        Assert.Equal(NineFortyFive, block.EndTime);
        Assert.Equal(9 * 60, block.StartMinutes);
        Assert.Equal(45, block.DurationMinutes);
        Assert.Equal("moved", block.MovedChipText);

        block.Edit();

        var editor = Assert.IsType<SessionEditorViewModel>(rig.Calendar.ActiveTaskEditor);
        Assert.Equal(Tuesday, editor.OccurrenceDate);
        Assert.Equal("moved", editor.OccurrenceChip);
    }

    [Fact]
    public void AnOrdinaryOccurrence_IsNotMarkedMoved()
    {
        var rig = new Rig();
        rig.SkipStored(NextTuesday); // an exception elsewhere in the series changes nothing here

        var block = rig.BlockOn(Tuesday);

        Assert.False(block.IsMoved);
        Assert.Equal(Tuesday, block.OriginalDate);
        Assert.Equal(SeriesStart, block.StartTime);
    }

    [Fact]
    public void CompletingAMovedOccurrence_FromItsBlock_StoresItUnderTheOriginalDate()
    {
        var rig = new Rig();
        rig.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);
        rig.Announcements = 0;

        rig.BlockOn(Thursday).ToggleOccurrenceDoneCommand.Execute(null);

        Assert.Null(rig.Shell.Failures.Message);
        Assert.Equal(1, rig.Announcements);
        Assert.NotNull(rig.Completions.Get(rig.Series.Id, Tuesday));
        Assert.Null(rig.Completions.Get(rig.Series.Id, Thursday));
        Assert.True(rig.BlockOn(Thursday).IsDone);
    }

    [Fact]
    public void DeleteOnAMovedBlock_ArmsTheRemoveScheduleConfirmation_OnItsOriginalDate()
    {
        var rig = new Rig();
        rig.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);

        rig.BlockOn(Thursday).UnscheduleCommand.Execute(null);

        var editor = Assert.IsType<SessionEditorViewModel>(rig.Calendar.ActiveTaskEditor);
        Assert.Equal(Tuesday, editor.OccurrenceDate);
        Assert.NotNull(editor.Confirmation);
    }

    /// <summary>
    /// The Desk is keyed by the original date and shows where the occurrence sits: its scope
    /// line, its ruled strip's ends, and its now-dot all read the shown date and own times.
    /// </summary>
    [Fact]
    public void TheDesk_FromAMovedBlock_IsKeyedByTheOriginalDate_AndShowsWhereTheOccurrenceSits()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig(Thursday, new TimeOnly(9, 20));
        rig.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);

        rig.BlockOn(Thursday).OpenDeskCommand.Execute(null);

        var desk = Assert.IsType<DeskViewModel>(rig.Shell.ActiveDesk);
        Assert.Equal(Tuesday, desk.OccurrenceDate);
        Assert.Equal("DESK · Thu, Aug 13 · 9:00 – 9:45 AM", desk.ScopeLine);
        Assert.Equal("9:00 AM", desk.StartText);
        Assert.Equal("9:45 AM", desk.EndText);
        Assert.True(desk.IsNowInSession);
        Assert.Equal(20.0 / 45, desk.NowFraction, 3);

        desk.ToggleDoneCommand.Execute(null);
        Assert.NotNull(rig.Completions.Get(rig.Series.Id, Tuesday));
    }

    [Fact]
    public void NudgingAMovedBlock_MovesOnlyThatOccurrence_WithOneAnnouncement()
    {
        var rig = new Rig();
        rig.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);
        rig.Announcements = 0;

        rig.BlockOn(Thursday).Nudge(15);

        Assert.Null(rig.Shell.Failures.Message);
        Assert.Equal(1, rig.Announcements);
        var moved = rig.Exceptions.Get(rig.Series.Id, Tuesday);
        Assert.Equal((Thursday, new TimeOnly(9, 15), new TimeOnly(10, 0)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal((LastTuesday, SeriesStart, SeriesEnd), (rig.Stored.Date, rig.Stored.StartTime, rig.Stored.EndTime));
        Assert.Equal(new TimeOnly(9, 15), rig.BlockOn(Thursday).StartTime);
    }

    [Fact]
    public void ResizingAMovedBlock_ChangesOnlyThatOccurrence()
    {
        var rig = new Rig();
        rig.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);
        rig.Announcements = 0;

        rig.BlockOn(Thursday).ResizeBy(15);

        Assert.Equal(1, rig.Announcements);
        var moved = rig.Exceptions.Get(rig.Series.Id, Tuesday);
        Assert.Equal((Thursday, Nine, new TimeOnly(10, 0)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal((SeriesStart, SeriesEnd), (rig.Stored.StartTime, rig.Stored.EndTime));
    }

    [Fact]
    public void NudgingAMovedBlockADay_MovesOnlyThatOccurrence_AcrossDays()
    {
        var rig = new Rig();
        rig.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);
        rig.Announcements = 0;

        rig.BlockOn(Thursday).NudgeDays(1);

        Assert.Equal(1, rig.Announcements);
        Assert.Equal(Thursday.AddDays(1), rig.Exceptions.Get(rig.Series.Id, Tuesday)?.MovedDate);
        Assert.Empty(rig.BlocksOn(Thursday));
        Assert.Equal(Tuesday, rig.BlockOn(Thursday.AddDays(1)).OriginalDate);
        Assert.Equal(LastTuesday, rig.Stored.Date);
    }

    [Fact]
    public void MovingAMovedBlockBackWhereTheSeriesPutsIt_RestoresIt()
    {
        var rig = new Rig();
        rig.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);
        rig.Announcements = 0;
        var block = rig.BlockOn(Thursday);

        block.MoveTo(Tuesday, SeriesStart);
        // The occurrence keeps its own 45 minutes, so it lands at 16:00-16:45, still moved.
        Assert.Equal(new TimeOnly(16, 45), rig.Exceptions.Get(rig.Series.Id, Tuesday)?.MovedEnd);
        rig.BlockOn(Tuesday).ResizeTo(SeriesEnd);

        Assert.Equal(2, rig.Announcements);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Tuesday));
        Assert.False(rig.BlockOn(Tuesday).IsMoved);
    }

    [Fact]
    public void AnOrdinaryRepeatingBlock_StillNudgesItsWholeSeries()
    {
        var rig = new Rig();
        rig.MoveStored(NextTuesday, Thursday, Nine, NineFortyFive);
        rig.Announcements = 0;

        rig.BlockOn(Tuesday).Nudge(15);

        Assert.Equal(new TimeOnly(16, 15), rig.Stored.StartTime);
        // A series time edit never touches a moved occurrence.
        Assert.Equal(Nine, rig.Exceptions.Get(rig.Series.Id, NextTuesday)?.MovedStart);
    }

    /// <summary>
    /// Ruling 4: moving onto a date the series already occurs on leaves two occurrences of one
    /// session in one column, each its own: its own times, its own original date, its own editor.
    /// </summary>
    [Fact]
    public void TwoOccurrencesOfOneSession_InOneColumn_AreEachTheirOwn()
    {
        var rig = new Rig();
        rig.MoveStored(NextTuesday, Tuesday, Nine, NineFortyFive);

        var both = rig.BlocksOn(Tuesday);

        Assert.Equal(2, both.Count);
        var moved = both.Single(b => b.IsMoved);
        var natural = both.Single(b => !b.IsMoved);
        Assert.Equal((NextTuesday, Nine), (moved.OriginalDate, moved.StartTime));
        Assert.Equal((Tuesday, SeriesStart), (natural.OriginalDate, natural.StartTime));

        moved.Edit();
        Assert.Equal(NextTuesday, Assert.IsType<SessionEditorViewModel>(rig.Calendar.ActiveTaskEditor).OccurrenceDate);
        rig.Calendar.CloseActiveEditor();
        natural.Edit();
        Assert.Equal(Tuesday, Assert.IsType<SessionEditorViewModel>(rig.Calendar.ActiveTaskEditor).OccurrenceDate);
    }

    [Fact]
    public void TheWeekAllocation_CountsAMovedOccurrence_AtItsOwnLength()
    {
        var rig = new Rig();
        rig.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);

        Assert.Equal(45, Assert.Single(rig.Calendar.WeekAllocation).Minutes);
    }

    /// <summary>
    /// The NOTE tab sits on the earliest pending occurrence, named by its original date: with a
    /// moved occurrence and a natural one of the same session in one column, only the moved one
    /// (the earlier) wears it.
    /// </summary>
    [Fact]
    public void TheNoteTab_IsKeyedByTheOriginalDate_SoTwoOccurrencesInOneColumnDoNotBothWearIt()
    {
        var rig = new Rig();
        rig.Calendar.SetOccurrenceDone(rig.Series.Id, LastTuesday, true, "stopped at km 3");
        rig.MoveStored(NextTuesday, Tuesday, Nine, NineFortyFive);

        var both = rig.BlocksOn(Tuesday);

        Assert.True(both.Single(b => b.IsMoved).HasHandoffWaiting);
        Assert.False(both.Single(b => !b.IsMoved).HasHandoffWaiting);
    }

    /// <summary>The note's FROM line names the day the run actually happened on.</summary>
    [Fact]
    public void ANoteWrittenOnAMovedOccurrence_SaysFromWhereThatOccurrenceSat()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();
        rig.MoveStored(LastTuesday, LastTuesday.AddDays(1), Nine, NineFortyFive); // Wed Aug 5
        rig.Calendar.SetOccurrenceDone(rig.Series.Id, LastTuesday, true, "stopped at km 3");

        var block = rig.BlockOn(Tuesday);

        Assert.Equal("FROM Wed, Aug 5", block.HandoffFromText);
        block.OpenDeskCommand.Execute(null);
        Assert.Equal("FROM Wed, Aug 5", Assert.IsType<DeskViewModel>(rig.Shell.ActiveDesk).PreviousNoteFromText);
    }
}
