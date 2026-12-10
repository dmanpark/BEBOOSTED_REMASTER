using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Tests.Projects;

/// <summary>
/// A Log's summary line (spec "Sections", Log view; owner decision "Log summary"): the latest
/// result and the best one, best following the section's direction. Entries without a result
/// count for neither. Nothing else is summarised: no trend, delta or streak.
/// </summary>
public sealed class LogSummaryTests
{
    private static readonly ProjectSectionId Section = ProjectSectionId.New();
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 14, 10, 0, TimeSpan.Zero);

    private static LogEntry Entry(int day, double? result, int minutesLater = 0)
        => LogEntry.Create(
            Section, new DateOnly(2026, 11, day), $"Test on Nov {day}", result, null, Now.AddMinutes(minutesLater));

    [Fact]
    public void WhenHigherIsBetter_BestIsTheHighestResult_AndLatestIsTheNewestEntrysResult()
    {
        var summary = LogSummary.For([Entry(5, 12), Entry(12, 19), Entry(19, 31), Entry(26, 28)], higherIsBetter: true);

        Assert.Equal(new LogSummary(28, 31), summary);
    }

    [Fact]
    public void WhenLowerIsBetter_BestIsTheLowestResult()
    {
        var summary = LogSummary.For([Entry(5, 12), Entry(12, 19), Entry(19, 31), Entry(26, 28)], higherIsBetter: false);

        Assert.Equal(new LogSummary(28, 12), summary);
    }

    [Fact]
    public void TheOrderTheEntriesArriveIn_DoesNotDecideLatest()
    {
        var summary = LogSummary.For([Entry(26, 28), Entry(5, 12), Entry(19, 31)], higherIsBetter: true);

        Assert.Equal(28, summary.Latest);
    }

    [Fact]
    public void TwoEntriesOnOneDay_TheOneLoggedLaterIsLatest()
    {
        var summary = LogSummary.For([Entry(26, 28, minutesLater: 5), Entry(26, 24)], higherIsBetter: true);

        Assert.Equal(28, summary.Latest);
    }

    [Fact]
    public void ANewerEntryWithoutAResult_IsSkipped_LatestIsTheNewestThatHasOne()
    {
        var summary = LogSummary.For([Entry(19, 31), Entry(26, 28), Entry(28, null)], higherIsBetter: true);

        Assert.Equal(new LogSummary(28, 31), summary);
    }

    [Fact]
    public void AnEntryWithoutAResult_IsNotCountedAsZero_WhenLowerIsBetter()
    {
        var summary = LogSummary.For([Entry(12, 19), Entry(19, null), Entry(26, 28)], higherIsBetter: false);

        Assert.Equal(new LogSummary(28, 19), summary);
    }

    [Fact]
    public void WithNoResultsAtAll_ThereIsNoLatestAndNoBest()
    {
        Assert.Equal(new LogSummary(null, null), LogSummary.For([Entry(12, null), Entry(26, null)], higherIsBetter: true));
        Assert.Equal(new LogSummary(null, null), LogSummary.For([], higherIsBetter: false));
    }
}
