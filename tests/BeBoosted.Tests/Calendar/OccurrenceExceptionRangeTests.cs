using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// <see cref="CalendarService.GetOccurrences"/> with exceptions applied: a skipped occurrence
/// is absent, a moved one sits at its shown date and its own times wherever its original date
/// is, an exception that no longer applies is ignored, and the list stays in shown order. The
/// handoff reads order a moved occurrence by where it sits too.
/// </summary>
public sealed class OccurrenceExceptionRangeTests : IDisposable
{
    private static readonly DateOnly Tuesday = OccurrenceExceptionFixture.Tuesday;
    private static readonly TimeOnly Four = new(16, 0);
    private static readonly TimeOnly Five = new(17, 0);
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly Ten = new(10, 0);

    private readonly OccurrenceExceptionFixture _world = new();

    /// <summary>Tuesdays 16:00–17:00, from three weeks before today.</summary>
    private CalendarBlock AddTuesdays()
        => _world.AddSeries(Tuesday.AddDays(-21), Four, Five, DayOfWeek.Tuesday);

    private List<BlockOccurrence> OccurrencesOf(
        CalendarBlock session, DateOnly from, DateOnly to, CalendarService? service = null)
        => (service ?? _world.Service).GetOccurrences(from, to)
            .Where(o => o.Block.Id == session.Id)
            .ToList();

    // ---- Where a moved occurrence appears ----

    [Fact]
    public void AMovedOccurrence_AppearsAtItsShownDate_WhenItsOriginalDateIsOutsideTheRange()
    {
        var series = AddTuesdays();
        _world.Service.MoveOccurrence(
            series.Id, Tuesday.AddDays(-7), Tuesday.AddDays(1), Nine, new TimeOnly(9, 30));

        var week = OccurrencesOf(series, Tuesday, Tuesday.AddDays(6));

        Assert.Equal(new[] { Tuesday, Tuesday.AddDays(1) }, week.Select(o => o.Date).ToArray());
        var moved = week[1];
        Assert.Equal(Tuesday.AddDays(-7), moved.OriginalDate);
        Assert.Equal(Nine, moved.StartTime);
        Assert.Equal(new TimeOnly(9, 30), moved.EndTime);
        Assert.True(moved.IsMoved);
    }

    [Fact]
    public void AMovedOccurrence_IsCompletedByItsOriginalDate_EvenWhenThatDateIsOutsideTheRange()
    {
        var series = AddTuesdays();
        _world.Service.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(-7), completed: true);
        _world.Service.MoveOccurrence(
            series.Id, Tuesday.AddDays(-7), Tuesday.AddDays(1), Nine, new TimeOnly(9, 30));

        var week = OccurrencesOf(series, Tuesday, Tuesday.AddDays(6));

