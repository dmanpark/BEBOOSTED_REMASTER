using System.Runtime.InteropServices;
using BeBoosted.Desktop;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests;

/// <summary>
/// Continuing from the dispatcher hook is best effort — Handled keeps the process
/// alive, it does not make the interrupted operation's state coherent. These pin the
/// conditions under which continuing is not even that.
/// </summary>
public sealed class FailureBackstopTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 9, 17, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AnOrdinaryException_MayContinue()
    {
        var breaker = new FailureBackstop.Breaker();

        Assert.False(breaker.MustStop(new InvalidOperationException("ordinary"), Start));
    }

    [Theory]
    [MemberData(nameof(CorruptedState))]
    public void ACorruptedStateException_MustStop(Exception error)
    {
        var breaker = new FailureBackstop.Breaker();

        Assert.True(breaker.MustStop(error, Start));
    }

    public static TheoryData<Exception> CorruptedState() =>
    [
        new OutOfMemoryException(),
        new AccessViolationException(),
        new SEHException(),
    ];

    [Theory]
    [InlineData(11)] // SQLITE_CORRUPT
    [InlineData(26)] // SQLITE_NOTADB
    public void SqliteCorruption_MustStop(int code)
    {
        var breaker = new FailureBackstop.Breaker();

        Assert.True(breaker.MustStop(new SqliteException("corrupt", code), Start));
    }

    [Theory]
    [InlineData(13)] // SQLITE_FULL
    [InlineData(10)] // SQLITE_IOERR
    public void DiskFullAndIoErrors_MayContinue(int code)
    {
        var breaker = new FailureBackstop.Breaker();

        Assert.False(
            breaker.MustStop(new SqliteException("disk", code), Start),
            "the user can sometimes act on these, so reporting beats stopping");
    }

    [Fact]
    public void TheSameFailureRepeating_TripsTheBreaker()
    {
        var breaker = new FailureBackstop.Breaker();

        for (var i = 0; i < 3; i++)
        {
            Assert.False(breaker.MustStop(new InvalidOperationException("spinning"), Start.AddSeconds(i)));
        }

        Assert.True(
            breaker.MustStop(new InvalidOperationException("spinning"), Start.AddSeconds(4)),
            "continuing has become a loop");
    }

    [Fact]
    public void TheSameFailureSpacedOut_DoesNotTripIt()
    {
        var breaker = new FailureBackstop.Breaker();

        for (var i = 0; i < 6; i++)
        {
            Assert.False(breaker.MustStop(
                new InvalidOperationException("occasional"),
                Start.AddSeconds(i * 20)));
        }
    }

    /// <summary>
    /// "Your saved work is unaffected" is exactly the claim GuardedViewModelBase already
    /// refuses to make for a plain SqliteException (it says the screen may be stale
    /// instead). An ordinary repeat trip is not a known-corrupted condition — the loop is
    /// what's unsafe, not the exception itself — so the reassurance is still true there.
    /// </summary>
    [Fact]
    public void FatalDetail_ForAnOrdinaryException_SaysSavedWorkIsUnaffected()
    {
        var detail = FailureBackstop.FatalDetail(new InvalidOperationException("boom"));

        Assert.Contains("Your saved work is unaffected.", detail);
    }

    [Theory]
    [MemberData(nameof(CorruptedState))]
    public void FatalDetail_ForACorruptedStateException_DoesNotClaimSavedWorkIsUnaffected(Exception error)
    {
        var detail = FailureBackstop.FatalDetail(error);

        Assert.DoesNotContain("Your saved work is unaffected.", detail);
    }

    [Theory]
    [InlineData(11)] // SQLITE_CORRUPT
    [InlineData(26)] // SQLITE_NOTADB
    public void FatalDetail_ForSqliteCorruption_DoesNotClaimSavedWorkIsUnaffected(int code)
    {
        var detail = FailureBackstop.FatalDetail(new SqliteException("corrupt", code));

        Assert.DoesNotContain("Your saved work is unaffected.", detail);
    }

    /// <summary>
    /// Whole-branch review, minor 2. SQLITE_IOERR and SQLITE_FULL are deliberately kept
    /// out of the corruption set (see <see cref="SqliteCorruption_MustStop"/>), so four
    /// of one inside the window trip the breaker and reach <c>FatalDetail</c> through its
    /// non-corruption arm — which promised the saved work was fine. The spec refuses that
    /// claim for exactly these: "This design does not assert that the file on disk is
    /// intact: SQLITE_IOERR means an operating-system I/O operation failed, and what that
    /// implies depends on which operation failed."
    /// </summary>
    [Theory]
    [InlineData(10)] // SQLITE_IOERR
    [InlineData(13)] // SQLITE_FULL
    public void FatalDetail_ForAStorageFailure_DoesNotClaimSavedWorkIsUnaffected(int code)
    {
        var detail = FailureBackstop.FatalDetail(new SqliteException("disk", code));

        Assert.DoesNotContain("Your saved work is unaffected.", detail);
        Assert.Contains("log file", detail, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whole-branch review, minor 2. The dispatcher hook's notice told the user "Settings
    /// → About shows where the log file is." The About panel renders VERSION and DATA
    /// LOCATION only. This branch had already written that rule down for the guard's own
    /// message — <c>GuardedViewModelBaseTests</c>: "the message must point at a panel that
    /// actually contains what it promises" — and then worded the backstop's the way that
    /// test forbids.
    /// </summary>
    [Fact]
    public void TheContinueNotice_PointsAtWhatTheAboutPanelActuallyShows()
    {
        var notice = FailureBackstop.ContinueNotice;

        Assert.DoesNotContain("log file", notice, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("data folder", notice, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("logs", notice, StringComparison.OrdinalIgnoreCase);
    }
}
