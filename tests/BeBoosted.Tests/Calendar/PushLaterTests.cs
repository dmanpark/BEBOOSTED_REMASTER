using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Infrastructure.Planning;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// Pushing sessions later, on SQLite. The dragged session lands at the drop point; the
/// sessions it overlaps are taken in start order (ties by id), the first starts where the
/// dragged one ends, and each later one the pushed one now overlaps starts where that one
/// ends, each keeping its length and its date. External events, pending proposals and
/// sessions that already have an outcome never move: a pushed session is left overlapping
/// them, not stepped past them. Nothing is written when the chain does not fit before
/// midnight. An Inbox drop creates its session in the same transaction.
/// </summary>
public sealed class PushLaterTests : IDisposable
{
    private static readonly DateOnly Monday = OccurrenceExceptionFixture.Tuesday.AddDays(-1);
    private static readonly DateOnly Tuesday = OccurrenceExceptionFixture.Tuesday;

    private const string MidnightRefusal = "Not enough room before midnight to push these sessions.";

    private readonly OccurrenceExceptionFixture _world = new();

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    private static SessionRef Ref(CalendarBlock oneOff) => new(oneOff.Id, oneOff.Date);

    private SessionPlace PlaceOf(CalendarBlock oneOff)
    {
        var stored = _world.Blocks.GetById(oneOff.Id);
        Assert.NotNull(stored);
        return new(stored.Date, stored.StartTime, stored.EndTime);
    }

    [Fact]
    public void Push_PutsTheDraggedSessionAtTheDropPoint_AndStartsTheOverlappedOneWhereItEnds()
    {
        var dragged = _world.AddOneOff(Monday, At(9), At(10));
        var overlapped = _world.AddOneOff(Tuesday, At(10), At(10, 45));

        var record = _world.Service.PushLater(Ref(dragged), Tuesday, At(9, 30));

        Assert.Equal(new SessionPlace(Tuesday, At(9, 30), At(10, 30)), PlaceOf(dragged));
        Assert.Equal(new SessionPlace(Tuesday, At(10, 30), At(11, 15)), PlaceOf(overlapped));
        Assert.Null(record.Created);
        Assert.Equal([dragged.Id, overlapped.Id], record.Moved.Select(m => m.Session.Id));
        Assert.Equal(new SessionPlace(Monday, At(9), At(10)), record.Moved[0].From);
        Assert.Equal(new SessionPlace(Tuesday, At(10), At(10, 45)), record.Moved[1].From);
        Assert.Equal(new SessionPlace(Tuesday, At(10, 30), At(11, 15)), record.Moved[1].To);
    }

    [Fact]
    public void Push_MovesATwoBlockChain()
    {
        var dragged = _world.AddOneOff(Monday, At(14), At(15));
        var first = _world.AddOneOff(Tuesday, At(9, 30), At(10, 30));
        var second = _world.AddOneOff(Tuesday, At(10, 45), At(11, 15));

        var record = _world.Service.PushLater(Ref(dragged), Tuesday, At(9));

        Assert.Equal(new SessionPlace(Tuesday, At(9), At(10)), PlaceOf(dragged));
        Assert.Equal(new SessionPlace(Tuesday, At(10), At(11)), PlaceOf(first));
        Assert.Equal(new SessionPlace(Tuesday, At(11), At(11, 30)), PlaceOf(second));
        Assert.Equal([dragged.Id, first.Id, second.Id], record.Moved.Select(m => m.Session.Id));
    }

