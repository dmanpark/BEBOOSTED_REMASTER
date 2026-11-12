using System.Globalization;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>The one place every linked File's status sentence is written: Drive's, and a local folder's.</summary>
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

        return Synced(link.LastSyncedAt, now);
    }

    /// <summary>
    /// A folder-linked File's status: Drive's wording for a sync that worked, and the folder's own
    /// sentence for a folder that has gone or cannot be read. The sync records no other problem
    /// for a folder; one would read as unreadable.
    /// </summary>
    public static string For(FolderLink link, bool syncing, DateTimeOffset now)
    {
        if (syncing)
        {
            return "Syncing…";
        }

        return link.Problem switch
        {
            DriveSyncProblem.None => Synced(link.LastSyncedAt, now),
            DriveSyncProblem.SourceMissing => "Folder not found — it was moved or deleted.",
            _ => link.LastSyncedAt is { } at
                ? $"That folder can't be read — showing the list from {Time(at, now, atPrefix: false)}."
                : "That folder can't be read.",
        };
    }

    private static string Synced(DateTimeOffset? lastSyncedAt, DateTimeOffset now)
    {
        if (lastSyncedAt is not { } synced)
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
