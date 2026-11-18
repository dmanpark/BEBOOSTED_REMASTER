using System.Globalization;
using Avalonia.Data.Converters;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// A label under a proportion-bar segment shows only when it fits the segment: values are the
/// label's natural width and the segment's width; the result is the label's opacity (1 or 0).
/// A small gutter keeps a label that does fit from running into the next segment's label.
/// Opacity rather than visibility, so the label keeps its measured width while it is hidden.
/// </summary>
public sealed class LabelFitConverter : IMultiValueConverter
{
    /// <summary>The space a shown label leaves before the next segment begins.</summary>
    public const double Gutter = 8;

    public static LabelFitConverter Instance { get; } = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
        => values is [double label, double segment]
            && double.IsFinite(label) && double.IsFinite(segment)
            && label > 0 && label + Gutter <= segment
                ? 1d
                : 0d;
}
