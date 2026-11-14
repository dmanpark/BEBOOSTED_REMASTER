using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// Whether a swap is offered, on SQLite. <see cref="CalendarService.CanSwap"/> is true exactly
/// when <see cref="CalendarService.SwapSessions"/> would accept the pair: both sessions are on
/// the calendar, the target may be displaced, neither would end after 23:59, and they are not
/// the same session. It writes nothing.
/// </summary>
public sealed class CanSwapTests : IDisposable
{
    private static readonly DateOnly Monday = OccurrenceExceptionFixture.Tuesday.AddDays(-1);
    private static readonly DateOnly Tuesday = OccurrenceExceptionFixture.Tuesday;
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);

    private readonly OccurrenceExceptionFixture _world = new();

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    private static SessionRef Ref(CalendarBlock oneOff) => new(oneOff.Id, oneOff.Date);

    private SessionPlace PlaceOf(CalendarBlock oneOff)
    {
        var stored = _world.Blocks.GetById(oneOff.Id);
        Assert.NotNull(stored);
        return new(stored.Date, stored.StartTime, stored.EndTime);
    }

    /// <summary>Tuesdays 16:00–17:00, from three weeks before today.</summary>
    private static CalendarBlock AddTuesdays(OccurrenceExceptionFixture world)
        => world.AddSeries(Tuesday.AddDays(-21), At(16), At(17), DayOfWeek.Tuesday);

    [Fact]
    public void CanSwap_IsTrue_ForAPairTheSwapAccepts_AndChangesNothing()
    {
        var series = AddTuesdays(_world);
        var dragged = _world.AddOneOff(Thursday, At(9), At(9, 30));

        Assert.True(_world.Service.CanSwap(Ref(dragged), new SessionRef(series.Id, Tuesday)));

        Assert.Equal(new SessionPlace(Thursday, At(9), At(9, 30)), PlaceOf(dragged));
        Assert.Empty(_world.Exceptions.GetForBlock(series.Id));
        _world.Service.SwapSessions(Ref(dragged), new SessionRef(series.Id, Tuesday));
        Assert.Equal(new SessionPlace(Tuesday, At(16), At(16, 30)), PlaceOf(dragged));
    }

    /// <summary>
    /// The dragged session lands at the target's start with its own length, and the target at
    /// the dragged session's stored start with its own: 23:59 itself fits on either side, a
    /// minute more does not.
    /// </summary>
    [Theory]
    [InlineData(false, 59, true)]
    [InlineData(false, 60, false)]
    [InlineData(true, 59, true)]
    [InlineData(true, 60, false)]
    public void CanSwap_FitsWhenASessionWouldEndAt2359_ButNotAMinuteLater_OnEitherSide(
        bool targetSide, int minutes, bool fits)
    {
        var late = _world.AddOneOff(Tuesday, At(23), At(23, 30));
        var measured = _world.AddOneOff(Monday, At(9), At(9).AddMinutes(minutes));
        var (dragged, target) = targetSide ? (late, measured) : (measured, late);

        Assert.Equal(fits, _world.Service.CanSwap(Ref(dragged), Ref(target)));
    }

    /// <summary>
    /// A moved occurrence keeps its own length, not its series': Tuesdays 16:00–17:00, with
    /// Tuesday's occurrence moved to Thursday 22:00–23:30, dropped onto a one-off at Tuesday
    /// 22:45 would end at 00:15.
    /// </summary>
    [Fact]
    public void CanSwap_IsFalse_ForAMovedOccurrenceWhoseOwnLengthWouldRunPastMidnight()
    {
        var series = AddTuesdays(_world);
        _world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, At(22), At(23, 30));
        var target = _world.AddOneOff(Tuesday, At(22, 45), At(23, 15));

        Assert.False(_world.Service.CanSwap(new SessionRef(series.Id, Tuesday), Ref(target)));
    }

    [Theory]
    [InlineData("resolved")]
    [InlineData("closed task")]
    [InlineData("completed occurrence")]
    [InlineData("external event")]
    public void CanSwap_IsFalse_ForATargetThatCannotBeDisplaced(string kind)
    {
        var dragged = _world.AddOneOff(Thursday, At(14), At(15));
        var series = AddTuesdays(_world);
        SessionRef target;
        switch (kind)
        {
            case "resolved":
                var resolved = _world.AddOneOff(Tuesday, At(9), At(10));
                _world.Service.RecordOutcome(resolved.Id, BlockOutcome.Done);
                target = Ref(resolved);
                break;
            case "closed task":
                var task = _world.AddTask("Closed");
                task.Complete(_world.Now);
                _world.Tasks.Update(task);
                target = Ref(_world.AddOneOff(task, Tuesday, At(9), At(10)));
                break;
            case "completed occurrence":
                _world.Service.CompleteOccurrence(series.Id, Tuesday);
                target = new SessionRef(series.Id, Tuesday);
                break;
            default:
                target = Ref(_world.AddExternal(Tuesday, At(9), At(10)));
                break;
        }

        Assert.False(_world.Service.CanSwap(Ref(dragged), target));
    }

    [Theory]
    [InlineData("dragged unscheduled")]
    [InlineData("target unscheduled")]
    [InlineData("target occurrence skipped")]
    [InlineData("no occurrence on that date")]
    public void CanSwap_IsFalse_WhenASessionIsNotOnTheCalendar(string which)
    {
        var dragged = _world.AddOneOff(Thursday, At(14), At(15));
        var series = AddTuesdays(_world);
        var target = new SessionRef(series.Id, Tuesday);
        switch (which)
        {
            case "dragged unscheduled":
                _world.Service.UnscheduleSession(dragged.Id);
                break;
            case "target unscheduled":
                var gone = _world.AddOneOff(Tuesday, At(9), At(10));
                _world.Service.UnscheduleSession(gone.Id);
                target = Ref(gone);
                break;
            case "target occurrence skipped":
                _world.Service.SkipOccurrence(series.Id, Tuesday);
                break;
            default:
                target = new SessionRef(series.Id, Thursday);
                break;
        }

        Assert.False(_world.Service.CanSwap(Ref(dragged), target));
    }

    [Theory]
    [InlineData("one-off")]
    [InlineData("one-off named by another date")]
    [InlineData("occurrence")]
    public void CanSwap_IsFalse_ForTheSameSessionTwice(string kind)
    {
        var series = AddTuesdays(_world);
        var oneOff = _world.AddOneOff(Thursday, At(14), At(15));
        var (dragged, target) = kind switch
        {
            "one-off" => (Ref(oneOff), Ref(oneOff)),
            "one-off named by another date" => (Ref(oneOff), new SessionRef(oneOff.Id, Tuesday)),
            _ => (new SessionRef(series.Id, Tuesday), new SessionRef(series.Id, Tuesday)),
        };

        Assert.False(_world.Service.CanSwap(dragged, target));
    }

    /// <summary>
    /// Every kind of pair, each in a database of its own: <see cref="CalendarService.CanSwap"/>
    /// and <see cref="CalendarService.SwapSessions"/> give the same answer, and it is the
    /// expected one.
    /// </summary>
    [Fact]
    public void CanSwap_AgreesWithWhetherTheSwapIsAccepted_ForEveryKindOfPair()
    {
        var disagreements = new List<string>();
        foreach (var (name, accepted, build) in Pairs())
        {
            // A database of its own, so an accepted swap never changes the next pair.
            using var world = new OccurrenceExceptionFixture();
            var (dragged, target) = build(world);

            var canSwap = world.Service.CanSwap(dragged, target);
            var swapped = Swaps(world, dragged, target);

            if (canSwap != accepted || swapped != accepted)
            {
                disagreements.Add($"{name}: CanSwap {canSwap}, SwapSessions accepted {swapped}, expected {accepted}");
            }
        }

        if (disagreements.Count > 0)
        {
            Assert.Fail(string.Join(Environment.NewLine, disagreements));
        }
    }

    private static bool Swaps(OccurrenceExceptionFixture world, SessionRef dragged, SessionRef target)
    {
        try
        {
            world.Service.SwapSessions(dragged, target);
            return true;
        }
        catch (Exception refusal) when (refusal is DomainException or InvalidOperationException)
        {
            return false;
        }
    }

    private static IEnumerable<Pair> Pairs()
    {
        yield return new Pair("two one-offs", true, world =>
            (Ref(world.AddOneOff(Monday, At(9), At(10))), Ref(world.AddOneOff(Thursday, At(15), At(15, 45)))));
        yield return new Pair("a one-off and an occurrence", true, world =>
            (Ref(world.AddOneOff(Thursday, At(9), At(9, 30))), new SessionRef(AddTuesdays(world).Id, Tuesday)));
        yield return new Pair("a moved occurrence and a one-off", true, world =>
        {
            var series = AddTuesdays(world);
            world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, At(9), At(10));
            return (new SessionRef(series.Id, Tuesday), Ref(world.AddOneOff(Tuesday, At(13), At(14))));
        });
        yield return new Pair("two occurrences of one series", true, world =>
        {
            var series = AddTuesdays(world);
            world.Service.MoveOccurrence(series.Id, Tuesday.AddDays(7), Thursday, At(14), At(15));
            return (new SessionRef(series.Id, Tuesday.AddDays(7)), new SessionRef(series.Id, Tuesday));
        });
        yield return new Pair("a dragged session that has an outcome", true, world =>
        {
            var dragged = world.AddOneOff(Monday, At(9), At(10));
            world.Service.RecordOutcome(dragged.Id, BlockOutcome.Done);
            return (Ref(dragged), Ref(world.AddOneOff(Thursday, At(13), At(14))));
        });
        yield return new Pair("the dragged session would end at 23:59", true, world =>
            (Ref(world.AddOneOff(Tuesday, At(9), At(10))), Ref(world.AddOneOff(Tuesday, At(22, 59), At(23, 30)))));
        yield return new Pair("the target would end at 23:59", true, world =>
            (Ref(world.AddOneOff(Tuesday, At(23), At(23, 30))), Ref(world.AddOneOff(Tuesday, At(9), At(9, 59)))));
        yield return new Pair("the dragged session would end after 23:59", false, world =>
            (Ref(world.AddOneOff(Tuesday, At(9), At(10, 1))), Ref(world.AddOneOff(Tuesday, At(22, 59), At(23, 30)))));
        yield return new Pair("the target would end after 23:59", false, world =>
            (Ref(world.AddOneOff(Tuesday, At(23), At(23, 30))), Ref(world.AddOneOff(Tuesday, At(9), At(10)))));
        yield return new Pair("a moved occurrence whose own length runs past midnight", false, world =>
        {
            var series = AddTuesdays(world);
            world.Service.MoveOccurrence(series.Id, Tuesday, Thursday, At(22), At(23, 30));
            return (new SessionRef(series.Id, Tuesday), Ref(world.AddOneOff(Tuesday, At(22, 45), At(23, 15))));
        });
        yield return new Pair("a resolved target", false, world =>
        {
            var target = world.AddOneOff(Tuesday, At(9), At(10));
            world.Service.RecordOutcome(target.Id, BlockOutcome.Done);
            return (Ref(world.AddOneOff(Thursday, At(14), At(15))), Ref(target));
        });
        yield return new Pair("a target whose task is closed", false, world =>
        {
            var task = world.AddTask("Closed");
            task.Complete(world.Now);
            world.Tasks.Update(task);
            return (Ref(world.AddOneOff(Thursday, At(14), At(15))), Ref(world.AddOneOff(task, Tuesday, At(9), At(10))));
        });
        yield return new Pair("a completed occurrence", false, world =>
        {
            var series = AddTuesdays(world);
            world.Service.CompleteOccurrence(series.Id, Tuesday);
            return (Ref(world.AddOneOff(Thursday, At(14), At(15))), new SessionRef(series.Id, Tuesday));
        });
        yield return new Pair("an external event", false, world =>
            (Ref(world.AddOneOff(Thursday, At(14), At(15))), Ref(world.AddExternal(Tuesday, At(9), At(10)))));
        yield return new Pair("a dragged session that is gone", false, world =>
        {
            var dragged = world.AddOneOff(Monday, At(9), At(10));
            world.Service.UnscheduleSession(dragged.Id);
            return (Ref(dragged), Ref(world.AddOneOff(Thursday, At(13), At(14))));
        });
        yield return new Pair("a target that is gone", false, world =>
        {
            var target = world.AddOneOff(Thursday, At(13), At(14));
            world.Service.UnscheduleSession(target.Id);
            return (Ref(world.AddOneOff(Monday, At(9), At(10))), Ref(target));
        });
        yield return new Pair("a skipped occurrence", false, world =>
        {
            var series = AddTuesdays(world);
            world.Service.SkipOccurrence(series.Id, Tuesday);
            return (Ref(world.AddOneOff(Thursday, At(14), At(15))), new SessionRef(series.Id, Tuesday));
        });
        yield return new Pair("a date the series does not occur on", false, world =>
            (Ref(world.AddOneOff(Thursday, At(14), At(15))), new SessionRef(AddTuesdays(world).Id, Thursday)));
        yield return new Pair("the same session twice", false, world =>
        {
            var oneOff = world.AddOneOff(Thursday, At(14), At(15));
            return (Ref(oneOff), Ref(oneOff));
        });
    }

    public void Dispose() => _world.Dispose();

    /// <summary>One row of the table: how to build a pair of sessions, and whether a swap of them is accepted.</summary>
    private sealed record Pair(
        string Name, bool Accepted, Func<OccurrenceExceptionFixture, (SessionRef Dragged, SessionRef Target)> Build);
}
