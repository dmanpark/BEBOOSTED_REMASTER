namespace BeBoosted.Domain.Calendar;

/// <summary>
/// Whether enough time is on the calendar before a task is due: the minutes still pending
/// on its sessions against the work that remains. Derived on demand, never stored.
/// </summary>
public sealed record Coverage(int PendingMinutes, int RemainingMinutes, DateOnly Deadline)
{
    public double Fraction
        => RemainingMinutes <= 0 ? 1 : Math.Min(1, (double)PendingMinutes / RemainingMinutes);

    /// <summary>True whenever <see cref="RemainingMinutes"/> is zero or less.</summary>
    public bool IsCovered => PendingMinutes >= RemainingMinutes;

    public int ShortfallMinutes => Math.Max(0, RemainingMinutes - PendingMinutes);
}
