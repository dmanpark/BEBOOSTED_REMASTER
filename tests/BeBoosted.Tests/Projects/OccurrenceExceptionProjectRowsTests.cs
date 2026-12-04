using BeBoosted.Application.Calendar;
using BeBoosted.Application.Projects;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Projects;

/// <summary>
/// A project's session rows follow occurrence exceptions, on SQLite: a skipped occurrence is
/// not listed, a moved one is listed at its shown date and its own times, and whatever keys the
/// row for completion keeps the original date. Today is Tuesday, November 10, 2026 at 14:10.
/// </summary>
public sealed class OccurrenceExceptionProjectRowsTests : IDisposable
{
    private static readonly DateOnly Tuesday = new(2026, 11, 10);
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly Ten = new(10, 0);
    private static readonly TimeOnly Four = new(16, 0);
    private static readonly TimeOnly Five = new(17, 0);

    private readonly ResourceGroupFixture _f = new();
    private readonly CalendarService _calendar;
    private readonly ProjectService _projects;

    public OccurrenceExceptionProjectRowsTests()
    {
        _f.Now = new DateTimeOffset(Tuesday.ToDateTime(new TimeOnly(14, 10)));
        _calendar = new CalendarService(
            new SqliteCalendarBlockRepository(_f.Database.Factory),
            new SqliteOccurrenceCompletionRepository(_f.Database.Factory),
            new SqliteCalendarMutations(_f.Database.Factory),
            new SqliteTaskRepository(_f.Database.Factory), _f,
            new SqliteSessionNoteRepository(_f.Database.Factory),
            new SqliteOccurrenceExceptionRepository(_f.Database.Factory));
        _projects = _f.CreateService();
    }

    /// <summary>
    /// Tuesdays 16:00–17:00 from three weeks ago, on a task of the project. With nothing
    /// skipped or moved its rows are November 3, overdue, and today, upcoming.
    /// </summary>
    private CalendarBlock AddTuesdays()
    {
        var task = _calendar.CreateTask(
            new TaskDetailsRequest("Stats HW", _f.Project.Id, null, null, null),
            new TaskScheduleRequest(Tuesday.AddDays(-21), Four, Five, RecurrenceRule.Weekly(1, DayOfWeek.Tuesday)));
        return Assert.Single(_calendar.GetSessionsForTask(task.Id));
    }

    private (DateOnly Date, TimeOnly Start, TimeOnly End, DateOnly OriginalDate, ProjectBlockState State)[] Rows()
        => _projects.GetScheduledBlocks(_f.Project.Id)
            .Select(row => (row.Date, row.StartTime, row.EndTime, row.OriginalDate, row.State))
            .ToArray();

    [Fact]
    public void ASkippedOccurrence_IsNotListed()
    {
        var series = AddTuesdays();

        _calendar.SkipOccurrence(series.Id, Tuesday);

        Assert.Equal(
            new[]
            {
                (Tuesday.AddDays(-7), Four, Five, Tuesday.AddDays(-7), ProjectBlockState.Overdue),
                (Tuesday.AddDays(7), Four, Five, Tuesday.AddDays(7), ProjectBlockState.Upcoming),
            },
            Rows());
    }

    [Fact]
    public void AMovedOccurrence_IsListedAtItsShownDateAndTimes_KeyedByItsOriginalDate()
    {
        var series = AddTuesdays();

        _calendar.MoveOccurrence(series.Id, Tuesday, Tuesday.AddDays(1), Nine, new TimeOnly(9, 45));

        Assert.Equal(
            new[]
            {
                (Tuesday.AddDays(-7), Four, Five, Tuesday.AddDays(-7), ProjectBlockState.Overdue),
                (Tuesday.AddDays(1), Nine, new TimeOnly(9, 45), Tuesday, ProjectBlockState.Upcoming),
            },
            Rows());
    }

    [Fact]
    public void ACompletedMovedOccurrence_IsDoneAtItsShownDate()
    {
        var series = AddTuesdays();
        _calendar.MoveOccurrence(series.Id, Tuesday.AddDays(-7), Tuesday.AddDays(-6), Ten, new TimeOnly(11, 0));

        _calendar.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(-7), completed: true);

