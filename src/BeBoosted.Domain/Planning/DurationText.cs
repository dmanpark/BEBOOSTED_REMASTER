using System.Globalization;

namespace BeBoosted.Domain.Planning;

/// <summary>
/// The planner's compact duration wording — "45 min", "2 h", "1 h 30". The Why line, the
/// estimate margin note, and the draft reality line all read it from here, so they always
/// agree on how a duration is written. The parts are joined with U+00A0 (no-break space)
/// so a duration never wraps mid-value.
/// </summary>
public static class DurationText
{
    public static string Format(TimeSpan duration) => Format(checked((int)duration.TotalMinutes));

    public static string Format(int minutes)
        => minutes switch
        {
            < 60 => string.Create(CultureInfo.InvariantCulture, $"{minutes}\u00A0min"),
            _ when minutes % 60 == 0 => string.Create(
                CultureInfo.InvariantCulture, $"{minutes / 60}\u00A0h"),
            _ => string.Create(
                CultureInfo.InvariantCulture, $"{minutes / 60}\u00A0h\u00A0{minutes % 60}"),
        };
}
