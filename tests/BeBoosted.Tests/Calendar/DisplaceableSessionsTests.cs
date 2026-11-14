using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Infrastructure.Planning;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// The one query that decides what a drop can displace: given what is dragged, a date and a
/// start, the sessions it would overlap that a swap or a push may move, in start order (ties by
/// id). Another session is a local one-off session with no outcome whose task is open, or an
/// uncompleted occurrence of a local repeating session, named by its original date. External
/// events, pending proposals and sessions that already have an outcome never are.
/// </summary>
public sealed class DisplaceableSessionsTests : IDisposable
{
    private static readonly DateOnly Monday = OccurrenceExceptionFixture.Tuesday.AddDays(-1);
    private static readonly DateOnly Tuesday = OccurrenceExceptionFixture.Tuesday;
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);

    private readonly OccurrenceExceptionFixture _world = new();

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    private static SessionRef Ref(CalendarBlock oneOff) => new(oneOff.Id, oneOff.Date);

    /// <summary>A two-hour one-off on Monday, dragged onto Tuesday at nine (until eleven).</summary>
    private IReadOnlyList<DisplaceableSession> DropAtNineOnTuesday()
        => _world.Service.GetDisplaceableSessions(Ref(_world.AddOneOff(Monday, At(14), At(16))), Tuesday, At(9));

    [Fact]
    public void AnOpenOneOffSession_IsDisplaceable_ButOneWithAnOutcomeOrAClosedTaskIsNot()
    {
        var open = _world.AddOneOff(_world.AddTask("Essay"), Tuesday, At(9), At(9, 30));
        var resolved = _world.AddOneOff(Tuesday, At(9, 30), At(10));
        _world.Service.RecordOutcome(resolved.Id, BlockOutcome.DidntHappen);
        var closedTask = _world.AddTask("Closed");
        closedTask.Complete(_world.Now);
        _world.Tasks.Update(closedTask);
        _world.AddOneOff(closedTask, Tuesday, At(10), At(10, 30));

        var displaceable = DropAtNineOnTuesday();

        var only = Assert.Single(displaceable);
        Assert.Equal(Ref(open), only.Session);
        Assert.Equal("Essay", only.Title);
        Assert.Equal(new SessionPlace(Tuesday, At(9), At(9, 30)), only.Place);
    }

    [Fact]
    public void AnExternalEventOrAPendingProposal_IsNeverDisplaceable()
    {
        _world.AddExternal(Tuesday, At(9), At(10));
        var proposed = new ProposedBlock(
            CalendarBlockId.New(), _world.AddTask("Proposed").Id, Tuesday, At(10), At(11),
            new WhyEvidence(null, "1h", null, "Free", null));
        new SqlitePlanningProposalRepository(_world.Database.Factory)
            .Save(PlanningProposal.CreateDraft(PlanningPeriod.ForToday(Tuesday), [proposed], _world.Now));

        Assert.Empty(DropAtNineOnTuesday());
    }

    [Fact]
    public void AnUncompletedOccurrence_IsDisplaceable_ButACompletedOrSkippedOneIsNot()
    {
        var open = _world.AddSeries(Tuesday.AddDays(-21), At(9), At(9, 30), DayOfWeek.Tuesday);
        var completed = _world.AddSeries(Tuesday.AddDays(-21), At(9, 30), At(10), DayOfWeek.Tuesday);
        _world.Service.CompleteOccurrence(completed.Id, Tuesday);
        var skipped = _world.AddSeries(Tuesday.AddDays(-21), At(10), At(10, 30), DayOfWeek.Tuesday);
        _world.Service.SkipOccurrence(skipped.Id, Tuesday);

        var only = Assert.Single(DropAtNineOnTuesday());

        Assert.Equal(new SessionRef(open.Id, Tuesday), only.Session);
        Assert.Equal("Stats HW", only.Title);
    }

    [Fact]
    public void AMovedOccurrence_IsDisplaceableWhereItSitsNow_NotAtItsOriginalPlace()
    {
        var movedAway = _world.AddSeries(Tuesday.AddDays(-21), At(9), At(10), DayOfWeek.Tuesday);
        _world.Service.MoveOccurrence(movedAway.Id, Tuesday, Thursday, At(9), At(10));
        var movedIn = _world.AddSeries(Tuesday.AddDays(-20), At(16), At(17), DayOfWeek.Wednesday);
        _world.Service.MoveOccurrence(movedIn.Id, Tuesday.AddDays(1), Tuesday, At(10), At(10, 45));

        var only = Assert.Single(DropAtNineOnTuesday());

        Assert.Equal(new SessionRef(movedIn.Id, Tuesday.AddDays(1)), only.Session);
        Assert.Equal(new SessionPlace(Tuesday, At(10), At(10, 45)), only.Place);
    }

    [Fact]
    public void AMovedOccurrenceDroppedOnAnotherOccurrenceOfItsSeries_StillCountsItAsAnotherSession()
    {
        var series = _world.AddSeries(Tuesday.AddDays(-21), At(9), At(10), DayOfWeek.Tuesday);
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(7), Thursday, At(14), At(15));

        var displaceable = _world.Service.GetDisplaceableSessions(
            new SessionRef(series.Id, Tuesday.AddDays(7)), Tuesday, At(9, 30));

        var only = Assert.Single(displaceable);
        Assert.Equal(new SessionRef(series.Id, Tuesday), only.Session);
    }

    [Fact]
    public void AMovedOccurrence_IsMeasuredByItsOwnLength_NotItsSeries()
    {
        var series = _world.AddSeries(Tuesday.AddDays(-21), At(9), At(10), DayOfWeek.Tuesday);
        _world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(7), Thursday, At(14), At(15, 30));
        var oneOff = _world.AddOneOff(Tuesday, At(13), At(13, 30));
        var dragged = new SessionRef(series.Id, Tuesday.AddDays(7));

        var displaceable = _world.Service.GetDisplaceableSessions(dragged, Tuesday, At(12));

        Assert.Equal(Ref(oneOff), Assert.Single(displaceable).Session);
        Assert.Equal(Ref(oneOff), _world.Service.PreviewPush(dragged, Tuesday, At(12)).Pushed[0].Session);
    }

    [Fact]
    public void TheDraggedSessionItself_IsNeverInTheResult()
    {
        var dragged = _world.AddOneOff(Tuesday, At(9), At(10));

        Assert.Empty(_world.Service.GetDisplaceableSessions(Ref(dragged), Tuesday, At(9, 15)));
    }

    [Fact]
    public void TheResult_HoldsOnlyWhatOverlaps_InStartOrder_TiesById()
    {
        var touchingBefore = _world.AddOneOff(Tuesday, At(8), At(9));
        var late = _world.AddOneOff(Tuesday, At(10, 30), At(11, 30));
        var tiedA = _world.AddOneOff(Tuesday, At(9, 30), At(10));
        var tiedB = _world.AddOneOff(Tuesday, At(9, 30), At(10));
        var early = _world.AddOneOff(Tuesday, At(8, 30), At(9, 15));
        var touchingAfter = _world.AddOneOff(Tuesday, At(11), At(12));
        var (firstTied, secondTied) = string.CompareOrdinal(tiedA.Id.ToString(), tiedB.Id.ToString()) < 0
            ? (tiedA, tiedB)
            : (tiedB, tiedA);

        var displaceable = DropAtNineOnTuesday();

        Assert.Equal(
            [Ref(early), Ref(firstTied), Ref(secondTied), Ref(late)],
            displaceable.Select(d => d.Session));
        Assert.DoesNotContain(displaceable, d => d.Session == Ref(touchingBefore) || d.Session == Ref(touchingAfter));
    }

    [Fact]
    public void AnInboxTask_IsMeasuredByItsEstimate_OrHalfAnHourWithoutOne()
    {
        var at1015 = _world.AddOneOff(Tuesday, At(10, 15), At(11));
        var at0945 = _world.AddOneOff(Monday, At(9, 45), At(10, 15));
        var estimated = _world.AddTask("Long read", estimateMinutes: 90);
        var unestimated = _world.AddTask("Quick call");

        var long90 = _world.Service.GetDisplaceableSessions(estimated.Id, Tuesday, At(9));
        var short30 = _world.Service.GetDisplaceableSessions(unestimated.Id, Monday, At(9, 30));
        var touching30 = _world.Service.GetDisplaceableSessions(unestimated.Id, Monday, At(9, 15));

        Assert.Equal(Ref(at1015), Assert.Single(long90).Session);
        Assert.Equal(Ref(at0945), Assert.Single(short30).Session);
        Assert.Empty(touching30);
    }

    [Fact]
    public void ASessionThatIsGone_DisplacesNothing()
    {
        var dragged = _world.AddOneOff(Monday, At(9), At(10));
        _world.AddOneOff(Tuesday, At(9), At(10));
        _world.Service.UnscheduleSession(dragged.Id);

        Assert.Empty(_world.Service.GetDisplaceableSessions(Ref(dragged), Tuesday, At(9)));
    }

    public void Dispose() => _world.Dispose();
}
