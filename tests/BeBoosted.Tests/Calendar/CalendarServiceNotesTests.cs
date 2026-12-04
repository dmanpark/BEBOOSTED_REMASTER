using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Planning;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// Handoff notes travel with outcomes: written in the same transaction as the outcome or
/// occurrence completion, removed or re-keyed wherever the session's ledger row is, and
/// read back as the note of the latest earlier session of the same task.
/// </summary>
public sealed class CalendarServiceNotesTests : IDisposable
{
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now { get; set; }

        public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);
    }

    /// <summary>Friday, November 6, 2026.</summary>
    private static readonly DateOnly Date = new(2026, 11, 6);

    private static readonly TimeOnly Nine = new(9, 0);

    private readonly TempDatabase _database = new();
    private readonly FixedClock _clock = new();
    private readonly SqliteTaskRepository _tasks;
    private readonly SqliteCalendarBlockRepository _blocks;
    private readonly SqliteOccurrenceCompletionRepository _completions;
    private readonly SqliteSessionOutcomeLedger _ledger;
    private readonly SqliteSessionNoteRepository _notes;
    private readonly CalendarService _service;

    public CalendarServiceNotesTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());

        // Pinned from local wall time, so every date below is the same day in any zone.
        _clock.Now = new DateTimeOffset(Date.ToDateTime(new TimeOnly(14, 10)));
        _tasks = new SqliteTaskRepository(_database.Factory);
        _blocks = new SqliteCalendarBlockRepository(_database.Factory);
        _completions = new SqliteOccurrenceCompletionRepository(_database.Factory);
        _ledger = new SqliteSessionOutcomeLedger(_database.Factory);
        _notes = new SqliteSessionNoteRepository(_database.Factory);
        _service = CreateService(new SqliteCalendarMutations(_database.Factory));
    }

    // ---- A note is written with the outcome ----

    [Theory]
    [InlineData(BlockOutcome.Done)]
    [InlineData(BlockOutcome.NeedsMoreTime)]
    [InlineData(BlockOutcome.DidntHappen)]
    public void RecordOutcome_WithANote_PersistsItForThatSession(BlockOutcome outcome)
    {
        var task = AddTask("Proof set");
        var block = AddSession(task, Date, Nine);

        _service.RecordOutcome(
            block.Id, outcome, handoffNote: "  stopped at §2.3, the proof needs the lemma  ");

        var note = Assert.Single(_notes.GetForBlock(block.Id));
        Assert.Equal(Date, note.OccurrenceDate);
        Assert.Equal("stopped at §2.3, the proof needs the lemma", note.Note);
        Assert.Equal(_clock.Now, note.WrittenAt);
        Assert.Equal(outcome, _blocks.GetById(block.Id)!.Outcome);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void RecordOutcome_WithABlankNote_WritesNoNote_AndStillRecordsTheOutcome(string? blank)
    {
        var task = AddTask("Proof set");
        var block = AddSession(task, Date, Nine);

        _service.RecordOutcome(block.Id, BlockOutcome.Done, handoffNote: blank);

        Assert.Empty(_notes.GetForBlock(block.Id));
        Assert.Equal(BlockOutcome.Done, _blocks.GetById(block.Id)!.Outcome);
        Assert.Single(_ledger.GetForTask(task.Id));
    }

    [Fact]
    public void RecordingAgainWithABlankNote_LeavesTheStoredNoteAlone()
    {
        var task = AddTask("Proof set");
        var block = AddSession(task, Date, Nine);
        _service.RecordOutcome(
            block.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(30), "first pass done");
        var writtenAt = _clock.Now;
        _clock.Now = _clock.Now.AddMinutes(20);

        _service.RecordOutcome(block.Id, BlockOutcome.Done, handoffNote: "   ");

        var note = Assert.Single(_notes.GetForBlock(block.Id));
        Assert.Equal("first pass done", note.Note);
        Assert.Equal(writtenAt, note.WrittenAt);
    }

    [Fact]
    public void RecordingAgainWithANewNote_ReplacesTheStoredOne()
    {
        var task = AddTask("Proof set");
        var block = AddSession(task, Date, Nine);
        _service.RecordOutcome(
            block.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(30), "first pass done");
        _clock.Now = _clock.Now.AddMinutes(20);

        _service.RecordOutcome(block.Id, BlockOutcome.Done, handoffNote: "all of it, check §3");

        var note = Assert.Single(_notes.GetForBlock(block.Id));
        Assert.Equal("all of it, check §3", note.Note);
        Assert.Equal(_clock.Now, note.WrittenAt);
    }

    [Fact]
    public void RecordOutcome_WithAnOverLengthNote_RecordsNoOutcome()
    {
        var task = AddTask("Proof set");
        var block = AddSession(task, Date, Nine);
        var tooLong = new string('x', SessionNote.MaxLength + 1);

        var error = Assert.Throws<DomainException>(() => _service.RecordOutcome(
            block.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(30), tooLong));

        Assert.Equal("A handoff note is one line — keep it under 280 characters.", error.Message);
        Assert.Equal(BlockOutcome.None, _blocks.GetById(block.Id)!.Outcome);
        Assert.Equal(TimeSpan.FromMinutes(60), _tasks.GetById(task.Id)!.EstimatedDuration);
        Assert.Empty(_ledger.GetForTask(task.Id));
        Assert.Empty(_notes.GetForBlock(block.Id));
    }

    [Fact]
    public void SetOccurrenceCompletion_WithAnOverLengthNote_CompletesNothing()
    {
        var (task, series) = AddFridaySeries();
        var tooLong = new string('x', SessionNote.MaxLength + 1);

        var error = Assert.Throws<DomainException>(() => _service.SetOccurrenceCompletion(
            series.Id, Date, completed: true, tooLong));

        Assert.Equal("A handoff note is one line — keep it under 280 characters.", error.Message);
        Assert.False(_service.IsOccurrenceCompleted(series.Id, Date));
        Assert.Empty(_ledger.GetForTask(task.Id));
        Assert.Empty(_notes.GetForBlock(series.Id));
    }

    // ---- Repeating occurrences carry their own notes ----

    [Fact]
    public void RepeatingOccurrences_CarryIndependentNotes()
    {
        var (_, series) = AddFridaySeries();

        Assert.True(_service.SetOccurrenceCompletion(
            series.Id, Date.AddDays(-7), completed: true, "read chapter 1"));
        Assert.True(_service.SetOccurrenceCompletion(
            series.Id, Date, completed: true, "read chapter 2"));

        Assert.Equal(2, _notes.GetForBlock(series.Id).Count);
        Assert.Equal("read chapter 1", _notes.Get(series.Id, Date.AddDays(-7))!.Note);
        Assert.Equal("read chapter 2", _notes.Get(series.Id, Date)!.Note);
    }

    [Fact]
    public void CompletingAnAlreadyCompleteOccurrence_WithANote_IsAQuietNoOp()
    {
        var (_, series) = AddFridaySeries();
        Assert.True(_service.SetOccurrenceCompletion(series.Id, Date, completed: true));

        var changed = _service.SetOccurrenceCompletion(
            series.Id, Date, completed: true, "a thought after the fact");

        Assert.False(changed);
        Assert.Empty(_notes.GetForBlock(series.Id));
    }

    [Fact]
    public void ReopeningThroughSetOccurrenceCompletion_IgnoresTheNoteGiven()
    {
        var (_, series) = AddFridaySeries();
        Assert.True(_service.SetOccurrenceCompletion(series.Id, Date, completed: true));

        Assert.True(_service.SetOccurrenceCompletion(
            series.Id, Date, completed: false, "this note is ignored"));

        Assert.Empty(_notes.GetForBlock(series.Id));
    }

    // ---- A note exists only for a resolved session ----

    [Fact]
    public void ClearingAnOutcome_RemovesItsNote()
    {
        var task = AddTask("Proof set");
        var block = AddSession(task, Date, Nine);
        _service.RecordOutcome(block.Id, BlockOutcome.Done, handoffNote: "stopped at §2.3");
        Assert.Single(_notes.GetForBlock(block.Id));

        Assert.True(_service.ClearSessionOutcome(block.Id));

        Assert.Empty(_notes.GetForBlock(block.Id));
    }

    [Fact]
    public void ReopeningAnOccurrence_RemovesItsNote_AndOnlyItsNote()
    {
        var (_, series) = AddFridaySeries();
        _service.SetOccurrenceCompletion(series.Id, Date.AddDays(-7), completed: true, "read chapter 1");
        _service.SetOccurrenceCompletion(series.Id, Date, completed: true, "read chapter 2");

        Assert.True(_service.ReopenOccurrence(series.Id, Date));

        var kept = Assert.Single(_notes.GetForBlock(series.Id));
        Assert.Equal(Date.AddDays(-7), kept.OccurrenceDate);
    }

    [Fact]
    public void ReopeningTheTask_RemovesTheNotesOfTheSessionsItReopens_AndKeepsTheRest()
    {
        var task = AddTask("Proof set");
        var done = AddSession(task, Date.AddDays(-2), Nine);
        var missed = AddSession(task, Date.AddDays(-1), Nine);
        _service.RecordOutcome(done.Id, BlockOutcome.Done, handoffNote: "stopped at §2.3");
        _service.RecordOutcome(missed.Id, BlockOutcome.DidntHappen, handoffNote: "sick, try Monday");
        Assert.True(_service.CompleteTask(task.Id));

        Assert.True(_service.ReopenTask(task.Id));

        Assert.Empty(_notes.GetForBlock(done.Id));
        Assert.Equal("sick, try Monday", Assert.Single(_notes.GetForBlock(missed.Id)).Note);
    }

    [Fact]
    public void SavingTheDetailsOfAnOpenTask_KeepsItsSessionsDoneOutcomesLedgerRowsAndHandoffNotes()
    {
        var task = AddTask("Proof set");
        var done = AddSession(task, Date.AddDays(-2), Nine);
        AddSession(task, Date.AddDays(2), Nine);
        _service.RecordOutcome(done.Id, BlockOutcome.Done, handoffNote: "stopped at §2.3");
        var deadline = Date.AddDays(10);

        // The whole-task editor sends its Completed box on every save.
        _service.UpdateTaskDetails(
            task.Id,
            new TaskDetailsRequest(task.Title, task.ProjectId, deadline, task.EstimatedDuration, task.SectionItemId),
            new TaskCompletionRequest(Date, Completed: false));

        Assert.Multiple(
            () => Assert.Equal(deadline, _tasks.GetById(task.Id)!.Deadline),
            () => Assert.Equal(BlockOutcome.Done, _blocks.GetById(done.Id)!.Outcome),
            () => Assert.Equal(done.Id, Assert.Single(_ledger.GetForTask(task.Id)).BlockId),
            () => Assert.Equal("stopped at §2.3", Assert.Single(_notes.GetForBlock(done.Id)).Note));
    }

    [Fact]
    public void SavingTheDetailsOfACompletedTask_StillCompleted_ChangesNoSession()
    {
        var task = AddTask("Proof set");
        var done = AddSession(task, Date.AddDays(-2), Nine);
        var cleared = AddSession(task, Date.AddDays(-1), Nine);
        _service.RecordOutcome(done.Id, BlockOutcome.Done, handoffNote: "stopped at §2.3");
        Assert.True(_service.CompleteTask(task.Id));
        Assert.True(_service.ClearSessionOutcome(cleared.Id));
        var deadline = Date.AddDays(10);

        _service.UpdateTaskDetails(
            task.Id,
            new TaskDetailsRequest(task.Title, task.ProjectId, deadline, task.EstimatedDuration, task.SectionItemId),
            new TaskCompletionRequest(Date, Completed: true));

        Assert.Multiple(
            () => Assert.Equal(deadline, _tasks.GetById(task.Id)!.Deadline),
            () => Assert.Equal(BlockOutcome.None, _blocks.GetById(cleared.Id)!.Outcome),
            () => Assert.Equal(done.Id, Assert.Single(_ledger.GetForTask(task.Id)).BlockId));
    }

    [Fact]
    public void TheSessionEditorReopeningAnOccurrence_RemovesItsNote()
    {
        var (task, series) = AddFridaySeries();
        _service.SetOccurrenceCompletion(series.Id, Date, completed: true, "read chapter 2");
        Assert.Single(_notes.GetForBlock(series.Id));

        _service.UpdateSessionSchedule(
            task.Id, series.Id,
            new TaskScheduleRequest(series.Date, series.StartTime, series.EndTime, series.Recurrence),
            new TaskCompletionRequest(Date, Completed: false));

        Assert.Empty(_notes.GetForBlock(series.Id));
    }

    [Fact]
    public void ConvertingAResolvedOneOffToRepeating_RemovesItsNote()
    {
        var task = AddTask("Proof set");
        var block = AddSession(task, Date, Nine);
        _service.RecordOutcome(block.Id, BlockOutcome.Done, handoffNote: "stopped at §2.3");
        Assert.Single(_notes.GetForBlock(block.Id));

        // A new anchor date too, so the note must be found under the date it was written on.
        _service.UpdateSessionSchedule(
            task.Id, block.Id,
            new TaskScheduleRequest(
                Date.AddDays(7), Nine, new TimeOnly(10, 0),
                RecurrenceRule.Weekly(1, DayOfWeek.Friday)));

        Assert.Empty(_notes.GetForBlock(block.Id));
    }

    [Fact]
    public void ARepeatingScheduleEdit_RemovesTheNotesOfOccurrencesThatNoLongerExist()
    {
        var (task, series) = AddFridaySeries();
        _service.SetOccurrenceCompletion(series.Id, Date, completed: true, "read chapter 2");
        Assert.Single(_notes.GetForBlock(series.Id));

        // Fridays become Mondays: the completed Friday occurrence no longer exists.
        _service.UpdateSessionSchedule(
            task.Id, series.Id,
            new TaskScheduleRequest(
                Date.AddDays(-4), Nine, new TimeOnly(10, 0),
                RecurrenceRule.Weekly(1, DayOfWeek.Monday)));

        Assert.Empty(_notes.GetForBlock(series.Id));
    }

    [Fact]
    public void UnschedulingASession_DeletesItsNotes()
    {
        var task = AddTask("Proof set");
        var block = AddSession(task, Date, Nine);
        _service.RecordOutcome(block.Id, BlockOutcome.Done, handoffNote: "stopped at §2.3");
        Assert.Single(_notes.GetForBlock(block.Id));

        _service.UnscheduleSession(block.Id);

        Assert.Empty(_notes.GetForBlock(block.Id));
    }

    [Fact]
    public void DeletingTheTask_DeletesTheNotesOfItsSessions()
    {
        var (task, series) = AddFridaySeries();
        _service.SetOccurrenceCompletion(series.Id, Date, completed: true, "read chapter 2");
        Assert.Single(_notes.GetForTask(task.Id));

        _service.DeleteTask(task.Id);

        Assert.Empty(_notes.GetForBlock(series.Id));
    }

    // ---- A moved session's note follows it ----

    [Theory]
    [InlineData(nameof(CalendarService.MoveBlock))]
    [InlineData(nameof(CalendarService.RescheduleSession))]
    [InlineData(nameof(CalendarService.UpdateSessionSchedule))]
    public void MovingAResolvedSession_CarriesItsNoteToTheNewDate(string move)
    {
        var task = AddTask("Proof set");
        var block = AddSession(task, Date, Nine);
        _service.RecordOutcome(block.Id, BlockOutcome.Done, handoffNote: "stopped at §2.3");
        var writtenAt = _clock.Now;
        _clock.Now = _clock.Now.AddHours(1);
        var target = Date.AddDays(3);

        switch (move)
        {
            case nameof(CalendarService.MoveBlock):
                _service.MoveBlock(block.Id, target, new TimeOnly(13, 0));
                break;
            case nameof(CalendarService.RescheduleSession):
                _service.RescheduleSession(
                    block.Id, target, new TimeOnly(13, 0), TimeSpan.FromMinutes(90));
                break;
            default:
                _service.UpdateSessionSchedule(
                    task.Id, block.Id,
                    new TaskScheduleRequest(target, new TimeOnly(13, 0), new TimeOnly(14, 0), null));
                break;
        }

        var note = Assert.Single(_notes.GetForBlock(block.Id));
        Assert.Equal(target, note.OccurrenceDate);
        Assert.Equal("stopped at §2.3", note.Note);
        Assert.Equal(writtenAt, note.WrittenAt);
    }

    // ---- The handoff waiting for a session ----

    [Fact]
    public void GetHandoffFor_ReturnsTheLatestEarlierNote_AndIgnoresLaterSessions()
    {
        var task = AddTask("Proof set");
        var first = AddSession(task, Date.AddDays(-4), Nine);
        var second = AddSession(task, Date.AddDays(-2), Nine);
        var asked = AddSession(task, Date, Nine);
        var ahead = AddSession(task, Date.AddDays(3), Nine);
        _service.RecordOutcome(first.Id, BlockOutcome.Done, handoffNote: "read the setup");
        _service.RecordOutcome(second.Id, BlockOutcome.Done, handoffNote: "stopped at §2.3");
        _service.RecordOutcome(ahead.Id, BlockOutcome.Done, handoffNote: "finished early");

        var handoff = _service.GetHandoffFor(asked.Id, Date);

        Assert.NotNull(handoff);
        Assert.Equal(second.Id, handoff.BlockId);
        Assert.Equal("stopped at §2.3", handoff.Note);
    }

    [Fact]
    public void GetHandoffFor_OrdersByCalendarTime_NotByWhenTheNoteWasWritten()
    {
        var task = AddTask("Proof set");
        var older = AddSession(task, Date.AddDays(-4), Nine);
        var newer = AddSession(task, Date.AddDays(-2), Nine);
        var asked = AddSession(task, Date, Nine);

        // The earlier session's note is written last.
        _service.RecordOutcome(newer.Id, BlockOutcome.Done, handoffNote: "from the newer session");
        _clock.Now = _clock.Now.AddHours(2);
        _service.RecordOutcome(older.Id, BlockOutcome.Done, handoffNote: "from the older session");

        Assert.Equal("from the newer session", _service.GetHandoffFor(asked.Id, Date)?.Note);
    }

    [Fact]
    public void GetHandoffFor_OnTheSameDay_ComparesStartTimes()
    {
        var task = AddTask("Proof set");
        var morning = AddSession(task, Date, Nine);
        var asked = AddSession(task, Date, new TimeOnly(13, 0));
        var evening = AddSession(task, Date, new TimeOnly(18, 0));
        _service.RecordOutcome(morning.Id, BlockOutcome.Done, handoffNote: "from the morning");
        _service.RecordOutcome(evening.Id, BlockOutcome.Done, handoffNote: "from the evening");

        Assert.Equal("from the morning", _service.GetHandoffFor(asked.Id, Date)?.Note);
        Assert.Null(_service.GetHandoffFor(morning.Id, Date));
    }

    [Fact]
    public void GetHandoffFor_NeverReturnsTheNoteOnTheAskedForSessionItself()
    {
        var task = AddTask("Proof set");
        var earlier = AddSession(task, Date.AddDays(-2), Nine);
        var asked = AddSession(task, Date, Nine);
        _service.RecordOutcome(earlier.Id, BlockOutcome.Done, handoffNote: "stopped at §2.3");
        _service.RecordOutcome(asked.Id, BlockOutcome.Done, handoffNote: "its own note");

        Assert.Equal("stopped at §2.3", _service.GetHandoffFor(asked.Id, Date)?.Note);
        Assert.Null(_service.GetHandoffFor(earlier.Id, Date.AddDays(-2)));
    }

    [Fact]
    public void GetHandoffFor_ARepeatingOccurrence_ReturnsThePreviousOccurrencesNote()
    {
        var (_, series) = AddFridaySeries();
        _service.SetOccurrenceCompletion(series.Id, Date.AddDays(-7), completed: true, "read chapter 1");
        _service.SetOccurrenceCompletion(series.Id, Date, completed: true, "read chapter 2");

        Assert.Null(_service.GetHandoffFor(series.Id, Date.AddDays(-7)));
        Assert.Equal("read chapter 1", _service.GetHandoffFor(series.Id, Date)?.Note);
        Assert.Equal("read chapter 2", _service.GetHandoffFor(series.Id, Date.AddDays(7))?.Note);
    }

    [Fact]
    public void GetHandoffFor_IsNull_ForAMissingBlock_ABlockWithoutATask_OrNoEarlierNote()
    {
        var task = AddTask("Proof set");
        var asked = AddSession(task, Date, Nine);
        var later = AddSession(task, Date.AddDays(3), Nine);
        _service.RecordOutcome(later.Id, BlockOutcome.Done, handoffNote: "finished early");
        var orphan = CalendarBlock.Rehydrate(
            CalendarBlockId.New(), taskId: null, title: null, Date,
            Nine, new TimeOnly(10, 0), BlockKind.TaskSession, null,
            CalendarBlock.LocalProvider, null, 0, BlockOutcome.None, null, _clock.Now, _clock.Now);
        _blocks.Add(orphan);

        Assert.Null(_service.GetHandoffFor(CalendarBlockId.New(), Date));
        Assert.Null(_service.GetHandoffFor(orphan.Id, Date));

        // The task has a note, but only on a later session.
        Assert.Null(_service.GetHandoffFor(asked.Id, Date));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GetHandoffFor_AnExactTieOnDateAndStart_GoesToTheNoteWrittenLast(bool lastWrittenSortsLast)
    {
        // Two sessions of one task at the same date and start. Their ids are fixed so the
        // note written last sorts first in one case and last in the other: the pick must
        // not depend on the repository's order.
        var task = AddTask("Proof set");
        var low = AddSessionWithId(task, "00000000-0000-0000-0000-000000000001", Date.AddDays(-2), Nine);
        var high = AddSessionWithId(task, "00000000-0000-0000-0000-000000000002", Date.AddDays(-2), Nine);
        var asked = AddSession(task, Date, Nine);
        var (first, last) = lastWrittenSortsLast ? (low, high) : (high, low);
        _service.RecordOutcome(first.Id, BlockOutcome.Done, handoffNote: "written first");
        _clock.Now = _clock.Now.AddMinutes(30);
        _service.RecordOutcome(last.Id, BlockOutcome.Done, handoffNote: "written last");

        Assert.Equal("written last", _service.GetHandoffFor(asked.Id, Date)?.Note);
    }

    // ---- Which tasks have a note waiting ----

    [Fact]
    public void GetTaskIdsWithHandoff_IncludesATaskWhosePendingSessionHasAnEarlierNote_AndExcludesOneWhoseOnlyNoteIsLater()
    {
        var waiting = AddTask("Proof set");
        var waitingDone = AddSession(waiting, Date.AddDays(-2), Nine);
        AddSession(waiting, Date, Nine);
        _service.RecordOutcome(waitingDone.Id, BlockOutcome.Done, handoffNote: "stopped at §2.3");

        var aheadOnly = AddTask("Lab report");
        AddSession(aheadOnly, Date, Nine);
        var aheadDone = AddSession(aheadOnly, Date.AddDays(3), Nine);
        _service.RecordOutcome(aheadDone.Id, BlockOutcome.Done, handoffNote: "finished early");

        var noNotes = AddTask("Reading");
        AddSession(noNotes, Date, Nine);

        var withHandoff = _service.GetTaskIdsWithHandoff(Date, Date.AddDays(6));

        Assert.Equal(waiting.Id, Assert.Single(withHandoff));
    }

    [Fact]
    public void GetTaskIdsWithHandoff_IncludesATask_WhenAnyPendingSessionInRangeHasAnEarlierNote()
    {
        // Monday was never resolved and has nothing before it; Tuesday is Done with a
        // note; Wednesday is pending, and Tuesday's note waits for it.
        var monday = Date.AddDays(-4);
        var task = AddTask("Proof set");
        AddSession(task, monday, Nine);
        var tuesday = AddSession(task, monday.AddDays(1), Nine);
        AddSession(task, monday.AddDays(2), Nine);
        _service.RecordOutcome(tuesday.Id, BlockOutcome.Done, handoffNote: "stopped at §2.3");

        var withHandoff = _service.GetTaskIdsWithHandoff(monday, monday.AddDays(2));

        Assert.Equal(task.Id, Assert.Single(withHandoff));
    }

    [Fact]
    public void GetTaskIdsWithHandoff_IgnoresResolvedSessions()
    {
        // Every session in range is resolved, the last one after an earlier note: none
        // of them is waiting for anything.
        var task = AddTask("Proof set");
        var before = AddSession(task, Date.AddDays(-2), Nine);
        var inRange = AddSession(task, Date, Nine);
        _service.RecordOutcome(before.Id, BlockOutcome.Done, handoffNote: "stopped at §2.3");
        _service.RecordOutcome(inRange.Id, BlockOutcome.Done, handoffNote: "finished it");

        Assert.Empty(_service.GetTaskIdsWithHandoff(Date, Date.AddDays(6)));
    }

    [Fact]
    public void GetTaskIdsWithHandoff_SkipsCompletedOccurrences()
    {
        var (task, series) = AddFridaySeries();
        _service.SetOccurrenceCompletion(series.Id, Date.AddDays(-7), completed: true, "read chapter 1");
        _service.SetOccurrenceCompletion(series.Id, Date, completed: true, "read chapter 2");

        // Today's occurrence is complete, so it waits for nothing, though last week's note
        // is earlier; next Friday's is pending, and today's note waits for it.
        Assert.Empty(_service.GetTaskIdsWithHandoff(Date, Date.AddDays(6)));
        Assert.Equal(task.Id, Assert.Single(_service.GetTaskIdsWithHandoff(Date, Date.AddDays(7))));
    }

    // ---- One transaction ----

    [Fact]
    public void RecordOutcome_WhenTheNoteWriteFails_RollsBackTheOutcome()
    {
        var task = AddTask("Proof set");
        var block = AddSession(task, Date, Nine);
        var service = CreateService(new FailingNoteMutations(_database.Factory));

        Assert.Throws<InvalidOperationException>(() => service.RecordOutcome(
            block.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(30), "stopped at §2.3"));

        Assert.Equal(BlockOutcome.None, _blocks.GetById(block.Id)!.Outcome);
        Assert.Equal(TimeSpan.FromMinutes(60), _tasks.GetById(task.Id)!.EstimatedDuration);
        Assert.Empty(_ledger.GetForTask(task.Id));
        Assert.Empty(_notes.GetForBlock(block.Id));
    }

    [Fact]
    public void SetOccurrenceCompletion_WhenTheNoteWriteFails_RollsBackTheCompletion()
    {
        var (task, series) = AddFridaySeries();
        var service = CreateService(new FailingNoteMutations(_database.Factory));

        Assert.Throws<InvalidOperationException>(() => service.SetOccurrenceCompletion(
            series.Id, Date, completed: true, "read chapter 2"));

        Assert.False(_service.IsOccurrenceCompleted(series.Id, Date));
        Assert.Empty(_ledger.GetForTask(task.Id));
        Assert.Empty(_notes.GetForBlock(series.Id));
    }

    [Fact]
    public void MovingAResolvedSession_WhenTheNoteWriteFails_KeepsTheBlockAndItsNoteWhereTheyWere()
    {
        var task = AddTask("Proof set");
        var block = AddSession(task, Date, Nine);
        _service.RecordOutcome(block.Id, BlockOutcome.Done, handoffNote: "stopped at §2.3");
        var service = CreateService(new FailingNoteMutations(_database.Factory));

        Assert.Throws<InvalidOperationException>(
            () => service.MoveBlock(block.Id, Date.AddDays(3), new TimeOnly(13, 0)));

        Assert.Equal(Date, _blocks.GetById(block.Id)!.Date);
        Assert.Equal(Date, Assert.Single(_ledger.GetForTask(task.Id)).OccurrenceDate);
        Assert.Equal(Date, Assert.Single(_notes.GetForBlock(block.Id)).OccurrenceDate);
    }

    private TaskItem AddTask(string title)
    {
        var task = TaskItem.Create(title, _clock.Now, estimatedDuration: TimeSpan.FromMinutes(60));
        _tasks.Add(task);
        return task;
    }

    private CalendarBlock AddSession(TaskItem task, DateOnly date, TimeOnly start)
    {
        var block = CalendarBlock.CreateTaskSession(
            task.Id, date, start, start.AddHours(1), _clock.Now);
        _blocks.Add(block);
        return block;
    }

    private CalendarBlock AddSessionWithId(TaskItem task, string id, DateOnly date, TimeOnly start)
    {
        var block = CalendarBlock.Rehydrate(
            CalendarBlockId.Parse(id), task.Id, title: null, date, start, start.AddHours(1),
            BlockKind.TaskSession, null, CalendarBlock.LocalProvider, null, 0,
            BlockOutcome.None, null, _clock.Now, _clock.Now);
        _blocks.Add(block);
        return block;
    }

    /// <summary>A weekly Friday 9:00 session that began the Friday before <see cref="Date"/>.</summary>
    private (TaskItem Task, CalendarBlock Series) AddFridaySeries()
    {
        var task = AddTask("Reading");
        var series = CalendarBlock.CreateTaskSession(
            task.Id, Date.AddDays(-7), Nine, new TimeOnly(10, 0), _clock.Now,
            RecurrenceRule.Weekly(1, DayOfWeek.Friday));
        _blocks.Add(series);
        return (task, series);
    }

    private CalendarService CreateService(ICalendarMutations mutations)
        => new(
            _blocks, _completions, mutations, _tasks, _clock, _notes,
            new SqliteOccurrenceExceptionRepository(_database.Factory));

    /// <summary>A real single-connection transaction whose note writes fail.</summary>
    private sealed class FailingNoteMutations(SqliteConnectionFactory factory) : ICalendarMutations
    {
        public void Execute(
            Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository,
                IPlanningProposalRepository, ISessionOutcomeLedger, ISessionNoteRepository,
                IOccurrenceExceptionRepository> mutation)
        {
            using var connection = factory.Open();
            using var transaction = connection.BeginTransaction();
            mutation(
                new SqliteCalendarBlockRepository(connection, transaction),
                new SqliteOccurrenceCompletionRepository(connection, transaction),
                new SqliteTaskRepository(connection, transaction),
                new SqlitePlanningProposalRepository(connection, transaction),
                new SqliteSessionOutcomeLedger(connection, transaction),
                new ThrowingNotes(new SqliteSessionNoteRepository(connection, transaction)),
                new SqliteOccurrenceExceptionRepository(connection, transaction));
            transaction.Commit();
        }
    }

    private sealed class ThrowingNotes(ISessionNoteRepository inner) : ISessionNoteRepository
    {
        public void Upsert(SessionNote note)
            => throw new InvalidOperationException("injected note failure");

        public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate)
            => inner.Remove(blockId, occurrenceDate);

        public SessionNote? Get(CalendarBlockId blockId, DateOnly occurrenceDate)
            => inner.Get(blockId, occurrenceDate);

        public IReadOnlyList<SessionNote> GetForBlock(CalendarBlockId blockId)
            => inner.GetForBlock(blockId);

        public IReadOnlyList<SessionNote> GetForTask(TaskId taskId)
            => inner.GetForTask(taskId);
    }

    public void Dispose() => _database.Dispose();
}
