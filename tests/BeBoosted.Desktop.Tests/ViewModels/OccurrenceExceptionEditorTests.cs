using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// H1d: the repeating session editor's THIS OCCURRENCE section skips, moves and restores one
/// occurrence. A move is staged and saved with the schedule in one call; Skip and Restore act
/// at once through the unsaved-changes gate. The occurrence is always named by its original
/// date. Today is Tuesday, August 11, 2026; the series runs on Tuesdays from August 4,
/// 16:00 to 17:00.
/// </summary>
public sealed class OccurrenceExceptionEditorTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;          // Tue Aug 11
    private static readonly DateOnly LastTuesday = Today.AddDays(-7);       // Tue Aug 4
    private static readonly DateOnly NextTuesday = Today.AddDays(7);        // Tue Aug 18
    private static readonly DateOnly Thursday = Today.AddDays(2);           // Thu Aug 13
    private static readonly TimeOnly SeriesStart = new(16, 0);
    private static readonly TimeOnly SeriesEnd = new(17, 0);
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly NineFortyFive = new(9, 45);

    /// <summary>One shared store of each kind: the calendar, its coverage and the editor read what the service writes.</summary>
    private sealed class Rig
    {
        public Rig()
        {
            Blocks.Tasks = Tasks;
            var proposals = new InMemoryPlanningProposalRepository();
            Mutations = new InMemoryCalendarMutations(Blocks, Completions, Tasks, proposals);
            Service = new CalendarService(
                Blocks, Completions, Mutations, Tasks, Clock, Mutations.Notes, Mutations.Exceptions);
            var ranks = new InMemoryPrioritizationRepository();
            var planning = new PlanningService(
                proposals, new InboxQueryService(Tasks, Blocks), ranks, Service, Mutations, Clock);
            Calendar = TestShell.CreateCalendarViewModel(
                new InMemorySettingsStore(), Clock, Tasks, Blocks, new InMemoryProjectRepository(),
                Service, planning, ranks, completions: Completions, exceptions: Mutations.Exceptions);
            Calendar.DataChanged += () => Announcements++;
            Task = TaskItem.Create("Morning run — 5 km", Clock.Now);
            Tasks.Add(Task);
            Series = CalendarBlock.CreateTaskSession(
                Task.Id, LastTuesday, SeriesStart, SeriesEnd, Clock.Now,
                RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
            Blocks.Add(Series);
        }

        public FakeClock Clock { get; } = new(Today);

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public InMemoryCalendarMutations Mutations { get; }

        public IOccurrenceExceptionRepository Exceptions => Mutations.Exceptions;

        public CalendarService Service { get; }

        public CalendarViewModel Calendar { get; }

        public TaskItem Task { get; }

        public CalendarBlock Series { get; }

        public int Announcements { get; set; }

        public CalendarBlock Stored => Blocks.GetById(Series.Id) ?? throw new InvalidOperationException("gone");

        public void MoveStored(DateOnly original, DateOnly date, TimeOnly start, TimeOnly end)
            => Exceptions.Upsert(OccurrenceException.Move(Series, original, date, start, end));

        public void SkipStored(DateOnly original)
            => Exceptions.Upsert(OccurrenceException.Skip(Series, original));

        public SessionEditorViewModel Open(DateOnly original)
        {
            var editor = Calendar.OpenSessionEditorForBlock(Series.Id, original);
            Assert.NotNull(editor);
            Announcements = 0;
            return editor;
        }
    }

    private static DateTimeOffset AsPickerDate(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue));

    // ---- The three states of the section ----

    [Fact]
    public void AnOrdinaryOccurrence_OffersSkipAndMove_AndCarriesNoChip()
    {
        var rig = new Rig();

        var editor = rig.Open(Today);

        Assert.Equal("THIS OCCURRENCE · TUE, AUG 11", editor.OccurrenceSectionLabel);
        Assert.Null(editor.OccurrenceChip);
        Assert.False(editor.HasOccurrenceChip);
        Assert.True(editor.ShowCompletionOption);
        Assert.True(editor.ShowSkipAction);
        Assert.False(editor.ShowRestoreAction);
        Assert.True(editor.ShowMoveOption);
        Assert.False(editor.IsMovingOccurrence);
        Assert.False(editor.ShowMoveFields);
        Assert.Equal("Skip this occurrence", editor.SkipActionText);
        Assert.Equal("Move only this occurrence", editor.MoveCheckboxText);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void AMovedOccurrence_OpensUnderItsOriginalDate_WithTheMoveTicked_ItsStoredValues_AndTheMovedChip()
    {
        var rig = new Rig();
        rig.MoveStored(Today, Thursday, Nine, NineFortyFive);

        var editor = rig.Open(Today);

        Assert.Equal("THIS OCCURRENCE · TUE, AUG 11", editor.OccurrenceSectionLabel);
        Assert.Equal("Only Tue, Aug 11. Other occurrences aren't affected.", editor.OccurrenceNote);
        Assert.Equal("moved", editor.OccurrenceChip);
        Assert.Equal("MOVED", editor.OccurrenceChipLabel);
        Assert.True(editor.HasOccurrenceChip);
        Assert.True(editor.IsMovingOccurrence);
        Assert.True(editor.ShowMoveFields);
        Assert.Equal(AsPickerDate(Thursday), editor.MoveDate);
        Assert.Equal(Nine.ToTimeSpan(), editor.MoveStart);
        Assert.Equal(NineFortyFive.ToTimeSpan(), editor.MoveEnd);
        Assert.True(editor.ShowSkipAction);
        Assert.False(editor.ShowRestoreAction);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void ASkippedOccurrence_HidesCompletionAndMove_AndOffersRestoreWhereSkipWas()
    {
        var rig = new Rig();
        rig.SkipStored(Today);

        var editor = rig.Open(Today);

        Assert.Equal("THIS OCCURRENCE · TUE, AUG 11", editor.OccurrenceSectionLabel);
        Assert.Equal("skipped", editor.OccurrenceChip);
        Assert.Equal("SKIPPED", editor.OccurrenceChipLabel);
        Assert.False(editor.ShowCompletionOption);
        Assert.False(editor.ShowMoveOption);
        Assert.False(editor.ShowMoveFields);
        Assert.False(editor.ShowSkipAction);
        Assert.True(editor.ShowRestoreAction);
        Assert.Equal("Restore to the schedule", editor.RestoreActionText);
    }

    // ---- Move: staged, saved with the schedule ----

    [Fact]
    public void TickingMoveTheFirstTime_FillsTheOriginalDateAndTheSeriesTimes_AndCountsAsAnUnsavedChange()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);

        editor.IsMovingOccurrence = true;

        Assert.True(editor.ShowMoveFields);
        Assert.Equal(AsPickerDate(Today), editor.MoveDate);
        Assert.Equal(SeriesStart.ToTimeSpan(), editor.MoveStart);
        Assert.Equal(SeriesEnd.ToTimeSpan(), editor.MoveEnd);
        Assert.True(editor.IsDirty);

        editor.MoveStart = Nine.ToTimeSpan();
        editor.IsMovingOccurrence = false;
        Assert.False(editor.ShowMoveFields);
        Assert.False(editor.IsDirty);

        // Only the first tick fills: what the user typed comes back with the fields.
        editor.IsMovingOccurrence = true;
        Assert.Equal(Nine.ToTimeSpan(), editor.MoveStart);
    }

    [Fact]
    public void AStagedMove_SavesWithTheSchedule_MovesOnlyThatOccurrence_AndAnnouncesOnce()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);
        editor.IsMovingOccurrence = true;
        editor.MoveDate = AsPickerDate(Thursday);
        editor.MoveStart = Nine.ToTimeSpan();
        editor.MoveEnd = NineFortyFive.ToTimeSpan();
        editor.SessionTitle = "Easy 5 km";

        editor.SaveCommand.Execute(null);

        Assert.Equal(1, rig.Announcements);
        Assert.Null(rig.Calendar.ActiveTaskEditor);
        var stored = rig.Exceptions.Get(rig.Series.Id, Today);
        Assert.NotNull(stored);
        Assert.Equal(OccurrenceExceptionKind.Moved, stored.Kind);
        Assert.Equal(Thursday, stored.MovedDate);
        Assert.Equal(Nine, stored.MovedStart);
        Assert.Equal(NineFortyFive, stored.MovedEnd);
        Assert.Equal("Easy 5 km", rig.Stored.Title);   // the schedule went in the same save
        Assert.Equal(SeriesStart, rig.Stored.StartTime);
        var occurrences = rig.Service.GetOccurrences(LastTuesday, NextTuesday)
            .Select(o => (o.OriginalDate, o.Date, o.StartTime)).ToList();
        Assert.Equal(
            [(LastTuesday, LastTuesday, SeriesStart), (Today, Thursday, Nine), (NextTuesday, NextTuesday, SeriesStart)],
            occurrences);
    }

    [Fact]
    public void ChangingAStoredMove_IsAnUnsavedChange_AndSavingStoresTheNewOne()
    {
        var rig = new Rig();
        rig.MoveStored(Today, Thursday, Nine, NineFortyFive);
        var editor = rig.Open(Today);

        editor.MoveEnd = new TimeSpan(10, 15, 0);
        Assert.True(editor.IsDirty);
        editor.SaveCommand.Execute(null);

        Assert.Equal(1, rig.Announcements);
        Assert.Equal(new TimeOnly(10, 15), rig.Exceptions.Get(rig.Series.Id, Today)?.MovedEnd);
    }

    [Fact]
    public void UntickingMoveOnAMovedOccurrence_AndSaving_RestoresIt()
    {
        var rig = new Rig();
        rig.MoveStored(Today, Thursday, Nine, NineFortyFive);
        var editor = rig.Open(Today);

        editor.IsMovingOccurrence = false;
        Assert.True(editor.IsDirty);
        editor.SaveCommand.Execute(null);

        Assert.Equal(1, rig.Announcements);
        Assert.Null(rig.Calendar.ActiveTaskEditor);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Today));
        Assert.Contains(rig.Service.GetOccurrences(Today, Today), o => o.Block.Id == rig.Series.Id);
    }

    /// <summary>
    /// The addendum's ruling for a move the user never touched: the series edit wins and the
    /// exception goes with its weekday. Sending the stored move along would have refused the save.
    /// </summary>
    [Fact]
    public void AnUntouchedStoredMove_GoesWithItsWeekday_WhenTheSaveRemovesThatWeekday()
    {
        var rig = new Rig();
        rig.MoveStored(Today, Thursday, Nine, NineFortyFive);
        var editor = rig.Open(Today);

        editor.Schedule.Days.Single(d => d.Day == DayOfWeek.Tuesday).IsSelected = false;
        editor.Schedule.Days.Single(d => d.Day == DayOfWeek.Wednesday).IsSelected = true;
        editor.SaveCommand.Execute(null);

        Assert.Null(editor.Error);
        Assert.Equal(1, rig.Announcements);
        Assert.Null(rig.Calendar.ActiveTaskEditor);
        Assert.Equal([DayOfWeek.Wednesday], rig.Stored.Recurrence?.DaysOfWeek);
        Assert.Empty(rig.Exceptions.GetForBlock(rig.Series.Id));
    }

    /// <summary>
    /// H1b review N2: the service checks a staged move before it changes the session, so an
    /// in-memory rig's stored block is not left half-edited by a refused save.
    /// </summary>
    [Fact]
    public void AStagedMove_OnAWeekdayTheSameSaveRemoves_IsRefusedInline_AndTheBlockIsUntouched()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);
        editor.IsMovingOccurrence = true;
        editor.MoveDate = AsPickerDate(Thursday);
        editor.MoveStart = Nine.ToTimeSpan();
        editor.MoveEnd = NineFortyFive.ToTimeSpan();
        editor.Schedule.Days.Single(d => d.Day == DayOfWeek.Tuesday).IsSelected = false;
        editor.Schedule.Days.Single(d => d.Day == DayOfWeek.Wednesday).IsSelected = true;
        editor.Schedule.Start = new TimeSpan(15, 0, 0);

        editor.SaveCommand.Execute(null);

        Assert.Equal("That repeating task has no occurrence on that date.", editor.Error);
        Assert.Same(editor, rig.Calendar.ActiveTaskEditor);
        Assert.Equal(0, rig.Announcements);
        Assert.Equal(SeriesStart, rig.Stored.StartTime);
        Assert.Equal(SeriesEnd, rig.Stored.EndTime);
        Assert.Equal([DayOfWeek.Tuesday], rig.Stored.Recurrence?.DaysOfWeek);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Today));
    }

    [Fact]
    public void AStagedMoveThatEndsBeforeItStarts_IsRefusedInline_AndNothingIsWritten()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);
        editor.SessionTitle = "Easy 5 km";
        editor.IsMovingOccurrence = true;
        editor.MoveStart = new TimeSpan(10, 0, 0);
        editor.MoveEnd = Nine.ToTimeSpan();

        editor.SaveCommand.Execute(null);

        Assert.Equal("A session must end after it starts.", editor.Error);
        Assert.Same(editor, rig.Calendar.ActiveTaskEditor);
        Assert.Equal(0, rig.Announcements);
        Assert.Null(rig.Stored.Title);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Today));
    }

    [Fact]
    public void UntickingRepeats_DiscardsAStagedMove_AsItDiscardsAStagedCompletion()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);
        editor.IsMovingOccurrence = true;
        editor.IsOccurrenceCompleted = true;

        editor.Schedule.RepeatsWeekly = false;

        Assert.False(editor.IsMovingOccurrence);
        Assert.False(editor.IsOccurrenceCompleted);
        Assert.False(editor.ShowMoveFields);

        editor.Schedule.RepeatsWeekly = true;
        Assert.False(editor.IsMovingOccurrence);
    }

    // ---- Skip: at once, through the gate ----

    [Fact]
    public void Skip_OnACleanEditor_SkipsThatOccurrenceOnly_ClosesTheEditor_AndAnnouncesOnce()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);

        editor.SkipOccurrenceCommand.Execute(null);

        Assert.Equal(1, rig.Announcements);
        Assert.Null(rig.Calendar.ActiveTaskEditor);
        Assert.Equal(OccurrenceExceptionKind.Skip, rig.Exceptions.Get(rig.Series.Id, Today)?.Kind);
        Assert.Equal(
            [LastTuesday, NextTuesday],
            rig.Service.GetOccurrences(LastTuesday, NextTuesday).Select(o => o.Date));
    }

    [Fact]
    public void Skip_OnADirtyEditor_AsksFirst_AndKeepEditingSkipsNothing()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);
        editor.Schedule.Start = new TimeSpan(15, 0, 0);

        editor.SkipOccurrenceCommand.Execute(null);

        Assert.NotNull(editor.Gate);
        Assert.Equal("You have unsaved session changes.", editor.Gate.Title);
        Assert.Equal("Save schedule and continue", editor.Gate.SaveLabel);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Today));

        editor.GateKeepEditingCommand.Execute(null);

        Assert.Null(editor.Gate);
        Assert.Same(editor, rig.Calendar.ActiveTaskEditor);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Today));
        Assert.Equal(0, rig.Announcements);
    }

    [Fact]
    public void Skip_AfterDiscardingTheDraft_SkipsWithoutSavingTheDraft()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);
        editor.Schedule.Start = new TimeSpan(15, 0, 0);
        editor.SkipOccurrenceCommand.Execute(null);

        editor.GateDiscardAndContinueCommand.Execute(null);

        Assert.Equal(1, rig.Announcements);
        Assert.Null(rig.Calendar.ActiveTaskEditor);
        Assert.Equal(SeriesStart, rig.Stored.StartTime);
        Assert.Equal(OccurrenceExceptionKind.Skip, rig.Exceptions.Get(rig.Series.Id, Today)?.Kind);
    }

    [Fact]
    public void Skip_AfterSavingTheDraft_SavesThenSkips_EachAnnouncedOnce()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);
        editor.Schedule.Start = new TimeSpan(15, 0, 0);
        editor.SkipOccurrenceCommand.Execute(null);

        editor.GateSaveAndContinueCommand.Execute(null);

        Assert.Equal(2, rig.Announcements);
        Assert.Null(rig.Calendar.ActiveTaskEditor);
        Assert.Equal(new TimeOnly(15, 0), rig.Stored.StartTime);
        Assert.Equal(OccurrenceExceptionKind.Skip, rig.Exceptions.Get(rig.Series.Id, Today)?.Kind);
    }

    [Fact]
    public void Skip_IsNotOffered_WhileTheCompletionBoxIsTicked_OrOnACompletedOccurrence()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);

        editor.IsOccurrenceCompleted = true;
        Assert.False(editor.ShowSkipAction);
        editor.SkipOccurrenceCommand.Execute(null);
        Assert.Null(editor.Gate);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Today));

        rig.Calendar.CloseActiveEditor();
        rig.Service.CompleteOccurrence(rig.Series.Id, Today);
        var completed = rig.Open(Today);
        Assert.False(completed.ShowSkipAction);
        completed.IsOccurrenceCompleted = false;   // a staged reopen does not offer it either
        Assert.False(completed.ShowSkipAction);
    }

    [Fact]
    public void ASkipTheServiceRefuses_ShowsInline_AndKeepsTheEditorOpen()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);
        // Elsewhere, the series stops falling on Tuesdays.
        rig.Stored.SetRecurrence(RecurrenceRule.Weekly(1, DayOfWeek.Wednesday), rig.Clock.Now);

        editor.SkipOccurrenceCommand.Execute(null);

        Assert.Equal("That repeating task has no occurrence on that date.", editor.Error);
        Assert.Same(editor, rig.Calendar.ActiveTaskEditor);
        Assert.Equal(0, rig.Announcements);
        Assert.Empty(rig.Exceptions.GetForBlock(rig.Series.Id));
    }

    [Fact]
    public void ASkipOfASessionRemovedElsewhere_ShowsTheStaleNotice()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);
        rig.Blocks.Delete(rig.Series.Id);

        editor.SkipOccurrenceCommand.Execute(null);

        Assert.True(editor.IsStale);
        Assert.Same(editor, rig.Calendar.ActiveTaskEditor);
        Assert.Equal(0, rig.Announcements);
    }

    // ---- Restore: at once, on a skipped occurrence ----

    [Fact]
    public void Restore_OnASkippedOccurrence_PutsItBack_ClosesTheEditor_AndAnnouncesOnce()
    {
        var rig = new Rig();
        rig.SkipStored(Today);
        var editor = rig.Open(Today);

        editor.RestoreOccurrenceCommand.Execute(null);

        Assert.Equal(1, rig.Announcements);
        Assert.Null(rig.Calendar.ActiveTaskEditor);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Today));
        Assert.Contains(rig.Service.GetOccurrences(Today, Today), o => o.Block.Id == rig.Series.Id);
    }

    [Fact]
    public void Restore_OnADirtyEditor_AsksFirst()
    {
        var rig = new Rig();
        rig.SkipStored(Today);
        var editor = rig.Open(Today);
        editor.SessionTitle = "Easy 5 km";

        editor.RestoreOccurrenceCommand.Execute(null);

        Assert.NotNull(editor.Gate);
        Assert.Equal(OccurrenceExceptionKind.Skip, rig.Exceptions.Get(rig.Series.Id, Today)?.Kind);
        editor.GateDiscardAndContinueCommand.Execute(null);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Today));
        Assert.Null(rig.Stored.Title);
        Assert.Equal(1, rig.Announcements);
    }

    // ---- EditorOccurrenceFor: today's, else the latest elapsed, else the anchor — on original dates ----

    /// <summary>
    /// Today's occurrence is the one whose original date is today, wherever it sits now. An
    /// occurrence moved onto today from last week does not take its place.
    /// </summary>
    [Fact]
    public void TheScheduleRow_OpensTodaysOccurrence_ByItsOriginalDate_EvenWhenItWasMovedAway()
    {
        var rig = new Rig();
        rig.MoveStored(Today, Thursday, Nine, NineFortyFive);
        rig.MoveStored(LastTuesday, Today, Nine, NineFortyFive);
        var parent = rig.Calendar.OpenWholeTaskEditor(rig.Task.Id);
        Assert.NotNull(parent);

        parent.Sessions.Single().EditCommand.Execute(null);

        var editor = Assert.IsType<SessionEditorViewModel>(rig.Calendar.ActiveTaskEditor);
        Assert.Equal(Today, editor.OccurrenceDate);
        Assert.Equal("THIS OCCURRENCE · TUE, AUG 11", editor.OccurrenceSectionLabel);
        Assert.True(editor.IsMovingOccurrence);
        Assert.Equal(AsPickerDate(Thursday), editor.MoveDate);
    }

    [Fact]
    public void TheScheduleRow_OpensTodaysSkippedOccurrence_InItsSkippedState()
    {
        var rig = new Rig();
        rig.SkipStored(Today);
        var parent = rig.Calendar.OpenWholeTaskEditor(rig.Task.Id);
        Assert.NotNull(parent);

        parent.Sessions.Single().EditCommand.Execute(null);

        var editor = Assert.IsType<SessionEditorViewModel>(rig.Calendar.ActiveTaskEditor);
        Assert.Equal(Today, editor.OccurrenceDate);
        Assert.Equal("skipped", editor.OccurrenceChip);
        Assert.True(editor.ShowRestoreAction);

        // Restoring from a pushed editor returns to the whole-task editor, like a save.
        editor.RestoreOccurrenceCommand.Execute(null);
        Assert.Same(parent, rig.Calendar.ActiveTaskEditor);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Today));
    }
}