    [Fact]
    public void Push_WithThreeInTheChain_MovesARepeatingOneAsThatOccurrenceOnly()
    {
        var dragged = _world.AddOneOff(Monday, At(14), At(15));
        var first = _world.AddOneOff(Tuesday, At(9, 15), At(9, 45));
        var series = _world.AddSeries(Tuesday.AddDays(-21), At(10, 15), At(11), DayOfWeek.Tuesday);
        var third = _world.AddOneOff(Tuesday, At(11), At(11, 30));

        var record = _world.Service.PushLater(Ref(dragged), Tuesday, At(9));

        Assert.Equal(new SessionPlace(Tuesday, At(10), At(10, 30)), PlaceOf(first));
        var exception = Assert.Single(_world.Exceptions.GetForBlock(series.Id));
        Assert.Equal(Tuesday, exception.OccurrenceDate);
        Assert.Equal(Tuesday, exception.MovedDate);
        Assert.Equal(At(10, 30), exception.MovedStart);
        Assert.Equal(At(11, 15), exception.MovedEnd);
        Assert.Equal(new SessionPlace(Tuesday, At(11, 15), At(11, 45)), PlaceOf(third));

        var stored = _world.Blocks.GetById(series.Id);
        Assert.NotNull(stored);
        Assert.Equal(At(10, 15), stored.StartTime);
        Assert.Equal(At(11), stored.EndTime);
        Assert.Equal(new SessionRef(series.Id, Tuesday), record.Moved[2].Session);
        Assert.Null(record.Moved[2].ExceptionBefore);
    }

    [Fact]
    public void Push_StopsTheChainAtAFreeSlot()
    {
        var dragged = _world.AddOneOff(Monday, At(14), At(15));
        var overlapped = _world.AddOneOff(Tuesday, At(9, 30), At(10));
        var afterTheGap = _world.AddOneOff(Tuesday, At(10, 30), At(11));
        var later = _world.AddOneOff(Tuesday, At(12), At(13));

        var record = _world.Service.PushLater(Ref(dragged), Tuesday, At(9));

        Assert.Equal(new SessionPlace(Tuesday, At(10), At(10, 30)), PlaceOf(overlapped));
        Assert.Equal(new SessionPlace(Tuesday, At(10, 30), At(11)), PlaceOf(afterTheGap));
        Assert.Equal(new SessionPlace(Tuesday, At(12), At(13)), PlaceOf(later));
        Assert.Equal([dragged.Id, overlapped.Id], record.Moved.Select(m => m.Session.Id));
    }

    [Fact]
    public void Push_TakesTheOverlappedSessionsInStartOrder_TiesById()
    {
        var dragged = _world.AddOneOff(Monday, At(14), At(15));
        var early = _world.AddOneOff(Tuesday, At(8, 30), At(9, 15));
        var tiedA = _world.AddOneOff(Tuesday, At(9, 30), At(10));
        var tiedB = _world.AddOneOff(Tuesday, At(9, 30), At(10));
        var (firstTied, secondTied) = string.CompareOrdinal(tiedA.Id.ToString(), tiedB.Id.ToString()) < 0
            ? (tiedA, tiedB)
            : (tiedB, tiedA);

        _world.Service.PushLater(Ref(dragged), Tuesday, At(9));

        Assert.Equal(new SessionPlace(Tuesday, At(10), At(10, 45)), PlaceOf(early));
        Assert.Equal(new SessionPlace(Tuesday, At(10, 45), At(11, 15)), PlaceOf(firstTied));
        Assert.Equal(new SessionPlace(Tuesday, At(11, 15), At(11, 45)), PlaceOf(secondTied));
    }

    [Fact]
    public void Push_LeavesAPushedSessionOverlappingAnExternalEvent()
    {
        var dragged = _world.AddOneOff(Monday, At(14), At(15));
        var overlapped = _world.AddOneOff(Tuesday, At(9, 30), At(10, 30));
        var external = _world.AddExternal(Tuesday, At(10), At(11));

        _world.Service.PushLater(Ref(dragged), Tuesday, At(9));

        Assert.Equal(new SessionPlace(Tuesday, At(10), At(11)), PlaceOf(overlapped));
        Assert.Equal(new SessionPlace(Tuesday, At(10), At(11)), PlaceOf(external));
    }

