using System.Globalization;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>The one place every Drive status sentence is written.</summary>
public static class DriveStatusText
{
    public static string For(DriveLink link, bool syncing, DateTimeOffset now)
    {
        if (syncing)
        {
            return "Syncing…";
        }

        if (link.Problem != DriveSyncProblem.None)
        {
            return ForProblem(link.Problem, link.LastSyncedAt, now);
        }

        if (link.LastSyncedAt is not { } synced)
        {
            return "Not synced yet";
        }

        var age = now - synced;
        if (age < TimeSpan.FromMinutes(1))
        {
            return "Synced just now";
        }

        if (age < TimeSpan.FromMinutes(60))
        {
            return $"Synced {(int)age.TotalMinutes} min ago";
        }

        return $"Synced {Time(synced, now, atPrefix: true)}";
    }

    public static string ForProblem(DriveSyncProblem problem, DateTimeOffset? lastSyncedAt, DateTimeOffset now)
    {
        string WithList(string lead) => lastSyncedAt is { } at
            ? $"{lead} — showing the list from {Time(at, now, atPrefix: false)}."
            : $"{lead}.";

        return problem switch
        {
            DriveSyncProblem.NotConnected => "Not connected to Google Drive — connect in Settings.",
            DriveSyncProblem.Unreachable => WithList("Couldn't reach Google Drive"),
            DriveSyncProblem.SignInExpired => "Drive sign-in expired — reconnect in Settings.",
            DriveSyncProblem.NoAccess => "You no longer have access to this folder, or it was deleted.",
            DriveSyncProblem.UnreadableReply => WithList("Google Drive sent a reply BeBoosted couldn't read"),
            _ => string.Empty,
        };
    }

    private static string Time(DateTimeOffset at, DateTimeOffset now, bool atPrefix)
    {
        var local = at.ToLocalTime();
        if (DateOnly.FromDateTime(local.DateTime) == DateOnly.FromDateTime(now.ToLocalTime().DateTime))
        {
            var time = local.ToString("h:mm tt", CultureInfo.InvariantCulture);
            return atPrefix ? $"at {time}" : time;
        }

        return local.ToString("MMM d", CultureInfo.InvariantCulture);
    }
}
