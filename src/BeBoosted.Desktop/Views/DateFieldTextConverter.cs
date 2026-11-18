using System.Globalization;
using Avalonia.Data.Converters;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// The one text every date field shows (the shared DatePicker style in Styles/Controls.axaml):
/// its date as "MMM d, yyyy" in the current culture, or an em dash when it has none.
/// </summary>
public sealed class DateFieldTextConverter : IValueConverter
{
    public const string Format = "MMM d, yyyy";

    public const string NoDate = "—";

    public static DateFieldTextConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is DateTimeOffset date ? date.ToString(Format, culture) : NoDate;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException("A date field's face is read-only; the picker sets the date.");
}
