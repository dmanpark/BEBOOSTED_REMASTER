using BeBoosted.Application.Calendar;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// The owner's ruling of 2026-11-13, read through the figure the user sees: the Today draft's
/// reality line counts a moved, completed run toward the weekday it actually happened on, not
/// the weekday its series put it on. Today is Tuesday, August 11, 2026, so the line reads the
/// 56 days from Tuesday, June 16 to Monday, August 10.
/// </summary>
public sealed class OccurrenceExceptionRealityNoteTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly HalfPastTen = new(10, 30);

    /// <summary>The stores a shell reads, and a calendar service writing into the same ones.</summary>
    private sealed class Rig
    {
        public Rig()
        {
            Blocks.Tasks = Tasks;
            Exceptions = new InMemoryOccurrenceExceptionRepository(Blocks);
            var mutations = new InMemoryCalendarMutations(
                Blocks, Completions, Tasks, ledger: Ledger, exceptions: Exceptions);
            Service = new CalendarService(Blocks, Completions, mutations, Tasks, Clock, mutations.Notes, Exceptions);
        }

        public FakeClock Clock { get; } = new(Today);

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public InMemorySessionOutcomeLedger Ledger { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public CalendarService Service { get; }

        /// <summary>Mondays 9:00–10:30 since June 1, on a task of their own.</summary>
        public CalendarBlock AddMondays() => AddMondays(Nine, HalfPastTen);

        /// <summary>Mondays from <paramref name="start"/> to <paramref name="end"/> since June 1, on a task of their own.</summary>
        public CalendarBlock AddMondays(TimeOnly start, TimeOnly end)
        {
            var task = TaskItem.Create("Lab report", Clock.Now);
            Tasks.Add(task);
            var series = CalendarBlock.CreateTaskSession(
                task.Id, new DateOnly(2026, 6, 1), start, end, Clock.Now,
                RecurrenceRule.Weekly(1, DayOfWeek.Monday));
            Blocks.Add(series);
            return series;
        }

        /// <summary>An hour done on each of the last three Tuesdays: July 21 and 28, and August 4.</summary>
        public void AddTuesdayHistory()
        {
            for (var weeksBack = 1; weeksBack <= 3; weeksBack++)
            {
                var date = Today.AddDays(-7 * weeksBack);
                var task = TaskItem.Create($"Tuesday {weeksBack}", Clock.Now);
                task.Complete(Clock.Now);
                Tasks.Add(task);
                var session = CalendarBlock.CreateTaskSession(task.Id, date, Nine, new TimeOnly(10, 0), Clock.Now);
                session.RecordOutcome(BlockOutcome.Done, Clock.Now);
                Blocks.Add(session);
                Ledger.Upsert(new SessionOutcomeRecord(
                    session.Id, date, task.Id, null, BlockOutcome.Done, 60, null, Clock.Now));
            }
        }

        /// <summary>Moves one occurrence and completes it, as the session editor does.</summary>
        public void MoveAndComplete(CalendarBlock series, DateOnly originalDate, DateOnly shownDate)
        {
            Service.MoveOccurrence(series.Id, originalDate, shownDate, Nine, HalfPastTen);
            Service.SetOccurrenceCompletion(series.Id, originalDate, completed: true);
        }

        /// <summary>The shell over these stores, with a Today draft open.</summary>
        public ShellViewModel OpenTodayDraft()
        {
            Tasks.Add(TaskItem.Create("Plan me", Clock.Now, estimatedDuration: TimeSpan.FromMinutes(30)));
            var shell = TestShell.Create(
                tasks: Tasks, blocks: Blocks, completions: Completions, outcomeLedger: Ledger,
                clock: Clock, exceptions: Exceptions);
            shell.Calendar.CreateDraft(PlanningPeriod.ForToday(Today));
            return shell;
        }
    }

    [Fact]
    public void AMovedCompletedRun_CountsTowardTheWeekdayItHappenedOn()
    {
        var rig = new Rig();
        rig.AddTuesdayHistory();
        var mondays = rig.AddMondays();

        // Monday, July 27, done on Tuesday, July 28.
        rig.MoveAndComplete(mondays, Today.AddDays(-15), Today.AddDays(-14));
        var shell = rig.OpenTodayDraft();

        Assert.Equal(
            "Your Tuesdays have realized about 1 h 30 of planned work (last 8 weeks).",
            shell.Calendar.DraftRealityNote);
        shell.Calendar.VisibleDate = Today.AddDays(-1);
        Assert.Equal(
            "Your Mondays have realized about 0 min of planned work (last 8 weeks).",
            shell.Calendar.DraftRealityNote);
    }

    [Fact]
    public void ARunMovedIntoTheWindowFromOutsideIt_CountsTowardTheWeekdayItHappenedOn()
    {
        var rig = new Rig();
        rig.AddTuesdayHistory();
        var mondays = rig.AddMondays();

        // Monday, June 15, the day before the window, done on Tuesday, June 16, its first day:
        // four Tuesdays sampled, 3 h + 1 h 30 realized.
        rig.MoveAndComplete(mondays, Today.AddDays(-57), Today.AddDays(-56));
        var shell = rig.OpenTodayDraft();

        Assert.Equal(
            "Your Tuesdays have realized about 1 h 8 of planned work (last 8 weeks).",
            shell.Calendar.DraftRealityNote);
    }

    [Fact]
    public void ARunMovedOutOfTheWindow_NoLongerCountsTowardItsSeriesWeekday()
    {
        var rig = new Rig();
        var mondays = rig.AddMondays();

        // An hour every Monday afternoon too, so every Monday in the window stays sampled.
        rig.AddMondays(new TimeOnly(13, 0), new TimeOnly(14, 0));
        rig.Service.SetOccurrenceCompletion(mondays.Id, Today.AddDays(-15), completed: true);
        rig.Service.SetOccurrenceCompletion(mondays.Id, Today.AddDays(-8), completed: true);

        // Monday, August 10, the window's last day, done today: eight Mondays sampled, 3 h realized.
        rig.MoveAndComplete(mondays, Today.AddDays(-1), Today);
        var shell = rig.OpenTodayDraft();
        shell.Calendar.VisibleDate = Today.AddDays(-1);

        Assert.Equal(
            "Your Mondays have realized about 23 min of planned work (last 8 weeks).",
            shell.Calendar.DraftRealityNote);
    }
}
