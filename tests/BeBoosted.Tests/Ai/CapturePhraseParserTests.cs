using BeBoosted.Application.Ai;
using BeBoosted.Domain;

namespace BeBoosted.Tests.Ai;

public sealed class CapturePhraseParserTests
{
    private static readonly DateOnly Today = new(2026, 8, 11); // Tuesday

    [Theory]
    [InlineData("Review chapter for 45 min", 45)]
    [InlineData("Deep work for 2 hours", 120)]
    [InlineData("It needs two focused sessions", 180)]
    public void ParseDuration_ReadsExplicitDurations(string text, int minutes)
        => Assert.Equal(TimeSpan.FromMinutes(minutes), CapturePhraseParser.ParseDuration(text));

    [Theory]
    [InlineData("do it today", 2026, 8, 11)]
    [InlineData("submit tomorrow", 2026, 8, 12)]
    [InlineData("before Friday", 2026, 8, 14)]
    [InlineData("next Tuesday works", 2026, 8, 18)] // same weekday → next week
    public void ParseDeadline_ResolvesRelativeDays(string text, int y, int m, int d)
        => Assert.Equal(new DateOnly(y, m, d), CapturePhraseParser.ParseDeadline(text, Today));

    [Fact]
    public void MatchProject_ReturnsTheFirstProjectInListOrderWhoseNameAppears()
    {
        var deca = (new ProjectId(Guid.NewGuid()), "DECA");
        var deck = (new ProjectId(Guid.NewGuid()), "deck");

        var match = CapturePhraseParser.MatchProject("Finish the DECA deck", [deck, deca]);

        Assert.Equal(deck, match);
    }

    [Fact]
    public void MatchProject_ReturnsNullWhenNoNameAppears()
    {
        var projects = new[] { (new ProjectId(Guid.NewGuid()), "Chess") };

        Assert.Null(CapturePhraseParser.MatchProject("Finish the DECA deck", projects));
    }

    [Fact]
    public void Hints_ForTheCopyTableSentence_ReturnDeadlineDurationProjectInOrder()
    {
        var deca = (new ProjectId(Guid.NewGuid()), "DECA");

        var hints = CapturePhraseParser.Hints(
            "Finish the DECA deck before Friday, about 2 hours", Today, [deca]);

        Assert.Equal(
            [CaptureHintKind.Deadline, CaptureHintKind.Duration, CaptureHintKind.Project],
            hints.Select(hint => hint.Kind));
    }

    [Fact]
    public void Hints_DeadlineHint_CarriesLabelSpokenValueAndMatchSpan()
    {
        var hint = Assert.Single(CapturePhraseParser.Hints("Finish before Friday", Today, []));

        Assert.Equal(new CaptureHint(CaptureHintKind.Deadline, "Fri", "Friday", 14, 6), hint);
    }

    [Theory]
    [InlineData("Do it today", "Today", "today", 6, 5)]
    [InlineData("Submit tomorrow", "Tomorrow", "tomorrow", 7, 8)]
    public void Hints_DeadlineHint_NamesTodayAndTomorrowDirectly(
        string text, string label, string spoken, int start, int length)
    {
        var hint = Assert.Single(CapturePhraseParser.Hints(text, Today, []));

        Assert.Equal(new CaptureHint(CaptureHintKind.Deadline, label, spoken, start, length), hint);
    }

    [Fact]
    public void Hints_DurationHint_CarriesCompactLabelSpokenValueAndMatchSpan()
    {
        var hint = Assert.Single(CapturePhraseParser.Hints("Deck, about 2 hours", Today, []));

        Assert.Equal(
            new CaptureHint(CaptureHintKind.Duration, "2 h", "2 hours", 12, 6), hint);
    }

    [Theory]
    [InlineData("Read for 45 min", "45 min", "45 minutes")]
    [InlineData("Read for 1 hour", "1 h", "1 hour")]
    [InlineData("Read for 1 min", "1 min", "1 minute")]
    [InlineData("It needs three sessions", "4 h 30", "4 hours 30 minutes")]
    [InlineData("It needs two focused sessions", "3 h", "3 hours")]
    public void Hints_DurationHint_SpeaksSingularAndPluralWords(
        string text, string label, string spoken)
    {
        var hint = Assert.Single(CapturePhraseParser.Hints(text, Today, []));

        Assert.Equal(label, hint.Label);
        Assert.Equal(spoken, hint.AccessibleLabel);
    }

    [Fact]
    public void Hints_ProjectHint_CarriesTheStoredNameAndFirstOccurrenceSpan()
    {
        var deca = (new ProjectId(Guid.NewGuid()), "DECA");

        var hint = Assert.Single(CapturePhraseParser.Hints("Finish the deca deck", Today, [deca]));

        Assert.Equal(new CaptureHint(CaptureHintKind.Project, "DECA", "DECA", 11, 4), hint);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Hints_ForEmptyOrWhitespaceText_AreEmpty(string text)
        => Assert.Empty(CapturePhraseParser.Hints(text, Today, [(new ProjectId(Guid.NewGuid()), "DECA")]));

    [Fact]
    public void Hints_ForTwoWeekdays_YieldOneDeadlineEqualToTheParsersAnswer()
    {
        const string text = "Either Friday or Monday";

        var hint = Assert.Single(CapturePhraseParser.Hints(text, Today, []));

        var expected = CapturePhraseParser.ParseDeadline(text, Today);
        Assert.Equal(CaptureHintKind.Deadline, hint.Kind);
        Assert.Equal(expected?.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture), hint.Label);
        Assert.Equal("Monday", hint.AccessibleLabel);
        Assert.Equal(text.IndexOf("Monday", StringComparison.Ordinal), hint.Start);
    }

    [Fact]
    public void Hints_ForTwoDurations_YieldOneDurationEqualToTheParsersAnswer()
    {
        const string text = "30 min now and 2 hours later";

        var hint = Assert.Single(CapturePhraseParser.Hints(text, Today, []));

        Assert.Equal(TimeSpan.FromMinutes(30), CapturePhraseParser.ParseDuration(text));
        Assert.Equal("30 min", hint.Label);
        Assert.Equal(0, hint.Start);
    }
}
