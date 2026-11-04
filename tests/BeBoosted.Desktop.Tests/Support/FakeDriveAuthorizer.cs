using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Drive;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Tests.Support;

/// <summary>Returns a refresh token, throws a chosen failure, or waits on a gate until cancelled.</summary>
public sealed class FakeDriveAuthorizer : IDriveAuthorizer
{
    public string RefreshToken { get; set; } = "refresh-1";
    public Exception? Failure { get; set; }
    public TaskCompletionSource? Gate { get; set; }
    public Uri ConsentUri { get; set; } = new("https://accounts.google.com/o/oauth2/v2/auth?client_id=x");
    public List<string> Revoked { get; } = [];

    public async Task<string> AuthorizeAsync(
        string clientId, string clientSecret, Action<Uri> openBrowser, CancellationToken ct)
    {
        openBrowser(ConsentUri);
        if (Gate is { } gate) await gate.Task.WaitAsync(ct);
        if (Failure is { } failure) throw failure;
        return RefreshToken;
    }

    public Task RevokeAsync(string refreshToken, CancellationToken ct)
    {
        Revoked.Add(refreshToken);
        return Task.CompletedTask;
    }
}

public static class TestDrive
{
    /// <summary>A real Drive settings view model over fakes, for shells that only need it present.</summary>
    public static DriveSettingsViewModel Settings(
        ISettingsStore? store = null, ISecretProtector? protector = null)
    {
        var connection = new DriveConnection(store ?? new InMemorySettingsStore());
        var service = new DriveConnectionService(
            connection, protector ?? new ReversibleTestProtector(),
            new FakeDriveAuthorizer(), new FakeDriveClient());
        return new DriveSettingsViewModel(service, connection, new FakeFileReveal());
    }
}

/// <summary>
/// The Drive pieces a test shell is built over: the connection (set
/// <c>ProtectedRefreshToken</c> to mark it connected) and the fake client (seed items).
/// Pass one to <c>TestShell.Create(drive: ...)</c> to keep hold of them.
/// </summary>
public sealed class TestDriveHost
{
    public TestDriveHost(ISettingsStore? store = null)
    {
        Connection = new DriveConnection(store ?? new InMemorySettingsStore());
    }

    public DriveConnection Connection { get; }

    public FakeDriveClient Client { get; } = new();
}
