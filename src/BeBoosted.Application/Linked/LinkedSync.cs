namespace BeBoosted.Application.Linked;

/// <summary>The rules every linked File's sync shares, whatever it mirrors.</summary>
public static class LinkedSync
{
    /// <summary>
    /// Opening a File does not sync it again within this long of the last attempt,
    /// successful or not. Sync now passes <c>force</c> and ignores it.
    /// </summary>
    public static readonly TimeSpan OpenThrottle = TimeSpan.FromMinutes(2);

    /// <summary>The later of the last success and the last failure counts, so a failing File is not retried on every open.</summary>
    internal static bool IsThrottled(DateTimeOffset? lastSyncedAt, DateTimeOffset? problemAt, DateTimeOffset now)
    {
        var last = (lastSyncedAt, problemAt) switch
        {
            ({ } synced, { } problem) => synced > problem ? synced : problem,
            ({ } synced, null) => synced,
            (null, { } problem) => problem,
            _ => (DateTimeOffset?)null,
        };
        return last is { } at && now - at < OpenThrottle;
    }
}
