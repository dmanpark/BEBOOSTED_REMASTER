using BeBoosted.Domain.Planning;

namespace BeBoosted.Tests.Domain;

public sealed class DurationTextTests
{
    [Theory]
    [InlineData(45, "45 min")]
    [InlineData(59, "59 min")]
    [InlineData(60, "1 h")]
    [InlineData(120, "2 h")]
    [InlineData(90, "1 h 30")]
    [InlineData(130, "2 h 10")]
    [InlineData(65, "1 h 5")]
    public void Format_UsesThePlannersCompactWording(int minutes, string expected)
    {
        Assert.Equal(expected, DurationText.Format(minutes));
        Assert.Equal(expected, DurationText.Format(TimeSpan.FromMinutes(minutes)));
    }
}
