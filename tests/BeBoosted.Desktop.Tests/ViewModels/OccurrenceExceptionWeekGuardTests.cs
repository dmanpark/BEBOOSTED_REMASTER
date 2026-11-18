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

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// H1d's fix round, on the Week grid: a move to where the occurrence already sits announces
/// nothing; a move the service refuses reaches the notice sink once, as the service wrote it; a
/// moved block says so in its accessible name; and a note written on a one-off session names its
/// day without a read of the exception store. The visible week is Monday, August 10 to Sunday,
/// August 16, 2026; the series runs on Tuesdays from August 4, 16:00 to 17:00.
/// </summary>
public sealed class OccurrenceExceptionWeekGuardTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;        // Tue Aug 11
    private static readonly DateOnly Monday = Tuesday.AddDays(-1);          // Mon Aug 10
    private static readonly DateOnly LastTuesday = Tuesday.AddDays(-7);     // Tue Aug 4
    private static readonly DateOnly Wednesday = Tuesday.AddDays(1);        // Wed Aug 12
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);         // Thu Aug 13
    private static readonly DateOnly Friday = Tuesday.AddDays(3);           // Fri Aug 14
    private static readonly TimeOnly SeriesStart = new(16, 0);
    private static readonly TimeOnly SeriesEnd = new(17, 0);
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly NineFortyFive = new(9, 45);

    /// <summary>The block names are culture-formatted; read them in en-US.</summary>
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

    /// <summary>The exception store, counting each keyed read.</summary>
    private sealed class CountingExceptions(IOccurrenceExceptionRepository inner) : IOccurrenceExceptionRepository
    {
        public List<(CalendarBlockId BlockId, DateOnly Date)> Reads { get; } = [];

        public void Upsert(OccurrenceException exception) => inner.Upsert(exception);

        public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate) => inner.Remove(blockId, occurrenceDate);

        public OccurrenceException? Get(CalendarBlockId blockId, DateOnly occurrenceDate)
        {
            Reads.Add((blockId, occurrenceDate));
            return inner.Get(blockId, occurrenceDate);
        }

        public IReadOnlyList<OccurrenceException> GetForBlock(CalendarBlockId blockId) => inner.GetForBlock(blockId);

        public IReadOnlyList<OccurrenceException> GetBetween(DateOnly from, DateOnly to) => inner.GetBetween(from, to);
    }

    /// <summary>One shared store of each kind, the Week shown, and a sink that records.</summary>
    private sealed class Rig
    {
        public Rig()
        {
            Blocks.Tasks = Tasks;
            Exceptions = new CountingExceptions(new InMemoryOccurrenceExceptionRepository(Blocks));
            var proposals = new InMemoryPlanningProposalRepository();
            var mutations = new InMemoryCalendarMutations(Blocks, Completions, Tasks, proposals, exceptions: Exceptions);
            Service = new CalendarService(
                Blocks, Completions, mutations, Tasks, Clock, mutations.Notes, mutations.Exceptions);
            var ranks = new InMemoryPrioritizationRepository();
            var planning = new PlanningService(
                proposals, new InboxQueryService(Tasks, Blocks), ranks, Service, mutations, Clock);
            Calendar = TestShell.CreateCalendarViewModel(
                new InMemorySettingsStore(), Clock, Tasks, Blocks, new InMemoryProjectRepository(),
                Service, planning, ranks, Notices, completions: Completions, exceptions: Exceptions);
            Calendar.DataChanged += () => Announcements++;
            Task = TaskItem.Create("Morning run — 5 km", Clock.Now);
            Tasks.Add(Task);
            Series = CalendarBlock.CreateTaskSession(
                Task.Id, LastTuesday, SeriesStart, SeriesEnd, Clock.Now,
                RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
            Blocks.Add(Series);
            Calendar.ViewKind = CalendarViewKind.Week;
            Calendar.Reload();
        }

        public FakeClock Clock { get; } = new(Tuesday);

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public CountingExceptions Exceptions { get; }

        public RecordingSink Notices { get; } = new();

        public CalendarService Service { get; }

        public CalendarViewModel Calendar { get; }

        public TaskItem Task { get; }

        public CalendarBlock Series { get; }

        public int Announcements { get; set; }

        public CalendarBlock Stored => Blocks.GetById(Series.Id) ?? throw new InvalidOperationException("gone");

        public void MoveStored(DateOnly original, DateOnly date, TimeOnly start, TimeOnly end)
        {
            Exceptions.Upsert(OccurrenceException.Move(Series, original, date, start, end));
            Calendar.Reload();
        }

        public CalendarBlockViewModel BlockOn(DateOnly date)
            => Assert.Single(Calendar.Days.Single(day => day.Date == date).Blocks, b => b.Id == Series.Id);
    }

    // ---- The Week's own move of one occurrence (review M1, first and third guards) ----

    [Fact]
    public void MoveOccurrence_ToWhereItAlreadySits_AnnouncesNothing()
    {
        var rig = new Rig();
        rig.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);
        rig.Announcements = 0;

        rig.Calendar.MoveOccurrence(rig.Series.Id, Tuesday, Thursday, Nine, NineFortyFive);

        Assert.Equal(0, rig.Announcements);
        Assert.Empty(rig.Notices.Messages);
        var moved = rig.Exceptions.Get(rig.Series.Id, Tuesday);
        Assert.Equal((Thursday, Nine, NineFortyFive), (moved?.MovedDate, moved?.MovedStart, moved?.MovedEnd));
    }

    /// <summary>
    /// The drag's release calls <see cref="CalendarBlockViewModel.MoveTo"/>. Here the series stopped
    /// falling on Tuesdays after the Week was drawn, so the service refuses the moved block's move:
    /// the notice sink hears it once, in the service's words, and nothing is announced.
    /// </summary>
    [Fact]
    public void AMoveTheServiceRefuses_FromTheWeek_ReachesTheNoticeSinkOnce_InTheServicesWords()
    {
        var rig = new Rig();
        rig.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);
        var block = rig.BlockOn(Thursday);
        rig.Stored.SetRecurrence(RecurrenceRule.Weekly(1, DayOfWeek.Wednesday), rig.Clock.Now);
        rig.Announcements = 0;

        block.MoveTo(Friday, new TimeOnly(9, 30));

        Assert.Equal(["That repeating task has no occurrence on that date."], rig.Notices.Messages);
        Assert.Equal(0, rig.Announcements);
        Assert.Equal(Thursday, rig.Exceptions.Get(rig.Series.Id, Tuesday)?.MovedDate);
    }

    // ---- The moved block's accessible name (review M3, controller's ruling) ----

    [Fact]
    public void AMovedBlocksName_EndsRepeatingTaskMoved()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();
        rig.MoveStored(Tuesday, Thursday, Nine, NineFortyFive);

        Assert.Equal(
            "Morning run — 5 km, August 13, 9:00 to 9:45, repeating task, moved",
            rig.BlockOn(Thursday).AccessibleName);
    }

    [Fact]
    public void AnOrdinaryRepeatingBlocksName_IsUnchanged()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();

        Assert.Equal(
            "Morning run — 5 km, August 11, 4:00 to 5:00, repeating task",
            rig.BlockOn(Tuesday).AccessibleName);
    }

    // ---- The FROM line of a one-off session's note (review N6) ----

    /// <summary>
    /// A one-off session has no occurrence to skip or move, so the day its note came from is its
    /// own: the Week names it without asking the exception store.
    /// </summary>
    [Fact]
    public void ANoteWrittenOnAOneOffSession_NamesItsDay_WithoutReadingTheExceptionStore()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();
        var essay = TaskItem.Create("Essay draft", rig.Clock.Now);
        rig.Tasks.Add(essay);
        var monday = CalendarBlock.CreateTaskSession(essay.Id, Monday, Nine, new TimeOnly(10, 0), rig.Clock.Now);
        var wednesday = CalendarBlock.CreateTaskSession(essay.Id, Wednesday, Nine, new TimeOnly(10, 0), rig.Clock.Now);
        rig.Blocks.Add(monday);
        rig.Blocks.Add(wednesday);
        rig.Service.RecordOutcome(monday.Id, BlockOutcome.Done, handoffNote: "outline done, start section 2");
        rig.Exceptions.Reads.Clear();

        rig.Calendar.Reload();

        var waiting = Assert.Single(rig.Calendar.Days.Single(day => day.Date == Wednesday).Blocks, b => b.Id == wednesday.Id);
        Assert.Equal("FROM Mon, Aug 10", waiting.HandoffFromText);
        Assert.DoesNotContain((monday.Id, Monday), rig.Exceptions.Reads);
    }
}
