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
        // A width or fraction that is not a finite, non-negative number would otherwise
        // leak NaN or infinity into layout; it draws nothing instead.
        if (values is not [double width, double fraction]
            || !double.IsFinite(width) || width < 0 || !double.IsFinite(fraction))
        {
            return 0d;
        }

        var left = Math.Round(width * Math.Clamp(fraction, 0, 1));
        return leftShare ? left : width - left;
    }
}