        Assert.Equal(
            new[]
            {
                (Tuesday, Four, Five, Tuesday, ProjectBlockState.Upcoming),
                (Tuesday.AddDays(-6), Ten, new TimeOnly(11, 0), Tuesday.AddDays(-7), ProjectBlockState.Done),
            },
            Rows());
    }

    [Fact]
    public void AnOccurrenceMovedEarlierToday_HasElapsed_ByItsOwnEnd()
    {
        var series = AddTuesdays();

        _calendar.MoveOccurrence(series.Id, Tuesday, Tuesday, Nine, Ten);

        Assert.Equal(
            new[]
            {
                (Tuesday, Nine, Ten, Tuesday, ProjectBlockState.Overdue),
                (Tuesday.AddDays(7), Four, Five, Tuesday.AddDays(7), ProjectBlockState.Upcoming),
            },
            Rows());
    }

    // ---- The Overdue row: the most recent occurrence whose place in the series has elapsed decides ----

    /// <summary>Today at 18:00: today's occurrence has ended, so it is the most recent elapsed one.</summary>
    private void AfterTodaysOccurrence() => _f.Now = new DateTimeOffset(Tuesday.ToDateTime(new TimeOnly(18, 0)));

    [Fact]
    public void ASeriesWithNoExceptions_ListsWhatItAlwaysListed()
    {
        var series = AddTuesdays();
        _calendar.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(-14), completed: true);

        Assert.Equal(
            new[]
            {
                (Tuesday.AddDays(-7), Four, Five, Tuesday.AddDays(-7), ProjectBlockState.Overdue),
                (Tuesday, Four, Five, Tuesday, ProjectBlockState.Upcoming),
                (Tuesday.AddDays(-14), Four, Five, Tuesday.AddDays(-14), ProjectBlockState.Done),
            },
            Rows());

        AfterTodaysOccurrence();

        Assert.Equal(
            new[]
            {
                (Tuesday, Four, Five, Tuesday, ProjectBlockState.Overdue),
                (Tuesday.AddDays(7), Four, Five, Tuesday.AddDays(7), ProjectBlockState.Upcoming),
                (Tuesday.AddDays(-14), Four, Five, Tuesday.AddDays(-14), ProjectBlockState.Done),
            },
            Rows());
    }

    [Fact]
    public void CompletingTheMostRecentElapsedOccurrence_LeavesNoOverdueRow()
    {
        var series = AddTuesdays();
        AfterTodaysOccurrence();

        _calendar.SetOccurrenceCompletion(series.Id, Tuesday, completed: true);

        Assert.Equal(
            new[]
            {
                (Tuesday.AddDays(7), Four, Five, Tuesday.AddDays(7), ProjectBlockState.Upcoming),
                (Tuesday, Four, Five, Tuesday, ProjectBlockState.Done),
            },
            Rows());
    }

    [Fact]
    public void SkippingTheMostRecentElapsedOccurrence_LeavesNoOverdueRow_AndDoesNotSurfaceTheOneBefore()
    {
        var series = AddTuesdays();
        AfterTodaysOccurrence();

        _calendar.SkipOccurrence(series.Id, Tuesday);

        Assert.Equal(
            new[] { (Tuesday.AddDays(7), Four, Five, Tuesday.AddDays(7), ProjectBlockState.Upcoming) },
            Rows());
    }

    [Fact]
    public void MovingTheMostRecentElapsedOccurrenceToTomorrow_LeavesNoOverdueRow_AndListsItAsUpcoming()
    {
        var series = AddTuesdays();
        AfterTodaysOccurrence();

        _calendar.MoveOccurrence(series.Id, Tuesday, Tuesday.AddDays(1), Nine, new TimeOnly(9, 45));

        Assert.Equal(
            new[] { (Tuesday.AddDays(1), Nine, new TimeOnly(9, 45), Tuesday, ProjectBlockState.Upcoming) },
            Rows());
    }

    [Fact]
    public void MovingTheMostRecentElapsedOccurrenceToAnotherElapsedTime_KeepsItOverdue_WhereItNowSits()
    {
        var series = AddTuesdays();
        AfterTodaysOccurrence();

        // To Monday, November 2: before last Tuesday's, which must not take its place.
        _calendar.MoveOccurrence(series.Id, Tuesday, Tuesday.AddDays(-8), Ten, new TimeOnly(11, 0));

        Assert.Equal(
            new[]
            {
                (Tuesday.AddDays(-8), Ten, new TimeOnly(11, 0), Tuesday, ProjectBlockState.Overdue),
                (Tuesday.AddDays(7), Four, Five, Tuesday.AddDays(7), ProjectBlockState.Upcoming),
            },
            Rows());
    }

    [Fact]
    public void AnOccurrenceMovedFromAheadIntoThePast_GivesWayToALaterElapsedPlaceInTheSeries()
    {
        var series = AddTuesdays();
        AfterTodaysOccurrence();

        // Next Tuesday's, moved to yesterday morning, sits in the past unresolved; but today's
        // place in the series elapsed after it, and today's was skipped.
        _calendar.MoveOccurrence(series.Id, Tuesday.AddDays(7), Tuesday.AddDays(-1), Ten, new TimeOnly(11, 0));
        _calendar.SkipOccurrence(series.Id, Tuesday);

        Assert.Equal(
            new[] { (Tuesday.AddDays(14), Four, Five, Tuesday.AddDays(14), ProjectBlockState.Upcoming) },
            Rows());
    }

    // ---- From the re-review of the H1c fix: the Overdue rule as built ----

    /// <summary>
    /// A ruling, as built: an occurrence moved in from ahead and completed is the most recent
    /// elapsed run, so it lets an older missed occurrence go quietly, exactly as completing the
    /// latest natural occurrence does. November 3 was missed; November 17 is moved to Monday,
    /// November 9, and completed. It is Tuesday, November 10, at 14:10.
    /// </summary>
    [Fact]
    public void AnOccurrenceMovedInFromAheadAndCompleted_LetsAnOlderMissedOneGoQuietly()
    {
        var series = AddTuesdays();
        _calendar.MoveOccurrence(series.Id, Tuesday.AddDays(7), Tuesday.AddDays(-1), Ten, new TimeOnly(11, 0));

        _calendar.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(7), completed: true);

        Assert.Equal(
            new[]
            {
                (Tuesday, Four, Five, Tuesday, ProjectBlockState.Upcoming),
                (Tuesday.AddDays(-1), Ten, new TimeOnly(11, 0), Tuesday.AddDays(7), ProjectBlockState.Done),
            },
            Rows());
    }

    /// <summary>
    /// The tie-break: next Tuesday's occurrence, moved onto exactly November 3 at 16:00 to 17:00,
    /// ends at the moment that place in the series elapsed. A tie is not later, so the moved one
    /// decides: the Overdue row is it, not November 3's own.
    /// </summary>
    [Fact]
    public void AnOccurrenceMovedInFromAhead_ToExactlyTheTimeOfAnElapsedPlace_Decides()
    {
        var series = AddTuesdays();

        _calendar.MoveOccurrence(series.Id, Tuesday.AddDays(7), Tuesday.AddDays(-7), Four, Five);

        Assert.Equal(
            new[]
            {
                (Tuesday.AddDays(-7), Four, Five, Tuesday.AddDays(7), ProjectBlockState.Overdue),
                (Tuesday, Four, Five, Tuesday, ProjectBlockState.Upcoming),
            },
            Rows());
    }

    /// <summary>
    /// The same tie, seeded so that the tie-break is what decides: November 3's own occurrence
    /// was moved earlier that day (9:00 to 10:00), so it is listed among the moved occurrences
    /// and seen before next Tuesday's, which is moved onto November 3 at 16:00 to 17:00. Both
    /// decide at November 3, 17:00; the later original date wins, so the Overdue row is next
    /// Tuesday's occurrence, not November 3's own.
    /// </summary>
    [Fact]
    public void ATieWithAnElapsedPlaceSeenFirst_IsStillDecidedByTheOccurrenceMovedInFromAhead()
    {
        var series = AddTuesdays();
        _calendar.MoveOccurrence(series.Id, Tuesday.AddDays(-7), Tuesday.AddDays(-7), Nine, Ten);

        _calendar.MoveOccurrence(series.Id, Tuesday.AddDays(7), Tuesday.AddDays(-7), Four, Five);

        Assert.Equal(
            new[]
            {
                (Tuesday.AddDays(-7), Four, Five, Tuesday.AddDays(7), ProjectBlockState.Overdue),
                (Tuesday, Four, Five, Tuesday, ProjectBlockState.Upcoming),
            },
            Rows());
    }

    /// <summary>
    /// The deciding occurrence was moved out of the window into the past: today's, moved to
    /// Monday, October 26, fifteen days back. The Overdue row is that occurrence where it sits,
    /// even though its date is outside the 14 days. It is 18:00, after today's place.
    /// </summary>
    [Fact]
    public void ADecidingOccurrenceMovedOutOfTheWindowIntoThePast_IsTheOverdueRow_WhereItSits()
    {
        var series = AddTuesdays();
        AfterTodaysOccurrence();

        _calendar.MoveOccurrence(series.Id, Tuesday, Tuesday.AddDays(-15), Ten, new TimeOnly(11, 0));

        Assert.Equal(
            new[]
            {
                (Tuesday.AddDays(-15), Ten, new TimeOnly(11, 0), Tuesday, ProjectBlockState.Overdue),
                (Tuesday.AddDays(7), Four, Five, Tuesday.AddDays(7), ProjectBlockState.Upcoming),
            },
            Rows());
    }

    public void Dispose() => _f.Dispose();
}
