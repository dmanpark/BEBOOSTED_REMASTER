using BeBoosted.Application.Calendar;
using BeBoosted.Domain.Calendar;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// The weekday and week figures follow occurrence exceptions, on SQLite. A skipped occurrence
/// is not scheduled; a moved one is scheduled at its shown date with its own length; and, by
/// the owner's ruling of 2026-11-13, a run's realized minutes count on the date it actually
/// happened on, wherever its ledger row's original date is. Today is Tuesday, November 10, 2026:
/// the weekday window is September 15 to November 9 and the complete weeks are September 14 to
/// November 8.
/// </summary>
public sealed class OccurrenceExceptionCalibrationTests : IDisposable
{
    private static readonly DateOnly Tuesday = OccurrenceExceptionFixture.Tuesday;

    /// <summary>Tuesday, September 1, 2026: before both windows.</summary>
    private static readonly DateOnly LongAgo = Tuesday.AddDays(-70);

    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly Ten = new(10, 0);
    private static readonly TimeOnly HalfPastTen = new(10, 30);
    private static readonly TimeOnly Four = new(16, 0);
    private static readonly TimeOnly Five = new(17, 0);

    private readonly OccurrenceExceptionFixture _world = new();
    private readonly CalibrationService _calibration;

    public OccurrenceExceptionCalibrationTests()
        => _calibration = new CalibrationService(
            _world.Ledger, _world.Blocks, _world.Completions, _world.Exceptions, _world);

    /// <summary>Tuesdays 16:00–17:00 since before both windows: eight Tuesdays in each.</summary>
    private CalendarBlock AddTuesdays() => _world.AddSeries(LongAgo, Four, Five, DayOfWeek.Tuesday);

    /// <summary>Mondays 9:00–10:30 since before both windows.</summary>
    private CalendarBlock AddMondays() => _world.AddSeries(LongAgo.AddDays(-1), Nine, HalfPastTen, DayOfWeek.Monday);

    /// <summary>Moves one occurrence and completes it, as the session editor does.</summary>
    private void MoveAndComplete(
        CalendarBlock series, DateOnly originalDate, DateOnly shownDate, TimeOnly start, TimeOnly end)
    {
        _world.Service.MoveOccurrence(series.Id, originalDate, shownDate, start, end);
        _world.Service.SetOccurrenceCompletion(series.Id, originalDate, completed: true);
    }

    private WeekdayRealization WeekdayOf(DayOfWeek day) => Assert.IsType<WeekdayRealization>(_calibration.ForWeekday(day));

    // ---- Skip and move ----

    [Fact]
    public void ASkippedOccurrence_IsNotScheduled()
    {
        var series = AddTuesdays();

        _world.Service.SkipOccurrence(series.Id, Tuesday.AddDays(-7));

        Assert.Equal(7, WeekdayOf(DayOfWeek.Tuesday).WeeksSampled);
        Assert.Equal((60, 0, 7), _calibration.ForWeeks());
    }

    [Fact]
    public void AMovedOccurrence_IsScheduledAtItsShownDate_WithItsOwnLength()
    {
        var series = AddTuesdays();

        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(-7), Tuesday.AddDays(-6), Nine, new TimeOnly(9, 45));

