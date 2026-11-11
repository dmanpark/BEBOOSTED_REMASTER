using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// Splits the coverage rule's width by the covered fraction: values are the rule's width
/// and the fraction (0..1). <see cref="Left"/> is the graphite share, <see cref="Right"/>
/// the hatched remainder; the two always add up to the whole width.
/// </summary>
public sealed class CoverageWidthConverter(bool leftShare) : IMultiValueConverter
{
    public static CoverageWidthConverter Left { get; } = new(true);

    public static CoverageWidthConverter Right { get; } = new(false);

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [double width, double fraction] || double.IsNaN(width) || double.IsNaN(fraction))
        {
            return 0d;
        }

        var left = Math.Round(Math.Max(0, width) * Math.Clamp(fraction, 0, 1));
        return leftShare ? left : Math.Max(0, width) - left;
    }
}
