using System.Globalization;
using Avalonia.Data.Converters;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// One span of a proportion bar's laid-out width: values are the bar's width, where the span
/// starts and where it ends (fractions 0..1). Edges round to whole pixels so neighbouring
/// spans meet without a seam, and a span that ends at 1 ends at the bar's full width, so spans
/// laid end to end always fill the bar exactly. The coverage rule is the two-span case
/// (<see cref="CoverageWidthConverter"/>); the Week allocation bar lays out one span per segment.
/// </summary>
public sealed class ShareWidthConverter : IMultiValueConverter
{
    public static ShareWidthConverter Instance { get; } = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
        => values is [double width, double start, double end]
            && IsDrawable(width) && double.IsFinite(start) && double.IsFinite(end)
                ? Span(width, start, end)
                : 0d;

    /// <summary>
    /// A width that is not a finite, non-negative number would otherwise leak NaN or infinity
    /// into layout; a converter that sees one draws nothing instead.
    /// </summary>
    internal static bool IsDrawable(double width) => double.IsFinite(width) && width >= 0;

    /// <summary>Where a fraction of the width falls, rounded to a whole pixel.</summary>
    internal static double Edge(double width, double fraction) => Math.Round(width * Math.Clamp(fraction, 0, 1));

    /// <summary>The span from <paramref name="start"/> to <paramref name="end"/>; one ending at 1 reaches the full width.</summary>
    internal static double Span(double width, double start, double end)
        => Math.Max(0, (end >= 1 ? width : Edge(width, end)) - Edge(width, start));
}
