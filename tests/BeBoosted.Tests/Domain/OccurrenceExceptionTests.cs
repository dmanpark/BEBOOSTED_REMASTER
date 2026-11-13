using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Tests.Domain;

/// <summary>
/// An occurrence exception skips or moves one occurrence of a repeating local session,
/// named by its original date. It is checked against the session in this order: a local
/// session, then repeating and occurring on that date, then (for a move) the times. Only
/// the existing refusal sentences are used.
/// </summary>
public sealed class OccurrenceExceptionTests
{
    private const string ExternalRefusal = "External events are never edited by BeBoosted.";
    private const string NoOccurrenceRefusal = "That repeating task has no occurrence on that date.";
    private const string TimesRefusal = "A block must end after it starts.";

    private static readonly DateTimeOffset Now = new(2026, 11, 10, 14, 0, 0, TimeSpan.FromHours(-8));

    /// <summary>A Tuesday; the series below starts here.</summary>
    private static readonly DateOnly Tuesday = new(2026, 11, 10);

    private static CalendarBlock RepeatingSession()
        => CalendarBlock.CreateTaskSession(
            TaskId.New(), Tuesday, new TimeOnly(16, 0), new TimeOnly(17, 0), Now,
            RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));

    private static CalendarBlock OneOffSession()
        => CalendarBlock.CreateTaskSession(
            TaskId.New(), Tuesday, new TimeOnly(16, 0), new TimeOnly(17, 0), Now);

    private static CalendarBlock RepeatingExternalEvent()
        => CalendarBlock.Rehydrate(
            CalendarBlockId.New(), null, "External", Tuesday, new TimeOnly(9, 0), new TimeOnly(10, 0),
            BlockKind.ExternalEvent, RecurrenceRule.Weekly(1, DayOfWeek.Tuesday),
            "google", "evt-1", 0, BlockOutcome.None, null, Now, Now);

    [Fact]
    public void TheKinds_ArePersistedAsOneForSkipAndTwoForMoved()
    {
        Assert.Equal(1, (int)OccurrenceExceptionKind.Skip);
        Assert.Equal(2, (int)OccurrenceExceptionKind.Moved);
    }

    [Fact]
    public void Skip_NamesTheOriginalDate_CarriesNoMovedFields_AndLeavesTheSessionAlone()
    {
        var session = RepeatingSession();

        var skip = OccurrenceException.Skip(session, Tuesday.AddDays(7));

        Assert.Equal(session.Id, skip.BlockId);
        Assert.Equal(Tuesday.AddDays(7), skip.OccurrenceDate);
        Assert.Equal(OccurrenceExceptionKind.Skip, skip.Kind);
        Assert.Null(skip.MovedDate);
        Assert.Null(skip.MovedStart);
        Assert.Null(skip.MovedEnd);
        Assert.Equal(Now, session.ModifiedAt);
    }

    [Fact]
    public void Move_NamesTheOriginalDate_AndCarriesTheNewDateStartAndEnd()
    {
        var session = RepeatingSession();

        var move = OccurrenceException.Move(
            session, Tuesday, Tuesday.AddDays(2), new TimeOnly(10, 0), new TimeOnly(11, 30));

        Assert.Equal(session.Id, move.BlockId);
        Assert.Equal(Tuesday, move.OccurrenceDate);
        Assert.Equal(OccurrenceExceptionKind.Moved, move.Kind);
        Assert.Equal(Tuesday.AddDays(2), move.MovedDate);
        Assert.Equal(new TimeOnly(10, 0), move.MovedStart);
        Assert.Equal(new TimeOnly(11, 30), move.MovedEnd);
        Assert.Equal(new TimeOnly(16, 0), session.StartTime);
        Assert.Equal(Now, session.ModifiedAt);
    }

    [Fact]
    public void Move_OntoADateTheSeriesAlreadyOccursOn_IsAllowed()
    {
        var session = RepeatingSession();

        var move = OccurrenceException.Move(
            session, Tuesday, Tuesday.AddDays(7), new TimeOnly(9, 0), new TimeOnly(10, 0));

        Assert.Equal(Tuesday.AddDays(7), move.MovedDate);
    }

    [Fact]
    public void SkipAndMove_RefuseAnExternalEvent()
    {
        var external = RepeatingExternalEvent();

        var skip = Assert.Throws<DomainException>(() => OccurrenceException.Skip(external, Tuesday));
        var move = Assert.Throws<DomainException>(() => OccurrenceException.Move(
            external, Tuesday, Tuesday.AddDays(1), new TimeOnly(9, 0), new TimeOnly(10, 0)));

        Assert.Equal(ExternalRefusal, skip.Message);
        Assert.Equal(ExternalRefusal, move.Message);
    }

    [Fact]
    public void SkipAndMove_RefuseAOneOffSession()
    {
        var oneOff = OneOffSession();

        var skip = Assert.Throws<DomainException>(() => OccurrenceException.Skip(oneOff, Tuesday));
        var move = Assert.Throws<DomainException>(() => OccurrenceException.Move(
            oneOff, Tuesday, Tuesday.AddDays(1), new TimeOnly(9, 0), new TimeOnly(10, 0)));

        Assert.Equal(NoOccurrenceRefusal, skip.Message);
        Assert.Equal(NoOccurrenceRefusal, move.Message);
    }

    [Fact]
    public void SkipAndMove_RefuseADateTheSeriesDoesNotOccurOn()
    {
        var session = RepeatingSession();
        var wednesday = Tuesday.AddDays(1);
        var tuesdayBeforeTheSeriesStarts = Tuesday.AddDays(-7);

        foreach (var date in new[] { wednesday, tuesdayBeforeTheSeriesStarts })
        {
            var skip = Assert.Throws<DomainException>(() => OccurrenceException.Skip(session, date));
            var move = Assert.Throws<DomainException>(() => OccurrenceException.Move(
                session, date, Tuesday.AddDays(2), new TimeOnly(9, 0), new TimeOnly(10, 0)));

            Assert.Equal(NoOccurrenceRefusal, skip.Message);
            Assert.Equal(NoOccurrenceRefusal, move.Message);
        }
    }

    [Fact]
    public void Move_RefusesAnEndThatIsNotAfterItsStart_SoAMoveNeverCrossesMidnight()
    {
        var session = RepeatingSession();
        (TimeOnly Start, TimeOnly End)[] refused =
        [
            (new TimeOnly(10, 0), new TimeOnly(10, 0)),
            (new TimeOnly(11, 0), new TimeOnly(10, 0)),
            (new TimeOnly(23, 30), new TimeOnly(0, 30)),
        ];

        foreach (var (start, end) in refused)
        {
            var error = Assert.Throws<DomainException>(
                () => OccurrenceException.Move(session, Tuesday, Tuesday.AddDays(2), start, end));

            Assert.Equal(TimesRefusal, error.Message);
        }
    }

    [Fact]
    public void Move_ChecksTheSessionFirst_ThenTheDate_ThenTheTimes()
    {
        var backwards = (Start: new TimeOnly(11, 0), End: new TimeOnly(10, 0));
        var wednesday = Tuesday.AddDays(1);

        var external = Assert.Throws<DomainException>(() => OccurrenceException.Move(
            RepeatingExternalEvent(), wednesday, Tuesday.AddDays(2), backwards.Start, backwards.End));
        var oneOff = Assert.Throws<DomainException>(() => OccurrenceException.Move(
            OneOffSession(), wednesday, Tuesday.AddDays(2), backwards.Start, backwards.End));
        var notAnOccurrence = Assert.Throws<DomainException>(() => OccurrenceException.Move(
            RepeatingSession(), wednesday, Tuesday.AddDays(2), backwards.Start, backwards.End));

        Assert.Equal(ExternalRefusal, external.Message);
        Assert.Equal(NoOccurrenceRefusal, oneOff.Message);
        Assert.Equal(NoOccurrenceRefusal, notAnOccurrence.Message);
    }

    [Fact]
    public void Rehydrate_RebuildsASkipAndAMove_EqualToWhatTheFactoriesMade()
    {
        var session = RepeatingSession();
        var skip = OccurrenceException.Skip(session, Tuesday);
        var move = OccurrenceException.Move(
            session, Tuesday.AddDays(7), Tuesday.AddDays(9), new TimeOnly(8, 0), new TimeOnly(8, 45));

        Assert.Equal(
            skip,
            OccurrenceException.Rehydrate(
                session.Id, Tuesday, OccurrenceExceptionKind.Skip, null, null, null));
        Assert.Equal(
            move,
            OccurrenceException.Rehydrate(
                session.Id, Tuesday.AddDays(7), OccurrenceExceptionKind.Moved,
                Tuesday.AddDays(9), new TimeOnly(8, 0), new TimeOnly(8, 45)));
    }

    [Fact]
    public void Rehydrate_RefusesAMoveMissingAnyOfItsDateStartOrEnd()
    {
        var id = CalendarBlockId.New();
        DateOnly? date = Tuesday.AddDays(2);
        TimeOnly? start = new TimeOnly(10, 0);
        TimeOnly? end = new TimeOnly(11, 0);

        Assert.Throws<ArgumentException>(() => OccurrenceException.Rehydrate(
            id, Tuesday, OccurrenceExceptionKind.Moved, null, start, end));
        Assert.Throws<ArgumentException>(() => OccurrenceException.Rehydrate(
            id, Tuesday, OccurrenceExceptionKind.Moved, date, null, end));
        Assert.Throws<ArgumentException>(() => OccurrenceException.Rehydrate(
            id, Tuesday, OccurrenceExceptionKind.Moved, date, start, null));
    }

    [Fact]
    public void Rehydrate_RefusesASkipCarryingAnyMovedField()
    {
        var id = CalendarBlockId.New();

        Assert.Throws<ArgumentException>(() => OccurrenceException.Rehydrate(
            id, Tuesday, OccurrenceExceptionKind.Skip, Tuesday.AddDays(2), null, null));
        Assert.Throws<ArgumentException>(() => OccurrenceException.Rehydrate(
            id, Tuesday, OccurrenceExceptionKind.Skip, null, new TimeOnly(10, 0), null));
        Assert.Throws<ArgumentException>(() => OccurrenceException.Rehydrate(
            id, Tuesday, OccurrenceExceptionKind.Skip, null, null, new TimeOnly(11, 0)));
    }

    [Fact]
    public void Rehydrate_RefusesAKindThatIsNeitherSkipNorMoved()
    {
        var id = CalendarBlockId.New();

        Assert.Throws<ArgumentException>(() => OccurrenceException.Rehydrate(
            id, Tuesday, (OccurrenceExceptionKind)0, null, null, null));
        Assert.Throws<ArgumentException>(() => OccurrenceException.Rehydrate(
            id, Tuesday, (OccurrenceExceptionKind)3, Tuesday.AddDays(2), new TimeOnly(10, 0), new TimeOnly(11, 0)));
    }
}
