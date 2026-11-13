using System.Globalization;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// One Monday-start week of the Horizon: its mono label and the deadlines that fall in it,
/// already in order. Built once per reload and never changed.
/// </summary>
public sealed class HorizonWeekViewModel
{
    public HorizonWeekViewModel(DateOnly monday, DateOnly today, IReadOnlyList<HorizonDeadlineViewModel> deadlines)
    {
        Monday = monday;
        Sunday = monday.AddDays(6);
        IsoWeek = ISOWeek.GetWeekOfYear(monday.ToDateTime(TimeOnly.MinValue));
        LabelText = string.Create(CultureInfo.CurrentCulture, $"WK {IsoWeek} · {RangeText(Monday, Sunday)}");
        IsCurrentWeek = today >= Monday && today <= Sunday;
        Deadlines = deadlines;
    }

    public DateOnly Monday { get; }

    public DateOnly Sunday { get; }

    /// <summary>The ISO 8601 week of the Monday, as the Calendar header numbers weeks.</summary>
    public int IsoWeek { get; }

    /// <summary><c>WK 46 · Nov 10–16</c>, or <c>WK 1 · Dec 29–Jan 4</c> across months.</summary>
    public string LabelText { get; }

    /// <summary>The week holds today; it carries the lime today chip.</summary>
    public bool IsCurrentWeek { get; }

    public IReadOnlyList<HorizonDeadlineViewModel> Deadlines { get; }

    public bool HasDeadlines => Deadlines.Count > 0;

    /// <summary>
    /// <c>Nov 10–16</c> inside one month, <c>Dec 29–Jan 4</c> across two: an en dash with no
    /// spaces, and the month as the culture writes it.
    /// </summary>
    private static string RangeText(DateOnly monday, DateOnly sunday)
    {
        var culture = CultureInfo.CurrentCulture;
        var start = monday.ToString("MMM d", culture);
        var end = monday.Month == sunday.Month
            ? sunday.Day.ToString(culture)
            : sunday.ToString("MMM d", culture);
        return $"{start}–{end}";
    }
}