    [Fact]
    public void Push_LeavesAPushedSessionOverlappingAPendingProposal()
    {
        var dragged = _world.AddOneOff(Monday, At(14), At(15));
        var overlapped = _world.AddOneOff(Tuesday, At(9, 30), At(10, 30));
        var proposals = new SqlitePlanningProposalRepository(_world.Database.Factory);
        var proposed = new ProposedBlock(
            CalendarBlockId.New(), _world.AddTask("Proposed").Id, Tuesday, At(10), At(11),
            new WhyEvidence(null, "1h", null, "Free", null));
        var draft = PlanningProposal.CreateDraft(PlanningPeriod.ForToday(Tuesday), [proposed], _world.Now);
        proposals.Save(draft);

        _world.Service.PushLater(Ref(dragged), Tuesday, At(9));

        Assert.Equal(new SessionPlace(Tuesday, At(10), At(11)), PlaceOf(overlapped));
        var stored = proposals.GetById(draft.Id)?.Blocks.Single();
        Assert.NotNull(stored);
        Assert.Equal(At(10), stored.StartTime);
        Assert.Equal(At(11), stored.EndTime);
        Assert.Equal(ProposedBlockStatus.Pending, stored.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Push_LeavesAPushedSessionOverlappingAResolvedOne(bool completedOccurrence)
    {
        var dragged = _world.AddOneOff(Monday, At(14), At(15));
        var overlapped = _world.AddOneOff(Tuesday, At(9, 30), At(10, 30));
        var series = _world.AddSeries(Tuesday.AddDays(-21), At(10), At(11), DayOfWeek.Tuesday);
        CalendarBlock? resolved = null;
        if (completedOccurrence)
        {
            _world.Service.CompleteOccurrence(series.Id, Tuesday);
        }
        else
        {
            _world.Service.SkipOccurrence(series.Id, Tuesday);
            resolved = _world.AddOneOff(Tuesday, At(10), At(11));
            _world.Service.RecordOutcome(resolved.Id, BlockOutcome.Done);
        }

        var record = _world.Service.PushLater(Ref(dragged), Tuesday, At(9));

        Assert.Equal(new SessionPlace(Tuesday, At(10), At(11)), PlaceOf(overlapped));
        Assert.Equal([dragged.Id, overlapped.Id], record.Moved.Select(m => m.Session.Id));
        if (resolved is not null)
        {
            Assert.Equal(new SessionPlace(Tuesday, At(10), At(11)), PlaceOf(resolved));
        }
        else
        {
            Assert.Empty(_world.Exceptions.GetForBlock(series.Id));
        }
    }

    [Fact]
    public void Push_ThatWouldEndAfterMidnight_IsRefused_AndNothingIsWritten()
    {
        var dragged = _world.AddOneOff(Monday, At(14), At(15));
        var overlapped = _world.AddOneOff(Tuesday, At(22, 30), At(23, 30));

        var refusal = Assert.Throws<DomainException>(
            () => _world.Service.PushLater(Ref(dragged), Tuesday, At(22)));

        Assert.Equal(MidnightRefusal, refusal.Message);
        Assert.Equal(new SessionPlace(Monday, At(14), At(15)), PlaceOf(dragged));
        Assert.Equal(new SessionPlace(Tuesday, At(22, 30), At(23, 30)), PlaceOf(overlapped));
    }

    [Fact]
    public void Push_EndingAt2359_Fits()
    {
        var dragged = _world.AddOneOff(Monday, At(14), At(15));
        var overlapped = _world.AddOneOff(Tuesday, At(22, 30), At(23, 29));

        _world.Service.PushLater(Ref(dragged), Tuesday, At(22));

        Assert.Equal(new SessionPlace(Tuesday, At(23), At(23, 59)), PlaceOf(overlapped));
    }

    [Fact]
    public void Push_WhenALaterWriteFails_RollsBackTheDraggedSessionsMove()
    {
        var dragged = _world.AddOneOff(Monday, At(14), At(15));
        var overlapped = _world.AddOneOff(Tuesday, At(9, 30), At(10, 30));
        var service = _world.CreateService(new FailOnSecondCalendarWrite(_world.Database.Factory));

        var failure = Assert.Throws<InvalidOperationException>(
            () => service.PushLater(Ref(dragged), Tuesday, At(9)));

        Assert.Equal(FailOnSecondCalendarWrite.Message, failure.Message);
        Assert.Equal(new SessionPlace(Monday, At(14), At(15)), PlaceOf(dragged));
        Assert.Equal(new SessionPlace(Tuesday, At(9, 30), At(10, 30)), PlaceOf(overlapped));
    }

    // ---- An Inbox drop ----

    [Fact]
    public void PushFromTheInbox_CreatesTheSessionAndPushesTheChain()
    {
        var task = _world.AddTask("Read chapter 3", estimateMinutes: 45);
        var overlapped = _world.AddOneOff(Tuesday, At(9), At(10));

        var record = _world.Service.PushLater(task.Id, Tuesday, At(9));

        var created = Assert.Single(_world.Blocks.GetForTask(task.Id));
        Assert.Equal(new SessionPlace(Tuesday, At(9), At(9, 45)), new SessionPlace(created.Date, created.StartTime, created.EndTime));
        Assert.Null(created.Recurrence);
        Assert.Equal(new CreatedSession(created.Id, new SessionPlace(Tuesday, At(9), At(9, 45))), record.Created);
        Assert.Equal(new SessionPlace(Tuesday, At(9, 45), At(10, 45)), PlaceOf(overlapped));
        var moved = Assert.Single(record.Moved);
        Assert.Equal(overlapped.Id, moved.Session.Id);
    }

    [Fact]
    public void PushFromTheInbox_WhenAPushedWriteFails_CreatesNothing()
    {
        var task = _world.AddTask("Read chapter 3", estimateMinutes: 45);
        var overlapped = _world.AddOneOff(Tuesday, At(9), At(10));
        var service = _world.CreateService(new FailOnSecondCalendarWrite(_world.Database.Factory));

        var failure = Assert.Throws<InvalidOperationException>(() => service.PushLater(task.Id, Tuesday, At(9)));

        Assert.Equal(FailOnSecondCalendarWrite.Message, failure.Message);
        Assert.Empty(_world.Blocks.GetForTask(task.Id));
        Assert.Equal(new SessionPlace(Tuesday, At(9), At(10)), PlaceOf(overlapped));
    }

    [Fact]
    public void PushFromTheInbox_ThatWouldEndAfterMidnight_CreatesNothing()
    {
        var task = _world.AddTask("Read chapter 3", estimateMinutes: 60);
        var overlapped = _world.AddOneOff(Tuesday, At(22, 30), At(23, 30));

        var refusal = Assert.Throws<DomainException>(() => _world.Service.PushLater(task.Id, Tuesday, At(22)));

        Assert.Equal(MidnightRefusal, refusal.Message);
        Assert.Empty(_world.Blocks.GetForTask(task.Id));
        Assert.Equal(new SessionPlace(Tuesday, At(22, 30), At(23, 30)), PlaceOf(overlapped));
    }

    [Fact]
    public void PushFromTheInbox_OfACompletedTask_IsRefused_AsSchedulingItIs()
    {
        var task = _world.AddTask("Done already");
        task.Complete(_world.Now);
        _world.Tasks.Update(task);
        var overlapped = _world.AddOneOff(Tuesday, At(9), At(10));

        var refusal = Assert.Throws<DomainException>(() => _world.Service.PushLater(task.Id, Tuesday, At(9)));

        Assert.Equal(
            "That task is already complete — reopen it before scheduling more work.", refusal.Message);
        Assert.Empty(_world.Blocks.GetForTask(task.Id));
        Assert.Equal(new SessionPlace(Tuesday, At(9), At(10)), PlaceOf(overlapped));
    }

    public void Dispose() => _world.Dispose();
}
