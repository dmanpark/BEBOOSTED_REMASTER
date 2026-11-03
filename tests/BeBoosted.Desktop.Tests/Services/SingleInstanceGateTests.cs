using BeBoosted.Desktop.Services;

namespace BeBoosted.Desktop.Tests.Services;

/// <summary>
/// Two copies of the app on one data root would each hold their own in-memory view of
/// the same database and overwrite each other's writes. The gate is what the launcher
/// consults before anything else starts: one holder per data root, and a disposable
/// claim so the next launch after a clean exit is admitted again. Every test uses its
/// own throwaway root, so nothing here can collide with a running copy of the app.
/// </summary>
public sealed class SingleInstanceGateTests
{
    private static string NewRoot() =>
        Path.Combine(Path.GetTempPath(), $"beboosted-gate-{Guid.NewGuid():N}");

    [Fact]
    public void FirstClaim_IsAdmitted()
    {
        using var gate = SingleInstanceGate.TryAcquire(NewRoot());

        Assert.NotNull(gate);
    }

    [Fact]
    public void SecondClaimOnTheSameRoot_IsRefusedWhileTheFirstIsHeld()
    {
        var root = NewRoot();
        using var first = SingleInstanceGate.TryAcquire(root);

        using var second = SingleInstanceGate.TryAcquire(root);

        Assert.NotNull(first);
        Assert.Null(second);
    }

    [Fact]
    public void ReleasedClaim_AdmitsTheNextLaunch()
    {
        var root = NewRoot();
        var first = SingleInstanceGate.TryAcquire(root);
        Assert.NotNull(first);
        first.Dispose();

        using var next = SingleInstanceGate.TryAcquire(root);

        Assert.NotNull(next);
    }

    [Fact]
    public void DifferentRoots_DoNotBlockEachOther()
    {
        // BEBOOSTED_DATA_DIR test runs must stay possible while the installed app is open.
        using var live = SingleInstanceGate.TryAcquire(NewRoot());
        using var isolated = SingleInstanceGate.TryAcquire(NewRoot());

        Assert.NotNull(live);
        Assert.NotNull(isolated);
    }

    [Fact]
    public void SpellingsOfOneRoot_ShareOneClaim()
    {
        var root = NewRoot();
        using var first = SingleInstanceGate.TryAcquire(root);

        using var trailingSeparator = SingleInstanceGate.TryAcquire(root + Path.DirectorySeparatorChar);
        using var otherCase = SingleInstanceGate.TryAcquire(root.ToUpperInvariant());

        Assert.NotNull(first);
        Assert.Null(trailingSeparator);
        Assert.Null(otherCase);
    }

    [Fact]
    public void MutexName_IsSessionLocalAndCarriesNoPath()
    {
        var root = NewRoot();

        var name = SingleInstanceGate.MutexNameFor(root);

        Assert.StartsWith(@"Local\BeBoosted.Instance.", name);
        Assert.DoesNotContain(Path.GetFileName(root), name, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Path.DirectorySeparatorChar.ToString(), name[@"Local\".Length..]);
    }
}
