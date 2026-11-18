using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// Previewing a push, on SQLite. <see cref="CalendarService.PreviewPush(SessionRef, DateOnly, TimeOnly)"/>
/// and its Inbox form say where the dragged session would sit, every session the push would
/// move (in chain order, each with where it is and where it would go) and whether the chain
/// fits before midnight. They write nothing, and they plan with the push's own planning, so
/// the push then does exactly what the preview said.
/// </summary>
public sealed class PushPreviewTests : IDisposable
{
    private static readonly DateOnly Monday = OccurrenceExceptionFixture.Tuesday.AddDays(-1);
    private static readonly DateOnly Tuesday = OccurrenceExceptionFixture.Tuesday;
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);

    private const string MidnightRefusal = "Not enough room before midnight to push these sessions.";

    private readonly OccurrenceExceptionFixture _world = new();

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    private static SessionRef Ref(CalendarBlock oneOff) => new(oneOff.Id, oneOff.Date);

    private static SessionPlace OnTuesday(int startHour, int startMinute, int endHour, int endMinute)
        => new(Tuesday, At(startHour, startMinute), At(endHour, endMinute));

    /// <summary>Every session, exception, completion, ledger row and note, as text to compare.</summary>
    private string Snapshot()
    {
        var blocks = _world.Blocks.GetAll().OrderBy(b => b.Id.ToString(), StringComparer.Ordinal).ToList();
        var lines = blocks.Select(b => $"{b.Id} {b.Date:O} {b.StartTime} {b.EndTime} {b.Outcome} {b.Recurrence is not null}")
            .Concat(blocks.SelectMany(b => _world.Exceptions.GetForBlock(b.Id)).Select(e => e.ToString()))
            .Concat(blocks.SelectMany(b => _world.Completions.GetForBlock(b.Id)).Select(c => $"{c.BlockId} done {c.OccurrenceDate:O}"))
            .Concat(blocks.SelectMany(b => _world.Notes.GetForBlock(b.Id)).Select(n => $"{n.BlockId} note {n.OccurrenceDate:O}"))
            .Concat(_world.Ledger.GetBetween(DateOnly.MinValue, DateOnly.MaxValue).Select(r => $"{r.BlockId} row {r.OccurrenceDate:O}"));
        return string.Join("\n", lines);
    }

    /// <summary>Where the calendar shows a session on <paramref name="date"/> now: a one-off by its id, an occurrence by its original date.</summary>
    private SessionPlace ShownOn(DateOnly date, CalendarBlockId id, DateOnly occurrenceDate)
    {
        var shown = Assert.Single(
            _world.Service.GetOccurrences(date, date),
            o => o.Block.Id == id && (o.Block.Recurrence is null || o.OriginalDate == occurrenceDate));
        return new(shown.Date, shown.StartTime, shown.EndTime);
    }

    [Theory]
    [InlineData("one overlapped")]
    [InlineData("two overlapped directly")]
    [InlineData("a cascade of three")]
    [InlineData("a chain that stops at a free slot")]
    [InlineData("left overlapping something that cannot move")]
    [InlineData("a dragged moved occurrence")]
    [InlineData("an Inbox task")]
    public void ThePreview_WritesNothing_AndThePushThenDoesExactlyWhatItSaid(string scenario)
    {
        var (preview, push, draggedTo, pushedTo) = Arrange(scenario);
        var before = Snapshot();

        var said = preview();

        Assert.Equal(before, Snapshot());
        Assert.True(said.Fits);
        Assert.Equal(draggedTo, said.Dragged);
        Assert.Equal(pushedTo, said.Pushed.Select(p => p.To));

        var record = push();

        Assert.Equal(said.Dragged, record.Created?.Place ?? record.Moved[0].To);
        Assert.Equal(
            said.Pushed.Select(p => (p.Session, p.From, p.To)),
            record.Moved.Skip(record.Created is null ? 1 : 0).Select(m => (m.Session, m.From, m.To)));
        Assert.All(said.Pushed, p => Assert.Equal(p.To, ShownOn(p.To.Date, p.Session.Id, p.Session.OccurrenceDate)));
        var dragged = record.Created is { } created
            ? ShownOn(said.Dragged.Date, created.Id, said.Dragged.Date)
            : ShownOn(said.Dragged.Date, record.Moved[0].Session.Id, record.Moved[0].Session.OccurrenceDate);
        Assert.Equal(said.Dragged, dragged);
    }

    [Fact]
    public void APushedSession_IsNamedAsTheOverlapQueryNamesIt()
    {
        var dragged = _world.AddOneOff(Monday, At(14), At(15));
        var essay = _world.AddOneOff(_world.AddTask("Essay"), Tuesday, At(9, 30), At(10, 30));

        var said = _world.Service.PreviewPush(Ref(dragged), Tuesday, At(9));

        var only = Assert.Single(said.Pushed);
        var overlapped = Assert.Single(_world.Service.GetDisplaceableSessions(Ref(dragged), Tuesday, At(9)));
        Assert.Equal((overlapped.Session, overlapped.Title, overlapped.Place), (only.Session, only.Title, only.From));
        Assert.Equal((Ref(essay), "Essay"), (only.Session, only.Title));
    }

    /// <summary>
    /// A 30-minute session dropped at 22:00 pushes a session at 22:15–22:45 to 22:30–23:00, and
    /// then one at 22:50–23:50 to 23:00, where it would end at midnight. The preview says the
    /// chain does not fit, lists only what fits before it, and writes nothing; the push is then
    /// refused and writes nothing either.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APreviewOfAChainThatDoesNotFit_SaysSo_AndThePushIsThenRefused(bool fromTheInbox)
    {
        var first = _world.AddOneOff(Tuesday, At(22, 15), At(22, 45));
        _world.AddOneOff(Tuesday, At(22, 50), At(23, 50));
        Func<PushPreview> preview;
        Action push;
        if (fromTheInbox)
        {
            var task = _world.AddTask("Quick call");
            preview = () => _world.Service.PreviewPush(task.Id, Tuesday, At(22));
            push = () => _world.Service.PushLater(task.Id, Tuesday, At(22));
        }
        else
        {
            var dragged = _world.AddOneOff(Monday, At(14), At(14, 30));
            preview = () => _world.Service.PreviewPush(Ref(dragged), Tuesday, At(22));
            push = () => _world.Service.PushLater(Ref(dragged), Tuesday, At(22));
        }

        var before = Snapshot();

        var said = preview();

        Assert.Equal(before, Snapshot());
        Assert.False(said.Fits);
        Assert.Equal(OnTuesday(22, 0, 22, 30), said.Dragged);
        var fitting = Assert.Single(said.Pushed);
        Assert.Equal((Ref(first), OnTuesday(22, 30, 23, 0)), (fitting.Session, fitting.To));

        var refusal = Assert.Throws<DomainException>(push);

        Assert.Equal(MidnightRefusal, refusal.Message);
        Assert.Equal(before, Snapshot());
    }

    /// <summary>
    /// What the push refuses before it plans its chain, the preview refuses the same way: a
    /// dragged session that is gone, an Inbox task that is complete, and one whose estimate is
    /// not positive.
    /// </summary>
    [Theory]
    [InlineData("dragged session gone")]
    [InlineData("task complete")]
    [InlineData("estimate not positive")]
    public void APreview_RefusesWhatThePushRefusesBeforeItPlans(string why)
    {
        _world.AddOneOff(Tuesday, At(9), At(10));
        Func<PushPreview> preview;
        Action push;
        if (why == "dragged session gone")
        {
            var dragged = _world.AddOneOff(Monday, At(14), At(15));
            _world.Service.UnscheduleSession(dragged.Id);
            preview = () => _world.Service.PreviewPush(Ref(dragged), Tuesday, At(9));
            push = () => _world.Service.PushLater(Ref(dragged), Tuesday, At(9));
        }
        else
        {
            var task = _world.AddTask("Read chapter 3", estimateMinutes: 45);
            if (why == "task complete")
            {
                task.Complete(_world.Now);
                _world.Tasks.Update(task);
            }
            else
            {
                using var connection = _world.Database.Factory.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE tasks SET estimated_minutes = 0 WHERE id = $id;";
                command.Parameters.AddWithValue("$id", task.Id.ToString());
                Assert.Equal(1, command.ExecuteNonQuery());
            }

            preview = () => _world.Service.PreviewPush(task.Id, Tuesday, At(9));
            push = () => _world.Service.PushLater(task.Id, Tuesday, At(9));
        }

        var before = Snapshot();

        var previewRefusal = Assert.Throws<DomainException>(() => preview());
        var pushRefusal = Assert.Throws<DomainException>(push);

        Assert.Equal(pushRefusal.Message, previewRefusal.Message);
        Assert.Equal(before, Snapshot());
    }

    /// <summary>
    /// Each scenario's preview and push, where the dragged session should land, and where each
    /// pushed session should go, in chain order. Unless it says otherwise, a one-hour one-off is
    /// dragged from Monday 14:00 to Tuesday 9:00.
    /// </summary>
    private (Func<PushPreview> Preview, Func<SwapOrPushRecord> Push, SessionPlace DraggedTo, SessionPlace[] PushedTo) Arrange(
        string scenario)
    {
        switch (scenario)
        {
            case "one overlapped":
                _world.AddOneOff(Tuesday, At(10), At(10, 45));
                return FromMonday(At(9, 30), OnTuesday(9, 30, 10, 30), OnTuesday(10, 30, 11, 15));
            case "two overlapped directly":
                _world.AddOneOff(Tuesday, At(9, 15), At(9, 45));
                _world.AddOneOff(Tuesday, At(9, 30), At(10, 15));
                return FromMonday(At(9), OnTuesday(9, 0, 10, 0), OnTuesday(10, 0, 10, 30), OnTuesday(10, 30, 11, 15));
            case "a cascade of three":
                _world.AddOneOff(Tuesday, At(9, 30), At(10, 30));
                _world.AddOneOff(Tuesday, At(10, 45), At(11, 15));
                _world.AddSeries(Tuesday.AddDays(-21), At(11, 20), At(11, 50), DayOfWeek.Tuesday);
                return FromMonday(
                    At(9), OnTuesday(9, 0, 10, 0),
                    OnTuesday(10, 0, 11, 0), OnTuesday(11, 0, 11, 30), OnTuesday(11, 30, 12, 0));
            case "a chain that stops at a free slot":
                _world.AddOneOff(Tuesday, At(9, 30), At(10));
                _world.AddOneOff(Tuesday, At(10, 30), At(11));
                return FromMonday(At(9), OnTuesday(9, 0, 10, 0), OnTuesday(10, 0, 10, 30));
            case "left overlapping something that cannot move":
                _world.AddOneOff(Tuesday, At(9, 30), At(10, 30));
                _world.AddExternal(Tuesday, At(10), At(11));
                var resolved = _world.AddOneOff(Tuesday, At(10, 45), At(11, 15));
                _world.Service.RecordOutcome(resolved.Id, BlockOutcome.Done);
                return FromMonday(At(9), OnTuesday(9, 0, 10, 0), OnTuesday(10, 0, 11, 0));
            case "a dragged moved occurrence":
                var series = _world.AddSeries(Tuesday.AddDays(-21), At(9), At(10), DayOfWeek.Tuesday);
                var nextTuesday = Tuesday.AddDays(7);
                _world.Service.MoveOccurrence(series.Id, nextTuesday, Thursday, At(14), At(15, 30));
                var occurrence = new SessionRef(series.Id, nextTuesday);
                return (
                    () => _world.Service.PreviewPush(occurrence, Tuesday, At(9, 30)),
                    () => _world.Service.PushLater(occurrence, Tuesday, At(9, 30)),
                    OnTuesday(9, 30, 11, 0),
                    [OnTuesday(11, 0, 12, 0)]);
            default:
                var task = _world.AddTask("Read chapter 3", estimateMinutes: 45);
                _world.AddOneOff(Tuesday, At(9), At(10));
                return (
                    () => _world.Service.PreviewPush(task.Id, Tuesday, At(9)),
                    () => _world.Service.PushLater(task.Id, Tuesday, At(9)),
                    OnTuesday(9, 0, 9, 45),
                    [OnTuesday(9, 45, 10, 45)]);
        }
    }

    /// <summary>A one-hour one-off on Monday at 14:00, previewed and pushed onto Tuesday at <paramref name="start"/>.</summary>
    private (Func<PushPreview>, Func<SwapOrPushRecord>, SessionPlace, SessionPlace[]) FromMonday(
        TimeOnly start, SessionPlace draggedTo, params SessionPlace[] pushedTo)
    {
        var dragged = _world.AddOneOff(Monday, At(14), At(15));
        return (
            () => _world.Service.PreviewPush(Ref(dragged), Tuesday, start),
            () => _world.Service.PushLater(Ref(dragged), Tuesday, start),
            draggedTo,
            pushedTo);
    }

    public void Dispose() => _world.Dispose();
}
