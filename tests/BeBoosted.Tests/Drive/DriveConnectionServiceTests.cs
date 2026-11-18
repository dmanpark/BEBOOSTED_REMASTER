using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Drive;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Drive;

public sealed class DriveConnectionServiceTests
{
    private sealed class PrefixProtector : ISecretProtector
    {
        public bool IsAvailable => true;
        public string Protect(string plaintext) => "enc:" + plaintext;
        public string? TryUnprotect(string ciphertext) =>
            ciphertext.StartsWith("enc:", StringComparison.Ordinal) ? ciphertext[4..] : null;
    }

    private sealed class FakeAuthorizer : IDriveAuthorizer
    {
        public Func<CancellationToken, Task<string>> Authorize { get; set; } = _ => Task.FromResult("rt-1");
        public Func<string, Task> Revoke { get; set; } = _ => Task.CompletedTask;
        public List<string> Revoked { get; } = [];

        public Task<string> AuthorizeAsync(string clientId, string clientSecret, Action<Uri> openBrowser, CancellationToken ct) =>
            Authorize(ct);

        public Task RevokeAsync(string refreshToken, CancellationToken ct)
        {
            Revoked.Add(refreshToken);
            return Revoke(refreshToken);
        }
    }

    private static (DriveConnectionService Service, DriveConnection Connection, FakeAuthorizer Authorizer) Create(
        TimeSpan? timeout = null)
    {
        var connection = new DriveConnection(new InMemorySettingsStore());
        var authorizer = new FakeAuthorizer();
        var client = new FakeDriveClient { AccountEmail = "me@example.com" };
        var service = timeout is { } t
            ? new DriveConnectionService(connection, new PrefixProtector(), authorizer, client, t)
            : new DriveConnectionService(connection, new PrefixProtector(), authorizer, client);
        return (service, connection, authorizer);
    }

    [Fact]
    public async Task Connect_StoresOnlyCiphertext_AndTheAccount()
    {
        var (service, connection, _) = Create();

        await service.ConnectAsync("cid", "sec", _ => { }, TestContext.Current.CancellationToken);

        Assert.Equal("cid", connection.ClientId);
        Assert.Equal("enc:sec", connection.ProtectedClientSecret);
        Assert.Equal("enc:rt-1", connection.ProtectedRefreshToken);
        Assert.Equal("me@example.com", connection.AccountEmail);
    }

    [Fact]
    public async Task Connect_TimesOut_AsTimedOut()
    {
        var (service, connection, authorizer) = Create(TimeSpan.FromMilliseconds(50));
        authorizer.Authorize = async ct => { await Task.Delay(Timeout.Infinite, ct); return "x"; };

        var ex = await Assert.ThrowsAsync<DriveConnectException>(() =>
            service.ConnectAsync("cid", "sec", _ => { }, TestContext.Current.CancellationToken));

        Assert.Equal(DriveConnectFailure.TimedOut, ex.Failure);
        Assert.Null(connection.ProtectedRefreshToken);
    }

    [Fact]
    public async Task Connect_CallerCancel_PropagatesAsCancellation()
    {
        var (service, _, authorizer) = Create();
        authorizer.Authorize = async ct => { await Task.Delay(Timeout.Infinite, ct); return "x"; };
        using var cts = new CancellationTokenSource();

        var task = service.ConnectAsync("cid", "sec", _ => { }, cts.Token);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Theory]
    [InlineData("", "s")]
    [InlineData("c", " ")]
    public async Task Connect_BlankFields_AreMissingClient(string id, string secret)
    {
        var (service, connection, _) = Create();

        var ex = await Assert.ThrowsAsync<DriveConnectException>(() =>
            service.ConnectAsync(id, secret, _ => { }, TestContext.Current.CancellationToken));

        Assert.Equal(DriveConnectFailure.MissingClient, ex.Failure);
        Assert.Null(connection.ClientId);
    }

    [Fact]
    public async Task Disconnect_RevokesBestEffortAndClears()
    {
        var (service, connection, authorizer) = Create();
        await service.ConnectAsync("cid", "sec", _ => { }, TestContext.Current.CancellationToken);
        authorizer.Revoke = _ => throw new HttpRequestException("offline");

        await service.DisconnectAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["rt-1"], authorizer.Revoked);
        Assert.False(connection.IsConnected);
        Assert.Null(connection.AccountEmail);
        Assert.False(connection.SignInExpired);
    }
}
