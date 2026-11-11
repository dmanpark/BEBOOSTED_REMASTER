using System.Globalization;
using BeBoosted.Desktop.Views;

namespace BeBoosted.Desktop.Tests.Ui;

public sealed class CoverageWidthConverterTests
{
    private static double Convert(CoverageWidthConverter converter, double width, double fraction)
        => Assert.IsType<double>(converter.Convert([width, fraction], typeof(double), null, CultureInfo.InvariantCulture));

    [Theory]
    [InlineData(0.0, 0.0, 200.0)]
    [InlineData(1.0, 200.0, 0.0)]
    [InlineData(0.4, 80.0, 120.0)]
    public void ASplitOfANormalWidth_AddsUpToTheWholeWidth(double fraction, double left, double right)
    {
        Assert.Equal(left, Convert(CoverageWidthConverter.Left, 200, fraction));
        Assert.Equal(right, Convert(CoverageWidthConverter.Right, 200, fraction));
    }

    [Theory]
    [InlineData(double.NaN, 0.4)]
    [InlineData(double.PositiveInfinity, 0.4)]
    [InlineData(double.PositiveInfinity, 0.0)]
    [InlineData(double.NegativeInfinity, 0.4)]
    [InlineData(-50.0, 0.4)]
    [InlineData(200.0, double.NaN)]
    [InlineData(200.0, double.PositiveInfinity)]
    [InlineData(200.0, double.NegativeInfinity)]
    public void ANonFiniteOrNegativeInput_YieldsZeroNotNaN(double width, double fraction)
    {
        Assert.Equal(0, Convert(CoverageWidthConverter.Left, width, fraction));
        Assert.Equal(0, Convert(CoverageWidthConverter.Right, width, fraction));
    }
}
