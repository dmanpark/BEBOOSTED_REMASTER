using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Tests.ViewModels;

public sealed class DriveStatusTextTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 14, 10, 0, TimeSpan.Zero);

    private static DriveLink Link(DateTimeOffset? synced, DriveSyncProblem problem = DriveSyncProblem.None)
        => new("folder", synced, problem, null);

    // Times are compared in local time, so build them from local clock values.
    private static DateTimeOffset Local(int y, int m, int d, int h, int min)
        => new(new DateTime(y, m, d, h, min, 0, DateTimeKind.Local));

    public static TheoryData<DriveLink, bool, DateTimeOffset, string> Cases()
    {
        var now = Local(2026, 11, 3, 14, 10);
        var morning = Local(2026, 11, 3, 10, 42);
        var earlier = Local(2026, 10, 30, 9, 0);
        return new()
        {
            { Link(null), true, now, "Syncing…" },
            { Link(now.AddMinutes(-3), DriveSyncProblem.Unreachable), true, now, "Syncing…" },
            { Link(null), false, now, "Not synced yet" },
            { Link(now.AddSeconds(-30)), false, now, "Synced just now" },
            { Link(now.AddMinutes(-5).AddSeconds(-40)), false, now, "Synced 5 min ago" },
            { Link(now.AddMinutes(-59)), false, now, "Synced 59 min ago" },
            { Link(morning), false, now, "Synced at 10:42 AM" },
            { Link(earlier), false, now, "Synced Oct 30" },
            { Link(null, DriveSyncProblem.NotConnected), false, now, "Not connected to Google Drive — connect in Settings." },
            { Link(morning, DriveSyncProblem.NotConnected), false, now, "Not connected to Google Drive — connect in Settings." },
            { Link(morning, DriveSyncProblem.Unreachable), false, now, "Couldn't reach Google Drive — showing the list from 10:42 AM." },
            { Link(earlier, DriveSyncProblem.Unreachable), false, now, "Couldn't reach Google Drive — showing the list from Oct 30." },
            { Link(null, DriveSyncProblem.Unreachable), false, now, "Couldn't reach Google Drive." },
            { Link(morning, DriveSyncProblem.SignInExpired), false, now, "Drive sign-in expired — reconnect in Settings." },
            { Link(morning, DriveSyncProblem.NoAccess), false, now, "You no longer have access to this folder, or it was deleted." },
            { Link(morning, DriveSyncProblem.UnreadableReply), false, now, "Google Drive sent a reply BeBoosted couldn't read — showing the list from 10:42 AM." },
            { Link(null, DriveSyncProblem.UnreadableReply), false, now, "Google Drive sent a reply BeBoosted couldn't read." },
        };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void For_EveryState(DriveLink link, bool syncing, DateTimeOffset now, string expected)
        => Assert.Equal(expected, DriveStatusText.For(link, syncing, now));
}
