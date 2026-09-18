using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.ViewModels;

public sealed class GuardedViewModelBaseTests
{
    private sealed class Sink : INoticeSink
    {
        public List<string> Reports { get; } = [];

        public void Report(string message) => Reports.Add(message);
    }

    private sealed class Subject(INoticeSink notices) : GuardedViewModelBase(notices)
    {
        public bool Run(Action mutation, Action? refresh = null) => TryMutate(mutation, refresh);

        public Task<bool> RunAsync(Func<Task> mutation, Action? refresh = null)
            => TryMutateAsync(mutation, refresh);
    }

    [Fact]
    public void ASucceedingMutation_RefreshesAndSaysNothing()
    {
        var sink = new Sink();
        var refreshed = false;

        var ok = new Subject(sink).Run(() => { }, () => refreshed = true);

        Assert.True(ok);
        Assert.True(refreshed);
        Assert.Empty(sink.Reports);
    }

    [Fact]
    public void AFailingMutation_ReportsAndStillRefreshes()
    {
        var sink = new Sink();
        var refreshed = false;

        var ok = new Subject(sink).Run(
            () => throw new DomainException("That session was already removed."),
            () => refreshed = true);

        Assert.False(ok);
        Assert.True(refreshed, "the list is stale precisely because the write was refused");
        Assert.Equal("That session was already removed.", Assert.Single(sink.Reports));
    }

    [Fact]
    public void AFailingRefreshAfterASuccessfulMutation_DoesNotClaimItDidNotSave()
    {
        var sink = new Sink();

        var ok = new Subject(sink).Run(
            () => { },
            () => throw new InvalidOperationException("view blew up"));

        Assert.True(ok, "the write committed; returning false would invite a duplicate");
        var reported = Assert.Single(sink.Reports);
        Assert.Contains("saved", reported, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("didn't save", reported, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WhenBothFail_TheMutationsErrorIsTheOneReported()
    {
        var sink = new Sink();

        var ok = new Subject(sink).Run(
            () => throw new DomainException("That task no longer exists."),
            () => throw new InvalidOperationException("and the refresh broke too"));

        Assert.False(ok);
        var reported = Assert.Single(sink.Reports);
        Assert.Equal("That task no longer exists.", reported);
    }

    [Fact]
    public void ASqliteFailure_DoesNotRefreshAndDoesNotLeakSql()
    {
        var sink = new Sink();
        var refreshed = false;

        var ok = new Subject(sink).Run(
            () => throw new SqliteException("SQLITE_BUSY: database is locked", 5),
            () => refreshed = true);

        Assert.False(ok);
        Assert.False(refreshed, "re-reading the store that just failed is how one error becomes a loop");
        var reported = Assert.Single(sink.Reports);
        Assert.DoesNotContain("SQLITE", reported, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("database", reported, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheAsyncOverload_BehavesTheSameOnFailure()
    {
        var sink = new Sink();
        var refreshed = false;

        var ok = await new Subject(sink).RunAsync(
            () => throw new DomainException("Gone."),
            () => refreshed = true);

        Assert.False(ok);
        Assert.True(refreshed);
        Assert.Equal("Gone.", Assert.Single(sink.Reports));
    }

    [Fact]
    public async Task TheAsyncOverload_DoesNotClaimItDidNotSaveWhenOnlyRefreshFailed()
    {
        var sink = new Sink();

        var ok = await new Subject(sink).RunAsync(
            () => Task.CompletedTask,
            () => throw new InvalidOperationException("view blew up"));

        Assert.True(ok);
        Assert.Contains("saved", Assert.Single(sink.Reports), StringComparison.OrdinalIgnoreCase);
    }
}
