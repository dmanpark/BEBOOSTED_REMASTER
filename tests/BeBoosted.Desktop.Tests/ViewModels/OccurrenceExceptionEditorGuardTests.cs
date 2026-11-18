using System.Collections.Specialized;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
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
/// H1d's fix round, in the session editor: a Skip or Restore that changes nothing announces and
/// reloads nothing; a storage failure during either stays inline; unticking Repeats on a moved
/// occurrence converts from where it sits; and unticking then reticking Repeats on a stored move
/// puts the stored move back. Today is Tuesday, August 11, 2026; the series runs on Tuesdays from
/// August 4, 16:00 to 17:00.
/// </summary>
public sealed class OccurrenceExceptionEditorGuardTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;          // Tue Aug 11
    private static readonly DateOnly LastTuesday = Today.AddDays(-7);       // Tue Aug 4
    private static readonly DateOnly Thursday = Today.AddDays(2);           // Thu Aug 13
    private static readonly TimeOnly SeriesStart = new(16, 0);
    private static readonly TimeOnly SeriesEnd = new(17, 0);
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly NineFortyFive = new(9, 45);

    private const string StorageSentence = "Couldn't save — nothing was changed. Try again.";

    /// <summary>The exception store the service writes through, made to fail its writes on demand.</summary>
    private sealed class FlakyExceptions(IOccurrenceExceptionRepository inner) : IOccurrenceExceptionRepository
    {
        public const string RawText = "SQLite Error 5: 'database is locked'.";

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
                throw new SqliteException(RawText, 5);
            }
        }
    }

    /// <summary>One shared store of each kind; counts announcements and reloads.</summary>
    private sealed class Rig
    {
        public Rig()
        {
            Blocks.Tasks = Tasks;
            Exceptions = new FlakyExceptions(new InMemoryOccurrenceExceptionRepository(Blocks));
            var proposals = new InMemoryPlanningProposalRepository();
            var mutations = new InMemoryCalendarMutations(Blocks, Completions, Tasks, proposals, exceptions: Exceptions);
            Service = new CalendarService(
                Blocks, Completions, mutations, Tasks, Clock, mutations.Notes, mutations.Exceptions);
            var ranks = new InMemoryPrioritizationRepository();
            var planning = new PlanningService(
                proposals, new InboxQueryService(Tasks, Blocks), ranks, Service, mutations, Clock);
            Calendar = TestShell.CreateCalendarViewModel(
                new InMemorySettingsStore(), Clock, Tasks, Blocks, new InMemoryProjectRepository(),
                Service, planning, ranks, completions: Completions, exceptions: Exceptions);
            Calendar.DataChanged += () => Announcements++;
            // Every reload starts by clearing the days.
            Calendar.Days.CollectionChanged += (_, e) =>
            {
                if (e.Action == NotifyCollectionChangedAction.Reset)
                {
                    Reloads++;
                }
            };
            var task = TaskItem.Create("Morning run — 5 km", Clock.Now);
            Tasks.Add(task);
            Series = CalendarBlock.CreateTaskSession(
                task.Id, LastTuesday, SeriesStart, SeriesEnd, Clock.Now,
                RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
            Blocks.Add(Series);
        }

        public FakeClock Clock { get; } = new(Today);

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public FlakyExceptions Exceptions { get; }

        public CalendarService Service { get; }

        public CalendarViewModel Calendar { get; }

        public CalendarBlock Series { get; }

        public int Announcements { get; set; }

        public int Reloads { get; set; }

        public CalendarBlock Stored => Blocks.GetById(Series.Id) ?? throw new InvalidOperationException("gone");

        public void MoveStored(DateOnly original, DateOnly date, TimeOnly start, TimeOnly end)
            => Exceptions.Upsert(OccurrenceException.Move(Series, original, date, start, end));

        public void SkipStored(DateOnly original) => Exceptions.Upsert(OccurrenceException.Skip(Series, original));

        public SessionEditorViewModel Open(DateOnly original)
        {
            var editor = Calendar.OpenSessionEditorForBlock(Series.Id, original);
            Assert.NotNull(editor);
            Announcements = 0;
            Reloads = 0;
            return editor;
        }
    }

    private static DateTimeOffset AsPickerDate(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue));

    // ---- A write that changes nothing (review M1, first guard) ----

    [Fact]
    public void Skip_OfAnOccurrenceSkippedElsewhereMeanwhile_AnnouncesAndReloadsNothing()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);
        Assert.True(editor.ShowSkipAction);
        rig.SkipStored(Today);   // elsewhere, while the editor is open

        editor.SkipOccurrenceCommand.Execute(null);

        Assert.Equal(0, rig.Announcements);
        Assert.Equal(0, rig.Reloads);
        Assert.Null(editor.Error);
        Assert.Null(rig.Calendar.ActiveTaskEditor);
        Assert.Equal(OccurrenceExceptionKind.Skip, rig.Exceptions.Get(rig.Series.Id, Today)?.Kind);
    }

    [Fact]
    public void Restore_OfAnOccurrenceRestoredElsewhereMeanwhile_AnnouncesAndReloadsNothing()
    {
        var rig = new Rig();
        rig.SkipStored(Today);
        var editor = rig.Open(Today);
        Assert.True(editor.ShowRestoreAction);
        rig.Exceptions.Remove(rig.Series.Id, Today);   // elsewhere, while the editor is open

        editor.RestoreOccurrenceCommand.Execute(null);

        Assert.Equal(0, rig.Announcements);
        Assert.Equal(0, rig.Reloads);
        Assert.Null(editor.Error);
        Assert.Null(rig.Calendar.ActiveTaskEditor);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Today));
    }

    // ---- A storage failure (review M1, second guard) ----

    [Fact]
    public void AStorageFailureDuringSkip_ShowsTheInlineSentence_AndKeepsTheEditorOpen()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);
        rig.Exceptions.FailWrites = true;

        editor.SkipOccurrenceCommand.Execute(null);

        Assert.Equal(StorageSentence, editor.Error);
        Assert.DoesNotContain("SQLite", editor.Error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("locked", editor.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Same(editor, rig.Calendar.ActiveTaskEditor);
        Assert.Equal(0, rig.Announcements);
        Assert.Null(rig.Exceptions.Get(rig.Series.Id, Today));
    }

    [Fact]
    public void AStorageFailureDuringRestore_ShowsTheInlineSentence_AndKeepsTheEditorOpen()
    {
        var rig = new Rig();
        rig.SkipStored(Today);
        var editor = rig.Open(Today);
        rig.Exceptions.FailWrites = true;

        editor.RestoreOccurrenceCommand.Execute(null);

        Assert.Equal(StorageSentence, editor.Error);
        Assert.DoesNotContain("SQLite", editor.Error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("locked", editor.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Same(editor, rig.Calendar.ActiveTaskEditor);
        Assert.Equal(0, rig.Announcements);
        Assert.Equal(OccurrenceExceptionKind.Skip, rig.Exceptions.Get(rig.Series.Id, Today)?.Kind);
    }

    // ---- Unticking Repeats (review N5, controller's ruling) ----

    [Fact]
    public void UntickingRepeats_OnAMovedOccurrence_PrefillsTheOneOffFromWhereItSitsNow()
    {
        var rig = new Rig();
        rig.MoveStored(Today, Thursday, Nine, NineFortyFive);
        var editor = rig.Open(Today);

        editor.Schedule.RepeatsWeekly = false;

        Assert.Equal(AsPickerDate(Thursday), editor.Schedule.Date);
        Assert.Equal(Nine.ToTimeSpan(), editor.Schedule.Start);
        Assert.Equal(NineFortyFive.ToTimeSpan(), editor.Schedule.End);
    }

    [Fact]
    public void UntickingRepeats_OnAnOrdinaryOccurrence_StillPrefillsItsOriginalDateAndTheSeriesTimes()
    {
        var rig = new Rig();
        var editor = rig.Open(Today);

        editor.Schedule.RepeatsWeekly = false;

        Assert.Equal(AsPickerDate(Today), editor.Schedule.Date);
        Assert.Equal(SeriesStart.ToTimeSpan(), editor.Schedule.Start);
        Assert.Equal(SeriesEnd.ToTimeSpan(), editor.Schedule.End);
    }

    // ---- Unticking and reticking Repeats on a stored move (review N2; H1e's ruling R3) ----

    /// <summary>
    /// Turning Repeats off and on again changes nothing about the move: the section comes back
    /// with Move ticked and its three fields as stored, the series fields are the series' own
    /// again, the editor is clean, and Save leaves the occurrence where it sits and the series as
    /// it was.
    /// </summary>
    [Fact]
    public void UntickingThenReticking_RepeatsOnAStoredMove_PutsTheStoredMoveBack_AndSaveKeepsIt()
    {
        var rig = new Rig();
        rig.MoveStored(Today, Thursday, Nine, NineFortyFive);
        var editor = rig.Open(Today);

        editor.Schedule.RepeatsWeekly = false;
        editor.Schedule.RepeatsWeekly = true;

        Assert.True(editor.ShowOccurrenceSection);
        Assert.True(editor.ShowMoveOption);
        Assert.True(editor.IsMovingOccurrence);
        Assert.True(editor.ShowMoveFields);
        Assert.Equal(
            (AsPickerDate(Thursday), Nine.ToTimeSpan(), NineFortyFive.ToTimeSpan()),
            (editor.MoveDate, editor.MoveStart, editor.MoveEnd));
        Assert.Equal("moved", editor.OccurrenceChip);
        Assert.True(editor.ShowSkipAction);
        Assert.Equal(AsPickerDate(LastTuesday), editor.Schedule.Date);
        Assert.Equal(SeriesStart.ToTimeSpan(), editor.Schedule.Start);
        Assert.Equal(SeriesEnd.ToTimeSpan(), editor.Schedule.End);
        Assert.False(editor.IsDirty);

        editor.SaveCommand.Execute(null);

        Assert.Null(editor.Error);
        Assert.Equal(0, rig.Announcements); // H3e: a Save with nothing changed writes and announces nothing
        Assert.Null(rig.Calendar.ActiveTaskEditor);
        var moved = rig.Exceptions.Get(rig.Series.Id, Today);
        Assert.Equal((Thursday, Nine, NineFortyFive), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
        Assert.Equal((LastTuesday, SeriesStart, SeriesEnd), (rig.Stored.Date, rig.Stored.StartTime, rig.Stored.EndTime));
        Assert.Equal([DayOfWeek.Tuesday], rig.Stored.Recurrence?.DaysOfWeek);
        Assert.DoesNotContain(
            rig.Service.GetOccurrences(Today, Today),
            o => o.Block.Id == rig.Series.Id);
    }

    /// <summary>
    /// A move field changed before Repeats was unticked does not survive the round trip either:
    /// the re-tick brings back what is stored.
    /// </summary>
    [Fact]
    public void Reticking_RepeatsOnAStoredMove_BringsBackTheStoredFields_EvenAfterOneWasChanged()
    {
        var rig = new Rig();
        rig.MoveStored(Today, Thursday, Nine, NineFortyFive);
        var editor = rig.Open(Today);
        editor.MoveStart = new TimeSpan(10, 0, 0);
        Assert.True(editor.IsDirty);

        editor.Schedule.RepeatsWeekly = false;
        editor.Schedule.RepeatsWeekly = true;

        Assert.True(editor.IsMovingOccurrence);
        Assert.Equal(
            (AsPickerDate(Thursday), Nine.ToTimeSpan(), NineFortyFive.ToTimeSpan()),
            (editor.MoveDate, editor.MoveStart, editor.MoveEnd));
        Assert.False(editor.IsDirty);
    }
}
