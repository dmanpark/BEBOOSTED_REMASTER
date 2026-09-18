using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// One slot, so stacking is impossible by construction and the newest failure is the
/// one on screen. An identical repeat keeps the message alive without announcing it
/// twice — an ongoing problem should not fade on schedule, nor shout.
/// </summary>
public sealed class FailureNoticeTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 9, 17, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheNewestMessageReplacesTheOldOne()
    {
        var notice = new FailureNotice();

        notice.Report("first", Start);
        notice.Report("second", Start);

        Assert.Equal("second", notice.Message);
        Assert.True(notice.HasMessage);
    }

    [Fact]
    public void AnIdenticalRepeat_DoesNotReAnnounce()
    {
        var notice = new FailureNotice();
        var announcements = 0;
        notice.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FailureNotice.Message))
            {
                announcements++;
            }
        };

        notice.Report("the same thing", Start);
        notice.Report("the same thing", Start.AddSeconds(2));

        Assert.Equal(1, announcements);
    }

    [Fact]
    public void AnIdenticalRepeat_ResetsTheDismissTimer()
    {
        var notice = new FailureNotice();
        notice.Report("still broken", Start);
        notice.Report("still broken", Start.AddSeconds(6));

        // Without the reset this would be past the window and cleared.
        notice.Tick(Start.AddSeconds(12));

        Assert.Equal("still broken", notice.Message);
    }

    [Fact]
    public void AMessageExpiresOnItsOwn()
    {
        var notice = new FailureNotice();
        notice.Report("transient", Start);

        notice.Tick(Start.AddSeconds(FailureNotice.DisplaySeconds + 1));

        Assert.Null(notice.Message);
        Assert.False(notice.HasMessage);
    }

    [Fact]
    public void ClearingIsImmediate()
    {
        var notice = new FailureNotice();
        notice.Report("gone on navigate", Start);

        notice.Clear();

        Assert.Null(notice.Message);
    }
}
