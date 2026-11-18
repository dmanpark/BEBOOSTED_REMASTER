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
/// H8 (owner's ruling, 2026-11-16, D2): turning Repeats off and on again in the session editor
/// changes nothing about the opened occurrence's stored completion, as it changes nothing about
/// its stored move. A completion staged in the editor is not brought back. Today is Tuesday
/// 11 August 2026; the series runs on Tuesdays from 4 August, 16:00 to 17:00.
/// </summary>
public sealed class RepeatsRetickKeepsCompletionTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);    // Thu Aug 13
    private const string Handoff = "stopped at the second proof";

    private sealed class HandClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(Tuesday.ToDateTime(new TimeOnly(14, 10)));

        public DateOnly Today => Tuesday;
    }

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
                tasks: Tasks, blocks: Blocks, projects: new InMemoryProjectRepository(),
                completions: Completions, outcomeLedger: Outcomes, notes: Notes, clock: Clock,
                exceptions: Exceptions);
            Calendar.ViewKind = CalendarViewKind.Week;
            Calendar.VisibleDate = Tuesday;
            Task = TaskItem.Create("Morning run", Clock.Now, estimatedDuration: TimeSpan.FromMinutes(60));
            Tasks.Add(Task);
            Series = CalendarBlock.CreateTaskSession(
                Task.Id, Tuesday.AddDays(-7), new TimeOnly(16, 0), new TimeOnly(17, 0), Clock.Now,
                RecurrenceRule.Weekly(1, DayOfWeek.Tuesday, DayOfWeek.Thursday));
            Blocks.Add(Series);
            Calendar.Reload();
            Calendar.DataChanged += () => Announcements++;
        }

        public HandClock Clock { get; } = new();

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public InMemorySessionOutcomeLedger Outcomes { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public InMemorySessionNoteRepository Notes { get; }

        public ShellViewModel Shell { get; }

        public CalendarViewModel Calendar => Shell.Calendar;

        public TaskItem Task { get; }

        public CalendarBlock Series { get; }

        public int Announcements { get; set; }

        /// <summary>Completes the occurrence on the Week with a handoff note: completion, ledger row, note.</summary>
        public void CompleteWithNote(DateOnly original)
        {
            var block = Calendar.Days.SelectMany(day => day.Blocks)
                .Single(b => b.Id == Series.Id && b.OriginalDate == original);
            block.HandoffDraft = Handoff;
            block.ToggleOccurrenceDoneCommand.Execute(null);
            Assert.NotNull(Completions.Get(Series.Id, original));
            Assert.Single(Outcomes.GetForTask(Task.Id));
            Assert.Equal(Handoff, Notes.Get(Series.Id, original)?.Note);
        }

        public SessionEditorViewModel Open(DateOnly original)
        {
            Calendar.OpenTaskEditorForBlock(Series.Id, original);
            var editor = Assert.IsType<SessionEditorViewModel>(Calendar.ActiveTaskEditor);
            Announcements = 0;
            return editor;
        }

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    private static void AssertStoredCompletionIntact(Rig rig, DateOnly original)
    {
        Assert.NotNull(rig.Completions.Get(rig.Series.Id, original));
        Assert.Single(rig.Outcomes.GetForTask(rig.Task.Id));
        Assert.Equal(Handoff, rig.Notes.Get(rig.Series.Id, original)?.Note);
    }

    [Fact]
    public void ACompletedOccurrence_AfterRepeatsOffAndOn_StaysCompleted_Clean_AndSaveKeepsAllThree()
    {
        using var rig = new Rig();
        rig.CompleteWithNote(Thursday);
        var ledgerBefore = rig.Calendar.Ledger.Entries.Count;
        var editor = rig.Open(Thursday);
        Assert.True(editor.IsOccurrenceCompleted);

        editor.Schedule.RepeatsWeekly = false;
        editor.Schedule.RepeatsWeekly = true;

        Assert.True(editor.IsOccurrenceCompleted);
        Assert.False(editor.IsDirty);

        editor.SaveCommand.Execute(null);

        AssertStoredCompletionIntact(rig, Thursday);
        Assert.Equal(0, rig.Announcements);
        Assert.Equal(ledgerBefore, rig.Calendar.Ledger.Entries.Count);
    }

    [Fact]
    public void ACompletedMovedOccurrence_AfterRepeatsOffAndOn_KeepsTheMoveAndTheCompletion()
    {
        using var rig = new Rig();
        rig.CompleteWithNote(Thursday);
        rig.Exceptions.Upsert(OccurrenceException.Move(
            rig.Series, Thursday, Thursday.AddDays(1), new TimeOnly(9, 0), new TimeOnly(9, 45)));
        var editor = rig.Open(Thursday);
        Assert.True(editor.IsOccurrenceCompleted);
        Assert.True(editor.IsMovingOccurrence);

        editor.Schedule.RepeatsWeekly = false;
        editor.Schedule.RepeatsWeekly = true;

        Assert.True(editor.IsOccurrenceCompleted);
        Assert.True(editor.IsMovingOccurrence);
        Assert.False(editor.IsDirty);

        editor.SaveCommand.Execute(null);

        AssertStoredCompletionIntact(rig, Thursday);
        Assert.NotNull(rig.Exceptions.Get(rig.Series.Id, Thursday));
        Assert.Equal(0, rig.Announcements);
    }

    [Fact]
    public void AStagedCompletion_IsNotBroughtBackByRepeatsOffAndOn_AndSaveDoesNotCompleteIt()
    {
        using var rig = new Rig();
        var editor = rig.Open(Thursday);
        editor.IsOccurrenceCompleted = true; // staged, then abandoned by the untick

        editor.Schedule.RepeatsWeekly = false;
        editor.Schedule.RepeatsWeekly = true;

        Assert.False(editor.IsOccurrenceCompleted);

        editor.SaveCommand.Execute(null);

        Assert.Null(rig.Completions.Get(rig.Series.Id, Thursday));
    }

    [Fact]
    public void AStagedUntick_IsNotBroughtBackEither_TheStoredCompletionIs()
    {
        using var rig = new Rig();
        rig.CompleteWithNote(Thursday);
        var editor = rig.Open(Thursday);
        editor.IsOccurrenceCompleted = false; // staged, then abandoned by the untick

        editor.Schedule.RepeatsWeekly = false;
        editor.Schedule.RepeatsWeekly = true;

        Assert.True(editor.IsOccurrenceCompleted);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void AnUncompletedOccurrence_AfterRepeatsOffAndOn_StaysUncompleted()
    {
        using var rig = new Rig();
        var editor = rig.Open(Thursday);

        editor.Schedule.RepeatsWeekly = false;
        editor.Schedule.RepeatsWeekly = true;

        Assert.False(editor.IsOccurrenceCompleted);
        Assert.False(editor.IsDirty);
        editor.SaveCommand.Execute(null);
        Assert.Null(rig.Completions.Get(rig.Series.Id, Thursday));
    }
}
