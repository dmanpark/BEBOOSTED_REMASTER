using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// The one rule for a session's occurrences in a range, on plain objects: what the calendar,
/// and the services that expand sessions on their own, get for one block and its exceptions.
/// </summary>
public sealed class OccurrenceExpansionTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 14, 10, 0, TimeSpan.FromHours(-8));
    private static readonly DateOnly Tuesday = new(2026, 11, 10);
    private static readonly TimeOnly Four = new(16, 0);
    private static readonly TimeOnly Five = new(17, 0);
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly Ten = new(10, 0);

    private static CalendarBlock Tuesdays()
        => CalendarBlock.CreateTaskSession(
            TaskId.New(), Tuesday.AddDays(-21), Four, Five, Now, RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));

    [Fact]
    public void Expand_LeavesASkipOut_AndPutsAMoveAtItsShownDateAndOwnTimes()
    {
        var series = Tuesdays();
        OccurrenceException[] exceptions =
        [
            OccurrenceException.Skip(series, Tuesday),
            OccurrenceException.Move(series, Tuesday.AddDays(-7), Tuesday.AddDays(1), Nine, Ten),
            OccurrenceException.Move(series, Tuesday.AddDays(7), Tuesday.AddDays(15), Nine, Ten),
        ];

        var expanded = OccurrenceExpansion.Expand(series, exceptions, Tuesday.AddDays(-14), Tuesday.AddDays(7));

        Assert.Equal(
            new[]
            {
                new ExpandedOccurrence(Tuesday.AddDays(-14), Tuesday.AddDays(-14), Four, Five, IsMoved: false),
                new ExpandedOccurrence(Tuesday.AddDays(-7), Tuesday.AddDays(1), Nine, Ten, IsMoved: true),
            },
            expanded.ToArray());
    }

    [Fact]
    public void Expand_IgnoresExceptionsThatDoNotApplyToTheBlock()
    {
        var series = Tuesdays();
        var other = Tuesdays();
        OccurrenceException[] exceptions =
        [
            OccurrenceException.Skip(other, Tuesday),
            OccurrenceException.Rehydrate(
                series.Id, Tuesday.AddDays(1), OccurrenceExceptionKind.Moved, Tuesday.AddDays(2), Nine, Ten),
        ];

        var expanded = OccurrenceExpansion.Expand(series, exceptions, Tuesday, Tuesday.AddDays(6));

        Assert.Equal(
            new[] { new ExpandedOccurrence(Tuesday, Tuesday, Four, Five, IsMoved: false) },
            expanded.ToArray());
    }

    [Fact]
    public void Expand_AOneOffSession_YieldsItsOwnDateOnly_AndIgnoresExceptions()
    {
        var oneOff = CalendarBlock.CreateTaskSession(TaskId.New(), Tuesday, Four, Five, Now);
        OccurrenceException[] exceptions =
        [
            OccurrenceException.Rehydrate(oneOff.Id, Tuesday, OccurrenceExceptionKind.Skip, null, null, null),
        ];

        Assert.Equal(
            new[] { new ExpandedOccurrence(Tuesday, Tuesday, Four, Five, IsMoved: false) },
            OccurrenceExpansion.Expand(oneOff, exceptions, Tuesday.AddDays(-1), Tuesday.AddDays(1)).ToArray());
        Assert.Empty(OccurrenceExpansion.Expand(oneOff, exceptions, Tuesday.AddDays(1), Tuesday.AddDays(6)));
    }

    [Fact]
    public void Expand_ARangeThatEndsOnTheLastDate_StopsThere()
    {
        var series = Tuesdays();
        var lastTuesday = DateOnly.MaxValue.AddDays(
            -(((int)DateOnly.MaxValue.DayOfWeek - (int)DayOfWeek.Tuesday + 7) % 7));
        OccurrenceException[] exceptions =
        [
            OccurrenceException.Move(series, lastTuesday, DateOnly.MaxValue, Nine, Ten),
        ];

        var expanded = OccurrenceExpansion.Expand(
            series, exceptions, lastTuesday.AddDays(-7), DateOnly.MaxValue);

        Assert.Equal(
            new[]
            {
                new ExpandedOccurrence(lastTuesday.AddDays(-7), lastTuesday.AddDays(-7), Four, Five, IsMoved: false),
                new ExpandedOccurrence(lastTuesday, DateOnly.MaxValue, Nine, Ten, IsMoved: true),
            },
            expanded.ToArray());
    }

    [Fact]
    public void Enumerate_YieldsWhatExpandYields_ForASkipAMoveInAMoveOutAndAMoveWithin()
    {
        var series = Tuesdays();
        OccurrenceException[] exceptions =
        [
            OccurrenceException.Skip(series, Tuesday.AddDays(-7)),

            // In: from before the range into it.
            OccurrenceException.Move(series, Tuesday.AddDays(-21), Tuesday.AddDays(1), Nine, Ten),

            // Out: from the range to after it.
            OccurrenceException.Move(series, Tuesday.AddDays(7), Tuesday.AddDays(22), Nine, Ten),

            // Within: from one day of the range to an earlier one.
            OccurrenceException.Move(series, Tuesday, Tuesday.AddDays(-13), Nine, Ten),
        ];
        var from = Tuesday.AddDays(-14);
        var to = Tuesday.AddDays(14);

        var expanded = OccurrenceExpansion.Expand(series, exceptions, from, to);
        var enumerated = OccurrenceExpansion.Enumerate(series, exceptions, from, to).ToList();

        Assert.Equal(
            new[]
            {
                new ExpandedOccurrence(Tuesday.AddDays(-14), Tuesday.AddDays(-14), Four, Five, IsMoved: false),
                new ExpandedOccurrence(Tuesday, Tuesday.AddDays(-13), Nine, Ten, IsMoved: true),
                new ExpandedOccurrence(Tuesday.AddDays(-21), Tuesday.AddDays(1), Nine, Ten, IsMoved: true),
                new ExpandedOccurrence(Tuesday.AddDays(14), Tuesday.AddDays(14), Four, Five, IsMoved: false),
            },
            expanded.ToArray());

        // In no particular order; each occurrence is named once by its original date.
        Assert.Equal(
            expanded.OrderBy(occurrence => occurrence.OriginalDate),
            enumerated.OrderBy(occurrence => occurrence.OriginalDate));
    }

    [Fact]
    public void At_PutsAMovedOccurrenceWhereItSits_AndAnyOtherWhereTheSeriesPutsIt()
    {
        var series = Tuesdays();
        OccurrenceException[] exceptions =
        [
            OccurrenceException.Move(series, Tuesday.AddDays(-7), Tuesday.AddDays(1), Nine, new TimeOnly(9, 45)),
            OccurrenceException.Skip(series, Tuesday),
        ];

        Assert.Equal(
            new ExpandedOccurrence(Tuesday.AddDays(-7), Tuesday.AddDays(1), Nine, new TimeOnly(9, 45), IsMoved: true),
            OccurrenceExpansion.At(series, exceptions, Tuesday.AddDays(-7)));
        Assert.Equal(
            new ExpandedOccurrence(Tuesday, Tuesday, Four, Five, IsMoved: false),
            OccurrenceExpansion.At(series, exceptions, Tuesday));
        Assert.Equal(
            new ExpandedOccurrence(Tuesday.AddDays(7), Tuesday.AddDays(7), Four, Five, IsMoved: false),
            OccurrenceExpansion.At(series, exceptions, Tuesday.AddDays(7)));
    }

    [Fact]
    public void At_IgnoresAMoveThatDoesNotApplyToTheBlock()
    {
        var series = Tuesdays();
        var other = Tuesdays();
        OccurrenceException[] exceptions =
        [
            OccurrenceException.Move(other, Tuesday, Tuesday.AddDays(1), Nine, Ten),
            OccurrenceException.Rehydrate(
                series.Id, Tuesday.AddDays(1), OccurrenceExceptionKind.Moved, Tuesday.AddDays(2), Nine, Ten),
        ];

        Assert.Equal(
            new ExpandedOccurrence(Tuesday, Tuesday, Four, Five, IsMoved: false),
            OccurrenceExpansion.At(series, exceptions, Tuesday));
        Assert.Equal(
            new ExpandedOccurrence(Tuesday.AddDays(1), Tuesday.AddDays(1), Four, Five, IsMoved: false),
            OccurrenceExpansion.At(series, exceptions, Tuesday.AddDays(1)));
    }

    [Fact]
    public void ExpandedOccurrence_MeasuresItsOwnLength()
        => Assert.Equal(
            TimeSpan.FromMinutes(45),
            new ExpandedOccurrence(Tuesday, Tuesday.AddDays(1), Nine, new TimeOnly(9, 45), IsMoved: true).Duration);
}
