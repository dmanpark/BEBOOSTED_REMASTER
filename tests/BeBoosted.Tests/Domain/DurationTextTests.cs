using BeBoosted.Domain.Planning;

namespace BeBoosted.Tests.Domain;

public sealed class DurationTextTests
{
    [Theory]
    [InlineData(45, "45\u00A0min")]
    [InlineData(59, "59\u00A0min")]
    [InlineData(60, "1\u00A0h")]
    [InlineData(120, "2\u00A0h")]
    [InlineData(90, "1\u00A0h\u00A030")]
    [InlineData(130, "2\u00A0h\u00A010")]
    [InlineData(65, "1\u00A0h\u00A05")]
    public void Format_UsesThePlannersCompactWording(int minutes, string expected)
    {
        Assert.Equal(expected, DurationText.Format(minutes));
        Assert.Equal(expected, DurationText.Format(TimeSpan.FromMinutes(minutes)));
    }

    [Theory]
    [InlineData(45, "45\u00A0min")]
    [InlineData(120, "2\u00A0h")]
    [InlineData(90, "1\u00A0h\u00A030")]
    public void Format_NeverContainsAnOrdinarySpace(int minutes, string expected)
    {
        var text = DurationText.Format(minutes);

        Assert.DoesNotContain(' ', text);
        Assert.Equal(expected, text);
    }
}