        Assert.Equal(7, WeekdayOf(DayOfWeek.Tuesday).WeeksSampled);
        Assert.Null(_calibration.ForWeekday(DayOfWeek.Wednesday));
        Assert.Equal(58, _calibration.ForWeeks()?.PlannedMinutes); // (7 × 60 + 45) / 8
    }

    // ---- The owner's ruling: a run counts on the weekday it actually happened on ----

    [Fact]
    public void AMovedCompletedOccurrence_CountsTowardTheWeekdayItHappenedOn()
    {
        AddTuesdays();
        var mondays = AddMondays();

        // Monday, October 26, done on Tuesday, October 27.
        MoveAndComplete(mondays, Tuesday.AddDays(-15), Tuesday.AddDays(-14), Nine, HalfPastTen);

        var tuesdays = WeekdayOf(DayOfWeek.Tuesday);
        Assert.Equal(8, tuesdays.WeeksSampled);
        Assert.Equal(71, tuesdays.AveragePlannedMinutes);  // (8 × 60 + 90) / 8
        Assert.Equal(11, tuesdays.AverageRealizedMinutes); // 90 / 8
        var mondaysFigure = WeekdayOf(DayOfWeek.Monday);
        Assert.Equal(7, mondaysFigure.WeeksSampled);
        Assert.Equal(0, mondaysFigure.AverageRealizedMinutes);
    }

    [Fact]
    public void AnOccurrenceMovedIntoTheWindowFromOutsideIt_CountsTowardTheWeekdayItHappenedOn()
    {
        AddTuesdays();
        var mondays = AddMondays();

        // Monday, September 14, the day before the window, done on Tuesday, September 15, its first day.
        MoveAndComplete(mondays, Tuesday.AddDays(-57), Tuesday.AddDays(-56), Nine, HalfPastTen);

        var tuesdays = WeekdayOf(DayOfWeek.Tuesday);
        Assert.Equal(8, tuesdays.WeeksSampled);
        Assert.Equal(71, tuesdays.AveragePlannedMinutes);
        Assert.Equal(11, tuesdays.AverageRealizedMinutes);
    }

    [Fact]
    public void AnOccurrenceMovedOutOfTheWindow_NoLongerCountsTowardItsSeriesWeekday()
    {
        var mondays = AddMondays();

        // An hour every Monday afternoon too, so every Monday in the window stays sampled.
        _world.AddSeries(LongAgo.AddDays(-1), new TimeOnly(13, 0), new TimeOnly(14, 0), DayOfWeek.Monday);
        _world.Service.SetOccurrenceCompletion(mondays.Id, Tuesday.AddDays(-8), completed: true);

        // Monday, November 9, the window's last day, done today.
        MoveAndComplete(mondays, Tuesday.AddDays(-1), Tuesday, Nine, HalfPastTen);

        var mondaysFigure = WeekdayOf(DayOfWeek.Monday);
        Assert.Equal(8, mondaysFigure.WeeksSampled);
        Assert.Equal(139, mondaysFigure.AveragePlannedMinutes); // (7 × 90 + 8 × 60) / 8
        Assert.Equal(11, mondaysFigure.AverageRealizedMinutes); // 90 / 8
    }

    [Fact]
    public void ASeriesThatStartsAfterTheWindow_CountsAnOccurrenceMovedIntoIt()
    {
        AddTuesdays();
        var later = _world.AddSeries(Tuesday.AddDays(6), Nine, HalfPastTen, DayOfWeek.Monday);

        // Its first occurrence, Monday, November 16, done on Tuesday, November 3.
        MoveAndComplete(later, Tuesday.AddDays(6), Tuesday.AddDays(-7), Nine, HalfPastTen);

        var tuesdays = WeekdayOf(DayOfWeek.Tuesday);
        Assert.Equal(71, tuesdays.AveragePlannedMinutes);
        Assert.Equal(11, tuesdays.AverageRealizedMinutes);
    }

    [Fact]
    public void AnOccurrenceMovedOutOfTheWindowBackwards_NoLongerCountsTowardItsSeriesWeekday()
    {
        var mondays = AddMondays();

        // An hour every Monday afternoon too, so every Monday in the window stays sampled.
        _world.AddSeries(LongAgo.AddDays(-1), new TimeOnly(13, 0), new TimeOnly(14, 0), DayOfWeek.Monday);
        _world.Service.SetOccurrenceCompletion(mondays.Id, Tuesday.AddDays(-8), completed: true);

        // Monday, September 21, the window's first Monday, done on Sunday, September 13, before both windows.
        MoveAndComplete(mondays, Tuesday.AddDays(-50), Tuesday.AddDays(-58), Nine, HalfPastTen);

        var mondaysFigure = WeekdayOf(DayOfWeek.Monday);
        Assert.Equal(8, mondaysFigure.WeeksSampled);
        Assert.Equal(139, mondaysFigure.AveragePlannedMinutes); // (7 × 90 + 8 × 60) / 8
        Assert.Equal(11, mondaysFigure.AverageRealizedMinutes); // 90 / 8
        Assert.Equal((139, 11, 8), _calibration.ForWeeks());
    }

    [Fact]
    public void AnOccurrenceMovedOntoADayItsSeriesOccursOn_CountsBesideThatDaysOwn_BothCompleted()
    {
        var series = AddTuesdays();

        // Tuesday, November 3, moved onto Tuesday, October 27, and both done.
        MoveAndComplete(series, Tuesday.AddDays(-7), Tuesday.AddDays(-14), Nine, new TimeOnly(9, 45));
        _world.Service.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(-14), completed: true);

        var tuesdays = WeekdayOf(DayOfWeek.Tuesday);
        Assert.Equal(7, tuesdays.WeeksSampled);
        Assert.Equal(66, tuesdays.AveragePlannedMinutes);  // (7 × 60 + 45) / 7
        Assert.Equal(15, tuesdays.AverageRealizedMinutes); // (60 + 45) / 7
        Assert.Equal((66, 15, 7), _calibration.ForWeeks());
    }

    [Fact]
    public void ForWeeks_CountsAMovedRunInTheWeekItHappenedIn()
    {
        var mondays = AddMondays();

        // Monday, November 9, in the current week, done an hour long on Saturday, November 7.
        MoveAndComplete(mondays, Tuesday.AddDays(-1), Tuesday.AddDays(-3), Nine, Ten);

        Assert.Equal((98, 8, 8), _calibration.ForWeeks()); // (8 × 90 + 60) / 8, 60 / 8
    }

    // ---- What a ledger row or a completion says ----

    [Fact]
    public void ACompletedThenSkippedOccurrence_StillCountsAsRealized_ButIsNotScheduled()
    {
        var afternoons = AddTuesdays();
        _world.AddSeries(LongAgo, Nine, Ten, DayOfWeek.Tuesday);
        _world.Service.SetOccurrenceCompletion(afternoons.Id, Tuesday.AddDays(-7), completed: true);

        _world.Service.SkipOccurrence(afternoons.Id, Tuesday.AddDays(-7));

        var tuesdays = WeekdayOf(DayOfWeek.Tuesday);
        Assert.Equal(8, tuesdays.WeeksSampled);
        Assert.Equal(113, tuesdays.AveragePlannedMinutes); // (7 × 60 + 8 × 60) / 8
        Assert.Equal(8, tuesdays.AverageRealizedMinutes);  // 60 / 8
    }

    [Fact]
    public void AMovedCompletionWithoutALedgerRow_IsRealizedAtItsOwnLength()
    {
        var series = AddTuesdays();
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(-7), Tuesday.AddDays(-6), Nine, new TimeOnly(9, 45));

        // A completion from before the ledger existed.
        _world.Completions.Add(new OccurrenceCompletion(series.Id, Tuesday.AddDays(-7), _world.Now));

        Assert.Equal(6, _calibration.ForWeeks()?.RealizedMinutes); // 45 / 8
    }

    [Fact]
    public void ACompletedOccurrenceMovedAfterwards_IsRealizedAtTheMinutesItsRowStored()
    {
        var series = AddTuesdays();

        // Tuesday, November 3, done as the hour it was; then moved to Wednesday, 9:00–9:45.
        _world.Service.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(-7), completed: true);
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(-7), Tuesday.AddDays(-6), Nine, new TimeOnly(9, 45));

        Assert.Equal((58, 8, 8), _calibration.ForWeeks()); // (7 × 60 + 45) / 8, 60 / 8
    }

    [Fact]
    public void AMovedCompletedOccurrenceRestoredAfterwards_IsRealizedOnItsSeriesDay_AtTheMinutesItsRowStored()
    {
        var series = AddTuesdays();

        // Tuesday, November 3, done on Wednesday, 9:00–9:45, then put back on the schedule.
        MoveAndComplete(series, Tuesday.AddDays(-7), Tuesday.AddDays(-6), Nine, new TimeOnly(9, 45));
        Assert.True(_world.Service.RestoreOccurrence(series.Id, Tuesday.AddDays(-7)));

        var tuesdays = WeekdayOf(DayOfWeek.Tuesday);
        Assert.Equal(8, tuesdays.WeeksSampled);
        Assert.Equal(60, tuesdays.AveragePlannedMinutes);
        Assert.Equal(6, tuesdays.AverageRealizedMinutes); // 45 / 8
        Assert.Null(_calibration.ForWeekday(DayOfWeek.Wednesday));
    }

    public void Dispose() => _world.Dispose();
}
