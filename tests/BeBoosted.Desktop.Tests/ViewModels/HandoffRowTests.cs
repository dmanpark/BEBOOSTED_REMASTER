using System.Collections.Specialized;
using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Settings;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure;
using BeBoosted.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// "Where I stopped": the one-line note a session's outcome carries, and the NOTE tab on the
/// next session of the same task that it waits for. Design date: Tuesday 11 August 2026, the
/// clock at 14:10; the Week runs Monday 10 to Sunday 16.
/// </summary>
public sealed class HandoffRowTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;
    private static readonly DateOnly Monday = Today.AddDays(-1);
    private static readonly DateOnly Wednesday = Today.AddDays(1);

    private const string Stopped = "stopped at §2.3, the proof needs the lemma";

    private sealed record Rig(
        CalendarViewModel Calendar,
        InMemoryTaskRepository Tasks,
        InMemoryCalendarBlockRepository Blocks,
        InMemoryOccurrenceCompletionRepository Completions,
        ISessionNoteRepository Notes,
        FailureNotice Notices,
        FakeClock Clock);

    private static Rig Create()
    {
        var clock = new FakeClock(Today);
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository { Tasks = tasks };
        var completions = new InMemoryOccurrenceCompletionRepository();
        var proposals = new InMemoryPlanningProposalRepository();
        var mutations = new InMemoryCalendarMutations(blocks, completions, tasks, proposals);
        var service = new CalendarService(blocks, completions, mutations, tasks, clock, mutations.Notes, mutations.Exceptions);
        var ranks = new InMemoryPrioritizationRepository();
        var planning = new PlanningService(
            proposals, new InboxQueryService(tasks, blocks), ranks, service, mutations, clock);
        var notices = new FailureNotice();
        var calendar = TestShell.CreateCalendarViewModel(
            new InMemorySettingsStore(), clock, tasks, blocks, new InMemoryProjectRepository(),
            service, planning, ranks, notices, completions: completions);
        return new Rig(calendar, tasks, blocks, completions, mutations.Notes, notices, clock);
    }

    private static TaskItem AddTask(Rig rig, string title = "Draft §2.1")
    {
        var task = TaskItem.Create(title, rig.Clock.Now, estimatedDuration: TimeSpan.FromMinutes(90));
        rig.Tasks.Add(task);
        return task;
    }

    private static CalendarBlock AddSession(
        Rig rig, TaskItem task, DateOnly date, int startHour, RecurrenceRule? recurrence = null)
    {
        var session = CalendarBlock.CreateTaskSession(
            task.Id, date, new TimeOnly(startHour, 0), new TimeOnly(startHour + 1, 0), rig.Clock.Now, recurrence);
        rig.Blocks.Add(session);
        return session;
    }

    private static DailyRowViewModel Row(Rig rig, CalendarBlock session)
        => rig.Calendar.Daily.ScheduledRows
            .Concat(rig.Calendar.Daily.CompletedRows)
            .Single(row => row.BlockId == session.Id);

    private static CalendarBlockViewModel Block(Rig rig, CalendarBlock session, DateOnly date)
        => rig.Calendar.Days.SelectMany(day => day.Blocks)
            .Single(block => !block.IsProposal && block.Id == session.Id && block.Date == date);

    private static void ShowToday(Rig rig)
    {
        rig.Calendar.ViewKind = CalendarViewKind.Today;
        rig.Calendar.Reload();
    }

    private static void ShowWeek(Rig rig)
    {
        rig.Calendar.ViewKind = CalendarViewKind.Week;
        rig.Calendar.Reload();
    }

    /// <summary>"FROM {Tue, Nov 4}" is culture-formatted; these tests read it in en-US.</summary>
    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    // ---- The note travels with the outcome ----

    [Fact]
    public void TickingASessionRowWithANote_RecordsDone_AndKeepsTheNoteForThatSession()
    {
        var rig = Create();
        var task = AddTask(rig);
        var session = AddSession(rig, task, Today, 9);
        AddSession(rig, task, Today.AddDays(2), 9);
        ShowToday(rig);
        var row = Row(rig, session);

        row.HandoffDraft = Stopped;
        row.ToggleDoneCommand.Execute(null);

        Assert.Equal(BlockOutcome.Done, rig.Blocks.GetById(session.Id)?.Outcome);
        Assert.Equal(Stopped, rig.Notes.Get(session.Id, Today)?.Note);
        Assert.False(rig.Notices.HasMessage);
    }

    [Fact]
    public void TickingATodayRowWithANote_PutsTheNoteOnTheNextSessionsRow_FromThatSessionsDate()
    {
        using var culture = new EnglishCulture();
        var rig = Create();
        var task = AddTask(rig);
        var first = AddSession(rig, task, Today, 9);
        var next = AddSession(rig, task, Today, 15);
        ShowToday(rig);
        var row = Row(rig, first);

        row.HandoffDraft = Stopped;
        row.ToggleDoneCommand.Execute(null);

        var waiting = Row(rig, next);
        Assert.True(waiting.HasHandoffWaiting);
        Assert.Equal(Stopped, waiting.HandoffText);
        Assert.Equal("FROM Tue, Aug 11", waiting.HandoffFromText);
        Assert.False(Row(rig, first).HasHandoffWaiting);
    }

    /// <summary>
    /// S6, the owner's words: the spoken name is <c>Note from {Tue, Nov 4}: {note text}</c>, in
    /// sentence case (some screen readers spell capitals letter by letter), on the tab and wherever a
    /// block's or a row's name carries it. The visible FROM line does not change.
    /// </summary>
    [Fact]
    public void TheNotesSpokenName_IsSentenceCase_OnTheBlockAndTheRow_AndTheVisibleLineStays()
    {
        using var culture = new EnglishCulture();
        var rig = Create();
        var task = AddTask(rig);
        var monday = AddSession(rig, task, Monday, 9);
        var next = AddSession(rig, task, Today, 15);
        ShowWeek(rig);
        var block = Block(rig, monday, Monday);
        block.HandoffDraft = Stopped;
        block.ToggleSessionDoneCommand.Execute(null);
        const string Spoken = "Note from Mon, Aug 10: " + Stopped;

        var waitingBlock = Block(rig, next, Today);
        Assert.Equal(Spoken, waitingBlock.HandoffAccessibleName);
        Assert.EndsWith(", " + Spoken, waitingBlock.AccessibleName, StringComparison.Ordinal);
        Assert.Equal("FROM Mon, Aug 10", waitingBlock.HandoffFromText);

        ShowToday(rig);
        var waitingRow = Row(rig, next);
        Assert.Equal(Spoken, waitingRow.HandoffAccessibleName);
        Assert.EndsWith(", " + Spoken, waitingRow.AccessibleName, StringComparison.Ordinal);
        Assert.Equal("FROM Mon, Aug 10", waitingRow.HandoffFromText);
    }

    [Fact]
    public void TickingAWeekBlockWithANote_ShowsTheNoteOnTheNextBlock_AndTheTodayRowMirrorsIt()
    {
        using var culture = new EnglishCulture();
        var rig = Create();
        var task = AddTask(rig);
        var monday = AddSession(rig, task, Monday, 9);
        var next = AddSession(rig, task, Today, 15);
        ShowWeek(rig);
        var block = Block(rig, monday, Monday);

        block.HandoffDraft = Stopped;
        block.ToggleSessionDoneCommand.Execute(null);

        Assert.Equal(Stopped, rig.Notes.Get(monday.Id, Monday)?.Note);
        var waitingBlock = Block(rig, next, Today);
        Assert.True(waitingBlock.HasHandoffWaiting);
        Assert.Equal(Stopped, waitingBlock.HandoffText);
        Assert.Equal("FROM Mon, Aug 10", waitingBlock.HandoffFromText);
        Assert.False(Block(rig, monday, Monday).HasHandoffWaiting);

        ShowToday(rig);
        var waitingRow = Row(rig, next);
        Assert.True(waitingRow.HasHandoffWaiting);
        Assert.Equal(Stopped, waitingRow.HandoffText);
        Assert.Equal("FROM Mon, Aug 10", waitingRow.HandoffFromText);
    }

    [Fact]
    public void ABlankDraft_RecordsTheOutcome_AndWritesNoNote()
    {
        var rig = Create();
        var task = AddTask(rig);
        var first = AddSession(rig, task, Today, 9);
        var next = AddSession(rig, task, Today, 15);
        ShowToday(rig);
        var row = Row(rig, first);

        row.HandoffDraft = "   ";
        row.ToggleDoneCommand.Execute(null);

        Assert.Equal(BlockOutcome.Done, rig.Blocks.GetById(first.Id)?.Outcome);
        Assert.Null(rig.Notes.Get(first.Id, Today));
        var after = Row(rig, next);
        Assert.False(after.HasHandoffWaiting);
        Assert.Null(after.HandoffText);
        Assert.Null(after.HandoffFromText);
        Assert.False(rig.Notices.HasMessage);
    }

    /// <summary>
    /// The note rides the outcome's own write, so Needs more time with a note still runs
    /// the B4 re-slot after it — and the gesture is still one rebuild and one announcement.
    /// </summary>
    [Fact]
    public void NeedsMoreTimeWithANote_KeepsTheNote_AndStillReslots_WithOneReloadAndOneAnnouncement()
    {
        var rig = Create();
        var task = AddTask(rig);
        var session = AddSession(rig, task, Today, 9);
        ShowToday(rig);
        var reloads = 0;
        var announced = 0;
        rig.Calendar.Days.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset)
            {
                reloads++;
            }
        };
        rig.Calendar.DataChanged += () => announced++;
        var row = Row(rig, session);

        row.RemainingMinutes = 40;
        row.HandoffDraft = Stopped;
        row.RecordNeedsMoreTimeCommand.Execute(null);

        Assert.Equal(BlockOutcome.NeedsMoreTime, rig.Blocks.GetById(session.Id)?.Outcome);
        Assert.Equal(Stopped, rig.Notes.Get(session.Id, Today)?.Note);
        var proposal = Assert.Single(
            rig.Calendar.Daily.ScheduledRows, candidate => candidate.Kind == DailyRowKind.Proposal);
        Assert.Equal(task.Id, proposal.TaskId);
        Assert.Equal("Re-slot · 40 min left", proposal.SessionLabel); // DurationText's no-break space
        Assert.False(proposal.HasHandoffWaiting);
        Assert.Equal(1, reloads);
        Assert.Equal(1, announced);
        Assert.False(rig.Notices.HasMessage);
    }

    /// <summary>The Week block's twin of the Today row's test above: the same funnel, the same counts.</summary>
    [Fact]
    public void NeedsMoreTimeWithANoteOnAWeekBlock_KeepsTheNote_AndStillReslots_WithOneReloadAndOneAnnouncement()
    {
        var rig = Create();
        var task = AddTask(rig);
        var session = AddSession(rig, task, Today, 9);
        ShowWeek(rig);
        var reloads = 0;
        var announced = 0;
        rig.Calendar.Days.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset)
            {
                reloads++;
            }
        };
        rig.Calendar.DataChanged += () => announced++;
        var block = Block(rig, session, Today);

        block.RemainingMinutes = 40;
        block.HandoffDraft = Stopped;
        block.RecordNeedsMoreTimeCommand.Execute(null);

        Assert.Equal(BlockOutcome.NeedsMoreTime, rig.Blocks.GetById(session.Id)?.Outcome);
        Assert.Equal(Stopped, rig.Notes.Get(session.Id, Today)?.Note);
        var proposal = Assert.Single(
            rig.Calendar.Days.Single(day => day.Date == Today).Blocks, candidate => candidate.IsProposal);
        Assert.Equal("Re-slot · 40 min left", proposal.SessionLabel); // DurationText's no-break space
        Assert.False(proposal.HasHandoffWaiting);
        Assert.Equal(1, reloads);
        Assert.Equal(1, announced);
        Assert.False(rig.Notices.HasMessage);
    }

    [Fact]
    public void AnOccurrenceRowsTick_PassesItsDraft()
    {
        using var culture = new EnglishCulture();
        var rig = Create();
        var task = AddTask(rig, "Stats HW");
        var series = AddSession(
            rig, task, Monday, 16,
            RecurrenceRule.Weekly(1, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday));
        ShowToday(rig);
        var row = Row(rig, series);
        Assert.Equal(DailyRowKind.Obligation, row.Kind);

        row.HandoffDraft = Stopped;
        row.ToggleDoneCommand.Execute(null);

        Assert.NotNull(rig.Completions.Get(series.Id, Today));
        Assert.Equal(Stopped, rig.Notes.Get(series.Id, Today)?.Note);

        ShowWeek(rig);
        var wednesday = Block(rig, series, Wednesday);
        Assert.True(wednesday.HasHandoffWaiting);
        Assert.Equal("FROM Tue, Aug 11", wednesday.HandoffFromText);
        Assert.False(Block(rig, series, Today).HasHandoffWaiting);
    }

    [Fact]
    public void AWeekOccurrencesTick_PassesItsDraft()
    {
        var rig = Create();
        var task = AddTask(rig, "Stats HW");
        var series = AddSession(
            rig, task, Monday, 16,
            RecurrenceRule.Weekly(1, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday));
        ShowWeek(rig);
        var block = Block(rig, series, Monday);

        block.HandoffDraft = Stopped;
        block.ToggleOccurrenceDoneCommand.Execute(null);

        Assert.NotNull(rig.Completions.Get(series.Id, Monday));
        Assert.Equal(Stopped, rig.Notes.Get(series.Id, Monday)?.Note);
        Assert.Equal(Stopped, Block(rig, series, Today).HandoffText);
    }

    // ---- Which row wears the tab ----

    /// <summary>
    /// Every later pending session of the task has the note waiting by the service's rule;
    /// the tab goes on the earliest of them only, on both surfaces.
    /// </summary>
    [Fact]
    public void OnlyTheEarliestEligibleSessionOfATask_ShowsTheTab()
    {
        var rig = Create();
        var task = AddTask(rig);
        var monday = AddSession(rig, task, Monday, 9);
        var afternoon = AddSession(rig, task, Today, 15);
        var evening = AddSession(rig, task, Today, 18);
        var wednesday = AddSession(rig, task, Wednesday, 9);
        ShowWeek(rig);
        rig.Calendar.RecordOutcome(monday.Id, BlockOutcome.Done, null, Stopped);

        Assert.True(Block(rig, afternoon, Today).HasHandoffWaiting);
        Assert.False(Block(rig, evening, Today).HasHandoffWaiting);
        Assert.False(Block(rig, wednesday, Wednesday).HasHandoffWaiting);
        Assert.Single(
            rig.Calendar.Days.SelectMany(day => day.Blocks), block => block.HasHandoffWaiting);

        ShowToday(rig);
        Assert.True(Row(rig, afternoon).HasHandoffWaiting);
        Assert.False(Row(rig, evening).HasHandoffWaiting);
        Assert.Null(Row(rig, evening).HandoffText);
    }

    /// <summary>
    /// The Tuesday-morning session has the Monday note waiting by the service's rule and
    /// carries a note of its own, but it is resolved: the tab skips it for the next pending
    /// session, which shows the Tuesday note.
    /// </summary>
    [Fact]
    public void AResolvedSessionWithANoteOnIt_DoesNotShowTheTab()
    {
        using var culture = new EnglishCulture();
        var rig = Create();
        var task = AddTask(rig);
        var monday = AddSession(rig, task, Monday, 9);
        var morning = AddSession(rig, task, Today, 9);
        var afternoon = AddSession(rig, task, Today, 15);
        ShowWeek(rig);
        rig.Calendar.RecordOutcome(monday.Id, BlockOutcome.Done, null, "Monday's note");
        rig.Calendar.RecordOutcome(morning.Id, BlockOutcome.DidntHappen, null, "Tuesday's note");

        Assert.False(Block(rig, morning, Today).HasHandoffWaiting);
        var waiting = Block(rig, afternoon, Today);
        Assert.True(waiting.HasHandoffWaiting);
        Assert.Equal("Tuesday's note", waiting.HandoffText);
        Assert.Equal("FROM Tue, Aug 11", waiting.HandoffFromText);

        ShowToday(rig);
        Assert.False(Row(rig, morning).HasHandoffWaiting);
        Assert.True(Row(rig, afternoon).HasHandoffWaiting);
    }

    // ---- A failed record keeps the draft ----

    /// <summary>
    /// The outcome's failure path reports and returns without a rebuild, so the row the
    /// user typed into is the row still on screen, holding what they typed.
    /// </summary>
    [Fact]
    public void TheDraftSurvivesAFailedRecord()
    {
        var rig = Create();
        var task = AddTask(rig);
        var session = AddSession(rig, task, Today, 9);
        ShowToday(rig);
        var row = Row(rig, session);
        rig.Blocks.Delete(session.Id); // gone behind the row's back

        row.HandoffDraft = Stopped;
        row.ToggleDoneCommand.Execute(null);

        Assert.True(rig.Calendar.IsUndoToastVisible);
        Assert.Contains("no longer exists", rig.Calendar.UndoToastText, StringComparison.Ordinal);
        Assert.Same(row, Assert.Single(rig.Calendar.Daily.ScheduledRows));
        Assert.Equal(Stopped, row.HandoffDraft);
    }

    // ---- Over-length, through SQLite: the in-memory block double hands back the very
    // object the service mutated before it threw, so only a real store shows that
    // nothing was recorded ----

    private const string OneLine = "A handoff note is one line — keep it under 280 characters.";

    private sealed class SqliteRig : IDisposable
    {
        private readonly ServiceProvider _provider;

        public SqliteRig()
        {
            DataDirectory = Path.Combine(Path.GetTempPath(), $"beboosted-handoff-{Guid.NewGuid():N}");
            Directory.CreateDirectory(DataDirectory);
            Clock = new FakeClock(Today);
            var services = new ServiceCollection()
                .AddLogging()
                .AddBeBoostedInfrastructure(new Paths(DataDirectory));
            services.AddSingleton<IClock>(Clock);
            _provider = services.BuildServiceProvider();
            _provider.GetRequiredService<MigrationRunner>().Apply(EmbeddedMigrations.Load());

            Tasks = _provider.GetRequiredService<ITaskRepository>();
            Blocks = _provider.GetRequiredService<ICalendarBlockRepository>();
            Completions = _provider.GetRequiredService<IOccurrenceCompletionRepository>();
            Notes = _provider.GetRequiredService<ISessionNoteRepository>();
            Notices = new FailureNotice();
            Calendar = new CalendarViewModel(
                _provider.GetRequiredService<AppSettings>(),
                Clock,
                _provider.GetRequiredService<CalendarService>(),
                Tasks,
                _provider.GetRequiredService<PlanningService>(),
                _provider.GetRequiredService<IProjectRepository>(),
                _provider.GetRequiredService<SectionService>(),
                _provider.GetRequiredService<InboxQueryService>(),
                _provider.GetRequiredService<PrioritySortService>(),
                _provider.GetRequiredService<AiService>(),
                _provider.GetRequiredService<CoverageService>(),
                Notices);
        }

        public string DataDirectory { get; }

        public FakeClock Clock { get; }

        public ITaskRepository Tasks { get; }

        public ICalendarBlockRepository Blocks { get; }

        public IOccurrenceCompletionRepository Completions { get; }

        public ISessionNoteRepository Notes { get; }

        public FailureNotice Notices { get; }

        public CalendarViewModel Calendar { get; }

        public void Dispose()
        {
            _provider.Dispose();
            using (var pooled = new SqliteConnectionFactory(Path.Combine(DataDirectory, "beboosted.db")).Open())
            {
                SqliteConnection.ClearPool(pooled);
            }

            try
            {
                Directory.Delete(DataDirectory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup of this run's own temp directory.
            }
        }

        private sealed class Paths(string dataDirectory) : IAppDataPaths
        {
            public string DataDirectory { get; } = dataDirectory;

            public string LogsDirectory => Path.Combine(DataDirectory, "logs");

            public string ResourcesDirectory => Path.Combine(DataDirectory, "resources");
        }
    }

    [Fact]
    public void AnOverLengthNote_IsRefusedInTheServicesOwnWords_RecordsNothing_AndKeepsTheDraft()
    {
        using var rig = new SqliteRig();
        var task = TaskItem.Create("Draft §2.1", rig.Clock.Now, estimatedDuration: TimeSpan.FromMinutes(90));
        rig.Tasks.Add(task);
        var session = CalendarBlock.CreateTaskSession(
            task.Id, Today, new TimeOnly(9, 0), new TimeOnly(10, 0), rig.Clock.Now);
        rig.Blocks.Add(session);
        rig.Calendar.Reload();
        var reloads = 0;
        var announced = 0;
        rig.Calendar.Days.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset)
            {
                reloads++;
            }
        };
        rig.Calendar.DataChanged += () => announced++;
        var row = rig.Calendar.Daily.ScheduledRows.Single(candidate => candidate.BlockId == session.Id);
        var tooLong = new string('x', SessionNote.MaxLength + 1);

        row.HandoffDraft = tooLong;
        row.ToggleDoneCommand.Execute(null);

        Assert.True(rig.Calendar.IsUndoToastVisible);
        Assert.Equal(OneLine, rig.Calendar.UndoToastText);
        Assert.Equal(BlockOutcome.None, rig.Blocks.GetById(session.Id)?.Outcome);
        Assert.Null(rig.Notes.Get(session.Id, Today));
        Assert.Equal(0, reloads);
        Assert.Equal(0, announced);
        Assert.Same(row, rig.Calendar.Daily.ScheduledRows.Single(candidate => candidate.BlockId == session.Id));
        Assert.Equal(tooLong, row.HandoffDraft);
    }

    [Fact]
    public void AnOverLengthNoteOnAnOccurrence_ReachesTheNoticeSinkUnchanged_AndCompletesNothing()
    {
        using var rig = new SqliteRig();
        var task = TaskItem.Create("Stats HW", rig.Clock.Now);
        rig.Tasks.Add(task);
        var series = CalendarBlock.CreateTaskSession(
            task.Id, Monday, new TimeOnly(16, 0), new TimeOnly(17, 0), rig.Clock.Now,
            RecurrenceRule.Weekly(1, DayOfWeek.Monday, DayOfWeek.Tuesday));
        rig.Blocks.Add(series);
        rig.Calendar.Reload();
        var row = rig.Calendar.Daily.ScheduledRows.Single(candidate => candidate.BlockId == series.Id);

        row.HandoffDraft = new string('x', SessionNote.MaxLength + 1);
        row.ToggleDoneCommand.Execute(null);

        Assert.Equal(OneLine, rig.Notices.Message);
        Assert.Null(rig.Completions.Get(series.Id, Today));
        Assert.Null(rig.Notes.Get(series.Id, Today));
    }
}
