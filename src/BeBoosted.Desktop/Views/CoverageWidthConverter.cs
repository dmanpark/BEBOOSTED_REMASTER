using System.Globalization;
using Avalonia.Data.Converters;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// Splits the coverage rule's width by the covered fraction: values are the rule's width
/// and the fraction (0..1). <see cref="Left"/> is the graphite share, <see cref="Right"/>
/// the hatched remainder; the two always add up to the whole width. The two spans of
/// <see cref="ShareWidthConverter"/>: [0, fraction] and [fraction, 1].
/// </summary>
public sealed class CoverageWidthConverter(bool leftShare) : IMultiValueConverter
{
    public static CoverageWidthConverter Left { get; } = new(true);

    public static CoverageWidthConverter Right { get; } = new(false);

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [double width, double fraction]
            || !ShareWidthConverter.IsDrawable(width) || !double.IsFinite(fraction))
        {
            return 0d;
        }

        return leftShare
            ? ShareWidthConverter.Edge(width, fraction)
            : ShareWidthConverter.Span(width, fraction, 1);
    }
}
