using System.Globalization;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Settings;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// H1e, on Today: a row takes its times from the occurrence and keys every per-occurrence action
/// by the original date; a repeating row's Change time moves that one occurrence; moved and
/// skipped rows wear their chip and offer Restore; a skipped occurrence stays on the list, muted,
/// for whatever day is shown, and counts toward nothing. Today is Tuesday, August 11, 2026 at
/// 14:10; the series runs on Tuesdays from August 4, 16:00 to 17:00. The dangerous case is next
/// Tuesday's occurrence moved onto today: two rows of one session on one day.
/// </summary>
public sealed class OccurrenceExceptionTodayTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;        // Tue Aug 11
    private static readonly DateOnly LastTuesday = Tuesday.AddDays(-7);     // Tue Aug 4
    private static readonly DateOnly NextTuesday = Tuesday.AddDays(7);      // Tue Aug 18
    private static readonly DateOnly Wednesday = Tuesday.AddDays(1);        // Wed Aug 12
    private static readonly TimeOnly SeriesStart = new(16, 0);
    private static readonly TimeOnly SeriesEnd = new(17, 0);
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly NineFortyFive = new(9, 45);

    private const string StorageSentence =
        "That didn't save, and what's on screen may be out of date. "
        + "Settings → About shows your data folder; the log is in its logs subfolder.";

    /// <summary>The names and times are culture-formatted; read them in en-US.</summary>
    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    /// <summary>Every report, in order.</summary>
    private sealed class RecordingSink : INoticeSink
    {
        public List<string> Messages { get; } = [];

        public void Report(string message) => Messages.Add(message);
    }

    /// <summary>The exception store the service writes through, made to fail its writes on demand.</summary>
    private sealed class FlakyExceptions(IOccurrenceExceptionRepository inner) : IOccurrenceExceptionRepository
    {
        public bool FailWrites { get; set; }

        public void Upsert(OccurrenceException exception)
        {
            ThrowIfFailing();
            inner.Upsert(exception);
        }

        public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate)
        {
            ThrowIfFailing();
            inner.Remove(blockId, occurrenceDate);
        }

        public OccurrenceException? Get(CalendarBlockId blockId, DateOnly occurrenceDate)
            => inner.Get(blockId, occurrenceDate);

        public IReadOnlyList<OccurrenceException> GetForBlock(CalendarBlockId blockId) => inner.GetForBlock(blockId);

        public IReadOnlyList<OccurrenceException> GetBetween(DateOnly from, DateOnly to) => inner.GetBetween(from, to);

        private void ThrowIfFailing()
        {
            if (FailWrites)
            {
                throw new SqliteException("SQLite Error 5: 'database is locked'.", 5);
            }
        }
    }

    /// <summary>One shared store of each kind, Today shown, a sink that records, and the Desk requests heard.</summary>
    private sealed class Rig
    {
        public Rig()
        {
            Blocks.Tasks = Tasks;
            Notes = new InMemorySessionNoteRepository(Blocks);
            Exceptions = new FlakyExceptions(new InMemoryOccurrenceExceptionRepository(Blocks));
            var proposals = new InMemoryPlanningProposalRepository();
            var mutations = new InMemoryCalendarMutations(
                Blocks, Completions, Tasks, proposals, Ledger, Notes, Exceptions);
            Service = new CalendarService(
                Blocks, Completions, mutations, Tasks, Clock, mutations.Notes, mutations.Exceptions);
            var ranks = new InMemoryPrioritizationRepository();
            var planning = new PlanningService(
                proposals, new InboxQueryService(Tasks, Blocks), ranks, Service, mutations, Clock);
            Calendar = TestShell.CreateCalendarViewModel(
                new InMemorySettingsStore(), Clock, Tasks, Blocks, new InMemoryProjectRepository(),
                Service, planning, ranks, Notices, completions: Completions, exceptions: Exceptions);
            Calendar.DataChanged += () => Announcements++;
            Calendar.DeskRequested += (id, date) => DeskRequests.Add((id, date));
            // Every reload starts by clearing the days.
            Calendar.Days.CollectionChanged += (_, e) =>
            {
                if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                {
                    Reloads++;
                }
            };
            Task = TaskItem.Create("Morning run — 5 km", Clock.Now);
            Tasks.Add(Task);
            Series = CalendarBlock.CreateTaskSession(
                Task.Id, LastTuesday, SeriesStart, SeriesEnd, Clock.Now,
                RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
            Blocks.Add(Series);
            Calendar.ViewKind = CalendarViewKind.Today;
            Calendar.Reload();
        }

        public FakeClock Clock { get; } = new(Tuesday);

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public InMemorySessionOutcomeLedger Ledger { get; } = new();

        public InMemorySessionNoteRepository Notes { get; }

        public FlakyExceptions Exceptions { get; }

        public RecordingSink Notices { get; } = new();

        public CalendarService Service { get; }

        public CalendarViewModel Calendar { get; }

        public DailyListViewModel Daily => Calendar.Daily;

        public TaskItem Task { get; }

        public CalendarBlock Series { get; }

        public int Announcements { get; set; }

        public int Reloads { get; set; }

        public List<(CalendarBlockId Id, DateOnly Date)> DeskRequests { get; } = [];

        public CalendarBlock Stored => Blocks.GetById(Series.Id) ?? throw new InvalidOperationException("gone");

        public void MoveStored(DateOnly original, DateOnly date, TimeOnly start, TimeOnly end)
        {
            Exceptions.Upsert(OccurrenceException.Move(Series, original, date, start, end));
            Calendar.Reload();
            Announcements = 0;
        }

        public void SkipStored(DateOnly original)
        {
            Exceptions.Upsert(OccurrenceException.Skip(Series, original));
            Calendar.Reload();
            Announcements = 0;
        }

        /// <summary>Next Tuesday's occurrence moved onto today at 9:00 to 9:45, beside today's own.</summary>
        public void MoveNextTuesdayOntoToday() => MoveStored(NextTuesday, Tuesday, Nine, NineFortyFive);

        public void Show(DateOnly date)
        {
            Calendar.VisibleDate = date;
            Announcements = 0;
        }

        /// <summary>The series' rows on the list, wherever they are listed.</summary>
        public IReadOnlyList<DailyRowViewModel> SeriesRows()
            => Daily.ScheduledRows.Concat(Daily.CompletedRows).Where(row => row.BlockId == Series.Id).ToList();

        /// <summary>The series' row for the occurrence the series puts on <paramref name="original"/>.</summary>
        public DailyRowViewModel Row(DateOnly original) => Assert.Single(SeriesRows(), row => row.OriginalDate == original);
    }

    private static DateTimeOffset AsPickerDate(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue));

    // ---- Item 1: a row's times, chip and actions ----

    [Fact]
    public void AMovedRow_TakesItsOwnTimes_WearsTheMovedChip_AndOffersRestoreAndChangeTime()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();
        rig.MoveStored(Tuesday, Tuesday, new TimeOnly(18, 0), new TimeOnly(18, 45));

        var row = rig.Row(Tuesday);

        Assert.True(row.IsMoved);
        Assert.Equal((new TimeOnly(18, 0), new TimeOnly(18, 45)), (row.StartTime, row.EndTime));
        Assert.Equal("moved", row.OccurrenceChip);
        Assert.True(row.ShowRestoreAction);
        Assert.Equal("Restore to the schedule", row.RestoreActionName);
        Assert.True(row.ShowChangeTimeAction);
        Assert.False(row.ShowUnscheduleAction);
        Assert.Equal(
            "Morning run — 5 km, August 11, 6:00 – 6:45 PM, repeating task, moved",
            row.AccessibleName);
    }

    [Fact]
    public void AnOrdinaryRepeatingRow_OffersChangeTime_ButNeitherRestoreNorUnschedule_AndKeepsItsName()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();

        var row = rig.Row(Tuesday);

        Assert.False(row.IsMoved);
        Assert.False(row.IsSkipped);
        Assert.Null(row.OccurrenceChip);
        Assert.False(row.HasOccurrenceChip);
        Assert.False(row.ShowRestoreAction);
        Assert.True(row.ShowChangeTimeAction);
        Assert.NotNull(row.ScheduleEditor);
        Assert.False(row.ShowUnscheduleAction);
        Assert.Equal("Morning run — 5 km, August 11, 4:00 – 5:00 PM, repeating task", row.AccessibleName);
        Assert.Equal("Complete Morning run — 5 km", row.CompletionControlName);
    }

    [Fact]
    public void ADoneRepeatingRow_OffersNoChangeTime()
    {
        var rig = new Rig();
        rig.Calendar.SetOccurrenceDone(rig.Series.Id, Tuesday, done: true);

        var row = rig.Row(Tuesday);

        Assert.True(row.IsDone);
        Assert.False(row.ShowChangeTimeAction);
        Assert.Null(row.ScheduleEditor);
    }

    // ---- Item 2: Change time on a repeating row (the Daily route) ----

    [Fact]
    public void ChangeTime_OnARepeatingRow_MovesThatOccurrenceOnly_AndTheSeriesIsUnchanged()
    {
        var rig = new Rig();
        var editor = rig.Row(Tuesday).ScheduleEditor;
        Assert.NotNull(editor);
        Assert.Equal(AsPickerDate(Tuesday), editor.Date);
        Assert.Equal(SeriesStart.ToTimeSpan(), editor.Start);
        Assert.Equal(60, editor.DurationMinutes);

        editor.Date = AsPickerDate(Wednesday);
        editor.Start = Nine.ToTimeSpan();
        editor.DurationMinutes = 45;
        Assert.True(editor.Confirm());

        Assert.Null(editor.Error);
        Assert.Equal(1, rig.Announcements);
        Assert.Empty(rig.Notices.Messages);
        var moved = rig.Exceptions.Get(rig.Series.Id, Tuesday);
        Assert.Equal(
            (OccurrenceExceptionKind.Moved, Wednesday, Nine, NineFortyFive),
            (moved?.Kind, moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal(
            (LastTuesday, SeriesStart, SeriesEnd),
            (rig.Stored.Date, rig.Stored.StartTime, rig.Stored.EndTime));
        Assert.Equal([DayOfWeek.Tuesday], rig.Stored.Recurrence?.DaysOfWeek);
        Assert.Contains(
            rig.Service.GetOccurrences(NextTuesday, NextTuesday),
            o => o.Block.Id == rig.Series.Id && o.StartTime == SeriesStart);
        Assert.Empty(rig.SeriesRows());   // moved away from the day shown
    }

    [Fact]
    public void ChangeTime_OnAMovedRow_OpensWhereItSits_AndMovesTheOccurrenceItNames_NotTheDaysOwn()
    {
        var rig = new Rig();
        rig.MoveNextTuesdayOntoToday();
        var editor = rig.Row(NextTuesday).ScheduleEditor;
        Assert.NotNull(editor);
        Assert.Equal(AsPickerDate(Tuesday), editor.Date);
        Assert.Equal(Nine.ToTimeSpan(), editor.Start);
        Assert.Equal(45, editor.DurationMinutes);

        editor.Start = new TimeSpan(10, 0, 0);
        Assert.True(editor.Confirm());

        Assert.Equal(1, rig.Announcements);
        var moved = rig.Exceptions.Get(rig.Series.Id, NextTuesday);
        Assert.Equal((Tuesday, new TimeOnly(10, 0), new TimeOnly(10, 45)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Tuesday));
        Assert.Equal((SeriesStart, SeriesEnd), (rig.Row(Tuesday).StartTime, rig.Row(Tuesday).EndTime));
    }

    [Fact]
    public void ChangeTime_ClampsTheEndBeforeMidnight_AsTheOneOffPathDoes()
    {
        var rig = new Rig();
        var editor = rig.Row(Tuesday).ScheduleEditor;
        Assert.NotNull(editor);

        editor.Start = new TimeSpan(23, 30, 0);   // sixty minutes would cross midnight
        Assert.True(editor.Confirm());

        var moved = rig.Exceptions.Get(rig.Series.Id, Tuesday);
        Assert.Equal((Tuesday, new TimeOnly(23, 30), new TimeOnly(23, 59)), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
    }

    [Fact]
    public void ChangeTime_AMoveTheServiceRefuses_ShowsInTheFlyout_AndNothingIsAnnounced()
    {
        var rig = new Rig();
        var editor = rig.Row(Tuesday).ScheduleEditor;
        Assert.NotNull(editor);

        editor.Start = new TimeSpan(23, 59, 0);   // no room left before midnight
        Assert.False(editor.Confirm());

        Assert.Equal("A session must end after it starts.", editor.Error);
        Assert.Empty(rig.Notices.Messages);
        Assert.Equal(0, rig.Announcements);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Tuesday));
    }

    [Fact]
    public void ChangeTime_AStorageFailure_ShowsTheFlyoutsSentence_AndNothingIsAnnounced()
    {
        var rig = new Rig();
        var editor = rig.Row(Tuesday).ScheduleEditor;
        Assert.NotNull(editor);
        rig.Exceptions.FailWrites = true;

        editor.Start = Nine.ToTimeSpan();
        Assert.False(editor.Confirm());

        Assert.Equal(StorageSentence, editor.Error);
        Assert.DoesNotContain("locked", editor.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(rig.Notices.Messages);
        Assert.Equal(0, rig.Announcements);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Tuesday));
    }

    [Fact]
    public void ChangeTime_ToWhereTheOccurrenceAlreadySits_WritesNothing_AndAnnouncesNothing()
    {
        var rig = new Rig();
        var editor = rig.Row(Tuesday).ScheduleEditor;
        Assert.NotNull(editor);

        Assert.True(editor.Confirm());

        Assert.Null(editor.Error);
        Assert.Equal(0, rig.Announcements);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Tuesday));
    }

    [Fact]
    public void ChangeTime_WarnsOfAnotherOccurrenceOfTheSameSession_ButNeverOfTheOneBeingMoved()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();
        rig.MoveNextTuesdayOntoToday();
        var editor = rig.Row(Tuesday).ScheduleEditor;
        Assert.NotNull(editor);
        Assert.Null(editor.WarningText);   // at its own place: itself is never an overlap

        editor.Start = new TimeSpan(9, 15, 0);

        Assert.Equal("Overlaps Morning run — 5 km (9:00 – 9:45 AM).", editor.WarningText);

        var movedEditor = rig.Row(NextTuesday).ScheduleEditor;
        Assert.NotNull(movedEditor);
        Assert.Null(movedEditor.WarningText);
    }

    // ---- Items 2 to 5: the circle and the Desk act on the row's own occurrence ----

    [Fact]
    public void TickingAMovedRow_OnADayItsSeriesOccursOn_CompletesTheOccurrenceItNames_WithItsNote()
    {
        var rig = new Rig();
        rig.MoveNextTuesdayOntoToday();
        var moved = rig.Row(NextTuesday);
        moved.HandoffDraft = "Stopped at km 3";

        moved.ToggleDoneCommand.Execute(null);

        Assert.Empty(rig.Notices.Messages);
        Assert.Equal(1, rig.Announcements);
        Assert.NotNull(rig.Completions.Get(rig.Series.Id, NextTuesday));
        Assert.Null(rig.Completions.Get(rig.Series.Id, Tuesday));
        Assert.Equal("Stopped at km 3", rig.Notes.Get(rig.Series.Id, NextTuesday)?.Note);
        Assert.Null(rig.Notes.Get(rig.Series.Id, Tuesday));
        Assert.Equal([NextTuesday], rig.Ledger.GetForTask(rig.Task.Id).Select(record => record.OccurrenceDate));
        Assert.True(rig.Row(NextTuesday).IsDone);
        Assert.False(rig.Row(Tuesday).IsDone);
    }

    [Fact]
    public void UntickingAMovedRow_OnADayItsSeriesOccursOn_ReopensOnlyTheOccurrenceItNames()
    {
        var rig = new Rig();
        rig.MoveNextTuesdayOntoToday();
        rig.Service.SetOccurrenceCompletion(rig.Series.Id, Tuesday, completed: true, "Today's own note");
        rig.Service.SetOccurrenceCompletion(rig.Series.Id, NextTuesday, completed: true, "The moved one's note");
        rig.Calendar.Reload();
        rig.Announcements = 0;

        rig.Row(NextTuesday).ToggleDoneCommand.Execute(null);

        Assert.Equal(1, rig.Announcements);
        Assert.Null(rig.Completions.Get(rig.Series.Id, NextTuesday));
        Assert.Null(rig.Notes.Get(rig.Series.Id, NextTuesday));
        Assert.NotNull(rig.Completions.Get(rig.Series.Id, Tuesday));
        Assert.Equal("Today's own note", rig.Notes.Get(rig.Series.Id, Tuesday)?.Note);
        Assert.Equal([Tuesday], rig.Ledger.GetForTask(rig.Task.Id).Select(record => record.OccurrenceDate));

        rig.Row(Tuesday).ReopenCommand.Execute(null);

        Assert.Null(rig.Completions.Get(rig.Series.Id, Tuesday));
        Assert.Empty(rig.Ledger.GetForTask(rig.Task.Id));
    }

    [Fact]
    public void AMovedRow_OnADayItsSeriesDoesNotOccurOn_CanBeCompletedAndReopened()
    {
        var rig = new Rig();
        rig.MoveStored(NextTuesday, Wednesday, Nine, NineFortyFive);
        rig.Show(Wednesday);

        rig.Row(NextTuesday).ToggleDoneCommand.Execute(null);

        Assert.Empty(rig.Notices.Messages);
        Assert.NotNull(rig.Completions.Get(rig.Series.Id, NextTuesday));
        Assert.True(rig.Row(NextTuesday).IsDone);

        rig.Row(NextTuesday).ReopenCommand.Execute(null);

        Assert.Empty(rig.Notices.Messages);
        Assert.Null(rig.Completions.Get(rig.Series.Id, NextTuesday));
    }

    [Fact]
    public void EachRowsDesk_OpensOnItsOwnOccurrence()
    {
        var rig = new Rig();
        rig.MoveNextTuesdayOntoToday();

        rig.Row(NextTuesday).OpenDeskCommand.Execute(null);
        rig.Row(Tuesday).OpenDeskCommand.Execute(null);

        Assert.Equal([(rig.Series.Id, NextTuesday), (rig.Series.Id, Tuesday)], rig.DeskRequests);
    }

    [Fact]
    public void AMovedRowsDesk_OnADayItsSeriesDoesNotOccurOn_OpensOnItsOriginalDate()
    {
        var rig = new Rig();
        rig.MoveStored(NextTuesday, Wednesday, Nine, NineFortyFive);
        rig.Show(Wednesday);

        rig.Row(NextTuesday).OpenDeskCommand.Execute(null);

        Assert.Equal([(rig.Series.Id, NextTuesday)], rig.DeskRequests);
    }

    [Fact]
    public void TwoRowsOfOneSession_NameTheirCirclesWithTheirTimes_AndOneRowAloneKeepsItsName()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();
        Assert.Equal("Complete Morning run — 5 km", rig.Row(Tuesday).CompletionControlName);

        rig.MoveNextTuesdayOntoToday();

        Assert.Equal("Complete Morning run — 5 km, 9:00 – 9:45 AM", rig.Row(NextTuesday).CompletionControlName);
        Assert.Equal("Complete Morning run — 5 km, 4:00 – 5:00 PM", rig.Row(Tuesday).CompletionControlName);
        Assert.Equal(
            "Morning run — 5 km, August 11, 9:00 – 9:45 AM, repeating task, moved",
            rig.Row(NextTuesday).AccessibleName);
    }

    [Fact]
    public void TodaysOccurrenceMovedAway_HasNoRowToday_AndItsRestoreLivesAtTheDayItSitsOn()
    {
        var rig = new Rig();
        rig.MoveStored(Tuesday, Wednesday, Nine, NineFortyFive);

        Assert.Empty(rig.SeriesRows());

        rig.Show(Wednesday);
        var row = rig.Row(Tuesday);
        Assert.True(row.IsMoved);
        Assert.Equal(Wednesday, row.Date);
        Assert.True(row.ShowRestoreAction);

        row.RestoreOccurrenceCommand.Execute(null);

        Assert.Equal(1, rig.Announcements);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Tuesday));
        Assert.Empty(rig.SeriesRows());
    }

    // ---- Item 7: a skipped occurrence stays on the list, muted, for whatever day is shown ----

    [Fact]
    public void ASkippedOccurrence_OfAFutureDay_IsListedThatDay_WithTheChip_AndOnlyRestore()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();
        rig.SkipStored(NextTuesday);
        rig.Show(NextTuesday);

        var row = Assert.Single(rig.Daily.ScheduledRows);
        Assert.Equal(rig.Series.Id, row.BlockId);
        Assert.True(row.IsSkipped);
        Assert.Equal(NextTuesday, row.OriginalDate);
        Assert.Equal((SeriesStart, SeriesEnd), (row.StartTime, row.EndTime));
        Assert.Equal("skipped", row.OccurrenceChip);
        Assert.True(row.ShowRestoreAction);
        Assert.False(row.IsDone);
        Assert.False(row.ShowOccurrenceCheck);
        Assert.False(row.CanReopen);
        Assert.False(row.ShowChangeTimeAction);
        Assert.Null(row.ScheduleEditor);
        Assert.False(row.CanOpenDesk);
        Assert.False(row.CanEditRow);
        Assert.False(row.ShowUnscheduleAction);
        Assert.Equal(
            "Morning run — 5 km, August 18, 4:00 – 5:00 PM, repeating task, skipped",
            row.AccessibleName);
    }

    [Fact]
    public void ASkippedRow_IsLeftOutOfEveryCount()
    {
        var rig = new Rig();
        var other = TaskItem.Create("Lab report", rig.Clock.Now);
        rig.Tasks.Add(other);
        rig.Blocks.Add(CalendarBlock.CreateTaskSession(
            other.Id, Tuesday, new TimeOnly(11, 0), new TimeOnly(12, 0), rig.Clock.Now));

        rig.SkipStored(Tuesday);

        Assert.Equal(2, rig.Daily.ScheduledRows.Count);   // the skipped row is on the list
        Assert.Equal(1, rig.Daily.ScheduledCount);
        Assert.Equal("0 of 1 complete", rig.Daily.ProgressText);
        Assert.False(rig.Daily.IsScheduledEmpty);
        Assert.Equal(0, rig.Daily.CompletedCount);
    }

    [Fact]
    public void ADayWhoseOnlyOccurrenceIsSkipped_CountsNothing()
    {
        var rig = new Rig();

        rig.SkipStored(Tuesday);

        Assert.Single(rig.Daily.ScheduledRows);
        Assert.Equal(0, rig.Daily.ScheduledCount);
        Assert.True(rig.Daily.IsScheduledEmpty);
        Assert.False(rig.Daily.IsAllComplete);
        Assert.Equal("0 of 0 complete", rig.Daily.ProgressText);
    }

    [Fact]
    public void ACompletedOccurrenceSkippedAfterwards_IsNotCountedDone_AndHasNoCircle()
    {
        var rig = new Rig();
        rig.Service.SetOccurrenceCompletion(rig.Series.Id, Tuesday, completed: true);
        rig.Service.SkipOccurrence(rig.Series.Id, Tuesday);
        rig.Calendar.Reload();

        var row = Assert.Single(rig.Daily.ScheduledRows);
        Assert.True(row.IsSkipped);
        Assert.False(row.IsDone);
        Assert.False(row.ShowOccurrenceCheck);
        Assert.Empty(rig.Daily.CompletedRows);
        Assert.Equal("0 of 0 complete", rig.Daily.ProgressText);
    }

    [Fact]
    public void ASkippedRow_CannotBeTicked_EvenByItsCommand()
    {
        var rig = new Rig();
        rig.SkipStored(Tuesday);

        rig.Row(Tuesday).ToggleDoneCommand.Execute(null);

        Assert.Null(rig.Completions.Get(rig.Series.Id, Tuesday));
        Assert.Equal(0, rig.Announcements);
    }

    // ---- Restore ----

    [Fact]
    public void Restore_OnAMovedRow_PutsItBackWhereTheSeriesPutsIt_AndAnnouncesOnce()
    {
        var rig = new Rig();
        rig.MoveStored(Tuesday, Tuesday, new TimeOnly(18, 0), new TimeOnly(18, 45));

        rig.Row(Tuesday).RestoreOccurrenceCommand.Execute(null);

        Assert.Equal(1, rig.Announcements);
        Assert.Empty(rig.Notices.Messages);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Tuesday));
        var row = rig.Row(Tuesday);
        Assert.False(row.IsMoved);
        Assert.Equal((SeriesStart, SeriesEnd), (row.StartTime, row.EndTime));
        Assert.False(row.ShowRestoreAction);
    }

    [Fact]
    public void Restore_OnASkippedRow_BringsTheOccurrenceBack_AndAnnouncesOnce()
    {
        var rig = new Rig();
        rig.SkipStored(Tuesday);

        rig.Row(Tuesday).RestoreOccurrenceCommand.Execute(null);

        Assert.Equal(1, rig.Announcements);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Tuesday));
        var row = rig.Row(Tuesday);
        Assert.False(row.IsSkipped);
        Assert.True(row.ShowOccurrenceCheck);
        Assert.Equal(1, rig.Daily.ScheduledCount);
    }

    [Fact]
    public void Restore_OfARowRestoredElsewhereMeanwhile_AnnouncesNothing()
    {
        var rig = new Rig();
        rig.SkipStored(Tuesday);
        var row = rig.Row(Tuesday);
        rig.Exceptions.Remove(rig.Series.Id, Tuesday);   // elsewhere, while the row is on screen

        row.RestoreOccurrenceCommand.Execute(null);

        Assert.Equal(0, rig.Announcements);
        Assert.Empty(rig.Notices.Messages);
    }

    [Fact]
    public void Restore_AStorageFailure_IsReportedOnce_InTheGuardsWords_AndAnnouncesNothing()
    {
        var rig = new Rig();
        rig.SkipStored(Tuesday);
        rig.Exceptions.FailWrites = true;

        rig.Row(Tuesday).RestoreOccurrenceCommand.Execute(null);

        Assert.Equal([StorageSentence], rig.Notices.Messages);
        Assert.Equal(0, rig.Announcements);
        Assert.Equal(OccurrenceExceptionKind.Skip, rig.Exceptions.Get(rig.Series.Id, Tuesday)?.Kind);
    }

    [Fact]
    public void Restore_IsNotOfferedOnARowThatIsNeitherMovedNorSkipped_AndItsCommandDoesNothing()
    {
        var rig = new Rig();
        var row = rig.Row(Tuesday);
        rig.Reloads = 0;

        row.RestoreOccurrenceCommand.Execute(null);

        Assert.False(row.ShowRestoreAction);
        Assert.Equal(0, rig.Reloads);
        Assert.Equal(0, rig.Announcements);
        Assert.Empty(rig.Notices.Messages);
    }

    // ---- From the H1e review (M2 and N4): reload counts, and the paths no fact reached ----

    [Fact]
    public void ChangeTime_ThatMovesTheOccurrence_ReloadsOnce_AndAnnouncesOnce()
    {
        var rig = new Rig();
        var editor = rig.Row(Tuesday).ScheduleEditor;
        Assert.NotNull(editor);
        rig.Reloads = 0;

        editor.Start = Nine.ToTimeSpan();
        Assert.True(editor.Confirm());

        Assert.Equal((1, 1), (rig.Reloads, rig.Announcements));
    }

    [Fact]
    public void ChangeTime_ThatChangesNothing_NeitherReloadsNorAnnounces()
    {
        var rig = new Rig();
        var editor = rig.Row(Tuesday).ScheduleEditor;
        Assert.NotNull(editor);
        rig.Reloads = 0;

        Assert.True(editor.Confirm());

        Assert.Equal((0, 0), (rig.Reloads, rig.Announcements));
    }

    [Fact]
    public void Restore_OnAMovedRowAndOnASkippedRow_EachReloadsOnce_AndAnnouncesOnce()
    {
        var rig = new Rig();
        rig.MoveStored(Tuesday, Tuesday, new TimeOnly(18, 0), new TimeOnly(18, 45));
        rig.Reloads = 0;

        rig.Row(Tuesday).RestoreOccurrenceCommand.Execute(null);

        Assert.Equal((1, 1), (rig.Reloads, rig.Announcements));

        rig.SkipStored(Tuesday);
        rig.Reloads = 0;

        rig.Row(Tuesday).RestoreOccurrenceCommand.Execute(null);

        Assert.Equal((1, 1), (rig.Reloads, rig.Announcements));
    }

    [Fact]
    public void Restore_OfARowRestoredElsewhereMeanwhile_ReloadsOnce_SoTheRowIsCorrected()
    {
        var rig = new Rig();
        rig.SkipStored(Tuesday);
        var row = rig.Row(Tuesday);
        rig.Exceptions.Remove(rig.Series.Id, Tuesday);   // elsewhere, while the row is on screen
        rig.Reloads = 0;

        row.RestoreOccurrenceCommand.Execute(null);

        Assert.Equal((1, 0), (rig.Reloads, rig.Announcements));
        Assert.False(rig.Row(Tuesday).IsSkipped);
    }

    [Fact]
    public void Restore_OnADoneMovedRow_IsOffered_AndKeepsTheCompletionUnderTheOriginalDate()
    {
        var rig = new Rig();
        rig.MoveNextTuesdayOntoToday();
        rig.Calendar.SetOccurrenceDone(rig.Series.Id, NextTuesday, done: true);
        var row = rig.Row(NextTuesday);
        Assert.True(row.IsDone);
        Assert.True(row.ShowRestoreAction);
        rig.Announcements = 0;

        row.RestoreOccurrenceCommand.Execute(null);

        Assert.Equal(1, rig.Announcements);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, NextTuesday));
        Assert.NotNull(rig.Completions.Get(rig.Series.Id, NextTuesday));
        Assert.Null(rig.Completions.Get(rig.Series.Id, Tuesday));
    }

    [Fact]
    public void ChangeTime_BackToTheSeriesOwnDateAndTime_RestoresTheOccurrence_AndTheRowIsOrdinaryAgain()
    {
        var rig = new Rig();
        rig.MoveStored(Tuesday, Wednesday, Nine, NineFortyFive);
        rig.Show(Wednesday);
        var editor = rig.Row(Tuesday).ScheduleEditor;
        Assert.NotNull(editor);
        rig.Reloads = 0;

        editor.Date = AsPickerDate(Tuesday);
        editor.Start = SeriesStart.ToTimeSpan();
        editor.DurationMinutes = 60;
        Assert.True(editor.Confirm());

        Assert.Equal((1, 1), (rig.Reloads, rig.Announcements));
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Tuesday));
        rig.Show(Tuesday);
        var row = rig.Row(Tuesday);
        Assert.False(row.IsMoved);
        Assert.Null(row.OccurrenceChip);
        Assert.Equal((SeriesStart, SeriesEnd), (row.StartTime, row.EndTime));
    }

    [Fact]
    public void Reopen_OnACompletedThenSkippedRow_DoesNothing_AndKeepsTheCompletion()
    {
        var rig = new Rig();
        rig.Service.SetOccurrenceCompletion(rig.Series.Id, Tuesday, completed: true);
        rig.Service.SkipOccurrence(rig.Series.Id, Tuesday);
        rig.Calendar.Reload();
        rig.Announcements = 0;

        rig.Row(Tuesday).ReopenCommand.Execute(null);

        Assert.NotNull(rig.Completions.Get(rig.Series.Id, Tuesday));
        Assert.Equal(0, rig.Announcements);
        Assert.Empty(rig.Notices.Messages);
    }
}
