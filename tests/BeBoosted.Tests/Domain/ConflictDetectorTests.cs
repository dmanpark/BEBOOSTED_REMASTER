using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;

namespace BeBoosted.Tests.Domain;

public sealed class ConflictDetectorTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 11, 14, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Date = new(2026, 8, 11);

    private static BlockOccurrence At(int startHour, int startMinute, int endHour, int endMinute, DateOnly? date = null)
    {
        var block = CalendarBlock.CreateTaskSession(
            TaskId.New(),
            date ?? Date,
            new TimeOnly(startHour, startMinute),
            new TimeOnly(endHour, endMinute),
            Now);
        return new BlockOccurrence(block, date ?? Date);
    }

    [Fact]
    public void OverlappingBlocks_AreBothFlagged()
    {
        var a = At(9, 0, 10, 30);
        var b = At(10, 0, 11, 0);
        var c = At(13, 0, 14, 0);

        var conflicts = ConflictDetector.FindConflicts([a, b, c]);

        Assert.Equal(2, conflicts.Count);
        Assert.Contains(a.Block.Id, conflicts);
        Assert.Contains(b.Block.Id, conflicts);
        Assert.DoesNotContain(c.Block.Id, conflicts);
    }

    [Fact]
    public void TouchingBlocks_DoNotConflict()
    {
        var a = At(9, 0, 10, 0);
        var b = At(10, 0, 11, 0);

        Assert.Empty(ConflictDetector.FindConflicts([a, b]));
    }

    [Fact]
    public void SameTimes_OnDifferentDays_DoNotConflict()
    {
        var a = At(9, 0, 10, 0);
        var b = At(9, 0, 10, 0, Date.AddDays(1));

        Assert.Empty(ConflictDetector.FindConflicts([a, b]));
    }

    [Fact]
    public void ChainedOverlaps_FlagEveryOverlappingPairMember()
    {
        var a = At(9, 0, 11, 0);
        var b = At(10, 0, 12, 0);
        var c = At(11, 30, 13, 0);
        var d = At(14, 0, 15, 0);

        var conflicts = ConflictDetector.FindConflicts([a, b, c, d]);

        Assert.Equal(3, conflicts.Count);
        Assert.DoesNotContain(d.Block.Id, conflicts);
    }

    [Fact]
    public void AnOccurrence_DefaultsToItsBlocksTimes_AndToItsOwnDateAsTheOriginal()
    {
        var plain = At(9, 0, 10, 30);
        var completed = new BlockOccurrence(plain.Block, Date, IsCompleted: true);

        Assert.Equal(Date, plain.OriginalDate);
        Assert.Equal(new TimeOnly(9, 0), plain.StartTime);
        Assert.Equal(new TimeOnly(10, 30), plain.EndTime);
        Assert.False(plain.IsMoved);
        Assert.False(plain.IsCompleted);
        Assert.True(completed.IsCompleted);
        Assert.Equal(Date, completed.OriginalDate);
    }

    [Fact]
    public void TwoOccurrencesOfOneSession_OnOneDay_DoNotThrow_AndAreFlaggedOnlyWhenTheyOverlap()
    {
        var series = CalendarBlock.CreateTaskSession(
            TaskId.New(), Date.AddDays(-7), new TimeOnly(16, 0), new TimeOnly(17, 0), Now,
            BeBoosted.Domain.Scheduling.RecurrenceRule.Weekly(1, Date.DayOfWeek));
        var ordinary = new BlockOccurrence(series, Date);
        var movedApart = new BlockOccurrence(series, Date)
        {
            OriginalDate = Date.AddDays(7),
            StartTime = new TimeOnly(9, 0),
            EndTime = new TimeOnly(10, 0),
            IsMoved = true,
        };
        var movedOnto = movedApart with { StartTime = new TimeOnly(16, 30), EndTime = new TimeOnly(17, 30) };

        Assert.Empty(ConflictDetector.FindConflicts([ordinary, movedApart]));
        Assert.Equal(series.Id, Assert.Single(ConflictDetector.FindConflicts([ordinary, movedOnto])));
    }
}