        Assert.False(week.Single(o => o.Date == Tuesday).IsCompleted);
        Assert.True(week.Single(o => o.Date == Tuesday.AddDays(1)).IsCompleted);
    }

    [Fact]
    public void AnOccurrenceMovedOutOfTheRange_IsLeftOut()
    {
        var series = AddTuesdays();
        _world.Service.MoveOccurrence(series.Id, Tuesday, Tuesday.AddDays(8), Nine, Ten);

        Assert.Empty(OccurrencesOf(series, Tuesday.AddDays(-6), Tuesday.AddDays(6)));
        var elsewhere = Assert.Single(OccurrencesOf(series, Tuesday.AddDays(8), Tuesday.AddDays(8)));
        Assert.Equal(Tuesday, elsewhere.OriginalDate);
    }

    [Fact]
    public void AnOccurrenceMovedBeforeItsSeriesStarts_AppearsInARangeThatEndsBeforeTheSeries()
    {
        var series = _world.AddSeries(Tuesday.AddDays(7), Four, Five, DayOfWeek.Tuesday);
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(7), Tuesday.AddDays(2), Nine, Ten);

        var week = OccurrencesOf(series, Tuesday, Tuesday.AddDays(6));

        var moved = Assert.Single(week);
        Assert.Equal(Tuesday.AddDays(2), moved.Date);
        Assert.Equal(Tuesday.AddDays(7), moved.OriginalDate);
        Assert.Equal(Nine, moved.StartTime);
    }

    [Fact]
    public void MovingOntoADateTheSeriesOccursOn_YieldsTwoOccurrencesThatDay_WithDifferentOriginalDates()
    {
        var series = AddTuesdays();
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(7), Tuesday, Nine, Ten);

        var day = OccurrencesOf(series, Tuesday, Tuesday);

        Assert.Equal(2, day.Count);
        Assert.Equal(new[] { Tuesday.AddDays(7), Tuesday }, day.Select(o => o.OriginalDate).ToArray());
        Assert.Equal(new[] { Nine, Four }, day.Select(o => o.StartTime).ToArray());
        Assert.Empty(ConflictDetector.FindConflicts(day));
    }

    [Fact]
    public void TheResult_StaysSortedByShownDate_ThenStart()
    {
        var afternoons = AddTuesdays();
        var mornings = _world.AddSeries(
            Tuesday.AddDays(-21), new TimeOnly(8, 0), new TimeOnly(8, 30), DayOfWeek.Tuesday, DayOfWeek.Thursday);
        _world.Service.MoveOccurrence(
            mornings.Id, Tuesday.AddDays(2), Tuesday, new TimeOnly(17, 30), new TimeOnly(18, 0));
        _world.Service.MoveOccurrence(
            afternoons.Id, Tuesday.AddDays(7), Tuesday.AddDays(1), new TimeOnly(7, 0), new TimeOnly(7, 30));

        var week = _world.Service.GetOccurrences(Tuesday, Tuesday.AddDays(6));

        Assert.Equal(
            new[]
            {
                (Tuesday, new TimeOnly(8, 0), mornings.Id),
                (Tuesday, Four, afternoons.Id),
                (Tuesday, new TimeOnly(17, 30), mornings.Id),
                (Tuesday.AddDays(1), new TimeOnly(7, 0), afternoons.Id),
            },
            week.Select(o => (o.Date, o.StartTime, o.Block.Id)).ToArray());
    }

    // ---- Exceptions that no longer apply are ignored ----

    [Fact]
    public void AnExceptionOfAnExternalEvent_IsIgnored()
    {
        var external = _world.AddExternal(Tuesday.AddDays(-7), RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        _world.Exceptions.Upsert(OccurrenceException.Rehydrate(
            external.Id, Tuesday, OccurrenceExceptionKind.Moved, Tuesday.AddDays(1), Nine, Ten));

        var week = OccurrencesOf(external, Tuesday, Tuesday.AddDays(6));

        var occurrence = Assert.Single(week);
        Assert.Equal(Tuesday, occurrence.Date);
        Assert.False(occurrence.IsMoved);
    }

    [Fact]
    public void AnExceptionOfASessionThatNoLongerRepeats_IsIgnored()
    {
        var series = _world.AddSeries(Tuesday, Four, Five, DayOfWeek.Tuesday);
        _world.Service.SkipOccurrence(series.Id, Tuesday);

        _world.Rewrite(series, recurrence: null);

        var day = Assert.Single(OccurrencesOf(series, Tuesday, Tuesday));
        Assert.Equal(Four, day.StartTime);
    }

    [Fact]
    public void AnExceptionOnADateTheSeriesNoLongerOccursOn_IsIgnored()
    {
        var series = _world.AddSeries(Tuesday.AddDays(-21), Four, Five, DayOfWeek.Tuesday, DayOfWeek.Thursday);
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(2), Tuesday.AddDays(3), Nine, Ten);

        _world.Rewrite(series, RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));

        var week = OccurrencesOf(series, Tuesday, Tuesday.AddDays(6));
        Assert.Equal(new[] { Tuesday }, week.Select(o => o.Date).ToArray());
    }

    [Fact]
    public void AnExceptionOfASessionThatIsGone_IsIgnored()
    {
        var series = AddTuesdays();
        var phantom = OccurrenceException.Rehydrate(
            CalendarBlockId.New(), Tuesday, OccurrenceExceptionKind.Moved, Tuesday.AddDays(1), Nine, Ten);
        var service = _world.CreateService(exceptions: new WithAPhantom(_world.Exceptions, phantom));

        var week = service.GetOccurrences(Tuesday, Tuesday.AddDays(6));

        var only = Assert.Single(week);
        Assert.Equal(series.Id, only.Block.Id);
    }

    // ---- Which note waits: earlier means where an occurrence sits now ----

    [Fact]
    public void GetHandoffFor_OrdersAMovedOccurrencesNote_ByWhereItSitsNow()
    {
        var series = AddTuesdays();
        _world.Service.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(-14), true, "two weeks ago");
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(-7), Tuesday.AddDays(1), Nine, Ten);
        _world.Service.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(-7), true, "moved past today");

        Assert.Equal("two weeks ago", _world.Service.GetHandoffFor(series.Id, Tuesday)?.Note);
        Assert.Equal("moved past today", _world.Service.GetHandoffFor(series.Id, Tuesday.AddDays(7))?.Note);
    }

    [Fact]
    public void GetHandoffFor_AMovedOccurrence_AsksFromWhereItSitsNow()
    {
        var series = AddTuesdays();
        _world.Service.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(-14), true, "two weeks ago");
        _world.Service.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(-7), true, "last week");

        _world.Service.MoveOccurrence(series.Id, Tuesday, Tuesday.AddDays(-8), Nine, Ten);

        Assert.Equal("two weeks ago", _world.Service.GetHandoffFor(series.Id, Tuesday)?.Note);
    }

    [Fact]
    public void GetTaskIdsWithHandoff_OrdersAMovedOccurrencesNote_ByWhereItSitsNow()
    {
        var series = AddTuesdays();
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(-7), Tuesday.AddDays(1), Nine, Ten);
        _world.Service.SetOccurrenceCompletion(series.Id, Tuesday.AddDays(-7), true, "moved past today");

        Assert.Empty(_world.Service.GetTaskIdsWithHandoff(Tuesday, Tuesday));
        Assert.Equal(
            series.TaskId,
            Assert.Single(_world.Service.GetTaskIdsWithHandoff(Tuesday.AddDays(7), Tuesday.AddDays(7))));
    }

    public void Dispose() => _world.Dispose();

    /// <summary>The real store plus one exception whose session does not exist.</summary>
    private sealed class WithAPhantom(IOccurrenceExceptionRepository inner, OccurrenceException phantom)
        : IOccurrenceExceptionRepository
    {
        public void Upsert(OccurrenceException exception) => inner.Upsert(exception);

        public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate) => inner.Remove(blockId, occurrenceDate);

        public OccurrenceException? Get(CalendarBlockId blockId, DateOnly occurrenceDate)
            => blockId == phantom.BlockId && occurrenceDate == phantom.OccurrenceDate
                ? phantom
                : inner.Get(blockId, occurrenceDate);

        public IReadOnlyList<OccurrenceException> GetForBlock(CalendarBlockId blockId)
            => blockId == phantom.BlockId ? [phantom] : inner.GetForBlock(blockId);

        public IReadOnlyList<OccurrenceException> GetBetween(DateOnly from, DateOnly to)
            => [phantom, .. inner.GetBetween(from, to)];
    }
}
